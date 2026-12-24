using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server.Materials;
using Content.Server.Worldgen.Components;
using Content.Server.Worldgen.Components.Debris;
using Content.Server.Worldgen.Systems;
using Content.Server.Worldgen.Systems.Debris;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class SpaceChunkPersistenceTests
{
    private const string RegrowthRock = "NFAsteroidDebrisSmall";

    [Test]
    public async Task AsteroidRegenerationRegistersOnlyNewLocalStockAndCannotPopulateTwice()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var chunk = CreateDroneCell(pair, map, RegrowthRock);
            var grid = em.GetComponent<DebrisFeaturePlacerControllerComponent>(chunk).OwnedDebris.Values.Single()!.Value;
            var state = em.GetComponent<WorldDebrisCleanupComponent>(grid);
            var cargo = em.SpawnAttachedTo("Crowbar", new EntityCoordinates(grid, .5f, .5f));
            Assert.That(state.Populated, Is.False);
            var load = typeof(LocalityLoaderSystem).GetMethod("PopulateLocalStructure", Private)!;
            load.Invoke(em.System<LocalityLoaderSystem>(), new object[] { grid });
            Assert.That(state.Populated, Is.True);
            Assert.That(state.OriginalRocks, Is.Positive);
            Assert.That(em.HasComponent<WorldDebrisStockComponent>(cargo), Is.False);
            var count = em.GetComponent<TransformComponent>(grid).ChildCount;
            load.Invoke(em.System<LocalityLoaderSystem>(), new object[] { grid });
            Assert.That(em.GetComponent<TransformComponent>(grid).ChildCount, Is.EqualTo(count));
            Assert.That(em.HasComponent<WorldDebrisStockComponent>(cargo), Is.False);
        });
    }

    [Test]
    public async Task AsteroidRegenerationRestoresOnlyTheVacatedPointInAPartialCell()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var system = em.System<DebrisFeaturePlacerSystem>();
            var before = system.Regeneration;
            var chunk = CreateDroneCell(pair, map, RegrowthRock);
            var slots = em.GetComponent<DebrisFeaturePlacerControllerComponent>(chunk).OwnedDebris;
            var (point, original) = slots.Single();
            Assert.That(em.HasComponent<WorldDebrisCleanupComponent>(original), Is.True);
            var neighbour = new Vector2(point.X > 64 ? 16 : 112, point.Y > 64 ? 16 : 112);
            var wreck = em.SpawnAttachedTo("NFWreckDebrisSmall", new EntityCoordinates(map.MapUid, neighbour));
            system.RestorePersistenceOwner(wreck, map.MapUid, Vector2i.Zero, neighbour);
            em.DeleteEntity(original);
            Assert.That(system.Regeneration.PendingSlots, Is.EqualTo(before.PendingSlots + 1));
            Assert.That(slots.Count, Is.EqualTo(1));
            ReloadDroneCell(em, chunk);
            Assert.That(slots.Count, Is.EqualTo(2));
            Assert.That(slots[neighbour], Is.EqualTo(wreck));
            var replacement = slots[point]!.Value;
            Assert.That(replacement, Is.Not.EqualTo(original));
            Assert.That(em.GetComponent<MetaDataComponent>(replacement).EntityPrototype!.ID, Is.EqualTo(RegrowthRock));
            Assert.That(em.HasComponent<WorldDebrisCleanupComponent>(replacement), Is.True);
            ReloadDroneCell(em, chunk);
            Assert.That(slots[point], Is.EqualTo(replacement));
            em.DeleteEntity(wreck);
            ReloadDroneCell(em, chunk);
            Assert.That(slots.Values.Single(), Is.EqualTo(replacement), "Wrecks must not inherit asteroid refill.");
            Assert.That(system.Regeneration.PendingSlots, Is.EqualTo(before.PendingSlots));
            Assert.That(system.Regeneration.Regenerated - before.Regenerated, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AsteroidRegenerationStartsAtDeletionSurvivesControllerEvictionAndRequiresAnotherApproach()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var clock = (GameTiming)pair.Server.ResolveDependency<IGameTiming>();
            var start = clock.TimeBase;
            try
            {
                var system = em.System<DebrisFeaturePlacerSystem>();
                var before = system.Regeneration;
                var chunk = CreateDroneCell(pair, map, RegrowthRock);
                var slots = em.GetComponent<DebrisFeaturePlacerControllerComponent>(chunk).OwnedDebris;
                var (point, original) = slots.Single();
                em.System<WorldDebrisCleanupSystem>().MarkMined(original!.Value);
                Assert.That(AsteroidRegenerationCVars.MinedDelaySeconds.DefaultValue, Is.EqualTo(1800));
                clock.TimeBase = (start.Item1 + TimeSpan.FromMinutes(40), start.Item2);
                em.RemoveComponent<LoadedChunkComponent>(chunk);
                em.DeleteEntity(original);
                Assert.That(system.Regeneration.MinedRemoved - before.MinedRemoved, Is.EqualTo(1));
                em.DeleteEntity(chunk);
                chunk = em.System<WorldControllerSystem>().GetOrCreateChunk(Vector2i.Zero, map.MapUid)!.Value;
                slots = em.GetComponent<DebrisFeaturePlacerControllerComponent>(chunk).OwnedDebris;
                clock.TimeBase = (start.Item1 + TimeSpan.FromMinutes(70) - TimeSpan.FromSeconds(1), start.Item2);
                ReloadDroneCell(em, chunk);
                Assert.That(slots, Is.Empty, "Eviction must not reroll a cooling slot.");
                clock.TimeBase = (start.Item1 + TimeSpan.FromMinutes(70), start.Item2);
                system.Update(0);
                system.ResumePersistenceWorldgen(chunk);
                Assert.That(slots, Is.Empty, "A timer or synthetic resume must not spawn rock around a stationary ship.");
                ReloadDroneCell(em, chunk);
                Assert.That(slots.Single().Key, Is.EqualTo(point));
                Assert.That(system.Regeneration.PendingSlots, Is.EqualTo(before.PendingSlots));
            }
            finally { clock.TimeBase = start; }
        });
    }

    [Test]
    public async Task AsteroidRegenerationRechecksCapacityAndFragmentObstructionsAfterDeferral()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        var cfg = pair.Server.CfgMan;
        var old = cfg.GetCVar(SpaceChunkCVars.AsteroidLimit);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var system = em.System<DebrisFeaturePlacerSystem>();
            var before = system.Regeneration;
            var chunk = CreateDroneCell(pair, map, RegrowthRock);
            var slots = em.GetComponent<DebrisFeaturePlacerControllerComponent>(chunk).OwnedDebris;
            var (point, original) = slots.Single();
            try
            {
                cfg.SetCVar(SpaceChunkCVars.AsteroidLimit, 0);
                em.DeleteEntity(original);
                ReloadDroneCell(em, chunk);
                Assert.That(slots, Is.Empty);
                Assert.That(system.Regeneration.CapacityDeferrals, Is.GreaterThan(before.CapacityDeferrals));
                var maps = em.System<SharedMapSystem>();
                var fragment = maps.CreateGridEntity(map.MapId);
                maps.SetTile(fragment, Vector2i.Zero, map.Tile.Tile);
                em.System<SharedTransformSystem>().SetWorldPosition(fragment, point + new Vector2(3, 0));
                em.EnsureComponent<MiningFragmentComponent>(fragment);
                cfg.SetCVar(SpaceChunkCVars.AsteroidLimit, 1);
                system.Update(0);
                Assert.That(slots, Is.Empty, "The regenerated footprint must be clear, not just its centre.");
                Assert.That(em.EntityExists(fragment), Is.True);
                Assert.That(system.Regeneration.BlockedVisits, Is.GreaterThan(before.BlockedVisits));
                em.DeleteEntity(fragment);
                system.Update(0);
                Assert.That(slots, Is.Empty);
                ReloadDroneCell(em, chunk);
                Assert.That(slots.Count, Is.EqualTo(1));
                Assert.That(system.Regeneration.PendingSlots, Is.EqualTo(before.PendingSlots));
            }
            finally { cfg.SetCVar(SpaceChunkCVars.AsteroidLimit, old); }
        });
    }

    [Test]
    public async Task AsteroidRegenerationNeverReplacesASleepingOriginal()
    {
        await using var pair = await StartHarness();
        await using var disk = await UseDisk(pair);
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var system = em.System<DebrisFeaturePlacerSystem>();
        EntityUid original = default, chunk = default;
        Vector2 point = default;
        AsteroidRegenerationMetrics before = default;
        await pair.Server.WaitAssertion(() =>
        {
            before = system.Regeneration;
            chunk = CreateDroneCell(pair, map, RegrowthRock);
            var slot = em.GetComponent<DebrisFeaturePlacerControllerComponent>(chunk).OwnedDebris.Single();
            point = slot.Key;
            original = slot.Value!.Value;
            em.System<WorldDebrisCleanupSystem>().MarkMined(original);
            em.RemoveComponent<LoadedChunkComponent>(chunk);
            ExpireIdle(em);
        });
        await Pump(pair, () => !em.EntityExists(original) && em.System<SpaceChunkSystem>().SleepingRegions == 1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(system.Regeneration.PendingSlots, Is.EqualTo(before.PendingSlots));
            Assert.That(system.Regeneration.SleepingOriginalsSkipped, Is.GreaterThan(before.SleepingOriginalsSkipped));
            ReloadDroneCell(em, chunk);
            Assert.That(system.ResidentAsteroids, Is.Zero);
            em.System<SpaceChunkSystem>().PrepareArrival(new EntityCoordinates(map.MapUid, point), 64);
        });
        await Pump(pair, () => em.System<SpaceChunkSystem>().SleepingRegions == 0);
        await pair.Server.WaitAssertion(() =>
        {
            ReloadDroneCell(em, chunk);
            var slots = em.GetComponent<DebrisFeaturePlacerControllerComponent>(chunk).OwnedDebris;
            var restored = slots.Single();
            Assert.That(restored.Key, Is.EqualTo(point));
            Assert.That(em.System<WorldDebrisCleanupSystem>().WasMined(restored.Value!.Value), Is.True);
            Assert.That(system.ResidentAsteroids, Is.EqualTo(1));
            Assert.That(system.Regeneration.Regenerated, Is.EqualTo(before.Regenerated));
        });
        await Finish(pair, disk);
    }
}
