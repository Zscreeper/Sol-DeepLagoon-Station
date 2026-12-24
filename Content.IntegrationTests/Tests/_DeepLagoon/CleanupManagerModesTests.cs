#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server.Stack;
using Content.Server.Worldgen.Systems.Debris;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Station.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Mode = Content.Server._DeepLagoon.Cleanup.AdminCleanupSystem.Mode;
using Phase = Content.Server._DeepLagoon.Cleanup.AdminCleanupSystem.Phase;
using Stopwatch = System.Diagnostics.Stopwatch;
using Operation = Content.Server._DeepLagoon.Cleanup.AdminCleanupSystem.Operation;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class CleanupManagerModesTests
{
    private static void Drive(AdminCleanupSystem admin, Operation job)
    {
        for (var i = 0; i < 10000 && job.Phase is Phase.Scanning or Phase.Applying; i++)
        {
            job.NextSlice = TimeSpan.Zero;
            admin.Update(0);
        }
        Assert.That(job.Phase, Is.AnyOf(Phase.Ready, Phase.Done), job.Detail);
    }

    private static Operation Ready(AdminCleanupSystem admin, Mode mode)
    {
        var job = admin.PreviewManager(null, mode);
        Drive(admin, job);
        Assert.That(job.Phase, Is.EqualTo(Phase.Ready));
        return job;
    }

    private static void Drain(StagedMapDeletionSystem stage, EntityUid uid)
    {
        for (var i = 0; i < 256 && stage.IsPending(uid); i++) stage.Update(0);
        Assert.That(stage.IsPending(uid), Is.False);
    }

    [Test]
    public async Task ScanIsIncrementalAndOnlyAcceptsUnchangedMembersAtClick()
    {
        var samples = new double[10000];
        var steps = 0;
        long allocated = 0;
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var admin = e.System<AdminCleanupSystem>();
            var box = e.SpawnAttachedTo("CrateGenericSteel", map.GridCoords);
            var containers = e.System<SharedContainerSystem>();
            var pocket = containers.EnsureContainer<Container>(box, "preview-test");
            var moved = e.SpawnAttachedTo("Crowbar", map.GridCoords);
            Assert.That(containers.Insert(moved, pocket), Is.True);
            var before = Enumerable.Range(0, 1000).Select(_ => e.SpawnAttachedTo("SheetSteel1", map.GridCoords)).ToArray();
            var first = admin.PreviewManager(null, Mode.OtherFloor);
            Assert.That(first.ScanIndex, Is.Zero);
            Assert.That(first.Targets, Is.Empty);
            admin.Update(0);
            Assert.That(first.Phase, Is.EqualTo(Phase.Scanning));
            Assert.Throws<InvalidOperationException>(() => admin.Apply(first));
            admin.Execute(null, ["stop", first.Id]);
            Assert.That(first.Cursor, Is.Null);
            Assert.That(first.Phase, Is.EqualTo(Phase.Stopped));

            var job = admin.PreviewManager(null, Mode.OtherFloor);
            var late = e.SpawnAttachedTo("Screwdriver", map.GridCoords);
            Assert.That(containers.Remove(moved, pocket, destination: map.GridCoords), Is.True);
            e.DeleteEntity(before[0]);
            Drive(admin, job);
            var found = job.Targets.Select(t => t.Uid).ToHashSet();
            Assert.That(found.Contains(late) || found.Contains(moved) || found.Contains(before[0]), Is.False);
            Assert.That(before.Skip(1).All(found.Contains), Is.True);
            Assert.That(found.Count, Is.EqualTo(job.Targets.Count), "Overlapping component sources must be deduplicated.");
            Assert.That(job.Cursor, Is.Null);
            Assert.That(job.ScanIndex, Is.EqualTo(job.Total));
            // Repeat on the same scene under the lowest adaptive budget.
            // Measure just the scheduler call, excluding spawning and assertions.
            var budget = e.System<AdaptiveLoadSystem>().BackgroundWork;
            var next = admin.PreviewManager(null, Mode.OtherFloor);
            var scans = e.System<StagedMapDeletionSystem>().ProtectionScans;
            try
            {
                while (next.Phase == Phase.Scanning && steps < samples.Length)
                {
                    budget.Begin(true, .125, 70);
                    var bytes = GC.GetAllocatedBytesForCurrentThread();
                    var start = Stopwatch.GetTimestamp();
                    admin.Update(0);
                    samples[steps++] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
                }
            }
            finally
            {
                budget.Begin(false, 1, 0);
            }
            Assert.That(next.Phase, Is.EqualTo(Phase.Ready), next.Detail);
            Assert.That(steps, Is.GreaterThan(1));
            Assert.That(e.System<StagedMapDeletionSystem>().ProtectionScans - scans, Is.EqualTo(1));
            Assert.That(next.Targets.Any(t => t.Uid == late), Is.True);
            Assert.That(next.Targets.Any(t => t.Uid == moved), Is.True);
        });
        Array.Sort(samples, 0, steps);
        TestContext.Out.WriteLine($"F7 1000 items, low budget, {steps} steps: " +
            $"p95={samples[(steps - 1) * 95 / 100]:F3} ms p99={samples[(steps - 1) * 99 / 100]:F3} ms " +
            $"max={samples[steps - 1]:F3} ms allocated={allocated} bytes");
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ManualNpcModesPreservePetsTamedCarriedAndNewlyTowedCreatures()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var admin = e.System<AdminCleanupSystem>();
            EntityUid Spawn(string id) => e.SpawnAttachedTo(id, map.GridCoords);
            var person = Spawn("MobHuman");
            e.EnsureComponent<AdminCleanupProtectedComponent>(person);
            var hamster = Spawn("MobHamster");
            var petMouse = Spawn("MobMousePet");
            var wild = Spawn("MobMouse");
            var tamed = Spawn("MobMouse");
            var carried = Spawn("MobMouse");
            var towed = Spawn("MobMouse");
            var bot = Spawn("MobCleanBot");
            var containers = e.System<SharedContainerSystem>();
            var pocket = containers.EnsureContainer<Container>(person, "held-npc");
            Assert.That(containers.Insert(carried, pocket), Is.True);
            var job = Ready(admin, Mode.PeacefulNpcs);
            foreach (var uid in new[] { hamster, petMouse, carried })
                Assert.That(job.Targets.Any(t => t.Uid == uid), Is.False);
            foreach (var uid in new[] { wild, tamed, towed })
                Assert.That(job.Targets.Any(t => t.Uid == uid), Is.True);
            var friends = e.EnsureComponent<FactionExceptionComponent>(tamed);
            e.System<NpcFactionSystem>().IgnoreEntity((tamed, friends), person);
            Assert.That(e.System<PullingSystem>().TryStartPull(person, towed), Is.True);
            e.EnsureComponent<AdminCleanupPetComponent>(bot);
            admin.Apply(job);
            Drive(admin, job);
            Assert.That(e.EntityExists(wild), Is.False);
            foreach (var uid in new[] { hamster, petMouse, tamed, carried, towed, bot })
                Assert.That(e.EntityExists(uid), Is.True);
            Assert.That(Ready(admin, Mode.Cleanbots).Targets.Any(t => t.Uid == bot), Is.False);
            foreach (var uid in new[] { hamster, tamed, carried, bot })
                e.System<MobStateSystem>().ChangeMobState(uid, MobState.Dead);
            var dead = Ready(admin, Mode.DeadNpcs);
            foreach (var uid in new[] { hamster, tamed, carried, bot })
                Assert.That(dead.Targets.Any(t => t.Uid == uid), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ReleasedCargoOnlyChecksNestedChangesTimersAndReservations()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var admin = e.System<AdminCleanupSystem>();
            var items = e.System<LooseItemCleanupSystem>();
            var containers = e.System<SharedContainerSystem>();
            var space = new EntityCoordinates(map.MapUid, new Vector2(500));
            var untouched = e.SpawnAttachedTo("Crowbar", space);
            var protectedItem = e.SpawnAttachedTo("Crowbar", space);
            var recovered = e.SpawnAttachedTo("Crowbar", space);
            var drone = e.SpawnAttachedTo("Screwdriver", space);
            e.System<DroneEjectedCargoSystem>().Track(drone);
            Assert.That(items.TrackEjected(protectedItem) && items.TrackEjected(recovered), Is.True);
            (EntityUid Root, EntityUid Stack) Loaded(string id)
            {
                var root = e.SpawnAttachedTo(id, space);
                var inner = e.SpawnAttachedTo("ClothingBackpack", space);
                var stack = e.SpawnAttachedTo("SheetSteel1", space);
                Assert.That(containers.Insert(stack, containers.EnsureContainer<Container>(inner, "gui-inner")), Is.True);
                Assert.That(containers.Insert(inner, containers.EnsureContainer<Container>(root, "gui-root")), Is.True);
                Assert.That(items.TrackEjected(root), Is.True);
                return (root, stack);
            }
            var unchanged = Loaded("CrateGenericSteel");
            var changed = Loaded("ClothingBackpack");
            var late = e.SpawnAttachedTo("Crowbar", space);
            e.EnsureComponent<LooseItemCleanupComponent>(late);
            var job = admin.PreviewManager(null, Mode.SpaceCargo);
            Assert.That(items.TrackEjected(late), Is.True);
            Drive(admin, job);
            Assert.That(job.Targets.Any(t => t.Uid == late), Is.False);
            Assert.That(job.Targets.Any(t => t.Uid == untouched), Is.False);
            Assert.That(job.Targets.Single(t => t.Uid == unchanged.Root).Contents, Is.EqualTo(2));
            Assert.That(job.Targets.Single(t => t.Uid == changed.Root).Contents, Is.EqualTo(2));
            Assert.That(job.Targets.Single(t => t.Uid == drone).Early, Is.True);
            Assert.That(job.Targets.All(t => t.Uid != changed.Stack && t.Uid != unchanged.Stack), Is.True);
            e.System<StackSystem>().SetCount(changed.Stack, 2);
            e.EnsureComponent<PersonalStorageReservedComponent>(protectedItem);
            e.System<SharedTransformSystem>().SetCoordinates(recovered, map.GridCoords);
            admin.Apply(job);
            Drive(admin, job);
            Assert.That(e.EntityExists(unchanged.Root) || e.EntityExists(unchanged.Stack) || e.EntityExists(drone), Is.False);
            Assert.That(e.EntityExists(changed.Root) && e.EntityExists(changed.Stack), Is.True);
            Assert.That(e.EntityExists(untouched) && e.EntityExists(recovered) && e.EntityExists(protectedItem), Is.True);
            Assert.That(job.Skipped, Is.GreaterThanOrEqualTo(3));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FloorCategoriesIncludeUntimedItemsAndRejectChangedGridTypes()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var admin = e.System<AdminCleanupSystem>();
            var item = e.SpawnAttachedTo("Screwdriver", map.GridCoords);
            Assert.That(e.HasComponent<LooseItemCleanupComponent>(item), Is.False);
            Assert.That(Ready(admin, Mode.OtherFloor).Targets.Any(t => t.Uid == item), Is.True);
            e.EnsureComponent<StationMemberComponent>(map.Grid);
            var station = Ready(admin, Mode.StationFloor);
            Assert.That(station.Targets.Any(t => t.Uid == item), Is.True);
            Assert.That(Ready(admin, Mode.OtherFloor).Targets.Any(t => t.Uid == item), Is.False);
            e.EnsureComponent<ShipOwnershipComponent>(map.Grid);
            Assert.That(Ready(admin, Mode.ShipFloor).Targets.Any(t => t.Uid == item), Is.True);
            admin.Apply(station);
            Drive(admin, station);
            Assert.That(e.EntityExists(item), Is.True);
            Assert.That(station.Skipped, Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DebrisCategoriesKeepGraceAndUseNormalStagedCargoSeparation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var admin = e.System<AdminCleanupSystem>();
            var debris = e.System<WorldDebrisCleanupSystem>();
            var stage = e.System<StagedMapDeletionSystem>();
            var grid = map.Grid.Owner;
            e.AddComponent<WorldgenAsteroidComponent>(grid);
            debris.Register(grid);
            var state = e.GetComponent<WorldDebrisCleanupComponent>(grid);
            var timer = debris.Due(grid, state);
            Assert.That(Ready(admin, Mode.Asteroid).Targets.Single(t => t.Uid == grid).Early, Is.True);
            Assert.That(debris.Due(grid, state), Is.EqualTo(timer));
            state.OriginalRocks = 10;
            state.RemainingRocks = 1;
            debris.MarkMined(grid);
            Assert.That(Ready(admin, Mode.Depleted).Targets.Any(t => t.Uid == grid), Is.False);
            state.ActivityUntil = TimeSpan.Zero;
            Assert.That(Ready(admin, Mode.Depleted).Targets.Single(t => t.Uid == grid).Early, Is.True);
            state.Fragment = true;
            Assert.That(Ready(admin, Mode.Fragment).Targets.Single(t => t.Uid == grid).Early, Is.True);
            state.Fragment = false;
            state.Asteroid = false;
            var cargo = e.SpawnAttachedTo("Crowbar", map.GridCoords);
            var job = Ready(admin, Mode.Wreck);
            Assert.That(job.Targets.Single(t => t.Uid == grid).Early, Is.True);
            admin.Apply(job);
            Drive(admin, job);
            Assert.That(stage.IsPending(grid), Is.True);
            Assert.That(e.EntityExists(cargo), Is.True);
            Assert.That(job.Targets.Single(t => t.Uid == grid).Retirement, Is.EqualTo(grid));
            Drain(stage, grid);
            Assert.That(e.EntityExists(grid), Is.False);
            Assert.That(e.EntityExists(cargo), Is.True);
            Assert.That(e.GetComponent<LooseItemCleanupComponent>(cargo).InSpace, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShipArrivingBetweenPreviewAndApplyBlocksEarlyAsteroidAndStartsGrace()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var admin = e.System<AdminCleanupSystem>();
            var grid = map.Grid.Owner;
            e.AddComponent<WorldgenAsteroidComponent>(grid);
            e.System<WorldDebrisCleanupSystem>().Register(grid);
            var state = e.GetComponent<WorldDebrisCleanupComponent>(grid);
            var last = state.LastActivity;
            var maps = e.System<SharedMapSystem>();
            var ship = maps.CreateGridEntity(map.MapId);
            maps.SetTile(ship, Vector2i.Zero, map.Tile.Tile);
            e.EnsureComponent<ShipOwnershipComponent>(ship);
            var transforms = e.System<SharedTransformSystem>();
            var far = new EntityCoordinates(map.MapUid, new Vector2(400, 0));
            transforms.SetCoordinates(ship, far);
            var job = Ready(admin, Mode.Asteroid);
            Assert.That(job.Targets.Single(t => t.Uid == grid).Early, Is.True);
            transforms.SetCoordinates(ship, new EntityCoordinates(map.MapUid, new Vector2(129, 0)));
            admin.Apply(job);
            Drive(admin, job);
            Assert.That(job.Skipped, Is.Positive);
            Assert.That(e.System<StagedMapDeletionSystem>().IsPending(grid), Is.False);
            Assert.That(state.ClearAfter, Is.GreaterThanOrEqualTo(
                pair.Server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromSeconds(30)));
            Assert.That(state.LastActivity, Is.EqualTo(last));
            transforms.SetCoordinates(ship, far);
            Assert.That(Ready(admin, Mode.Asteroid).Targets.Any(t => t.Uid == grid), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DroneSalvageAfterQueueCancelsEarlyRemovalEvenWithoutDeadlineExtension()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var grid = map.Grid.Owner;
            var admin = e.System<AdminCleanupSystem>();
            var stage = e.System<StagedMapDeletionSystem>();
            var age = e.System<AgeCleanupSystem>();
            var core = e.SpawnAttachedTo("NpcDroneAiMedusa", map.GridCoords);
            var engine = e.SpawnAttachedTo("DebugThruster", map.GridCoords);
            var drone = e.EnsureComponent<NpcDroneCleanupComponent>(grid);
            age.RegisterDroneStock(grid, drone);
            e.DeleteEntity(engine);
            Assert.That(age.IsDue(grid), Is.False);
            var stranded = Ready(admin, Mode.StrandedDrone);
            Assert.That(stranded.Targets.Single(t => t.Uid == grid).Early, Is.True);
            e.DeleteEntity(core);
            admin.Apply(stranded);
            Drive(admin, stranded);
            Assert.That(stage.IsPending(grid), Is.False);
            var timer = e.GetComponent<AgeCleanupComponent>(grid);
            var deadline = timer.Due;
            var cargo = e.SpawnAttachedTo("Crowbar", map.GridCoords);
            var wreck = Ready(admin, Mode.CoreDrone);
            Assert.That(wreck.Targets.Single(t => t.Uid == grid).Early, Is.True);
            admin.Apply(wreck);
            Drive(admin, wreck);
            Assert.That(stage.IsPending(grid), Is.True);
            age.SalvageActivity(cargo);
            Assert.That(timer.Due, Is.EqualTo(deadline));
            Assert.That(timer.ActivityUntil, Is.GreaterThan(pair.Server.ResolveDependency<IGameTiming>().CurTime));
            Drain(stage, grid);
            Assert.That(e.EntityExists(grid) && e.EntityExists(cargo), Is.True);
            Assert.That(e.GetComponent<TransformComponent>(cargo).GridUid, Is.EqualTo(grid));
        });
        await pair.CleanReturnAsync();
    }
}
