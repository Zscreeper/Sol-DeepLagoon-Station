using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared.Preferences;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;

namespace Content.Tests.Server;

public sealed partial class ExchangeBankTests
{
    private async Task<(Guid User, ExchangeResult Wallet)> TerminalRecipient()
    {
        var user = Guid.NewGuid();
        await using (var db = new SqliteServerDbContext(_options))
        {
            db.Preference.Add(new Preference { UserId = user, AdminOOCColor = "#FF0000", LagoonCoins = 10 });
            await db.SaveChangesAsync();
        }
        var backend = new ServerDbSqlite(() => _options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        await backend.SaveCharacterSlotAsync(new NetUserId(user), new HumanoidCharacterProfile().WithBankBalance(1000), 0);
        await using var read = new SqliteServerDbContext(_options);
        return (user, await ExchangeOperations.Read(read, user, 0, 0));
    }

    private TerminalPaymentRequest TerminalRequest(ExchangeResult sender, Guid recipient, ExchangeResult receiver,
        string currency = "spessos", long units = 500) => new(Guid.NewGuid(), _user, 0, sender.ProfileId,
        recipient, 0, receiver.ProfileId, "", currency, units, "Исполнитель", "Получатель", "trade",
        RecipientAddress: currency is "spessos" or "LC" ? "" : receiver.Address);

    [Test]
    public async Task TerminalConcurrentBankPaymentsAndLostAcknowledgmentDebitExactlyOnce()
    {
        var (recipient, receiver) = await TerminalRecipient();
        TerminalPaymentRequest request;
        await using (var db = new SqliteServerDbContext(_options))
            request = TerminalRequest(await ExchangeOperations.Read(db, _user, 0, 0), recipient, receiver);
        async Task<TerminalPaymentResult> Pay()
        {
            await using var db = new SqliteServerDbContext(_options);
            return await ExchangeOperations.PayTerminal(db, request);
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(Pay)));
        Assert.That(results.Distinct().Count(), Is.EqualTo(1));
        Assert.That(results.All(result => result.Transfer == null), Is.True);
        await using var read = new SqliteServerDbContext(_options);
        Assert.That((await ExchangeOperations.Read(read, _user, 0, 0)).Bank, Is.EqualTo(799500));
        Assert.That((await ExchangeOperations.Read(read, recipient, 0, 0)).Bank, Is.EqualTo(1500));
        Assert.That(await read.BankFinancialOperations.CountAsync(p => p.Kind == "terminal_payment"), Is.EqualTo(1));
        Assert.That(await read.LagoonEconomyRecords.CountAsync(p => p.Id.StartsWith("terminal:payment:")), Is.EqualTo(1));
        // A different customer presenting the same invoice gets the original receipt, not another debit.
        var (other, otherWallet) = await TerminalRecipient();
        await using var second = new SqliteServerDbContext(_options);
        var result = await ExchangeOperations.PayTerminal(second, request with { Sender = other, SenderProfile = otherWallet.ProfileId });
        Assert.That(result.Request.Sender, Is.EqualTo(_user));
        Assert.That((await ExchangeOperations.Read(second, other, 0, 0)).Bank, Is.EqualTo(1000));
    }

