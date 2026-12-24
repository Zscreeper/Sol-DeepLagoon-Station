using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.Reserved;
using Content.Server.Gateway.Components;
using Content.Shared.Gateway;
using Content.Shared.Teleportation.Components;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ReservedGatewayTests
{
    private const string Hotel = "DLGatewayReservedHotel";
    private const string Central = "DLGatewayReservedCentral";

    [TestCase(true)]
    [TestCase(false)]
    public async Task TransitWorksInBothDirectionsAndRequiresLeavingTheExit(bool hotelFirst)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false, InLobby = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var tile = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        EntityUid hotelGrid = default, hubGrid = default, hotel = default, hub = default, passenger = default;
        await server.WaitAssertion(() =>
        {
            entities.System<SharedMapSystem>().CreateMap(out var map, runMapInit: true);
            hotelGrid = MakeGrid(entities, map, tile, 0);
            hubGrid = MakeGrid(entities, map, tile, 100);
            if (hotelFirst)
                hotel = entities.SpawnAttachedTo(Hotel, Center(hotelGrid));
            else
                hub = entities.SpawnAttachedTo(Central, Center(hubGrid));
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckGate(entities, hotelFirst ? hotel : hub, null);
            if (hotelFirst)
                hub = entities.SpawnAttachedTo(Central, Center(hubGrid));
            else
                hotel = entities.SpawnAttachedTo(Hotel, Center(hotelGrid));
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            // The game map adds the station grid components after the entities on it.
            CheckGate(entities, hotel, null);
            CheckGate(entities, hub, null);
            entities.AddComponent<DLReservedHotelGridComponent>(hotelGrid);
            entities.AddComponent<LagoonNetworkRelayOriginComponent>(hubGrid);
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckGate(entities, hotel, hub);
            CheckGate(entities, hub, hotel);
            passenger = entities.SpawnAttachedTo("MobHuman", Center(hotelGrid).Offset(Vector2.UnitX));
        });
        await server.WaitRunTicks(2);

        async Task Step(EntityUid grid, float offset)
        {
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(grid));
                var physics = entities.System<SharedPhysicsSystem>();
                Assert.That(physics.WakeBody(passenger), Is.True);
                entities.System<SharedTransformSystem>().SetLocalPosition(passenger, new Vector2(0.5f + offset, 0.5f));
            });
            await server.WaitRunTicks(2);
        }

        foreach (var (from, to, origin, exit) in new[] { (hotelGrid, hubGrid, hotel, hub), (hubGrid, hotelGrid, hub, hotel) })
        {
            await Step(from, 0.75f);
            await Step(from, 0.4f);
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(to));
                Assert.That(entities.GetComponent<PortalTimeoutComponent>(passenger).EnteredPortal, Is.EqualTo(origin));
            });
            // Advance inside the receiving sensor before leaving it. A single
            // transform jump to the next tile can skip that contact entirely.
            await Step(to, 0.15f);
            await Step(to, 0.35f);
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(to));
                Assert.That(entities.System<SharedPhysicsSystem>().GetTouchingContacts(exit), Is.Positive);
                Assert.That(entities.HasComponent<PortalTimeoutComponent>(passenger), Is.True);
            });
            await Step(to, 0.55f);
            await Step(to, 0.75f);
            await Step(to, 1f);
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(to));
                Assert.That(entities.System<SharedPhysicsSystem>().GetTouchingContacts(exit), Is.Zero);
                Assert.That(entities.HasComponent<PortalTimeoutComponent>(passenger), Is.False);
            });
        }
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DuplicatesFailClosedAndReplacingEitherEndpointRestoresThePair(bool duplicateHotel)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false, InLobby = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var tile = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        EntityUid localGrid = default, local = default, remote = default, duplicate = default, stray = default;
        var localProto = duplicateHotel ? Hotel : Central;

        await server.WaitAssertion(() =>
        {
            entities.System<SharedMapSystem>().CreateMap(out var map, runMapInit: true);
            var hotelGrid = MakeGrid(entities, map, tile, 0);
            var hubGrid = MakeGrid(entities, map, tile, 100);
            entities.AddComponent<DLReservedHotelGridComponent>(hotelGrid);
            entities.AddComponent<LagoonNetworkRelayOriginComponent>(hubGrid);
            localGrid = duplicateHotel ? hotelGrid : hubGrid;
            var remoteGrid = duplicateHotel ? hubGrid : hotelGrid;
            local = entities.SpawnAttachedTo(localProto, Center(localGrid));
            remote = entities.SpawnAttachedTo(duplicateHotel ? Central : Hotel, Center(remoteGrid));
            stray = entities.SpawnAttachedTo(localProto, Center(remoteGrid).Offset(Vector2.UnitX));
            entities.SpawnAttachedTo("GatewayCentral", Center(hubGrid).Offset(-Vector2.UnitX));
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckGate(entities, local, remote);
            CheckGate(entities, remote, local);
            CheckGate(entities, stray, null);
            duplicate = entities.SpawnAttachedTo(localProto, Center(localGrid).Offset(Vector2.UnitX));
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckGate(entities, local, null);
            CheckGate(entities, duplicate, null);
            CheckGate(entities, remote, null);
            entities.DeleteEntity(duplicate);
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckGate(entities, local, remote);
            CheckGate(entities, remote, local);
            entities.DeleteEntity(local);
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckGate(entities, remote, null);
            local = entities.SpawnAttachedTo(localProto, Center(localGrid));
        });
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckGate(entities, local, remote);
            CheckGate(entities, remote, local);
        });
        await pair.CleanReturnAsync();
    }

    private static EntityCoordinates Center(EntityUid grid) => new(grid, 0.5f, 0.5f);

    private static EntityUid MakeGrid(IEntityManager entities, MapId map, Tile tile, int offset)
    {
        var maps = entities.System<SharedMapSystem>();
        var grid = maps.CreateGridEntity(map);
        entities.System<SharedTransformSystem>().SetWorldPosition(grid.Owner, new Vector2(offset, 0));
        for (var x = -1; x <= 1; x++)
            maps.SetTile(grid, new Vector2i(x, 0), tile);
        return grid.Owner;
    }

    private static void CheckGate(IEntityManager entities, EntityUid gate, EntityUid? destination)
    {
        Assert.That(entities.HasComponent<GatewayComponent>(gate), Is.False);
        Assert.That(entities.GetComponent<PortalComponent>(gate).RandomTeleport, Is.False);
        Assert.That(entities.GetComponent<PhysicsComponent>(gate).CanCollide, Is.EqualTo(destination.HasValue));
        Assert.That(entities.System<LinkedEntitySystem>().GetLink(gate, out var actual), Is.EqualTo(destination.HasValue));
        Assert.That(actual, Is.EqualTo(destination));
        Assert.That(entities.System<SharedAppearanceSystem>().TryGetData<bool>(gate, GatewayVisuals.Active, out var active), Is.True);
        Assert.That(active, Is.EqualTo(destination.HasValue));
    }
}
