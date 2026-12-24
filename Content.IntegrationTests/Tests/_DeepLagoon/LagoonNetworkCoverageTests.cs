using System.Numerics;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared.Emp;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonNetworkCoverageTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task ResidentialCoverageIsLocalToItsGrid(bool hub)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var tile = new Tile(pair.Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            var transform = entities.System<SharedTransformSystem>();
            var network = entities.System<LagoonNetworkSystem>();
            maps.CreateMap(out var map);
            var residence = MakeGrid(maps, map, tile, Vector2i.Zero);
            var nearby = MakeGrid(maps, map, tile, Vector2i.Zero);
            transform.SetLocalPosition(nearby, new Vector2(4, 0));

            if (hub)
                entities.AddComponent<ApartmentHubComponent>(residence);
            else
                entities.AddComponent<ApartmentGridComponent>(residence);

            var device = entities.SpawnAttachedTo(null, new EntityCoordinates(residence, 0.5f, 0.5f));
            Assert.That(network.HasCoverage(device), Is.True);
            transform.SetCoordinates(device, new EntityCoordinates(nearby, 0.5f, 0.5f));
            Assert.That(network.HasCoverage(device), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StationCoverageFollowsGridBoundsAndApcAvailability()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var tile = new Tile(pair.Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        var entities = pair.Server.EntMan;
        EntityUid station = default, small = default, large = default, device = default, map = default, anotherMap = default;

        await pair.Server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            var transform = entities.System<SharedTransformSystem>();
            var network = entities.System<LagoonNetworkSystem>();
            map = maps.CreateMap(out var mapId);
            anotherMap = maps.CreateMap();
            var grid = MakeGrid(maps, mapId, tile, new Vector2i(4, 0), new Vector2i(5, 0), new Vector2i(6, 0));
            station = grid;
            entities.AddComponent<LagoonNetworkStationComponent>(station);
            small = entities.SpawnAttachedTo("APCBasic", new EntityCoordinates(station, 4.5f, 0.5f));
            large = entities.SpawnAttachedTo("LargeAPC", new EntityCoordinates(station, 5.5f, 0.5f));
            Assert.That(transform.AnchorEntity(small), Is.True);
            Assert.That(transform.AnchorEntity(large), Is.True);
            entities.System<BatterySystem>().SetCharge(small, 1000);
            entities.System<BatterySystem>().SetCharge(large, 1000);

            device = entities.SpawnAttachedTo(null, new EntityCoordinates(map, 10005.5f, 0.5f));
            Assert.That(network.HasCoverage(device), Is.True, "10000 m from the grid's center");
            transform.SetCoordinates(device, new EntityCoordinates(map, 10006.5f, 0.5f));
            Assert.That(network.HasCoverage(device), Is.False);
            maps.SetTile(grid, new Vector2i(7, 0), tile);
            maps.SetTile(grid, new Vector2i(8, 0), tile);
            Assert.That(network.HasCoverage(device), Is.True, "Adding tiles moves the coverage center");

            entities.System<ApcSystem>().ApcToggleBreaker(small);
            Assert.That(network.HasCoverage(device), Is.True, "The large APC can cover by itself");
            entities.System<BatterySystem>().SetCharge(large, 0);
            Assert.That(network.HasCoverage(device), Is.False, "A full battery with its breaker off and an empty battery cannot cover");
            entities.System<BatterySystem>().SetCharge(large, 1000);
        });

        // A station shares a failed power check between devices for the duration of a tick.
        await pair.RunTicksSync(1);
        await pair.Server.WaitAssertion(() =>
        {
            var network = entities.System<LagoonNetworkSystem>();
            var transform = entities.System<SharedTransformSystem>();
            Assert.That(network.HasCoverage(device), Is.True);
            transform.SetCoordinates(station, new EntityCoordinates(anotherMap, Vector2.Zero));
            Assert.That(network.HasCoverage(device), Is.False, "Coverage does not cross maps");
            transform.SetCoordinates(device, new EntityCoordinates(anotherMap, 10006.5f, 0.5f));
            Assert.That(network.HasCoverage(device), Is.True, "Coverage moves to the station's new map");
            entities.AddComponent<EmpDisabledComponent>(large);
            Assert.That(network.HasCoverage(device), Is.False);
        });

        await pair.RunTicksSync(1);
        await pair.Server.WaitAssertion(() =>
        {
            var network = entities.System<LagoonNetworkSystem>();
            entities.RemoveComponent<EmpDisabledComponent>(large);
            entities.GetComponent<PowerNetworkBatteryComponent>(large).CanDischarge = false;
            Assert.That(network.HasCoverage(device), Is.False);
            entities.System<ApcSystem>().ApcToggleBreaker(small);
        });

        await pair.RunTicksSync(1);
        await pair.Server.WaitAssertion(() =>
        {
            var network = entities.System<LagoonNetworkSystem>();
            Assert.That(network.HasCoverage(device), Is.True, "The ordinary APC can cover by itself");
            entities.System<SharedTransformSystem>().Unanchor(small);
            Assert.That(network.HasCoverage(device), Is.False);
            entities.DeleteEntity(station);
            Assert.That(network.HasCoverage(device), Is.False, "Deleting the grid removes its coverage");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BeaconCoverageUsesTheHeldLaptopPositionAndTracksMovingShuttle()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var tile = new Tile(pair.Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            var transform = entities.System<SharedTransformSystem>();
            var network = entities.System<LagoonNetworkSystem>();
            var map = maps.CreateMap(out var mapId);
            var shuttle = MakeGrid(maps, mapId, tile, Vector2i.Zero, new Vector2i(1, 0));
            var beacon = entities.SpawnAttachedTo("DLLagoonNetworkBeacon", new EntityCoordinates(shuttle, 0.5f, 0.5f));
            entities.SpawnAttachedTo("WallSolid", new EntityCoordinates(shuttle, 1.5f, 0.5f));
            Assert.That(transform.AnchorEntity(beacon), Is.True);

            var edge = new EntityCoordinates(map, 1000.5f, 0.5f);
            var player = entities.SpawnAttachedTo("MobHuman", edge);
            var laptop = entities.SpawnAttachedTo("DLLagoonLaptop", edge);
            Assert.That(entities.System<SharedHandsSystem>().TryPickup(player, laptop, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(network.HasCoverage(laptop), Is.False);

            // Set the power system's output directly to isolate radio coverage from the HV solver.
            var radio = entities.GetComponent<LagoonNetworkBeaconComponent>(beacon);
            radio.Online = true;
            Assert.That(network.HasCoverage(laptop), Is.True, "1000 m through a wall");
            transform.SetCoordinates(player, edge.Offset(Vector2.UnitX));
            Assert.That(network.HasCoverage(laptop), Is.False);

            transform.SetLocalPosition(shuttle, new Vector2(2000, 0));
            Assert.That(network.HasCoverage(laptop), Is.True, "The beacon moved with the shuttle");
            radio.Online = false;
            Assert.That(network.HasCoverage(laptop), Is.False);
            transform.Unanchor(beacon);
            radio.Online = true;
            Assert.That(network.HasCoverage(laptop), Is.False, "An unanchored beacon cannot cover");
            Assert.That(transform.AnchorEntity(beacon), Is.True);
            Assert.That(network.HasCoverage(laptop), Is.True);
            entities.DeleteEntity(beacon);
            Assert.That(network.HasCoverage(laptop), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    private static Entity<MapGridComponent> MakeGrid(SharedMapSystem maps, MapId map, Tile tile, params Vector2i[] coordinates)
    {
        var grid = maps.CreateGridEntity(map);
        foreach (var coordinate in coordinates)
            maps.SetTile(grid, coordinate, tile);
        return grid;
    }
}