    [Test]
    public async Task TerminalInsufficientMoneyAndChangedRecipientRollBackWithoutAReceipt()
    {
        var (recipient, receiver) = await TerminalRecipient();
        TerminalPaymentRequest request;
        await using (var db = new SqliteServerDbContext(_options))
            request = TerminalRequest(await ExchangeOperations.Read(db, _user, 0, 0), recipient, receiver, units: 800001);
        await using (var db = new SqliteServerDbContext(_options))
            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () => await ExchangeOperations.PayTerminal(db, request))!.Message,
                Is.EqualTo("insufficient_funds"));
        await using (var db = new SqliteServerDbContext(_options))
            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () => await ExchangeOperations.PayTerminal(db,
                request with { Units = 500, RecipientProfile = receiver.ProfileId + 9999 }))!.Message, Is.EqualTo("recipient_changed"));
        await using var read = new SqliteServerDbContext(_options);
        Assert.That((await ExchangeOperations.Read(read, _user, 0, 0)).Bank, Is.EqualTo(800000));
        Assert.That((await ExchangeOperations.Read(read, recipient, 0, 0)).Bank, Is.EqualTo(1000));
        Assert.That(await read.LagoonEconomyRecords.CountAsync(p => p.Id.StartsWith("terminal:payment:")), Is.Zero);
    }

    [Test]
    public async Task TerminalLcPaymentTouchesAccountWalletsAndJournalsBothSidesOnce()
    {
        var (recipient, receiver) = await TerminalRecipient();
        TerminalPaymentRequest request;
        await using (var db = new SqliteServerDbContext(_options))
            request = TerminalRequest(await ExchangeOperations.Read(db, _user, 0, 0), recipient, receiver, "LC", 25);
        await using (var db = new SqliteServerDbContext(_options)) await ExchangeOperations.PayTerminal(db, request);
        await using (var db = new SqliteServerDbContext(_options)) await ExchangeOperations.PayTerminal(db, request);
        await using var read = new SqliteServerDbContext(_options);
        Assert.That((await read.Preference.SingleAsync(p => p.UserId == _user)).LagoonCoins, Is.EqualTo(75));
        Assert.That((await read.Preference.SingleAsync(p => p.UserId == recipient)).LagoonCoins, Is.EqualTo(35));
        Assert.That(await read.LagoonCoinOperations.CountAsync(p => p.OperationId.StartsWith("terminal:payment:")), Is.EqualTo(2));
        Assert.That((await ExchangeOperations.Read(read, _user, 0, 0)).Bank, Is.EqualTo(800000));
        Assert.That((await ExchangeOperations.Read(read, recipient, 0, 0)).Bank, Is.EqualTo(1000));
    }

    [TestCase("contrib")]
    [TestCase("ideas")]
    [TestCase("goida")]
    public async Task TerminalCryptoRequiresWalletGrantAndTransfersExactSmallestUnits(string asset)
    {
        var (recipient, receiver) = await TerminalRecipient();
        TerminalPaymentRequest request;
        long bank;
        await using (var db = new SqliteServerDbContext(_options))
        {
            var sender = await ExchangeOperations.Read(db, _user, 0, 0);
            var login = await ExchangeOperations.LoginAccess(db, _user, 0, new(sender.Address, "terminal-secret", sender.ProfileId));
            var funded = await ExchangeOperations.Trade(db, _user,
                new(Guid.NewGuid(), 0, asset, 2000, true, long.MaxValue, sender.ProfileId, WalletAddress: sender.Address, WalletVersion: login.Version), 1);
            bank = funded.Bank;
            request = TerminalRequest(sender, recipient, receiver, asset, 1234) with { SenderAddress = sender.Address, WalletVersion = login.Version };
        }
        await using (var db = new SqliteServerDbContext(_options))
            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () => await ExchangeOperations.PayTerminal(db,
                request with { WalletVersion = Guid.NewGuid() }))!.Message, Is.EqualTo("wallet_locked"));
        await using (var db = new SqliteServerDbContext(_options))
        {
            var paid = await ExchangeOperations.PayTerminal(db, request);
            var transfer = paid.Transfer!;
            Assert.That((transfer.Operation, transfer.Asset, transfer.Units), Is.EqualTo((request.Invoice, asset, request.Units)));
            Assert.That((transfer.Sender, transfer.Recipient), Is.EqualTo((_user, recipient)));
            Assert.That((transfer.SenderAddress, transfer.RecipientAddress), Is.EqualTo((request.SenderAddress, receiver.Address)));
        }
        // The committed receipt is authoritative even when authorization has subsequently expired.
        await using (var db = new SqliteServerDbContext(_options))
        {
            var replay = await ExchangeOperations.PayTerminal(db, request with { WalletVersion = Guid.NewGuid() });
            Assert.That(replay.Transfer, Is.Null);
        }
        await using var read = new SqliteServerDbContext(_options);
        var after = await ExchangeOperations.Read(read, _user, 0, 2);
        Assert.That(after.Wallet[asset], Is.EqualTo(766));
        Assert.That(after.Bank, Is.EqualTo(bank));
        Assert.That((await ExchangeOperations.Read(read, recipient, 0, 2)).Wallet[asset], Is.EqualTo(1234));
        Assert.That(await read.BankFinancialOperations.CountAsync(p => p.Kind == "terminal_crypto_payment"), Is.EqualTo(1));
        var recipientAccess = await ExchangeOperations.LoginAccess(read, recipient, 0,
            new(receiver.Address, "terminal-destination", receiver.ProfileId));
        var now = DateTimeOffset.UtcNow.AddSeconds(1).ToUnixTimeMilliseconds();
        var outgoing = await ExchangeOperations.ReadDeepTradeHistory(read, request.SenderAddress, request.WalletVersion!.Value,
            now, asset, "terminalOut", 0, 0, 0);
        var incoming = await ExchangeOperations.ReadDeepTradeHistory(read, receiver.Address, recipientAccess.Version,
            now, asset, "terminalIn", 0, 0, 0);
        var debit = outgoing.Rows.Single();
        var credit = incoming.Rows.Single();
        Assert.That((debit.Units, debit.Balance, debit.Address), Is.EqualTo((-1234L, 766L, receiver.Address)));
        Assert.That((credit.Units, credit.Balance, credit.Address), Is.EqualTo((1234L, 1234L, request.SenderAddress)));
    }

    [Test]
    public async Task TerminalOrganizationOnlyAcceptsSpessosAndChangedInvoiceCannotReuseAReceipt()
    {
        TerminalPaymentRequest request;
        await using (var db = new SqliteServerDbContext(_options))
        {
            var sender = await ExchangeOperations.Read(db, _user, 0, 0);
            request = new(Guid.NewGuid(), _user, 0, sender.ProfileId, Guid.Empty, 0, 0,
                "Medical", "spessos", 50, "Врач", "Госпиталь", "medical");
        }
        await using (var db = new SqliteServerDbContext(_options))
            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () => await ExchangeOperations.PayTerminal(db,
                request with { Currency = "LC" }))!.Message, Is.EqualTo("invalid_invoice"));
        await using (var db = new SqliteServerDbContext(_options)) await ExchangeOperations.PayTerminal(db, request);
        await using (var db = new SqliteServerDbContext(_options))
            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () => await ExchangeOperations.PayTerminal(db,
                request with { Units = 51 }))!.Message, Is.EqualTo("invoice_changed"));
        await using var read = new SqliteServerDbContext(_options);
        Assert.That((await ExchangeOperations.Read(read, _user, 0, 0)).Bank, Is.EqualTo(799950));
    }
}
