using System.Linq;
using Content.Server._DeepLagoon.Economy;
using Content.Server._DeepLagoon.Reserved;
using Content.Server._NF.Bank;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared._Mono.CCVar;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.BUI;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Events;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Construction.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ReservedCargoTests
{
    [Test]
    public async Task VendorIsSoldAtFixedPriceAndDeliveredUnanchoredOnlyAtTheHotel()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var delivery = new EntityCoordinates(map.Grid, 1.5f, 0.5f);
        const string product = "DLReservedLustWish";
        const int price = 25_000;
        StationCargoOrderDatabaseComponent db = default!;

        await server.WaitAssertion(() =>
        {
            em.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            db = em.AddComponent<StationCargoOrderDatabaseComponent>(station);
            em.EnsureComponent<StationMemberComponent>(map.Grid).Station = station;
            var console = em.SpawnAttachedTo("ComputerCargoOrders", map.GridCoords);
            var pad = em.SpawnAttachedTo("CargoTelepad", delivery);
            em.System<SharedDeviceLinkSystem>().SaveLinks(null, console, pad, [("OrderSender", "OrderReceiver")]);
            var actor = em.SpawnAttachedTo("MobHumanDummy", map.GridCoords);
            var account = em.EnsureComponent<BankAccountComponent>(actor);
            var session = server.PlayerMan.Sessions.Single();
            server.PlayerMan.SetAttachedEntity(session, actor);
            server.CfgMan.SetCVar(MonoCVars.DepositEnabled, true);
            Assert.That(em.System<BankSystem>().TryBankDeposit(actor, 100_000), Is.True);
            var balance = account.Balance;
            var ui = em.System<SharedUserInterfaceSystem>();
            CargoConsoleInterfaceState Catalogue()
            {
                ui.OpenUi(console, CargoConsoleUiKey.Orders, actor);
                Assert.That(ui.TryGetUiState<CargoConsoleInterfaceState>(console, CargoConsoleUiKey.Orders, out var state), Is.True);
                ui.CloseUi(console, CargoConsoleUiKey.Orders, actor);
                return state!;
            }
            void Order() => em.EventBus.RaiseLocalEvent(console,
                new CargoConsoleAddOrderMessage("Test", "", product, 1) { Actor = actor });

            var groups = em.GetComponent<CargoOrderConsoleComponent>(console).AllowedGroups;
            groups.Add(CargoProductPrototype.ReservedGroup);
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            Assert.That(Catalogue().Prices.ContainsKey(product), Is.False);
            Order();
            Assert.That(db.Orders, Is.Empty);
            groups.Remove(CargoProductPrototype.ReservedGroup);
            em.AddComponent<DLReservedHotelGridComponent>(map.Grid);
            Assert.That(Catalogue().Prices[product], Is.EqualTo(price));
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, false);
            Assert.That(Catalogue().Prices[product], Is.EqualTo(price));
            Order();
            var order = db.Orders.Single();
            Assert.That(order.ProductId, Is.EqualTo("VendingMachineLustWish"));
            Assert.That(order.Price, Is.EqualTo(price));
            void Approve() => em.EventBus.RaiseLocalEvent(console,
                new CargoConsoleApproveOrderMessage(order.OrderId) { Actor = actor });
            em.RemoveComponent<DLReservedHotelGridComponent>(map.Grid);
            Approve();
            Assert.That(order.Approved, Is.False);
            Assert.That(account.Balance, Is.EqualTo(balance));
            em.AddComponent<DLReservedHotelGridComponent>(map.Grid);
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            Approve();
            Assert.That(order.Approved, Is.True);
            Assert.That(account.Balance, Is.EqualTo(balance - price));
            Assert.That(em.System<CargoSystem>().FulfillNextOrder([em.GetNetEntity(console)], db,
                new EntityCoordinates(map.MapUid, 5, 5), null), Is.False);
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, false);
            server.PlayerMan.SetAttachedEntity(session, null);
        });

        await server.WaitRunTicks(11 * server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(db.Orders, Is.Empty);
            var machines = em.EntityQueryEnumerator<LustWishVendorComponent, TransformComponent>();
            var delivered = 0;
            while (machines.MoveNext(out var vendor, out _, out var transform))
            {
                if (transform.GridUid != map.Grid.Owner)
                    continue;
                delivered++;
                Assert.That(transform.Coordinates, Is.EqualTo(delivery));
                Assert.That(transform.Anchored, Is.False);
#pragma warning disable RA0002 // Check the wrench permissions on the delivered machine.
                Assert.That(em.GetComponent<AnchorableComponent>(vendor).Flags,
                    Is.EqualTo(AnchorableFlags.Anchorable | AnchorableFlags.Unanchorable));
#pragma warning restore RA0002
            }
            Assert.That(delivered, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
