using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Currency;
using Content.Server._DeepLagoon.Economy;
using Content.Server._NF.Bank;
using Content.Server.Database;
using Content.Server.Power.Components;
using Content.Server.Preferences.Managers;
using Content.Server.VendingMachines;
using Content.Shared.VendingMachines;
using NUnit.Framework;
using Robust.Shared.Asynchronous;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class EconomyPaymentTests
{
    private static T Complete<T>(ITaskManager tasks, Task<T> task)
    { tasks.BlockWaitOnTask(task); return task.GetAwaiter().GetResult(); }

    [Test]
    public async Task AReservedBankCannotDispenseFreeVendorGoodsAndTheSamePurchaseWorksAfterRelease()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var server = pair.Server;
        var e = server.EntMan;
        var map = await pair.CreateTestMap();
        var player = await server.AddDummySession("busy_bank_buyer");
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        await PoolManager.WaitUntil(server, () => prefs.TryGetCachedPreferences(player.UserId, out _));
        var tasks = server.ResolveDependency<ITaskManager>();
        var db = server.ResolveDependency<IServerDbManager>();
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            var slot = prefs.GetPreferences(player.UserId).SelectedCharacterIndex;
            var account = Complete(tasks, db.ReadEconomyAccountAsync(player.UserId.UserId, slot));
            var body = e.SpawnEntity("MobHumanDummy", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(player, body);
            var bank = e.System<BankSystem>(); bank.SetConfirmedBankBalance(body, account.Bank);
            var vendor = e.SpawnEntity("FlatpackVendPremium", map.GridCoords);
            e.GetComponent<ApcPowerReceiverComponent>(vendor).NeedsPower = false;
            e.GetComponent<ApcPowerReceiverComponent>(vendor).Powered = true;
            var comp = e.GetComponent<VendingMachineComponent>(vendor);
            var vending = e.System<VendingMachineSystem>();
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var coinCatalogue = e.GetComponent<LagoonCoinVendingCatalogComponent>(vendor);
            var entry = comp.Inventory.Values.First(item => !coinCatalogue.Prices.ContainsKey(item.ID) && vending.GetPurchasePrice(vendor, prototypes.Index<EntityPrototype>(item.ID), comp) is > 0 and < 50000);
            var price = vending.GetPurchasePrice(vendor, prototypes.Index<EntityPrototype>(entry.ID), comp);
            Assert.That(account.Bank, Is.GreaterThanOrEqualTo(price));
            Assert.That(vending.IsAuthorized(vendor, body, comp), Is.True);
            var stock = entry.Amount;
            Assert.That(bank.BeginExchangePayment(player.UserId), Is.True);
            try
            {
                vending.AuthorizedVend(vendor, body, InventoryType.Regular, entry.ID, comp);
                Assert.That(comp.Ejecting, Is.False);
                Assert.That(comp.NextItemToEject, Is.Null);
                Assert.That(entry.Amount, Is.EqualTo(stock));
                Assert.That(Complete(tasks, db.ReadEconomyAccountAsync(player.UserId.UserId, slot)).Bank, Is.EqualTo(account.Bank));
            }
            finally { bank.EndExchangePayment(player.UserId); }
            vending.AuthorizedVend(vendor, body, InventoryType.Regular, entry.ID, comp);
            Assert.That(comp.Ejecting, Is.True);
            Assert.That(entry.Amount, Is.EqualTo(stock == uint.MaxValue ? stock : stock - 1));
            Assert.That(Complete(tasks, db.ReadEconomyAccountAsync(player.UserId.UserId, slot)).Bank, Is.EqualTo(account.Bank - price));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CameraVendorChargesAccountCoinsAndCannotEjectLcCamerasForFree()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var buyer = await server.AddDummySession("video_camera_buyer");
        var secondBuyer = await server.AddDummySession("broadcast_camera_buyer");
        var preferences = server.ResolveDependency<IServerPreferencesManager>();
        await PoolManager.WaitUntil(server, () => preferences.TryGetCachedPreferences(buyer.UserId, out _) &&
            preferences.TryGetCachedPreferences(secondBuyer.UserId, out _));

        var tasks = server.ResolveDependency<ITaskManager>();
        var database = server.ResolveDependency<IServerDbManager>();
        var prototypes = server.ResolveDependency<IPrototypeManager>();
        const string video = "DLVideoCamera";
        const string broadcast = "DLDigitalCamera";
        EntityUid vendor = default, firstBody = default, secondBody = default;
        VendingMachineComponent component = null!;
        VendingMachineSystem vending = null!;
        int Issued(string prototype) => entities.EntityQuery<MetaDataComponent, TransformComponent>(true)
            .Count(item => item.Item1.EntityPrototype?.ID == prototype && item.Item2.GridUid == map.Grid);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, false);
            firstBody = entities.SpawnEntity("MobHumanDummy", map.GridCoords);
            secondBody = entities.SpawnEntity("MobHumanDummy", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(buyer, firstBody);
            server.PlayerMan.SetAttachedEntity(secondBuyer, secondBody);

            vendor = entities.SpawnEntity("FlatpackVendPremium", map.GridCoords);
            var power = entities.GetComponent<ApcPowerReceiverComponent>(vendor);
            power.NeedsPower = false;
            power.Powered = true;
            component = entities.GetComponent<VendingMachineComponent>(vendor);
            vending = entities.System<VendingMachineSystem>();
            var coins = entities.GetComponent<LagoonCoinVendingCatalogComponent>(vendor);
            foreach (var (id, price, usesCoins) in new[]
            {
                ("DLPhotoCamera", 5000, false), (video, 10, true),
                (broadcast, 100, true), ("DLDigitalCameraTripod", 1000, false),
            })
            {
                Assert.That(component.Inventory[id].Amount, Is.EqualTo(uint.MaxValue));
                Assert.That(coins.Prices.ContainsKey(id), Is.EqualTo(usesCoins));
                Assert.That(vending.GetPurchasePrice(vendor, prototypes.Index<EntityPrototype>(id), component), Is.EqualTo(price));
            }

            // Isolate LC products to prove a forced random vend cannot pick any of them.
            foreach (var id in component.Inventory.Keys.Where(id => !coins.Prices.ContainsKey(id)).ToArray())
                component.Inventory.Remove(id);
            foreach (var camera in new[] { video, broadcast })
                Assert.That(vending.TryEjectVendorItem(vendor, InventoryType.Regular, camera, false), Is.False);
            vending.EjectRandom(vendor, false, forceEject: true);
            Assert.That(component.NextItemToEject, Is.Null);

            var wallet = entities.System<LagoonCoinSystem>();
            Complete(tasks, wallet.Grant(buyer.UserId, 10, "camera-test", null));
            Complete(tasks, wallet.Grant(secondBuyer.UserId, 100, "camera-test", null));
            vending.AuthorizedVend(vendor, firstBody, InventoryType.Regular, broadcast, component);
        });
        await PoolManager.WaitUntil(server, () => component.Denying);
        await server.WaitAssertion(() =>
        {
            Assert.That(Issued(broadcast), Is.Zero);
            Assert.That(Complete(tasks, database.GetLagoonCoinsAsync(buyer.UserId)), Is.EqualTo(10));
            vending.AuthorizedVend(vendor, firstBody, InventoryType.Regular, video, component);
            vending.AuthorizedVend(vendor, firstBody, InventoryType.Regular, video, component);
        });
        await PoolManager.WaitUntil(server, () => Issued(video) == 1 && !component.Ejecting);
        await server.WaitAssertion(() => vending.AuthorizedVend(vendor, secondBody, InventoryType.Regular, broadcast, component));
        await PoolManager.WaitUntil(server, () => Issued(broadcast) == 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(Issued(video), Is.EqualTo(1));
            foreach (var (player, item, amount) in new[] { (buyer, video, -10L), (secondBuyer, broadcast, -100L) })
            {
                Assert.That(component.Inventory[item].Amount, Is.EqualTo(uint.MaxValue));
                Assert.That(Complete(tasks, database.GetLagoonCoinsAsync(player.UserId)), Is.Zero);
                var operation = Complete(tasks, database.GetLagoonCoinHistoryAsync(player.UserId, 1))
                    .Single(entry => entry.OperationId.StartsWith("spend:vendor:", StringComparison.Ordinal));
                Assert.That(operation.Amount, Is.EqualTo(amount));
                Assert.That(operation.Reason, Does.Contain(prototypes.Index<EntityPrototype>(item).Name));
            }
        });
        await pair.CleanReturnAsync();
    }
}
