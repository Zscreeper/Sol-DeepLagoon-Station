using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Power.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Interaction;
using Content.Shared.Power;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LagoonNetworkBeaconTests
{
    private static readonly ProtoId<CargoProductPrototype> BeaconPurchase = "DLLagoonNetworkBeaconPurchase";

    [Test]
    public async Task CargoBeaconRequiresAnchoringAndFullHighVoltagePower()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var supplyCoords = map.GridCoords.Offset(Vector2.UnitX);
        EntityUid beacon = default, cable = default;
        PowerSupplierComponent supply = default!;

        await server.WaitAssertion(() =>
        {
            var cargo = server.ResolveDependency<IPrototypeManager>().Index(BeaconPurchase);
            Assert.That(cargo.Group, Is.EqualTo("market"));
            Assert.That(cargo.Category, Is.EqualTo("cargoproduct-category-name-shuttle"));
            Assert.That(cargo.Cost, Is.EqualTo(150000));

            var maps = entities.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            maps.SetTile(map.Grid, new Vector2i(2, 0), map.Tile.Tile);
            var pack = entities.SpawnAttachedTo(cargo.Product, map.GridCoords);
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(2 * Vector2.UnitX));
            var tool = entities.SpawnAttachedTo("Multitool", map.GridCoords);
            var unpack = new InteractUsingEvent(user, tool, pack, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(pack, unpack);
            Assert.That(unpack.Handled, Is.True);
            beacon = entities.AllEntities<LagoonNetworkBeaconComponent>().Single().Owner;
            Assert.That(entities.GetComponent<TransformComponent>(beacon).Anchored, Is.True);
            Assert.That(entities.GetComponent<PowerConsumerComponent>(beacon).DrawRate, Is.EqualTo(30000f));
            AssertOnline(false);

            entities.SpawnAttachedTo("CableHV", supplyCoords);
            cable = entities.SpawnAttachedTo("CableHV", map.GridCoords);
            supply = entities.GetComponent<PowerSupplierComponent>(entities.SpawnAttachedTo("DebugGenerator", supplyCoords));
            supply.SupplyRampPosition = 30000f;
        });

        await server.WaitRunTicks(server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            AssertOnline(true);
            supply.MaxSupply = 29999.9f;
        });

        await server.WaitRunTicks(server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<PowerConsumerComponent>(beacon).ReceivedPower, Is.InRange(29999.7f, 29999.99f));
            AssertOnline(false);
            supply.MaxSupply = 30000f;
        });

        await server.WaitRunTicks(server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            AssertOnline(true);
            var transforms = entities.System<SharedTransformSystem>();
            transforms.Unanchor(beacon);
            Assert.That(entities.GetComponent<TransformComponent>(beacon).Anchored, Is.False);
            AssertOnline(false);
            Assert.That(transforms.AnchorEntity(beacon), Is.True);
        });

        await server.WaitRunTicks(server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            AssertOnline(true);
            entities.DeleteEntity(cable);
            entities.SpawnAttachedTo("CableMV", map.GridCoords);
        });

        await server.WaitRunTicks(server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            AssertOnline(false);
            entities.SpawnAttachedTo("CableHV", map.GridCoords);
        });

        // Reconnecting the generator resets its supply ramp. Allow the solver
        // to establish the new demand and ramp from zero to the full 30 kW.
        await server.WaitRunTicks(3 * server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<PowerConsumerComponent>(beacon).ReceivedPower, Is.EqualTo(30000f));
            AssertOnline(true);
            var holder = entities.SpawnAttachedTo(null, map.GridCoords);
            var containers = entities.System<SharedContainerSystem>();
            var storage = containers.EnsureContainer<Container>(holder, "beacon-test");
            Assert.That(containers.Insert(beacon, storage, force: true), Is.True);
            AssertOnline(false);
        });

        await server.WaitRunTicks(server.Timing.TickRate);
        await server.WaitAssertion(() => AssertOnline(false));
        await pair.CleanReturnAsync();

        void AssertOnline(bool expected)
        {
            Assert.That(entities.GetComponent<LagoonNetworkBeaconComponent>(beacon).Online, Is.EqualTo(expected));
            var appearance = entities.System<SharedAppearanceSystem>();
            Assert.That(appearance.TryGetData<bool>(beacon, PowerDeviceVisuals.Powered, out var powered), Is.True);
            Assert.That(powered, Is.EqualTo(expected));
        }
    }
}
