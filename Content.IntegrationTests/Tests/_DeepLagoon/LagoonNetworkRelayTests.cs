using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._NF.Solar.Components;
using Content.Server._NF.GameRule;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.SMES;
using Content.Shared.Radio.Components;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LagoonNetworkRelayTests
{
    [TestCase("coin", 24, 6)]
    [TestCase("triad", 15, 2)]
    public async Task PlatformPowersItsRelayAndRadioFromWiredSolars(string variant, int panels, int radios)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var entities = server.EntMan;
        EntityUid platform = default, relay = default, edge = default;
        var solarSuppliers = new List<PowerSupplierComponent>();
        List<EntityUid> radioServers = [];

        await server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            var transform = entities.System<SharedTransformSystem>();
            var map = maps.CreateMap(out var mapId, runMapInit: false);
            var file = new ResPath($"/Maps/_DeepLagoon/POI/lagoon_net_relay_{variant}.yml");
            Assert.That(entities.System<MapLoaderSystem>().TryLoadGrid(mapId, file, out var loaded), Is.True);
            platform = loaded!.Value.Owner;
            maps.InitializeMap(mapId);

            relay = entities.AllEntities<LagoonNetworkBeaconComponent>()
                .Single(x => entities.GetComponent<TransformComponent>(x.Owner).GridUid == platform).Owner;
            Assert.That(entities.GetComponent<TransformComponent>(relay).Anchored, Is.True);
            Assert.That(entities.GetComponent<LagoonNetworkBeaconComponent>(relay).LongRange, Is.True);

            foreach (var panel in entities.AllEntities<NFSolarPanelComponent>())
            {
                if (entities.GetComponent<TransformComponent>(panel.Owner).GridUid == platform)
                    solarSuppliers.Add(entities.GetComponent<PowerSupplierComponent>(panel.Owner));
            }

            radioServers = entities.AllEntities<TelecomServerComponent>().Select(x => x.Owner)
                .Where(x => entities.GetComponent<TransformComponent>(x).GridUid == platform).ToList();
            Assert.That(solarSuppliers, Has.Count.EqualTo(panels));
            Assert.That(radioServers, Has.Count.EqualTo(radios));

            // Disable any SMES discharge so the long-range signal must come from the panels.
            foreach (var smes in entities.AllEntities<SmesComponent>())
            {
                if (entities.GetComponent<TransformComponent>(smes.Owner).GridUid == platform)
                    entities.GetComponent<PowerNetworkBatteryComponent>(smes.Owner).CanDischarge = false;
            }

            var relayPosition = transform.GetWorldPosition(relay);
            edge = entities.SpawnAttachedTo(null, new EntityCoordinates(map, relayPosition + new Vector2(10000, 0)));
        });

        await server.WaitRunTicks(8 * server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<PowerConsumerComponent>(relay).ReceivedPower, Is.EqualTo(3000));
            Assert.That(entities.System<LagoonNetworkSystem>().HasCoverage(edge), Is.True);
            Assert.That(radioServers.All(x => entities.GetComponent<ApcPowerReceiverComponent>(x).Powered), Is.True);

            var transform = entities.System<SharedTransformSystem>();
            var coordinates = entities.GetComponent<TransformComponent>(edge).Coordinates;
            transform.SetCoordinates(edge, coordinates.Offset(Vector2.UnitX));
            Assert.That(entities.System<LagoonNetworkSystem>().HasCoverage(edge), Is.False);
            transform.SetCoordinates(edge, coordinates);

            foreach (var panel in solarSuppliers)
                panel.Enabled = false;
        });

        await server.WaitRunTicks(server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<LagoonNetworkBeaconComponent>(relay).Online, Is.False);
            Assert.That(entities.System<LagoonNetworkSystem>().HasCoverage(edge), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SectorGeneratorLoadsEightCoinsAndTwoTriads()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var testMap = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var hub = testMap.Grid.Owner;
            var transform = entities.System<SharedTransformSystem>();
            var center = Vector2.Transform(testMap.Grid.Comp.LocalAABB.Center, transform.GetWorldMatrix(hub));
            var mapId = entities.GetComponent<TransformComponent>(hub).MapID;
            entities.AddComponent<LagoonNetworkRelayOriginComponent>(hub);
            entities.System<PointOfInterestSystem>().GenerateLagoonNetworkRelays(mapId, [hub]);
            var grids = new HashSet<EntityUid>();
            foreach (var entity in entities.AllEntities<LagoonNetworkBeaconComponent>())
            {
                var uid = entity.Owner;
                var beacon = entity.Comp;
                var xform = entities.GetComponent<TransformComponent>(uid);
                if (mapId != xform.MapID || !beacon.LongRange)
                    continue;
                Assert.That(xform.GridUid, Is.Not.Null);
                Assert.That(grids.Add(xform.GridUid!.Value), Is.True);
                Assert.That(Vector2.Distance(transform.GetWorldPosition(uid), center), Is.InRange(7000f,8000f));
            }

            var panels = entities.AllEntities<NFSolarPanelComponent>()
                .Select(x => entities.GetComponent<TransformComponent>(x.Owner).GridUid).ToList();
            var counts = grids.Select(grid => panels.Count(x => x == grid)).ToArray();
            Assert.That(counts, Has.Length.EqualTo(10));
            Assert.That(counts.Count(n => n == 24), Is.EqualTo(8));
            Assert.That(counts.Count(n => n == 15), Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GridOnlyStationNeverTransmitsAcrossItsGridBoundary()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var testMap = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var network = entities.System<LagoonNetworkSystem>();
            var grid = testMap.Grid.Owner;
            entities.AddComponent(grid, new LagoonNetworkStationComponent { GridOnly = true });
            var transform = entities.System<SharedTransformSystem>();
            var apc = entities.SpawnAttachedTo("APCBasic", testMap.GridCoords);
            Assert.That(transform.AnchorEntity(apc), Is.True);
            entities.System<BatterySystem>().SetCharge(apc, 1000);

            var device = entities.SpawnAttachedTo(null, testMap.GridCoords);
            Assert.That(network.HasCoverage(device), Is.True);
            var outside = new EntityCoordinates(testMap.MapUid,
                transform.GetWorldPosition(grid) + new Vector2(5, 0));
            transform.SetCoordinates(device, outside);
            Assert.That(network.HasCoverage(device), Is.False);

            transform.SetCoordinates(device, testMap.GridCoords);
            entities.System<ApcSystem>().ApcToggleBreaker(apc);
            Assert.That(network.HasCoverage(device), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
