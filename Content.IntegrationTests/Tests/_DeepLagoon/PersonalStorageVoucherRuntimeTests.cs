using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server.Database;
using Content.Server.Preferences.Managers;
using Content.Server.Storage.Components;
using Content.Shared.Interaction;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Asynchronous;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class PersonalStorageVoucherRuntimeTests : PersonalStorageServerTest
{
    private static T Complete<T>(ITaskManager tasks, Task<T> task) { tasks.BlockWaitOnTask(task); return task.GetAwaiter().GetResult(); }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyActualKitBuyerGetsOneReplacementAndRedemptionDoesNotChargeAgain(bool insurance)
    {
        var (server, world) = await StartStorageServer();
        var e = server.EntMan;
        var buyer = await server.AddDummySession("storage_kit_buyer"); var guest = await server.AddDummySession("storage_kit_guest");
        var prefs = server.ResolveDependency<IServerPreferencesManager>(); var db = server.ResolveDependency<IServerDbManager>();
        var tasks = server.ResolveDependency<ITaskManager>(); var scope = "boxtest" + Guid.NewGuid().ToString("N");
        await PoolManager.WaitUntil(server, () => prefs.TryGetCachedPreferences(buyer.UserId, out _) && prefs.TryGetCachedPreferences(guest.UserId, out _));
        var previousRun = Guid.NewGuid(); EconomyAccount paidAccount = default!, guestAccount = default!;
        var system = e.System<PersonalStorageSystem>(); var recovery = e.System<CrashRecoverySystem>();
        EntityUid buyerBody = default, guestBody = default, console = default; long afterPurchase = 0;
        await server.WaitAssertion(() =>
        {
            paidAccount = Complete(tasks, db.ReadEconomyAccountAsync(buyer.UserId.UserId, prefs.GetPreferences(buyer.UserId).SelectedCharacterIndex));
            guestAccount = Complete(tasks, db.ReadEconomyAccountAsync(guest.UserId.UserId, prefs.GetPreferences(guest.UserId).SelectedCharacterIndex));
            var backend = typeof(ServerDbManager).GetField("_db", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(db)!;
            var options = (Func<DbContextOptions<SqliteServerDbContext>>)typeof(ServerDbSqlite).GetField("_options", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(backend)!;
            using (var context = new SqliteServerDbContext(options()))
                Complete(tasks, CrashRecoveryOperations.Boot(context, scope, previousRun, DateTime.UtcNow.AddHours(-1)));
            var funded = Complete(tasks, db.DepositBankAsync(buyer.UserId, paidAccount.Slot, paidAccount.Bank, 100000, expectedProfile: paidAccount.Profile));
            var product = Guid.NewGuid(); var invoice = new RecoveryPayment(scope, previousRun, [product], 100000, buyer.UserId.UserId, paidAccount.Profile, Insured: insurance);
            afterPurchase = Complete(tasks, db.WithdrawBankAsync(buyer.UserId, paidAccount.Slot, funded, 100000, recovery: invoice, expectedProfile: paidAccount.Profile));
            Complete(tasks, db.RecordPaidPersonalStorageBoxAsync(scope, previousRun, buyer.UserId.UserId, product));
            server.CfgMan.SetCVar(RecoveryCVars.Scope, scope); server.CfgMan.SetCVar(RecoveryCVars.Enabled, insurance);
            buyerBody = e.SpawnEntity("MobHumanDummy", world.GridCoords); guestBody = e.SpawnEntity("MobHumanDummy", world.GridCoords);
            server.PlayerMan.SetAttachedEntity(buyer, buyerBody); server.PlayerMan.SetAttachedEntity(guest, guestBody);
            recovery.RegisterBody(buyerBody, buyer.UserId.UserId, paidAccount.Profile, paidAccount.Slot);
            recovery.RegisterBody(guestBody, guest.UserId.UserId, guestAccount.Profile, guestAccount.Slot);
            console = e.SpawnEntity("ComputerMarketConsoleNFNormal", world.GridCoords);
            e.System<Robust.Shared.Physics.Systems.SharedPhysicsSystem>().SetCanCollide(console, false);
        });
        await PoolManager.WaitUntil(server, () => recovery.Ready, 3600);
        await server.WaitAssertion(() =>
        {
            var candidates = (Dictionary<Guid, EntityUid>)typeof(PersonalStorageSystem).GetField("_spawnCandidates", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(system)!;
            candidates[buyer.UserId.UserId] = buyerBody; candidates[guest.UserId.UserId] = guestBody;
        });
        if (!insurance)
        {
            IDictionary Field(string name) => (IDictionary)typeof(PersonalStorageSystem).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(system)!;
            await PoolManager.WaitUntil(server, () => Field("_spawnCandidates").Count == 0, 1800);
            var account = await db.GetPersonalStorageAsync(scope, recovery.RunIdentity, buyer.UserId.UserId);
            await server.WaitAssertion(() =>
            {
                Assert.That(system.Available, Is.True);
                Assert.That(account.CrashVoucher, Is.True, "An old entitlement must not bypass the insurance switch.");
                Assert.That(account.TransactionBoxPending, Is.False, "This kit already reached the old world.");
                Assert.That(e.EntityQuery<PersonalStorageVoucherComponent>(true), Is.Empty);
                var copied = e.SpawnEntity("DLPersonalStorageCrashVoucher", world.GridCoords);
                var token = e.GetComponent<PersonalStorageVoucherComponent>(copied);
                token.User = buyer.UserId.UserId; token.Run = recovery.RunIdentity; token.Claim = account.BoxDelivery;
                e.EventBus.RaiseLocalEvent(copied, new AfterInteractEvent(buyerBody, copied, console, world.GridCoords, true));
            });
            await PoolManager.WaitUntil(server, () => Field("_work").Count == 0, 1800);
            await server.WaitAssertion(() =>
            {
                Assert.That(e.EntityQuery<PersonalStoragePurchaseBundleComponent>(true), Is.Empty,
                    "A previously issued insurance voucher must not manufacture a kit while insurance is off.");
                var run = recovery.RunIdentity;
                var funded = Complete(tasks, db.DepositBankAsync(buyer.UserId, paidAccount.Slot, afterPurchase, 100000, expectedProfile: paidAccount.Profile));
                var payment = recovery.BeginPurchase(buyerBody, 100000)!;
                Assert.That(payment, Is.Not.Null);
                Assert.That(payment.Insured, Is.False);
                afterPurchase = Complete(tasks, db.WithdrawBankAsync(buyer.UserId, paidAccount.Slot, funded, 100000, recovery: payment, expectedProfile: paidAccount.Profile));
                var order = new object();
                recovery.AttachPurchase(order, payment);
                var kit = e.SpawnEntity("DLPersonalStoragePurchaseBundle", world.GridCoords);
                recovery.BindPurchasedProduct(order, kit);
                Assert.That(Field("_purchaseNotes").Count, Is.EqualTo(1), "An ordinary paid kit must still reach the storage purchase adapter.");
            });
            await PoolManager.WaitUntil(server, () => Field("_purchaseNotes").Count == 0, 1800);
            await server.WaitAssertion(() => Assert.That(e.EntityQuery<PersonalStoragePurchaseBundleComponent>(true).Count(), Is.EqualTo(1)));
            Assert.That((await db.ReadEconomyAccountAsync(buyer.UserId.UserId, paidAccount.Slot)).Bank, Is.EqualTo(afterPurchase));
            var journal = await db.ReadCrashRecovery(scope, recovery.RunIdentity);
            Assert.That(journal.Purchases.Single().Insured, Is.False);
            await recovery.CloseNormally(); await recovery.StopWorker();
            return;
        }
        await PoolManager.WaitUntil(server, () => e.EntityQuery<PersonalStorageVoucherComponent>(true).Count() == 1, 1800);
        EntityUid voucher = default; Guid claim = default;
        await server.WaitAssertion(() =>
        {
            var token = e.EntityQuery<PersonalStorageVoucherComponent>(true).Single(); voucher = token.Owner; claim = token.Claim;
            Assert.That(token.User, Is.EqualTo(buyer.UserId.UserId));
            var use = new AfterInteractEvent(buyerBody, voucher, console, world.GridCoords, true);
            e.EventBus.RaiseLocalEvent(voucher, use); Assert.That(use.Handled, Is.True);
            e.EventBus.RaiseLocalEvent(voucher, new AfterInteractEvent(buyerBody, voucher, console, world.GridCoords, true));
        });
        IDictionary Work() => (IDictionary)typeof(PersonalStorageSystem).GetField("_work", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(system)!;
        await PoolManager.WaitUntil(server, () => Work().Count == 0, 1800);
        await server.WaitAssertion(() =>
        {
            Assert.That(e.EntityExists(voucher), Is.False);
            var bundle = e.EntityQuery<PersonalStoragePurchaseBundleComponent>(true).Single().Owner;
            Assert.That(e.GetComponent<EntityStorageComponent>(bundle).Contents.ContainedEntities.Select(uid => e.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID),
                Is.EquivalentTo(new[] { "DLPersonalStorageUpgrade", "DLPersonalStorageTransporter" }));
            // A copied physical paper with the old durable token cannot create a second kit.
            var duplicate = e.SpawnEntity("DLPersonalStorageCrashVoucher", world.GridCoords);
            var copied = e.GetComponent<PersonalStorageVoucherComponent>(duplicate);
            copied.User = buyer.UserId.UserId; copied.Run = recovery.RunIdentity; copied.Claim = claim;
            e.EventBus.RaiseLocalEvent(duplicate, new AfterInteractEvent(buyerBody, duplicate, console, world.GridCoords, true));
        });
        await PoolManager.WaitUntil(server, () => Work().Count == 0, 1800);
        await server.WaitAssertion(() => Assert.That(e.EntityQuery<PersonalStoragePurchaseBundleComponent>(true).Count(), Is.EqualTo(1)));
        Assert.That((await db.ReadEconomyAccountAsync(buyer.UserId.UserId, paidAccount.Slot)).Bank, Is.EqualTo(afterPurchase));
        Assert.That((await db.GetPersonalStorageAsync(scope, recovery.RunIdentity, guest.UserId.UserId)).CrashVoucher, Is.False);
        await recovery.CloseNormally(); await recovery.StopWorker();
    }
}
