using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared.Preferences;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;

namespace Content.Tests.Server;

/// <summary>Every operation reopens SQLite: no test relies on an in-memory account or successful ECS delivery.</summary>
[TestFixture]
public sealed class PersonalStorageTests
{
    private string _path = "";
    private DbContextOptions<SqliteServerDbContext> _options = default!;
    private Guid _user;
    private Guid _run;
    private int _profile;
    private DateTime _clock;
    private static readonly DateTime Now = new(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);
    private SqliteServerDbContext Db() => new(_options);

    [SetUp]
    public async Task Setup()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
        _path = Path.Combine(Path.GetTempPath(), "personal-storage-" + Guid.NewGuid() + ".db");
        _options = new DbContextOptionsBuilder<SqliteServerDbContext>().UseSqlite($"Data Source={_path};Pooling=False").Options;
        _user = Guid.NewGuid(); _run = Guid.NewGuid(); _clock = Now;
        await using (var db = Db())
        {
            await db.Database.MigrateAsync();
            db.Preference.Add(new Preference { UserId = _user, AdminOOCColor = "#FF0000", LagoonCoins = 20 });
            await db.SaveChangesAsync();
        }
        var backend = new ServerDbSqlite(() => _options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        await backend.SaveCharacterSlotAsync(new NetUserId(_user), new HumanoidCharacterProfile().WithBankBalance(1000000), 0);
        await using var read = Db();
        _profile = (await read.Profile.SingleAsync()).Id;
        await CrashRecoveryOperations.Boot(read, "test", _run, Now);
    }

    [TearDown]
    public void Cleanup() { SqliteConnection.ClearAllPools(); File.Delete(_path); File.Delete(_path + "-wal"); File.Delete(_path + "-shm"); }

    private Task<PersonalStorageAccount> Purchase(Guid? request = null) => WithDb(db => PersonalStorageOperations.Purchase(db, "test", _run, _user, _profile, request ?? Guid.NewGuid()));
    private Task<PersonalStorageAccount> Account() => WithDb(db => PersonalStorageOperations.Get(db, "test", _run, _user));
    private async Task<T> WithDb<T>(Func<SqliteServerDbContext, Task<T>> operation) { await using var db = Db(); return await operation(db); }
    private PersonalStorageSnapshot Item(Guid? id = null)
    {
        const string yaml = "meta:\n  format: 7\nentities: []\n";
        return new(new(id ?? Guid.NewGuid(), "ResearchDisk", "Saved item", 1, 1, PersonalStorageOperations.Hash(yaml)), yaml);
    }
    private async Task Deposit(PersonalStorageSnapshot item, Guid? recovery = null)
    {
        await using var db = Db();
        await PersonalStorageOperations.Deposit(db, "test", _run, _user, item, new("test", _run, recovery == null ? [] : [recovery.Value]));
    }
    private RecoveryExternal Delivery(Guid? identity = null, bool insured = true) => new("test", _run,
        [new(identity ?? Guid.NewGuid(), 1, _user, _profile, 1, "ResearchDisk", RecoveryLocation.Carried, null, [], "uid: 1\ncomponents: []\n", Insured: insured)]);
    private async Task<Guid> Crash()
    {
        var next = Guid.NewGuid();
        await using var db = Db();
        _clock = _clock.AddHours(1);
        await CrashRecoveryOperations.Boot(db, "test", next, _clock);
        _run = next;
        return next;
    }

