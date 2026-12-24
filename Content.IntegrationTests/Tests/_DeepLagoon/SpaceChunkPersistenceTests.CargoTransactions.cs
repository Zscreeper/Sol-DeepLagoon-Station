using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server._Mono.Cleanup;
using Content.Server.Worldgen.Components.Debris;
using Content.Server.Worldgen.Systems;
using Content.Server.Worldgen.Systems.Debris;
using Content.Server.Worldgen.Systems.GC;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Storage;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class SpaceChunkPersistenceTests
{
    private static void WaitForCargoTransfer(StagedMapDeletionSystem queue)
    {
        for (var i = 0; i < 2048 && queue.CargoInTransit == 0 && queue.PendingCount != 0; i++)
            queue.Update(0);
        Assert.That(queue.CargoInTransit, Is.Positive);
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public async Task CargoTransactionReturnsOnlyToReachableOriginalTile(bool asteroid, bool far)
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var queue = em.System<StagedMapDeletionSystem>();
            DrainPriorityTestQueue(queue);
            var returned = queue.CargoReturned;
            var missed = queue.CargoNotReturned;
            if (asteroid) em.AddComponent<WorldgenAsteroidComponent>(map.Grid);
            else em.AddComponent<WorldgenWreckComponent>(map.Grid);
            em.System<WorldDebrisCleanupSystem>().Register(map.Grid);
            var state = em.GetComponent<WorldDebrisCleanupComponent>(map.Grid);
            state.LastActivity -= TimeSpan.FromMinutes(16);
            var item = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            var protection = em.System<CargoProtectionSystem>();
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            WaitForCargoTransfer(queue);
            Assert.That(protection.IsUntouched(item), Is.True);
            Assert.That(em.GetComponent<TransformComponent>(item).ParentUid, Is.EqualTo(map.MapUid));
            if (far)
                em.System<SharedTransformSystem>().SetCoordinates(map.Grid, new EntityCoordinates(map.MapUid, new Vector2(220, 0)));
            em.EnsureComponent<ShipOwnershipComponent>(map.Grid);
            DrainPriorityTestQueue(queue);
            Assert.That(queue.CargoInTransit, Is.Zero);
            Assert.That(queue.CargoReturned - returned, Is.EqualTo(far ? 0 : 1));
            Assert.That(queue.CargoNotReturned - missed, Is.EqualTo(far ? 1 : 0));
            Assert.That(protection.IsProtected(item), Is.EqualTo(far));
            Assert.That(em.GetComponent<TransformComponent>(item).ParentUid, Is.EqualTo(far ? map.MapUid : map.Grid.Owner));
            if (!far) Assert.That(em.GetComponent<TransformComponent>(item).Coordinates, Is.EqualTo(map.GridCoords));
            Assert.That(em.System<AgeCleanupSystem>().IsDue(item), Is.False);
        });
    }

    [Test]
    public async Task CargoTransactionNeverReturnsReplenishedBagToCancelledDrone()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var queue = em.System<StagedMapDeletionSystem>();
            DrainPriorityTestQueue(queue);
            var age = DefeatDrone(em, map);
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            age.Due = TimeSpan.Zero;
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            WaitForCargoTransfer(queue);
            var protection = em.System<CargoProtectionSystem>();
            Assert.That(protection.IsUntouched(bag), Is.True);
            var item = em.SpawnAttachedTo("Screwdriver", new EntityCoordinates(map.MapUid, 10, 10));
            var storage = em.GetComponent<StorageComponent>(bag).Container;
            Assert.That(em.System<SharedContainerSystem>().Insert(item, storage), Is.True);
            Assert.That(protection.IsUntouched(bag), Is.False);
            Assert.That(protection.IsBranchProtected(item), Is.True);
            em.EnsureComponent<ShipOwnershipComponent>(map.Grid);
            DrainPriorityTestQueue(queue);
            Assert.That(em.GetComponent<TransformComponent>(bag).ParentUid, Is.EqualTo(map.MapUid));
            Assert.That(em.GetComponent<TransformComponent>(item).ParentUid, Is.EqualTo(bag));
            Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(bag), Is.False);
            var space = em.GetComponent<LooseItemCleanupComponent>(bag);
            Assert.That(space.InSpace && space.Loaded, Is.True);
            Assert.That(protection.IsProtected(bag), Is.False);
        });
    }

    [Test]
    public async Task CargoTransactionNewWallPreventsRollbackThroughSolidTile()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var queue = em.System<StagedMapDeletionSystem>();
            DrainPriorityTestQueue(queue);
            var age = DefeatDrone(em, map);
            var tool = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            age.Due = TimeSpan.Zero;
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            WaitForCargoTransfer(queue);
            var wall = em.SpawnAttachedTo("WallSolid", map.GridCoords);
            DrainPriorityTestQueue(queue);
            Assert.That(em.EntityExists(wall), Is.True);
            Assert.That(em.GetComponent<TransformComponent>(tool).ParentUid, Is.EqualTo(map.MapUid));
            Assert.That(em.System<CargoProtectionSystem>().IsProtected(tool), Is.True);
            Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(tool), Is.False);
        });
    }

    [Test]
    public async Task CargoTransactionAfterFirstBranchFinishesWithFullDroneTimer()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var queue = em.System<StagedMapDeletionSystem>();
            DrainPriorityTestQueue(queue);
            for (var i = 0; i < 150; i++) em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            var age = DefeatDrone(em, map);
            var item = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            age.Due = TimeSpan.Zero;
            var branches = queue.DeletedBranches;
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            WaitForCargoTransfer(queue);
            Assert.That(queue.DeletedBranches, Is.EqualTo(branches));
            Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(item), Is.False);
            for (var i = 0; i < 2048 && queue.DeletedBranches == branches; i++) queue.Update(0);
            Assert.That(queue.DeletedBranches, Is.GreaterThan(branches));
            Assert.That(em.EntityExists(map.Grid), Is.True);
            Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(item), Is.False);
            em.EnsureComponent<ShipOwnershipComponent>(map.Grid);
            DrainPriorityTestQueue(queue);
            Assert.That(em.GetComponent<TransformComponent>(item).ParentUid, Is.EqualTo(map.MapUid));
            Assert.That(em.System<CargoProtectionSystem>().IsProtected(item), Is.False);
            Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(item), Is.True);
            Assert.That(queue.CargoInTransit, Is.Zero);
        });
    }

    [Test]
    public async Task CargoTransactionScansLargeDepositOnceAndYieldsUnderPressure()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var queue = em.System<StagedMapDeletionSystem>();
            DrainPriorityTestQueue(queue);
            var age = DefeatDrone(em, map);
            var items = Enumerable.Range(0, 145).Select(_ => em.SpawnAttachedTo("Crowbar", map.GridCoords)).ToArray();
            age.Due = TimeSpan.Zero;
            var scan = new GridCargoScan();
            var debris = em.System<WorldDebrisCleanupSystem>();
            Assert.That(debris.ScanCargo(map.Grid, true, scan, 0), Is.EqualTo(CargoScanResult.Pending));
            Assert.That(scan.Visited, Is.EqualTo(1));
            while (debris.ScanCargo(map.Grid, true, scan, long.MaxValue) == CargoScanResult.Pending) { }
            Assert.That(scan.Result, Is.EqualTo(CargoScanResult.Ready));
            Assert.That(scan.Releases, Is.EquivalentTo(items));
            var before = queue.CargoNodesInspected;
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            queue.Update(0);
            Assert.That(queue.CargoInTransit, Is.Zero);
            Assert.That(queue.CargoNodesInspected - before, Is.InRange(1L, 64L));
            DrainPriorityTestQueue(queue);
            Assert.That(queue.CargoNodesInspected - before, Is.EqualTo(scan.Visited));
            Assert.That(items.All(em.System<DroneEjectedCargoSystem>().IsTracked), Is.True);
        });
    }

    [Test]
    public async Task CargoTransactionRejectsManagerProofForReplacedBagContents()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var age = DefeatDrone(em, map);
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var original = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            var storage = em.GetComponent<StorageComponent>(bag).Container;
            var containers = em.System<SharedContainerSystem>();
            Assert.That(containers.Insert(original, storage), Is.True);
            var preview = new GridCargoScan();
            var debris = em.System<WorldDebrisCleanupSystem>();
            Assert.That(debris.ScanCargo(map.Grid, true, preview, long.MaxValue), Is.EqualTo(CargoScanResult.Ready));
            Assert.That(preview.Members, Does.Contain(original));
            em.DeleteEntity(original);
            var replacement = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            Assert.That(containers.Insert(replacement, storage), Is.True);
            age.ActivityUntil = TimeSpan.Zero;
            var current = new GridCargoScan();
            Assert.That(debris.ScanCargo(map.Grid, true, current, long.MaxValue), Is.EqualTo(CargoScanResult.Ready));
            Assert.That(current.SameCargo(preview), Is.False);
            var queue = em.System<StagedMapDeletionSystem>();
            Assert.That(queue.QueueManagerCleanup(map.Grid, age, preview), Is.True);
            DrainPriorityTestQueue(queue);
            Assert.That(em.GetComponent<TransformComponent>(replacement).ParentUid, Is.EqualTo(bag));
            Assert.That(em.GetComponent<TransformComponent>(bag).ParentUid, Is.EqualTo(map.Grid.Owner));
            Assert.That(queue.CargoInTransit, Is.Zero);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task WorldDebrisLegacyGcNeverCollectsGridsEvenWithColdStorageOff(bool managed)
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var cfg = pair.Server.ResolveDependency<IConfigurationManager>();
            var cold = cfg.GetCVar(SpaceChunkCVars.Enabled);
            var cleanup = cfg.GetCVar(WorldDebrisCleanupCVars.Enabled);
            try
            {
                cfg.SetCVar(SpaceChunkCVars.Enabled, false);
                cfg.SetCVar(WorldDebrisCleanupCVars.Enabled, managed);
                // Use a live unmarked grid for the no-GC-component fallback.
                // The procedural generation helper deletes this initial grid.
                var grid = map.Grid.Owner;
                var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
                var debris = em.System<WorldDebrisCleanupSystem>();
                Assert.That(debris.ReservedFromGenericCleanup(grid), Is.False);
                em.System<GCQueueSystem>().TryGCEntity(grid);
                Assert.That(em.IsQueuedForDeletion(grid), Is.False);
                var chunk = em.SpawnAttachedTo(null, new EntityCoordinates(map.MapUid, Vector2.Zero));
                var placer = em.AddComponent<DebrisFeaturePlacerControllerComponent>(chunk);
                var owned = em.AddComponent<OwnedDebrisComponent>(grid);
#pragma warning disable RA0002
                owned.OwningController = chunk;
                placer.OwnedDebris[Vector2.Zero] = grid;
#pragma warning restore RA0002
                if (managed)
                {
                    em.AddComponent<WorldgenAsteroidComponent>(grid);
                    debris.Register(grid);
                }
                Assert.That(debris.ReservedFromGenericCleanup(grid), Is.True);
                Assert.That(em.System<GridCleanupSystem>().ShouldCleanupGrid(grid), Is.False);
                Assert.That(em.System<GridCleanupSystem>().CanContinueGridCleanup(grid, false), Is.False);
                var unload = new WorldChunkUnloadedEvent(chunk, Vector2i.Zero);
                em.EventBus.RaiseLocalEvent(chunk, ref unload);
                var request = new TryCancelGC();
                em.EventBus.RaiseLocalEvent(grid, ref request);
                Assert.That(request.Cancelled, Is.True);
                Assert.That(em.IsQueuedForDeletion(grid), Is.False);
                Assert.That(em.GetComponent<TransformComponent>(bag).ParentUid, Is.EqualTo(grid));
            }
            finally
            {
                cfg.SetCVar(SpaceChunkCVars.Enabled, cold);
                cfg.SetCVar(WorldDebrisCleanupCVars.Enabled, cleanup);
            }
        });
    }
}
