using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Content.Server.Database;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;

namespace Content.Tests.Server;

public sealed partial class ExchangeBankTests
{
    [Test]
    public async Task DeepTradeTransferHasTwoPrivateViewsAndOneMovementPerWalletAcrossConcurrentRetries()
    {
        ExchangeWalletAccess sender, recipient;
        ExchangeTransferRequest request;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await using (var setup = new SqliteServerDbContext(_options))
        {
            var first = await ExchangeOperations.Read(setup, _user, 0, now);
            var second = await ExchangeOperations.Read(setup, _user, 1, now);
            sender = await ExchangeOperations.LoginAccess(setup, _user, 0, new(first.Address, "first-password", first.ProfileId));
            recipient = await ExchangeOperations.LoginAccess(setup, _user, 1, new(second.Address, "second-password", second.ProfileId));
            await ExchangeOperations.Deposit(setup, _user, 0, "ideas", 2_000, Guid.NewGuid(), null, now,
                walletAddress: sender.Address, walletVersion: sender.Version);
            request = new(Guid.NewGuid(), 0, first.ProfileId, second.Address, second.ProfileId,
                "ideas", 700, sender.Address, sender.Version);
        }

        async Task<ExchangeResult> Transfer()
        {
            await using var db = new SqliteServerDbContext(_options);
            return await ExchangeOperations.Transfer(db, _user, request, now);
        }
        var transfers = await Task.WhenAll(Task.Run(Transfer), Task.Run(Transfer));
        Assert.That(transfers.Count(result => result.Applied), Is.EqualTo(1));

        await using var read = new SqliteServerDbContext(_options);
        var through = DateTimeOffset.UtcNow.AddSeconds(1).ToUnixTimeMilliseconds();
        var outgoing = await ExchangeOperations.ReadDeepTradeHistory(read, sender.Address, sender.Version, through,
            "ideas", "transferOut", 0, 0, 0);
        var incoming = await ExchangeOperations.ReadDeepTradeHistory(read, recipient.Address, recipient.Version, through,
            "ideas", "transferIn", 0, 0, 0);
        var debit = outgoing.Rows.Single();
        var credit = incoming.Rows.Single();
        Assert.That((debit.Address, debit.Units, debit.Balance), Is.EqualTo((recipient.Address, -700L, 1300L)));
        Assert.That((credit.Address, credit.Units, credit.Balance), Is.EqualTo((sender.Address, 700L, 700L)));
        Assert.That(JsonSerializer.Serialize(outgoing), Does.Not.Contain(_user.ToString()).And.Not.Contain(sender.Address));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ExchangeOperations.ReadDeepTradeHistory(read, recipient.Address, sender.Version, through, "", "", 0, 0, 0))!
            .Message, Is.EqualTo("wallet_locked"));

        var rotated = await ExchangeOperations.ChangePassword(read, _user, 0,
            new(sender.Address, request.ProfileId, "first-password", "new-password"));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ExchangeOperations.ReadDeepTradeHistory(read, sender.Address, sender.Version, through, "", "", 0, 0, 0))!
            .Message, Is.EqualTo("wallet_locked"));
        var filtered = await ExchangeOperations.ReadDeepTradeHistory(read, sender.Address, rotated, through,
            "ideas", "transferOut", debit.At, debit.At, 0);
        Assert.That(filtered.Rows, Has.Length.EqualTo(1));
        Assert.That(filtered.Rows[0], Is.EqualTo(debit));
        Assert.That((await ExchangeOperations.ReadDeepTradeHistory(read, sender.Address, rotated, through,
            "contrib", "", 0, 0, 0)).Rows, Is.Empty);
    }

    [Test]
    public async Task DeepTradeBackfillResumesAmongEqualTimestampsAndExpiresOnlyTheIndex()
    {
        var time = DateTimeOffset.UtcNow.AddMinutes(-1);
        var through = time.AddMinutes(2).ToUnixTimeMilliseconds();
        ExchangeWalletAccess wallet;
        await using (var db = new SqliteServerDbContext(_options))
        {
            var initial = await ExchangeOperations.Read(db, _user, 0, through);
            wallet = await ExchangeOperations.LoginAccess(db, _user, 0, new(initial.Address, "backfill-password", initial.ProfileId));
            for (var i = 0; i < 260; i++)
                SeedDeepTradeAudit(db, wallet.Address, "contrib", time, Guid.NewGuid(), i % 2 == 0);
            SeedDeepTradeAudit(db, wallet.Address, "ideas", time.AddDays(-91), Guid.NewGuid(), false);
            await db.SaveChangesAsync();
        }

        async Task<bool> Maintain(long now)
        {
            await using var db = new SqliteServerDbContext(_options);
            return await ExchangeOperations.MaintainDeepTradeHistory(db, now);
        }
        Assert.That(await Maintain(through), Is.True);
        await using (var partial = new SqliteServerDbContext(_options))
        {
            var result = await ExchangeOperations.ReadDeepTradeHistory(partial, wallet.Address, wallet.Version, through,
                "contrib", "mining", 0, 0, 0);
            Assert.That(result.Indexing, Is.True);
            Assert.That(result.More, Is.True);
        }
        Assert.That(await Maintain(through), Is.False);
        await using (var read = new SqliteServerDbContext(_options))
        {
            var page = await ExchangeOperations.ReadDeepTradeHistory(read, wallet.Address, wallet.Version, through,
                "contrib", "mining", 0, 0, 250);
            Assert.That(page.Indexing, Is.False);
            Assert.That(page.More, Is.False);
            Assert.That(page.Rows, Has.Length.EqualTo(10));
            Assert.That(page.Rows.All(row => row.Units == 10 && row.Balance == 50), Is.True);
            Assert.That(await read.LagoonEconomyRecords.CountAsync(row => row.Id.StartsWith("deeptrade:history:")), Is.EqualTo(260));
        }

        var expiry = time.AddDays(91).ToUnixTimeMilliseconds();
        Assert.That(await Maintain(expiry), Is.True);
        Assert.That(await Maintain(expiry), Is.False);
        await using var expired = new SqliteServerDbContext(_options);
        Assert.That(await expired.LagoonEconomyRecords.CountAsync(row => row.Id.StartsWith("deeptrade:history:")), Is.Zero);
        Assert.That(await expired.BankFinancialOperations.CountAsync(), Is.EqualTo(261));
    }

    [Test]
    public async Task DepositReplayReturnsSelectedWalletAndColdPublicMarketReadDoesNotWrite()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await using var db = new SqliteServerDbContext(_options);
        var market = await ExchangeOperations.ReadDeepTradeMarket(db, now);
        Assert.That(market.Pools.Keys, Is.EquivalentTo(ExchangeMarket.Assets.Select(asset => asset.Id)));
        Assert.That(await db.LagoonEconomyRecords.CountAsync(), Is.Zero);

        var original = await ExchangeOperations.Read(db, _user, 0, now);
        var extra = await ExchangeOperations.LoginAccess(db, _user, 0, new("", "deposit-password", original.ProfileId, true));
        var id = Guid.NewGuid();
        await ExchangeOperations.Deposit(db, _user, 0, "goida", 320, id, null, now,
            walletAddress: extra.Address, walletVersion: extra.Version);
        var replay = await ExchangeOperations.Deposit(db, _user, 0, "goida", 320, id, null, now,
            walletAddress: extra.Address, walletVersion: extra.Version);
        Assert.That(replay.Applied, Is.False);
        Assert.That(replay.Address, Is.EqualTo(extra.Address));
        Assert.That(replay.Wallet["goida"], Is.EqualTo(320));
        Assert.That((await ExchangeOperations.Read(db, _user, 0, now)).Wallet, Is.Empty);
        Assert.That(await db.LagoonEconomyRecords.CountAsync(row => row.Id.StartsWith("deeptrade:history:")), Is.EqualTo(1));
    }

    [Test]
    public async Task PortfolioUsesActorBankAndForeignAdditionalWalletWithoutLoadingOrWritingMarket()
    {
        var (owner, ownerProfile) = await TerminalRecipient();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        ExchangeWalletAccess extra;
        int actorProfile;
        await using (var setup = new SqliteServerDbContext(_options))
        {
            actorProfile = (await ExchangeOperations.Read(setup, _user, 0, now)).ProfileId;
            (await setup.Profile.SingleAsync(p => p.Id == actorProfile)).CharacterName = "Portfolio actor";
            (await setup.Profile.SingleAsync(p => p.Id == ownerProfile.ProfileId)).CharacterName = "Portfolio owner";
            await setup.SaveChangesAsync();
            extra = await ExchangeOperations.LoginAccess(setup, owner, 0, new("", "foreign-password", ownerProfile.ProfileId, true));
            await ExchangeOperations.Deposit(setup, owner, 0, "ideas", 1200, Guid.NewGuid(), null, now,
                walletAddress: extra.Address, walletVersion: extra.Version);
            Assert.That((await ExchangeOperations.LoginAccess(setup, _user, 0,
                new(extra.Address, "foreign-password", actorProfile))).Version, Is.EqualTo(extra.Version));
            await setup.LagoonEconomyRecords.Where(row => row.Id == "exchange:market:v1").ExecuteDeleteAsync();
        }

        await using var db = new SqliteServerDbContext(_options);
        var result = await ExchangeOperations.ReadDeepTradePortfolio(db, _user, 0, actorProfile, extra.Address, extra.Version);
        Assert.That(result.Bank, Is.EqualTo(800000));
        Assert.That(result.Character, Is.EqualTo("Portfolio owner"));
        Assert.That(result.Balances["ideas"], Is.EqualTo(1200));
        Assert.That(await db.LagoonEconomyRecords.AnyAsync(row => row.Id == "exchange:market:v1"), Is.False);
        Assert.That(db.ChangeTracker.HasChanges(), Is.False);
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ExchangeOperations.ReadDeepTradePortfolio(db, _user, 1, actorProfile, extra.Address, extra.Version))!
            .Message, Is.EqualTo("character_changed"));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ExchangeOperations.ReadDeepTradePortfolio(db, _user, 0, actorProfile, extra.Address, Guid.NewGuid()))!
            .Message, Is.EqualTo("wallet_locked"));
    }

    [Test]
    public async Task LegacyWalletGrantIsVersionedOnSuccessfulLoginAndOldGrantCannotReadPortfolio()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string address;
        int profile;
        await using (var setup = new SqliteServerDbContext(_options))
        {
            var wallet = await ExchangeOperations.Read(setup, _user, 0, now);
            (address, profile) = (wallet.Address, wallet.ProfileId);
            await ExchangeOperations.LoginAccess(setup, _user, 0, new(address, "legacy-password", profile));
            var hash = await setup.LagoonEconomyRecords.SingleAsync(row => row.Id == "exchange:password:" + address);
            var legacy = JsonNode.Parse(hash.Data)!.AsObject();
            legacy.Remove("Version");
            hash.Data = legacy.ToJsonString();
            await setup.SaveChangesAsync();
        }

        await using var db = new SqliteServerDbContext(_options);
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ExchangeOperations.ReadDeepTradePortfolio(db, _user, 0, profile, address, Guid.Empty))!
            .Message, Is.EqualTo("wallet_locked"));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ExchangeOperations.LoginAccess(db, _user, 0, new(address, "incorrect-password", profile)))!
            .Message, Is.EqualTo("bad_credentials"));
        var migrated = await ExchangeOperations.LoginAccess(db, _user, 0, new(address, "legacy-password", profile));
        Assert.That(migrated.Version, Is.Not.EqualTo(Guid.Empty));
        Assert.That((await ExchangeOperations.LoginAccess(db, _user, 0, new(address, "legacy-password", profile))).Version,
            Is.EqualTo(migrated.Version));
        var portfolio = await ExchangeOperations.ReadDeepTradePortfolio(db, _user, 0, profile, address, migrated.Version);
        Assert.That(portfolio.Bank, Is.EqualTo(800000));
        Assert.That(portfolio.Balances, Is.Empty);
    }

    private void SeedDeepTradeAudit(ServerDbContext db, string address, string asset, DateTimeOffset at, Guid id, bool delivered)
    {
        db.BankFinancialOperations.Add(new BankFinancialOperation
        {
            TransactionId = id,
            CreatedAt = at.UtcDateTime,
            Kind = "crypto_mining",
            Character = "Miner",
            UserId = _user,
            Delivered = delivered,
        });
        db.LagoonEconomyRecords.Add(new LagoonEconomyRecord
        {
            Id = ExchangeOperations.AuditPrefix + id.ToString("N"),
            UserId = _user,
            Data = JsonSerializer.Serialize(new ExchangeAudit(Guid.NewGuid(), asset, 10, address, 40, 50)),
        });
    }
}
