using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.Reserved;
using Content.Server._DeepLagoon.SpaceEnvironment;
using Content.Server._NF.GameRule;
using Content.Server.Cargo.Components;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Systems;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Cargo.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.Maps;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ReservedStationTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task HotelJobsUseTheirOwnCryosleepersAndRespectCapacity(bool inRound)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            Destructive = true,
            InLobby = inRound,
            DummyTicker = !inRound,
        });
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var ticker = em.System<GameTicker>();
            if (inRound)
            {
                ticker.SetGamePreset("sandbox");
                ticker.StartRound(force: true);
                Assert.That(ticker.CurrentPreset, Is.Not.Null);
            }
            Assert.That(ticker.RunLevel, Is.EqualTo(inRound ? GameRunLevel.InRound : GameRunLevel.PreRoundLobby));
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var gameMap = prototypes.Index<GameMapPrototype>(new ProtoId<GameMapPrototype>("DLReserved"));
            var poi = prototypes.Index<PointOfInterestPrototype>(gameMap.ID);
            Assert.That(poi.SpawnGroup, Is.EqualTo("Required"));
            Assert.That(poi.SpawnGamePreset, Is.Empty);
            Assert.That(poi.GridPath, Is.EqualTo(gameMap.MapPath));
            Assert.That(prototypes.EnumeratePrototypes<PointOfInterestPrototype>()
                .Count(p => p.GridPath == poi.GridPath), Is.EqualTo(1));
            Assert.That(gameMap.IsGrid, Is.True);

            var map = em.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            EntityUid grid;
            if (inRound)
            {
                em.System<PointOfInterestSystem>().GenerateRequireds(id, [poi], out var generated);
                grid = generated.Single();
            }
            else
                grid = ticker.MergeGameMap(gameMap, id).Single();
            var station = em.GetComponent<StationMemberComponent>(grid).Station;
            AssertHotelSupply(em, station, grid);
            AssertCoverage(em, grid);
            var jobs = em.System<StationJobsSystem>();
            var spawning = em.System<StationSpawningSystem>();
            var capacities = new Dictionary<string, int>
            {
                ["DLReservedGuard"] = 3,
                ["DLReservedWorker"] = 4,
                ["DLReservedDoctor"] = 1,
                ["DLReservedManager"] = 1,
            };
            var initial = jobs.GetRoundStartJobs(station);
            Assert.That(initial.Keys.Select(job => job.Id), Is.EquivalentTo(capacities.Keys));
            Assert.That(jobs.GetAvailableJobs(station).Select(job => job.Id), Is.EquivalentTo(capacities.Keys));
            var occupied = new HashSet<EntityUid>();
            var pods = new Dictionary<EntityUid, string>();
            var points = em.EntityQueryEnumerator<ContainerSpawnPointComponent, TransformComponent>();
            while (points.MoveNext(out var uid, out var point, out var transform))
            {
                if (transform.GridUid != grid)
                    continue;
                Assert.That(em.HasComponent<CryostorageComponent>(uid), Is.True);
#pragma warning disable RA0002 // Verify the actual job encoded by each mapped container.
                Assert.That(point.Job, Is.Not.Null);
                pods.Add(uid, point.Job.Value.Id);
#pragma warning restore RA0002
            }

            Assert.That(pods.Count, Is.EqualTo(9));
            // Neither a common arrival nor an unrestricted pod may pick up a failed hotel spawn.
            var fallback = em.GetComponent<TransformComponent>(pods.Keys.First()).Coordinates;
            em.SpawnAttachedTo("SpawnPointLatejoin", fallback);
            em.SpawnAttachedTo("CryogenicSleepUnitSpawner", fallback);
            foreach (var (job, capacity) in capacities)
            {
                Assert.That(prototypes.Index<JobPrototype>(job).AlwaysUseSpawner, Is.True);
                Assert.That(initial[job], Is.EqualTo(capacity));
                Assert.That(jobs.TryGetJobSlot(station, job, out var available), Is.True);
                Assert.That(available, Is.EqualTo(capacity));
                var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human");
                for (var index = 0; index < capacity; index++)
                {
                    var priority = (SpawnPriorityPreference) ((index + (inRound ? 1 : 0)) % 4);
                    var body = spawning.SpawnPlayerCharacterOnStation(station, job,
                        profile.WithSpawnPriorityPreference(priority),
                        spawnPointType: inRound ? SpawnPointType.LateJoin : SpawnPointType.Job);
                    Assert.That(body, Is.Not.Null, $"{job} at {priority}");
                    var pod = em.GetComponent<TransformComponent>(body.Value).ParentUid;
                    Assert.That(em.GetComponent<CryostorageContainedComponent>(body.Value).Cryostorage, Is.EqualTo(pod));
                    Assert.That(pods[pod], Is.EqualTo(job));
                    Assert.That(occupied.Add(pod), Is.True);
                    if (index == capacity - 1)
                    {
                        // The last sleeper is occupied but the last job slot has not yet been claimed.
                        var blocked = spawning.SpawnPlayerCharacterOnStation(station, job,
                            profile.WithSpawnPriorityPreference(SpawnPriorityPreference.Cryosleep),
                            spawnPointType: SpawnPointType.Job);
                        Assert.That(blocked, Is.Null);
                        Assert.That(jobs.TryGetJobSlot(station, job, out var remaining), Is.True);
                        Assert.That(remaining, Is.EqualTo(1));
                    }
                    Assert.That(jobs.TryAssignJob(station, job, new NetUserId(Guid.NewGuid())), Is.True);
                }

                Assert.That(jobs.TryAssignJob(station, job, new NetUserId(Guid.NewGuid())), Is.False);
            }

            Assert.That(occupied, Is.EquivalentTo(pods.Keys));
            Assert.That(jobs.GetAvailableJobs(station), Is.Empty);
            em.DeleteEntity(station);
            em.DeleteEntity(map);
        });
        await pair.CleanReturnAsync();
    }

    private static void AssertCoverage(IEntityManager em, EntityUid grid)
    {
        var center = em.System<SharedTransformSystem>().ToMapCoordinates(
            new EntityCoordinates(grid, em.GetComponent<MapGridComponent>(grid).LocalAABB.Center));
        var zones = em.System<GreenZoneSystem>();
        Assert.That(em.GetComponent<GreenZoneComponent>(grid).Radius, Is.EqualTo(1000f));
        Assert.That(zones.Contains(new MapCoordinates(center.Position + Vector2.UnitX * 999, center.MapId)), Is.True);
        Assert.That(zones.Contains(new MapCoordinates(center.Position + Vector2.UnitX * 1001, center.MapId)), Is.False);
        var radar = em.SpawnAttachedTo(null, new EntityCoordinates(grid, 64.5f, 0.5f));
        em.AddComponent<RadarConsoleComponent>(radar);
        var consoles = em.System<ShuttleConsoleSystem>();
        var zone = consoles.GetNavState(radar, new()).GreenZones.Single();
        Assert.That(zone.IsGreenZone, Is.True);
        Assert.That(zone.Range, Is.EqualTo(1000f));
        Assert.That(zone.Name, Is.Not.Empty);
        Assert.That(em.GetComponent<MetaDataComponent>(grid).EntityName, Does.Contain("Лагуна"));
        Assert.That(consoles.GetMapState(grid).Exclusions, Does.Contain(zone));
        var network = em.System<LagoonNetworkSystem>();
        Assert.That(em.GetComponent<LagoonNetworkStationComponent>(grid).GridOnly, Is.False);
        Assert.That(network.HasCoverage(radar), Is.True);
        var map = em.GetComponent<TransformComponent>(grid).MapUid!.Value;
        var probe = em.SpawnAttachedTo(null, new EntityCoordinates(map, center.Position + Vector2.UnitX * 9999));
        Assert.That(network.HasCoverage(probe), Is.True);
        em.System<SharedTransformSystem>().SetCoordinates(probe,
            new EntityCoordinates(map, center.Position + Vector2.UnitX * 10001));
        Assert.That(network.HasCoverage(probe), Is.False);
    }

    private static void AssertHotelSupply(IEntityManager em, EntityUid station, EntityUid grid)
    {
        Assert.That(em.HasComponent<DLReservedHotelGridComponent>(grid), Is.True);
        Assert.That(em.GetComponent<StationCargoOrderDatabaseComponent>(station).Capacity, Is.Positive);
        List<EntityUid> OnGrid<T>() where T : IComponent
        {
            var matches = new List<EntityUid>();
            var query = em.EntityQueryEnumerator<T, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var transform))
                if (transform.GridUid == grid)
                    matches.Add(uid);
            return matches;
        }
        var pads = OnGrid<CargoTelepadComponent>();
        var consoles = OnGrid<CargoOrderConsoleComponent>();
        Assert.That(pads, Has.Count.EqualTo(2));
        Assert.That(consoles, Has.Count.EqualTo(5));
        var links = em.System<SharedDeviceLinkSystem>();
        foreach (var console in consoles)
        {
            Assert.That(em.GetComponent<MetaDataComponent>(console).EntityPrototype!.ID, Is.EqualTo("ComputerCargoOrders"));
            foreach (var pad in pads)
                Assert.That(links.GetLinks(console, pad).Contains(("OrderSender", "OrderReceiver")), Is.True);
        }
    }
}