    [Test]
    public async Task WarehouseOnlyBootCompletesUnpublishedWithdrawalWithoutIssuingInsurance()
    {
        var stored = Item(); var withdrawing = Item(); var published = Item(); var pending = Item();
        await Deposit(stored); await Deposit(withdrawing); await Deposit(published); await Deposit(pending);
        var reserved = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, withdrawing.Item.Id, reserved);
        var pendingDelivery = Delivery(insured: false);
        var publishedDelivery = Delivery(insured: false);
        foreach (var (item, delivery) in new[] { (pending, pendingDelivery), (published, publishedDelivery) })
        {
            var claim = Guid.NewGuid();
            await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, claim);
            await using (var db = Db()) await PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, item.Item.Id, claim, _profile, delivery);
        }
        await using (var db = Db()) await CrashRecoveryOperations.AcknowledgeDelivery(db, "test", _run, publishedDelivery.Assets[0].Identity, _user, _profile);
        var insured = Delivery().Assets.Single(); var refund = new RecoveryPurchase(Guid.NewGuid(), _user, _profile, 123, [Guid.NewGuid()]);
        await using (var db = Db()) await CrashRecoveryOperations.Write(db, "test", _run, [insured], [refund], Now);
        var original = _run; var next = Guid.NewGuid();
        await using (var db = Db())
        {
            var boot = await CrashRecoveryOperations.Boot(db, "test", next, Now.AddHours(1), insurance: false);
            Assert.That(boot.Incidents.SelectMany(incident => incident.Assets).Select(asset => asset.Identity),
                Is.EquivalentTo(pendingDelivery.Assets.Select(asset => asset.Identity)));
            Assert.That(boot.Incidents.All(incident => incident.TransactionsOnly && incident.Purchases.Length == 0), Is.True);
        }
        _run = next;
        var account = await Account();
        Assert.That(account.Catalog.Select(item => item.Id), Is.EquivalentTo(new[] { stored.Item.Id, withdrawing.Item.Id }));
        Assert.That(account.Catalog.All(item => item.State == "stored"), Is.True);
        await using (var db = Db()) await CrashRecoveryOperations.Claim(db, "test", original, next, _user, _profile,
            pendingDelivery.Assets.Select(asset => asset.Identity).ToArray(), [], external: true);
        // A second crash before publication must still resume the same external transaction.
        var third = Guid.NewGuid();
        await using (var db = Db())
        {
            var boot = await CrashRecoveryOperations.Boot(db, "test", third, Now.AddHours(2), insurance: false);
            Assert.That(boot.Incidents.SelectMany(incident => incident.Assets).Count(asset => asset.Location == RecoveryLocation.Carried), Is.EqualTo(1));
            await CrashRecoveryOperations.Claim(db, "test", next, third, _user, _profile,
                pendingDelivery.Assets.Select(asset => asset.Identity).ToArray(), [], external: true);
        }
        await using (var db = Db()) await CrashRecoveryOperations.AcknowledgeDelivery(db, "test", third, next, _user, _profile);
        var fourth = Guid.NewGuid();
        await using (var db = Db())
        {
            var boot = await CrashRecoveryOperations.Boot(db, "test", fourth, Now.AddHours(3), insurance: false);
            Assert.That(boot.Incidents.SelectMany(incident => incident.Assets).Where(asset => asset.Location == RecoveryLocation.Carried), Is.Empty);
            Assert.That((await db.Profile.SingleAsync()).BankBalance, Is.EqualTo(1000000));
            var insuredBoot = await CrashRecoveryOperations.Boot(db, "test", fourth, Now.AddHours(3));
            Assert.That(insuredBoot.Incidents.SelectMany(incident => incident.Assets)
                .Where(asset => asset.Location == RecoveryLocation.Carried).Select(asset => asset.Identity), Is.EquivalentTo(new[] { insured.Identity }));
            await CrashRecoveryOperations.Close(db, "test", fourth, Now.AddHours(3), endRound: true);
        }
        _run = Guid.NewGuid();
        await using (var db = Db())
            Assert.That((await CrashRecoveryOperations.Boot(db, "test", _run, Now.AddHours(4))).Incidents, Is.Empty);
        Assert.That((await Account()).Catalog, Is.Empty);
    }

    [TestCase(false, false, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    public async Task OnlyUnfinishedOrdinaryBoxDeliverySurvivesWithoutInsurance(bool claimed, bool published, bool pending)
    {
        var purchase = await Purchase();
        if (claimed)
        {
            await using (var db = Db()) await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user, purchase.BoxDelivery);
            if (published)
            { await using var db = Db(); await CrashRecoveryOperations.AcknowledgeDelivery(db, "test", _run, purchase.BoxDelivery, _user, 0); }
        }
        _run = Guid.NewGuid();
        await using (var db = Db()) await CrashRecoveryOperations.Boot(db, "test", _run, Now.AddHours(1), insurance: false);
        var account = await Account();
        Assert.That(account.TransactionBoxPending, Is.EqualTo(pending));
        if (!pending) return;
        await using (var db = Db()) await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user, account.BoxDelivery, new("test", _run, [Guid.NewGuid()]));
        await using (var db = Db()) await CrashRecoveryOperations.AcknowledgeDelivery(db, "test", _run, account.BoxDelivery, _user, 0);
        Assert.That((await Account()).TransactionBoxPending, Is.False);
    }

    [Test]
    public async Task UninsuredPaidCargoBoxRegistersWithoutCreatingARefundEntitlement()
    {
        var product = Guid.NewGuid();
        var payment = new RecoveryPayment("test", _run, [product], 100000, _user, _profile, Insured: false);
        await using (var db = Db())
        {
            CrashRecoveryOperations.RecordPayment(db, payment, _user, await db.Profile.SingleAsync(), Guid.NewGuid());
            await db.SaveChangesAsync();
        }
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.RecordPaidBox(db, "test", _run, _user, product)).Purchased, Is.True);
        await using (var db = Db())
        {
            var incident = await CrashRecoveryOperations.ReadIncident(db, "test", _run);
            Assert.That(incident.Purchases.Single().Insured, Is.False);
            Assert.That(CrashRecoveryOperations.Refundable(incident.Purchases.Single(), []), Is.False);
        }
    }

    [Test]
    public async Task MixedInsuranceClaimRetainsOnlyOrdinaryPendingAssetsWhenInsuranceIsDisabled()
    {
        var ordinary = Delivery(); var gear = Delivery().Assets.Single(); var source = _run;
        await using (var db = Db())
        {
            await CrashRecoveryOperations.ImportExternal(db, ordinary, _user, _profile, default);
            await db.SaveChangesAsync();
            await CrashRecoveryOperations.Write(db, "test", source, [gear], [], Now);
        }
        var next = Guid.NewGuid();
        await using (var db = Db()) await CrashRecoveryOperations.Boot(db, "test", next, Now.AddHours(1));
        await using (var db = Db()) await CrashRecoveryOperations.Claim(db, "test", source, next, _user, _profile,
            [ordinary.Assets[0].Identity, gear.Identity], []);
        await using (var db = Db())
        {
            var boot = await CrashRecoveryOperations.Boot(db, "test", Guid.NewGuid(), Now.AddHours(2), insurance: false);
            Assert.That(boot.Incidents.SelectMany(incident => incident.Assets).Where(asset => asset.Location == RecoveryLocation.Carried)
                .Select(asset => asset.Identity), Is.EquivalentTo(new[] { ordinary.Assets[0].Identity }));
        }
    }

    [Test]
    public async Task LegacyExternalReceiptsResumeWithoutMistakingInsuranceForWarehouseTransactions()
    {
        var ordinary = Delivery(); var gear = Delivery().Assets.Single();
        await using (var db = Db())
        {
            await CrashRecoveryOperations.ImportExternal(db, ordinary, _user, _profile, default);
            await db.SaveChangesAsync();
            await CrashRecoveryOperations.Write(db, "test", _run, [gear], [], Now);
            await CrashRecoveryOperations.RegisterPendingDelivery(db, "test", _run, Guid.NewGuid(), _user, _profile, [gear.Identity], default, external: false);
            await db.SaveChangesAsync();
            foreach (var row in await db.LagoonEconomyRecords.Where(row => row.Id.Contains(":d:")).ToListAsync())
            {
                var legacy = System.Text.Json.Nodes.JsonNode.Parse(row.Data)!.AsObject();
                legacy.Remove("External"); legacy.Remove("ExternalAssets");
                row.Data = legacy.ToJsonString();
            }
            await db.SaveChangesAsync();
        }
        await using (var db = Db())
        {
            var boot = await CrashRecoveryOperations.Boot(db, "test", Guid.NewGuid(), Now.AddHours(1), insurance: false);
            Assert.That(boot.Incidents.SelectMany(incident => incident.Assets).Select(asset => asset.Identity),
                Is.EquivalentTo(new[] { ordinary.Assets[0].Identity }));
        }
    }

    [Test]
    public async Task PurchaseAndExpansionReplayNeverDoubleDebit()
    {
        var purchase = Guid.NewGuid(); var expand = Guid.NewGuid();
        await Purchase(purchase); await Purchase(purchase);
        for (var i = 0; i < 2; i++)
        { await using var db = Db(); Assert.That((await PersonalStorageOperations.Expand(db, "test", _run, _user, expand)).Capacity, Is.EqualTo(110)); }
        await using var read = Db();
        Assert.Multiple(() =>
        {
            Assert.That(read.Profile.Single().BankBalance, Is.EqualTo(900000));
            Assert.That(read.Preference.Single().LagoonCoins, Is.EqualTo(15));
            Assert.That(read.LagoonCoinOperations.Count(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task LegacyCapacityIsRecomputedWithoutLosingPurchasedSlotsOrContents()
    {
        await Purchase();
        await using (var db = Db()) await PersonalStorageOperations.Expand(db, "test", _run, _user, Guid.NewGuid());
        var snapshot = Item();
        snapshot = snapshot with { Item = snapshot.Item with { Contents = [new("Crowbar", "Nested crowbar", 1)] } };
        await Deposit(snapshot);
        await using (var db = Db())
        {
            var row = await db.LagoonEconomyRecords.SingleAsync(r => r.Id == "personal-v1:test:owner:" + _user.ToString("N"));
            var account = System.Text.Json.JsonSerializer.Deserialize<PersonalStorageAccount>(row.Data)!;
            row.Data = System.Text.Json.JsonSerializer.Serialize(account with { Capacity = 60 });
            await db.SaveChangesAsync();
        }
        var restored = await Account();
        Assert.That(restored.Capacity, Is.EqualTo(110));
        Assert.That(restored.Catalog.Single().Id, Is.EqualTo(snapshot.Item.Id));
        Assert.That(restored.Catalog.Single().Contents!.Single().Name, Is.EqualTo("Nested crowbar"));
    }

    [Test]
    public async Task FailedExpansionRollsBackReceiptAndCanRetryWithSameRequest()
    {
        await Purchase(); var request = Guid.NewGuid();
        await using (var db = Db()) await db.Preference.ExecuteUpdateAsync(s => s.SetProperty(p => p.LagoonCoins, 0));
        await using (var db = Db()) Assert.ThrowsAsync<InsufficientLagoonCoinsException>(() => PersonalStorageOperations.Expand(db, "test", _run, _user, request));
        Assert.That((await Account()).Capacity, Is.EqualTo(100));
        await using (var db = Db()) await db.Preference.ExecuteUpdateAsync(s => s.SetProperty(p => p.LagoonCoins, 5));
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.Expand(db, "test", _run, _user, request)).Capacity, Is.EqualTo(110));
    }

    [Test]
    public async Task CrashPreservesAccountCapacityCatalogAndResetsInterruptedClaim()
    {
        await Purchase(); var item = Item(); await Deposit(item);
        await using (var db = Db()) await PersonalStorageOperations.Expand(db, "test", _run, _user, Guid.NewGuid());
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, Guid.NewGuid());
        var previous = _run;
        await Crash();
        var restored = await Account();
        Assert.Multiple(() =>
        {
            Assert.That(restored.Purchased, Is.True);
            Assert.That(restored.CrashVoucher, Is.True);
            Assert.That(restored.Capacity, Is.EqualTo(110));
            Assert.That(restored.Catalog.Single().State, Is.EqualTo("stored"));
            Assert.That(restored.Catalog.Single().Claim, Is.EqualTo(Guid.Empty));
        });
        await using (var db = Db()) Assert.That((await CrashRecoveryOperations.ReadIncident(db, "test", previous)).Run.State, Is.EqualTo("crashed"));
        await Crash();
        Assert.That((await Account()).Catalog.Single().Id, Is.EqualTo(item.Item.Id), "a second crash must retain transferred storage too");
    }

    [Test]
    public async Task IntermediateCleanLobbiesPreserveOfflineCrashStorageAndItsOriginalEpoch()
    {
        await Purchase(); var item = Item(); await Deposit(item);
        await using (var db = Db()) await PersonalStorageOperations.Expand(db, "test", _run, _user, Guid.NewGuid());
        var original = _run;
        await Crash(); // owner stays offline; head still references the crashed original
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, Now.AddHours(2));
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, Now.AddHours(2));
        await Crash();
        var reset = await Account();
        Assert.Multiple(() =>
        {
            Assert.That(reset.Purchased, Is.True);
            Assert.That(reset.CrashVoucher, Is.True);
            Assert.That(reset.Capacity, Is.EqualTo(110), "LC-purchased capacity is permanent across clean rounds");
            Assert.That(reset.Catalog.Single().Id, Is.EqualTo(item.Item.Id));
            Assert.That(reset.Epoch, Is.EqualTo(0), "An unissued crash claim must retain the epoch owning its snapshots.");
            Assert.That(reset.RecoveryOrigin, Is.EqualTo(original));
        });
        await using var read = Db();
        Assert.That(await PersonalStorageOperations.CleanupStep(read, "test"), Is.False);
        Assert.That(await read.LagoonEconomyRecords.AnyAsync(r => r.Id.Contains(":item:")), Is.True);
        Assert.That((await CrashRecoveryOperations.ReadIncident(read, "test", original)).Run.State, Is.EqualTo("crashed"));
    }

    [Test]
    public async Task OrdinaryNonCrashedRoundStillExpiresItsStorage()
    {
        await Purchase(); await Deposit(Item());
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock);
        await Crash();
        var account = await Account();
        Assert.That(account.Purchased, Is.False);
        Assert.That(account.Catalog, Is.Empty);
        await using var read = Db();
        Assert.That(await read.LagoonEconomyRecords.AnyAsync(row => row.Id.Contains(":item:")), Is.False);
    }

    [Test]
    public async Task PreparedButUnredeemedShipVoucherSurvivesAnotherCleanLobbyStop()
    {
        var identity = Guid.NewGuid();
        await using (var db = Db())
            await PersonalStorageOperations.RegisterShip(db, "test", _run,
                new(identity, _user, _profile, "test-vessel", "Original shuttle", null, false, Guid.NewGuid(), _run, Revision: 1));
        var original = _run;
        await Crash();
        await using (var db = Db())
            Assert.That((await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single().State, Is.EqualTo("voucher"));
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock);
        await Crash();
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.CleanupStep(db, "test"), Is.False);
        await using (var db = Db())
        {
            var ready = (await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single();
            Assert.That(ready.Identity, Is.EqualTo(identity));
            Assert.That(ready.State, Is.EqualTo("voucher"));
            var account = await PersonalStorageOperations.Get(db, "test", _run, _user);
            Assert.That(account.RecoveryOrigin, Is.EqualTo(original));
            Assert.That(account.Epoch, Is.Zero);
        }
    }

    [Test]
    public async Task SnapshotWriteFaultRollsBackCatalogAndGearTombstone()
    {
        await Purchase(); var item = Item(); var recoveryId = Guid.NewGuid();
        var source = Delivery(recoveryId).Assets.Single();
        await using (var db = Db()) await CrashRecoveryOperations.Write(db, "test", _run, [source], [], Now);
        await using (var db = Db()) await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_storage BEFORE INSERT ON lagoon_economy_records WHEN NEW.lagoon_economy_records_id LIKE '%:item:%' BEGIN SELECT RAISE(ABORT, 'simulated durable failure'); END");
        Assert.ThrowsAsync<DbUpdateException>(() => Deposit(item, recoveryId));
        Assert.That((await Account()).Catalog, Is.Empty);
        await using var read = Db();
        Assert.That((await CrashRecoveryOperations.ReadIncident(read, "test", _run)).Assets.Single().Location, Is.EqualTo(RecoveryLocation.Carried));
    }

    [Test]
    public async Task DepositTombstonePreventsGearRecoveryAndDuplicatePurchaseRefund()
    {
        await Purchase(); var id = Guid.NewGuid(); var item = Item();
        var asset = Delivery(id).Assets.Single();
        var payment = new RecoveryPurchase(id, _user, _profile, 100, [id]);
        await using (var db = Db()) await CrashRecoveryOperations.Write(db, "test", _run, [asset], [payment], Now);
        await Deposit(item, id); await Deposit(item, id);
        await using (var db = Db()) await CrashRecoveryOperations.Write(db, "test", _run, [asset with { Revision = 900 }], [], Now);
        await using var read = Db();
        var incident = await CrashRecoveryOperations.ReadIncident(read, "test", _run);
        Assert.That(incident.Assets.Single().Location, Is.EqualTo(RecoveryLocation.Destroyed));
        Assert.That(CrashRecoveryOperations.Refundable(payment, incident.Assets), Is.False);
        Assert.That((await Account()).Catalog, Has.Length.EqualTo(1));
    }

    [Test]
    public async Task CompletedWithdrawalSurvivesCrashOnlyThroughDeliveryLedgerAndCannotReplayDeposit()
    {
        await Purchase(); var item = Item(); await Deposit(item); var claim = Guid.NewGuid(); var delivery = Delivery();
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, claim);
        for (var i = 0; i < 2; i++)
        { await using var db = Db(); await PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, item.Item.Id, claim, _profile, delivery); }
        await Deposit(item); // replay of the old deposit cannot recreate a consumed snapshot
        Assert.That((await Account()).Catalog, Is.Empty);
        var original = _run;
        await Crash();
        Assert.That((await Account()).Catalog, Is.Empty);
        await using var read = Db();
        var incident = await CrashRecoveryOperations.ReadIncident(read, "test", original);
        Assert.That(incident.Assets.Single().Identity, Is.EqualTo(delivery.Assets.Single().Identity));
    }

    [Test]
    public async Task InvalidatedWithdrawalChecksTheExactCountAndNeverRestoresConsumedSnapshots()
    {
        await Purchase();
        var item = Item();
        await Deposit(item);
        var claim = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, claim);
        await using (var db = Db()) Assert.ThrowsAsync<InvalidOperationException>(() =>
            PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, item.Item.Id, claim, _profile, null, invalidatedEntities: 2));
        Assert.That((await Account()).Catalog, Has.Length.EqualTo(1));
        for (var i = 0; i < 2; i++)
        {
            await using var db = Db();
            await PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, item.Item.Id, claim, _profile, null, invalidatedEntities: 1);
        }
        await Deposit(item);
        Assert.That((await Account()).Catalog, Is.Empty);
        var originalRun = _run;
        await Crash();
        await using var read = Db();
        Assert.That((await CrashRecoveryOperations.ReadIncident(read, "test", originalRun)).Assets, Is.Empty);
        Assert.That((await Account()).Catalog, Is.Empty);
    }

    [Test]
    public async Task ClaimConflictAndBadSnapshotDoNotConsumeGoodSnapshot()
    {
        await Purchase(); var item = Item(); await Deposit(item); var claim = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, claim);
        await using (var db = Db()) Assert.ThrowsAsync<InvalidOperationException>(() => PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, Guid.NewGuid()));
        await using (var db = Db()) await PersonalStorageOperations.CancelWithdrawal(db, "test", _run, _user, item.Item.Id, claim);
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, Guid.NewGuid()), Is.EqualTo(item));
        var broken = Item() with { Data = "corrupt" };
        Assert.ThrowsAsync<InvalidOperationException>(() => Deposit(broken));
        Assert.That((await Account()).Catalog, Has.Length.EqualTo(1));
    }

    [Test]
    public async Task BoxClaimIsSingleUseOwnerBoundAndRealCrashCreatesFreshVoucher()
    {
        var account = await Purchase(); var originalClaim = account.BoxDelivery;
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user, originalClaim), Is.True);
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user, originalClaim), Is.False);
        Assert.That((await Account()).BoxDelivery, Is.EqualTo(Guid.Empty));
        await Crash();
        account = await Account();
        Assert.That(account.CrashVoucher, Is.True);
        Assert.That(account.BoxDelivery, Is.Not.EqualTo(originalClaim));
        var voucherId = Guid.NewGuid(); var claim = account.BoxDelivery;
        await using (var db = Db()) Assert.ThrowsAsync<InvalidOperationException>(() => PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user, claim));
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user, claim, new("test", _run, [voucherId])), Is.True);
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user, claim, new("test", _run, [voucherId])), Is.False);
        await using var read = Db();
        Assert.That((await CrashRecoveryOperations.ReadIncident(read, "test", _run)).Assets.Single(a => a.Identity == voucherId).Location,
            Is.EqualTo(RecoveryLocation.Destroyed));
    }

    [Test]
    public async Task ReplayingWithdrawalWithDifferentGraphCannotAuthorizeSecondDelivery()
    {
        await Purchase(); var item = Item(); await Deposit(item); var claim = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, claim);
        await using (var db = Db()) await PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, item.Item.Id, claim, _profile, Delivery());
        await using (var db = Db()) Assert.ThrowsAsync<InvalidOperationException>(() => PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, item.Item.Id, claim, _profile, Delivery()));
        await using var read = Db();
        Assert.That((await CrashRecoveryOperations.ReadIncident(read, "test", _run)).Assets, Has.Length.EqualTo(1));
    }

    [Test]
    public async Task SharedAccessPointNeedsNoPhysicalPurchaseButDoesNotGrantCrashBoxVoucher()
    {
        var account = await Account();
        Assert.That(account.Purchased, Is.False);
        var item = Item(); await Deposit(item);
        await Crash();
        account = await Account();
        Assert.That(account.Catalog.Single().Id, Is.EqualTo(item.Item.Id));
        Assert.That(account.CrashVoucher, Is.False);
        Assert.That(account.BoxDelivery, Is.EqualTo(Guid.Empty));
    }

    [Test]
    public async Task OfflineCleanupUsesBoundedDurablePagesAndKeepsPermanentUpgrades()
    {
        await using (var db = Db()) await PersonalStorageOperations.Expand(db, "test", _run, _user, Guid.NewGuid());
        for (var i = 0; i < 35; i++) await Deposit(Item());
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, Now.AddHours(1));
        var steps = 0;
        while (true)
        {
            await using var db = Db();
            var before = await db.LagoonEconomyRecords.CountAsync(r => r.Id.Contains(":item:") || r.Id.Contains(":receipt:"));
            if (!await PersonalStorageOperations.CleanupStep(db, "test")) break;
            var after = await db.LagoonEconomyRecords.CountAsync(r => r.Id.Contains(":item:") || r.Id.Contains(":receipt:"));
            Assert.That(before - after, Is.LessThanOrEqualTo(64));
            if (++steps > 10) Assert.Fail("Cleanup did not advance its durable cursor.");
        }
        Assert.That(steps, Is.GreaterThanOrEqualTo(3));
        await using (var db = Db())
        {
            Assert.That(await db.LagoonEconomyRecords.AnyAsync(r => r.Id.Contains(":item:") || r.Id.Contains(":receipt:")), Is.False);
            Assert.That(await db.LagoonEconomyRecords.AnyAsync(r => r.Id.Contains(":upgrades:")), Is.True);
        }
        await Crash();
        Assert.That((await Account()).Capacity, Is.EqualTo(110));
        Assert.That((await Account()).Catalog, Is.Empty);
    }

    [TestCase(RecoveryLocation.Loose)]
    [TestCase(RecoveryLocation.Destroyed)]
    public async Task RetrievedThenDroppedOrSoldDoesNotRemainPermanentlyInsured(RecoveryLocation location)
    {
        var item = Item(); await Deposit(item); var claim = Guid.NewGuid(); var delivery = Delivery();
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, item.Item.Id, claim);
        await using (var db = Db()) await PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, item.Item.Id, claim, _profile, delivery);
        await using (var db = Db()) await CrashRecoveryOperations.Write(db, "test", _run,
            [delivery.Assets.Single() with { Revision = 2, Location = location }], [], Now);
        var previous = _run; await Crash();
        await using var read = Db();
        var incident = await CrashRecoveryOperations.ReadIncident(read, "test", previous);
        Assert.That(incident.Assets.All(a => a.Location != RecoveryLocation.Carried), Is.True);
        Assert.That((await Account()).Catalog, Is.Empty);
    }

    [Test]
    public async Task StaleTrackedHeartbeatCannotEraseStorageCrashWitness()
    {
        await using var stale = Db();
        var key = CrashRecoveryOperations.Prefix("test") + "run:" + _run.ToString("N");
        var old = await stale.LagoonEconomyRecords.SingleAsync(r => r.Id == key);
        Assert.That(System.Text.Json.JsonSerializer.Deserialize<RecoveryRun>(old.Data)!.HasPersonalStorage, Is.False);
        var item = Item(); await Deposit(item);
        await CrashRecoveryOperations.Write(stale, "test", _run, [], [], Now.AddMinutes(1));
        Assert.That(System.Text.Json.JsonSerializer.Deserialize<RecoveryRun>(old.Data)!.HasPersonalStorage, Is.True);
        await Crash();
        Assert.That((await Account()).Catalog.Single().Id, Is.EqualTo(item.Item.Id));
    }

    private RecoveryShipModel Ship(Guid? identity = null, bool voucher = false) => new(identity ?? Guid.NewGuid(), _user, _profile,
        "Wyvern_mini", "Owned ship", "Syndicate", voucher, Guid.NewGuid(), _run, Revision: 1, OriginalPrice: 50000);

    [TestCase(false)]
    [TestCase(true)]
    public async Task CompletedRoundCancelsOfflineAndPreparedStorageAndShipCompensation(bool prepared)
    {
        await Purchase(); await Deposit(Item());
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await Crash();
        if (prepared)
        {
            var account = await Account();
            await using (var db = Db()) await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user,
                account.BoxDelivery, new("test", _run, [Guid.NewGuid()]));
            await using (var db = Db()) Assert.That(await PersonalStorageOperations.GetShips(db, "test", _run, _user, []), Has.Length.EqualTo(1));
        }
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock, endRound: true);
        await Crash();
        var next = await Account();
        Assert.That(next.Catalog, Is.Empty);
        Assert.That(next.Purchased, Is.False);
        Assert.That(next.CrashVoucher, Is.False);
        Assert.That(next.BoxDelivery, Is.EqualTo(Guid.Empty));
        await using var read = Db();
        Assert.That(await PersonalStorageOperations.GetShips(read, "test", _run, _user, []), Is.Empty);
        Assert.That((await CrashRecoveryOperations.Boot(read, "test", _run, _clock)).Incidents, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task UnpublishedStorageWithdrawalSurvivesANormalStop(bool published)
    {
        var stored = Item(); await Deposit(stored); var claim = Guid.NewGuid(); var graph = Delivery();
        var source = _run;
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, stored.Item.Id, claim);
        await using (var db = Db()) await PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, stored.Item.Id, claim, _profile, graph);
        if (published)
            await using (var db = Db()) await CrashRecoveryOperations.AcknowledgeDelivery(db, "test", _run, graph.Assets[0].Identity, _user, _profile);
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock);
        await Crash();
        await using var read = Db();
        var boot = await CrashRecoveryOperations.Boot(read, "test", _run, _clock);
        var pending = boot.Incidents.Where(incident => incident.Run.Identity == source).SelectMany(incident => incident.Assets).ToArray();
        Assert.That(pending.Select(asset => asset.Identity), Is.EquivalentTo(published ? Array.Empty<Guid>() : new[] { graph.Assets[0].Identity }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PreparedStorageBoxRequiresPublicationBeforeItsCrashEntitlementExpires(bool published)
    {
        await Purchase(); await Crash();
        var account = await Account();
        await using (var db = Db()) await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user,
            account.BoxDelivery, new("test", _run, [Guid.NewGuid()]));
        if (published)
            await using (var db = Db()) await CrashRecoveryOperations.AcknowledgeDelivery(db, "test", _run, account.BoxDelivery, _user, 0);
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock);
        await Crash();
        var next = await Account();
        Assert.That(next.CrashVoucher, Is.EqualTo(!published));
        Assert.That(next.Purchased, Is.EqualTo(!published));
        if (!published) Assert.That((await Account()).BoxDelivery, Is.EqualTo(next.BoxDelivery));
    }

    [Test]
    public async Task RetainedEpochProtectsAnAlreadyRedeemedActiveShuttleUntilItsRunEnds()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await Crash();
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock);
        await Crash(); // global epoch changed while the original owner remained offline
        RecoveryShipModel voucher;
        await using (var db = Db()) voucher = (await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single();
        var operation = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user,
            ship.Identity, voucher.Claim, operation, new("test", _run, [Guid.NewGuid()]));
        await using (var db = Db()) await PersonalStorageOperations.FinishShipRedemption(db, "test", _run, _user,
            ship.Identity, operation, Guid.NewGuid(), true);
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.CleanupStep(db, "test"), Is.False);
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single().State, Is.EqualTo("active"));
        await Crash();
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single().State, Is.EqualTo("voucher"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TransferFromRetainedEpochToCurrentEpochLeavesOnlyTheNewOwnersClaim(bool returnToOriginal)
    {
        var ship = Ship(); var buyer = Guid.NewGuid();
        await using (var db = Db())
        {
            db.Preference.Add(new Preference { UserId = buyer, AdminOOCColor = "#FF0000" }); await db.SaveChangesAsync();
            await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        }
        var backend = new ServerDbSqlite(() => _options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        await backend.SaveCharacterSlotAsync(new NetUserId(buyer), new HumanoidCharacterProfile(), 0);
        int buyerProfile;
        await using (var db = Db()) buyerProfile = (await db.Profile.SingleAsync(profile => profile.Preference.UserId == buyer)).Id;
        await Crash();
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock);
        await Crash();
        await using (var db = Db()) await PersonalStorageOperations.GetShips(db, "test", _run, _user, []);
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run,
            ship with { Owner = buyer, Profile = buyerProfile, Run = _run, PreviousOwner = _user, Revision = 2 });
        // A delayed state update from the former owner's grid must not revive its transferred model.
        await using (var db = Db()) await PersonalStorageOperations.ChangeShipState(db, "test", _run, _user,
            ship.Identity, "active", 100);
        if (returnToOriginal)
            await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run,
                ship with { Run = _run, PreviousOwner = buyer, Revision = 3 });
        await Crash();
        var newOwner = returnToOriginal ? _user : buyer;
        var oldOwner = returnToOriginal ? buyer : _user;
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.GetShips(db, "test", _run, oldOwner, []), Is.Empty);
        await using (var db = Db())
        {
            var ready = await PersonalStorageOperations.GetShips(db, "test", _run, newOwner, []);
            Assert.That(ready, Has.Length.EqualTo(1));
            Assert.That(ready[0].Identity, Is.EqualTo(ship.Identity));
            Assert.That(ready[0].Owner, Is.EqualTo(newOwner));
        }
    }

    [Test]
    public async Task FullyAcknowledgedOldCompensationDoesNotInsureNewDepositsAcrossANormalEnd()
    {
        await Purchase(); var original = Item(); await Deposit(original);
        await Crash();
        var account = await Account();
        await using (var db = Db()) await PersonalStorageOperations.ClaimBoxDelivery(db, "test", _run, _user,
            account.BoxDelivery, new("test", _run, [Guid.NewGuid()]));
        await using (var db = Db()) await CrashRecoveryOperations.AcknowledgeDelivery(db, "test", _run, account.BoxDelivery, _user, 0);
        var claim = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginWithdrawal(db, "test", _run, _user, original.Item.Id, claim);
        await using (var db = Db()) await PersonalStorageOperations.CompleteWithdrawal(db, "test", _run, _user, original.Item.Id, claim, _profile, Delivery());
        await Deposit(Item());
        await using (var db = Db()) await CrashRecoveryOperations.Close(db, "test", _run, _clock);
        await Crash();
        Assert.That((await Account()).Catalog, Is.Empty);
    }

    [Test]
    public async Task ShipModelVoucherReplacesPaidRefundAndCanRecoverAfterAnotherCrash()
    {
        var ship = Ship(voucher: true);
        var purchase = new RecoveryPurchase(ship.Identity, _user, _profile, 50000, [ship.Identity]);
        await using (var db = Db()) await CrashRecoveryOperations.Write(db, "test", _run, [], [purchase], Now);
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await using (var db = Db()) Assert.That(CrashRecoveryOperations.Refundable(purchase,
            (await CrashRecoveryOperations.ReadIncident(db, "test", _run)).Assets), Is.False);
        await Crash();
        RecoveryShipModel[] models;
        await using (var db = Db()) models = await PersonalStorageOperations.GetShips(db, "test", _run, _user, []);
        var voucher = models.Single();
        Assert.That(voucher.State, Is.EqualTo("voucher"));
        Assert.That(voucher.Vessel, Is.EqualTo("Wyvern_mini"));
        Assert.That(voucher.Faction, Is.EqualTo("Syndicate"));
        var operation = Guid.NewGuid();
        var removal = new RecoveryRemoval("test", _run, [Guid.NewGuid()]);
        await using (var db = Db()) await PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user, ship.Identity, voucher.Claim, operation, removal);
        await using (var db = Db()) Assert.ThrowsAsync<InvalidOperationException>(() => PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user, ship.Identity, voucher.Claim, Guid.NewGuid(), removal));
        await using (var db = Db()) await PersonalStorageOperations.FinishShipRedemption(db, "test", _run, _user, ship.Identity, operation, Guid.NewGuid(), true);
        await Crash();
        await using (var db = Db())
        {
            var next = (await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single();
            Assert.That(next.State, Is.EqualTo("voucher"));
            Assert.That(next.Claim, Is.Not.EqualTo(voucher.Claim));
            Assert.That(next.PurchasedWithVoucher, Is.True, "Voucher provenance does not permanently remove crash eligibility.");
        }
    }

    [Test]
    public async Task DurableParkedShipIsNeverIssuedAsAnotherModelVoucher()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await Crash();
        await using var read = Db();
        var result = (await PersonalStorageOperations.GetShips(read, "test", _run, _user, [ship.ParkingIdentity])).Single();
        Assert.That(result.State, Is.EqualTo("parked"));
        Assert.That(result.Claim, Is.EqualTo(Guid.Empty));
    }

    [Test]
    public async Task DeletedShipDoesNotCreateCrashVoucher()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await using (var db = Db()) await PersonalStorageOperations.ChangeShipState(db, "test", _run, _user, ship.Identity, "deleted", 2);
        await Crash();
        await using var read = Db();
        Assert.That(await PersonalStorageOperations.GetShips(read, "test", _run, _user, []), Is.Empty);
    }

    [Test]
    public async Task ShipSaleCreditReceiptAndRevocationRollbackTogetherAndRetryOnce()
    {
        var ship = Ship(); var operation = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await using (var db = Db()) await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_ship_sale BEFORE INSERT ON lagoon_economy_records WHEN NEW.lagoon_economy_records_id LIKE '%:ship-sale:%' BEGIN SELECT RAISE(ABORT, 'simulated sale receipt failure'); END");
        await using (var db = Db()) Assert.ThrowsAsync<DbUpdateException>(() => PersonalStorageOperations.SellShip(db, "test", _run, _user, _profile, ship.Identity, _user, 500, operation, false));
        await using (var db = Db())
        {
            Assert.That((await db.Profile.SingleAsync()).BankBalance, Is.EqualTo(1000000));
            Assert.That((await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single().State, Is.EqualTo("active"));
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_ship_sale");
        }
        for (var i = 0; i < 2; i++)
        { await using var db = Db(); await PersonalStorageOperations.SellShip(db, "test", _run, _user, _profile, ship.Identity, _user, 500, operation, false); }
        await using (var db = Db()) Assert.That((await db.Profile.SingleAsync()).BankBalance, Is.EqualTo(1000500));
        await Crash();
        await using var read = Db();
        Assert.That(await PersonalStorageOperations.GetShips(read, "test", _run, _user, []), Is.Empty);
    }

    [Test]
    public async Task CancelledOrInterruptedPreparedShipRetainsAClaimableVoucher()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await Crash();
        RecoveryShipModel voucher;
        await using (var db = Db()) voucher = (await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single();
        var operation = Guid.NewGuid(); var removal = new RecoveryRemoval("test", _run, [Guid.NewGuid()]);
        await using (var db = Db()) await PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user, ship.Identity, voucher.Claim, operation, removal);
        await using (var db = Db()) await PersonalStorageOperations.FinishShipRedemption(db, "test", _run, _user, ship.Identity, operation, Guid.Empty, false);
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single().Claim, Is.EqualTo(voucher.Claim));
        await using (var db = Db()) await PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user, ship.Identity, voucher.Claim, Guid.NewGuid(), removal);
        await Crash();
        await using var read = Db();
        var recovered = (await PersonalStorageOperations.GetShips(read, "test", _run, _user, [])).Single();
        Assert.That(recovered.State, Is.EqualTo("voucher"));
        Assert.That(recovered.Claim, Is.Not.EqualTo(voucher.Claim));
    }

    [Test]
    public async Task RecalledParkedShipWithoutSnapshotGetsModelButSoldParkingDoesNot()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await using (var db = Db()) await PersonalStorageOperations.ChangeShipState(db, "test", _run, _user, ship.Identity, "parked", 2);
        await Crash();
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single().State, Is.EqualTo("voucher"));
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.GetShips(db, "test", _run, _user, [], retiredIdentities: [ship.ParkingIdentity]), Is.Empty);
    }

    [Test]
    public async Task AbortedAuthorizationCanAcknowledgeTwiceAndRetryTheSameVoucher()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await Crash();
        RecoveryShipModel voucher;
        await using (var db = Db()) voucher = (await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single();
        var operation = Guid.NewGuid(); var removal = new RecoveryRemoval("test", _run, [Guid.NewGuid()]);
        await using (var db = Db()) await PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user, ship.Identity, voucher.Claim, operation, removal);
        for (var index = 0; index < 2; index++)
        { await using var db = Db(); await PersonalStorageOperations.FinishShipRedemption(db, "test", _run, _user, ship.Identity, operation, Guid.Empty, false); }
        await using var next = Db();
        Assert.That((await PersonalStorageOperations.BeginShipRedemption(next, "test", _run, _user, ship.Identity, voucher.Claim, Guid.NewGuid(), removal)).State, Is.EqualTo("redeeming"));
    }

    [Test]
    public async Task IronmanSaleOutboxAndRecoveryBridgeDeliverOnlyOnce()
    {
        var ship = Ship(); var operation = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        for (var index = 0; index < 2; index++)
        { await using var db = Db(); await PersonalStorageOperations.SellShip(db, "test", _run, _user, _profile, ship.Identity, _user, 500, operation, true); }
        await Crash();
        await using (var db = Db())
        {
            Assert.That((await PersonalStorageOperations.PendingShipCash(db, "test", _run, _user)).Single().Amount, Is.EqualTo(500));
            Assert.That((await db.Profile.SingleAsync()).BankBalance, Is.EqualTo(1000000));
            Assert.That(await PersonalStorageOperations.GetShips(db, "test", _run, _user, []), Is.Empty);
        }
        var graph = Delivery();
        for (var index = 0; index < 2; index++)
        { await using var db = Db(); await PersonalStorageOperations.CompleteShipCash(db, "test", _run, _user, operation, graph); }
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.PendingShipCash(db, "test", _run, _user), Is.Empty);
        await using (var db = Db()) Assert.ThrowsAsync<InvalidOperationException>(() => PersonalStorageOperations.CompleteShipCash(db, "test", _run, _user, operation, Delivery()));
    }

    [Test]
    public async Task OwnershipTransferRemovesTheFormerOwnersClaimAndLateRegistrationCannotUndoDeletion()
    {
        var ship = Ship(); var buyer = Guid.NewGuid();
        await using (var db = Db())
        {
            db.Preference.Add(new Preference { UserId = buyer, AdminOOCColor = "#FF0000" }); await db.SaveChangesAsync();
            await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        }
        var backend = new ServerDbSqlite(() => _options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        await backend.SaveCharacterSlotAsync(new NetUserId(buyer), new HumanoidCharacterProfile(), 0);
        int buyerProfile;
        await using (var db = Db()) buyerProfile = (await db.Profile.SingleAsync(p => p.Preference.UserId == buyer)).Id;
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship with { Owner = buyer, Profile = buyerProfile, Revision = 2 });
        await Crash();
        await using (var db = Db()) Assert.That(await PersonalStorageOperations.GetShips(db, "test", _run, _user, []), Is.Empty);
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.GetShips(db, "test", _run, buyer, [])).Single().Owner, Is.EqualTo(buyer));
        await using (var db = Db()) await PersonalStorageOperations.ChangeShipState(db, "test", _run, buyer, ship.Identity, "deleted", 3);
        await using (var db = Db()) Assert.That((await PersonalStorageOperations.RegisterShip(db, "test", _run, ship with { Owner = buyer, Profile = buyerProfile, Run = _run, Revision = 2 })).State, Is.EqualTo("deleted"));
    }

    [Test]
    public async Task AccountShipVoucherAdoptsTheCurrentCharacterForParkingAndFutureSale()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        var backend = new ServerDbSqlite(() => _options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        await backend.SaveCharacterSlotAsync(new NetUserId(_user), new HumanoidCharacterProfile(), 1);
        int destination;
        await using (var db = Db()) destination = (await db.Profile.SingleAsync(p => p.Id != _profile)).Id;
        await Crash();
        RecoveryShipModel voucher;
        await using (var db = Db()) voucher = (await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single();
        var operation = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user, ship.Identity,
            voucher.Claim, operation, new("test", _run, [Guid.NewGuid()]));
        await using (var db = Db()) await PersonalStorageOperations.FinishShipRedemption(db, "test", _run, _user, ship.Identity,
            operation, Guid.NewGuid(), true, profile: destination);
        await using var read = Db();
        var restored = (await PersonalStorageOperations.GetShips(read, "test", _run, _user, [])).Single();
        Assert.That(restored.Profile, Is.EqualTo(destination));
        Assert.That(restored.Faction, Is.EqualTo(ship.Faction));
        Assert.That(restored.Vessel, Is.EqualTo(ship.Vessel));
    }

    [Test]
    public async Task PublishedShipDestroyedBeforeDeliveryAckCannotBeResurrectedByLateCompletion()
    {
        var ship = Ship();
        await using (var db = Db()) await PersonalStorageOperations.RegisterShip(db, "test", _run, ship);
        await Crash();
        RecoveryShipModel voucher;
        await using (var db = Db()) voucher = (await PersonalStorageOperations.GetShips(db, "test", _run, _user, [])).Single();
        var operation = Guid.NewGuid();
        await using (var db = Db()) await PersonalStorageOperations.BeginShipRedemption(db, "test", _run, _user, ship.Identity,
            voucher.Claim, operation, new("test", _run, [Guid.NewGuid()]));
        await using (var db = Db()) await PersonalStorageOperations.ChangeShipState(db, "test", _run, _user, ship.Identity, "deleted", 1);
        await using (var db = Db()) await PersonalStorageOperations.FinishShipRedemption(db, "test", _run, _user, ship.Identity, operation, Guid.NewGuid(), true);
        await Crash();
        await using var read = Db();
        Assert.That(await PersonalStorageOperations.GetShips(read, "test", _run, _user, []), Is.Empty);
    }
}
