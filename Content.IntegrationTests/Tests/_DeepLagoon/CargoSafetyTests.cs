#nullable enable
using System;
using System.Numerics;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Performance;
using Content.Server._NF.Bank;
using Content.Server.Mind;
using Content.Server.Stack;
using Content.Server.StationEvents.Components;
using Content.Server.Storage.EntitySystems;
using Content.Shared.Mind.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Stacks;
using Content.Shared.Throwing;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class CargoSafetyTests
{
    [Test]
    public async Task TopLevelStackKeepsItsOwnLifetimeAndUnclaimedLootHasNoTimer()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var clock = pair.Server.ResolveDependency<IGameTiming>();
            var stacks = e.System<StackSystem>();
            var loose = e.System<LooseItemCleanupSystem>();
            var cargo = e.System<DroneEjectedCargoSystem>();
            var at = new EntityCoordinates(map.MapUid, new Vector2(500));
            var ordinary = e.SpawnAttachedTo("SheetSteel1", at);
            var salvaged = e.SpawnAttachedTo("SheetSteel1", at);
            var generated = e.SpawnAttachedTo("ClothingBackpack", at);
            var untouched = e.SpawnAttachedTo("SheetSteel1", at);
            Assert.That(loose.TrackEjected(ordinary), Is.True);
            cargo.Track(salvaged);
            Assert.That(e.System<StorageSystem>().Insert(generated, untouched, out _, playSound: false), Is.True);
            var start = clock.RealTime.Ticks;
            stacks.SetCount(ordinary, 2);
            stacks.SetCount(salvaged, 2);
            stacks.SetCount(untouched, 2);
            var end = clock.RealTime.Ticks;
            var five = TimeSpan.FromMinutes(5).Ticks;
            var ten = TimeSpan.FromMinutes(10).Ticks;
            Assert.That(e.GetComponent<LooseItemCleanupComponent>(ordinary).Due, Is.InRange(start + five, end + five));
            Assert.That(e.GetComponent<DroneEjectedCargoComponent>(salvaged).Due, Is.InRange(start + ten, end + ten));
            Assert.That(e.HasComponent<LooseItemCleanupComponent>(generated), Is.False);
            Assert.That(loose.LoadedScheduled, Is.Zero);
            Assert.That(cargo.ScheduledRoots, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FullMergeRenewsOnlyOutermostEjectedContainer(bool drone)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var clock = pair.Server.ResolveDependency<IGameTiming>();
            var loose = e.System<LooseItemCleanupSystem>();
            var cargo = e.System<DroneEjectedCargoSystem>();
            var storage = e.System<StorageSystem>();
            var containers = e.System<SharedContainerSystem>();
            var at = new EntityCoordinates(map.MapUid, new Vector2(500));
            var root = e.SpawnAttachedTo("CrateGenericSteel", at);
            var inner = e.SpawnAttachedTo("ClothingBackpack", at);
            var stack = e.SpawnAttachedTo("SheetSteel1", at);
            Assert.That(storage.Insert(inner, stack, out _, playSound: false), Is.True);
            Assert.That(containers.Insert(inner, containers.EnsureContainer<Container>(root, "outer")), Is.True);
            if (drone) cargo.Track(root);
            else Assert.That(loose.TrackEjected(root), Is.True);
            var old = drone ? e.GetComponent<DroneEjectedCargoComponent>(root).Due :
                e.GetComponent<LooseItemCleanupComponent>(root).Due;
            var donor = e.SpawnAttachedTo("SheetSteel1", at);
            var start = clock.RealTime.Ticks;
            Assert.That(storage.Insert(inner, donor, out var merged, playSound: false), Is.True);
            Assert.That(merged, Is.EqualTo(stack));
            Assert.That(e.GetComponent<StackComponent>(stack).Count, Is.EqualTo(2));
            Assert.That(cargo.IsTracked(root), Is.False);
            var age = e.GetComponent<LooseItemCleanupComponent>(root);
            var delay = TimeSpan.FromMinutes(30).Ticks;
            Assert.That(age.Loaded, Is.True);
            Assert.That(age.Due, Is.InRange(start + delay, clock.RealTime.Ticks + delay));
            Assert.That(age.Due, Is.GreaterThan(old));
            var renewed = age.Due;
            e.System<StackSystem>().SetCount(stack, 1);
            e.System<SharedTransformSystem>().SetCoordinates(root, at.Offset(Vector2.UnitX));
            Assert.That(age.Due, Is.EqualTo(renewed), "Neither a withdrawal nor drift is a replenishment.");
            cargo.ProcessDue(old);
            loose.ProcessDue(old);
            Assert.That(e.EntityExists(root) && e.EntityExists(stack), Is.True);
            loose.ProcessDue(renewed);
            Assert.That(e.EntityExists(root) || e.EntityExists(inner) || e.EntityExists(stack), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TransfersSuspendTimersAndProtectFailedReturnsUntilARealChange()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var clock = pair.Server.ResolveDependency<IGameTiming>();
            var guards = e.System<CargoProtectionSystem>();
            var loose = e.System<LooseItemCleanupSystem>();
            var cargo = e.System<DroneEjectedCargoSystem>();
            var tf = e.System<SharedTransformSystem>();
            var containers = e.System<SharedContainerSystem>();
            var at = new EntityCoordinates(map.MapUid, new Vector2(500));
            var root = e.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var inner = e.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            Assert.That(containers.Insert(inner, containers.EnsureContainer<Container>(root, "outer")), Is.True);
            var storage = containers.EnsureContainer<Container>(inner, "nested");
            guards.Begin(root);
            tf.SetCoordinates(root, at);
            Assert.That(guards.IsUntouched(root) && guards.IsBranchProtected(inner), Is.True);
            Assert.That(loose.TrackEjected(root), Is.False);
            Assert.That(e.System<StagedMapDeletionSystem>().IsItemRetirementProtected(root), Is.True);
            tf.SetCoordinates(root, at.Offset(Vector2.UnitY));
            Assert.That(guards.IsUntouched(root), Is.True);
            guards.Keep(root);
            Assert.That(guards.FailedReturnCount, Is.EqualTo(1));
            Assert.That(loose.CanEject(root), Is.False);
            var stack = e.SpawnAttachedTo("SheetSteel1", at);
            Assert.That(containers.Insert(stack, storage), Is.True);
            var blast = new ThrownEvent(null, root);
            e.EventBus.RaiseLocalEvent(root, ref blast, broadcast: true);
            Assert.That(guards.FailedReturnCount, Is.EqualTo(1), "Automation and explosions cannot claim lost property.");
            var user = e.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = e.System<MindSystem>();
            minds.TransferTo(minds.CreateMind(null), user);
            var before = clock.RealTime.Ticks;
            var claimed = new ThrownEvent(user, root);
            e.EventBus.RaiseLocalEvent(root, ref claimed, broadcast: true);
            Assert.That(guards.FailedReturnCount, Is.Zero);
            Assert.That(guards.IsProtected(root), Is.False);
            var age = e.GetComponent<LooseItemCleanupComponent>(root);
            Assert.That(age.Due, Is.GreaterThanOrEqualTo(before + TimeSpan.FromMinutes(30).Ticks));

            tf.SetCoordinates(root, map.GridCoords);
            var floor = age.Due;
            guards.Begin(root);
            tf.SetCoordinates(root, at);
            tf.SetCoordinates(root, map.GridCoords);
            guards.Release(root);
            Assert.That(age.Due, Is.EqualTo(floor));
            guards.Begin(root);
            tf.SetCoordinates(root, at);
            e.System<StackSystem>().SetCount(stack, 2);
            Assert.That(guards.IsUntouched(root), Is.False);
            Assert.That(age.InSpace || cargo.IsTracked(root), Is.False, "No short timer during a transfer.");
            before = clock.RealTime.Ticks;
            guards.Finish(root, drone: true);
            Assert.That(cargo.IsTracked(root), Is.False);
            Assert.That(age.Loaded && age.InSpace, Is.True);
            Assert.That(age.Due, Is.GreaterThanOrEqualTo(before + TimeSpan.FromMinutes(30).Ticks));
            tf.SetCoordinates(root, map.GridCoords);
            guards.Begin(root);
            tf.SetCoordinates(root, at);
            e.System<StackSystem>().SetCount(stack, 1);
            Assert.That(guards.IsUntouched(root), Is.False, "Taking units must also veto automatic return.");
            guards.Finish(root, drone: true);
            Assert.That(cargo.IsTracked(root), Is.True, "A withdrawal is not a replenishment.");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ItemProtectionReadsRemoteReferencesAndLinkedChangesWithinTheSameTick()
    {
        double fullMs = 0, localMs = 0;
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var deletion = e.System<StagedMapDeletionSystem>();
            var root = e.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var inner = e.SpawnAttachedTo("Crowbar", map.GridCoords);
            var containers = e.System<SharedContainerSystem>();
            Assert.That(containers.Insert(inner, containers.EnsureContainer<Container>(root, "nested")), Is.True);
            var external = e.SpawnAttachedTo(null, map.GridCoords);
            var mind = e.System<MindSystem>().CreateMind(null).Comp;
            var flight = e.AddComponent<FTLComponent>(external);
            for (var i = 0; i < 1024; i++)
                e.AddComponent<MindContainerComponent>(e.SpawnAttachedTo(null, map.GridCoords));
            Assert.That(deletion.IsRetirementProtected(root) || deletion.IsItemRetirementProtected(root), Is.False);
            var timer = Stopwatch.StartNew();
            for (var i = 0; i < 128; i++)
                if (deletion.IsRetirementProtected(root)) Assert.Fail("Unrelated empty slots are not a guard.");
            fullMs = timer.Elapsed.TotalMilliseconds;
            var scans = deletion.ProtectionScans;
            var itemChecks = deletion.ItemProtectionChecks;
            timer.Restart();
            for (var i = 0; i < 128; i++)
                if (deletion.IsItemRetirementProtected(root)) Assert.Fail("Unrelated empty slots are not a guard.");
            localMs = timer.Elapsed.TotalMilliseconds;
            Assert.That(deletion.ItemProtectionChecks, Is.EqualTo(itemChecks + 128));
            Assert.That(deletion.ProtectionScans, Is.EqualTo(scans));
            mind.LastMob = inner;
            Assert.That(deletion.IsItemRetirementProtected(root), Is.True);
            mind.LastMob = null;
            Assert.That(deletion.IsItemRetirementProtected(root), Is.False);
#pragma warning disable RA0002 // Deliberately change a live target without moving an entity or advancing the tick.
            flight.State = FTLState.Travelling;
            flight.TargetCoordinates = new EntityCoordinates(inner, Vector2.Zero);
            Assert.That(deletion.IsItemRetirementProtected(root), Is.True);
            flight.TargetCoordinates = map.GridCoords;
            Assert.That(deletion.IsItemRetirementProtected(root), Is.False);
            var slot = e.AddComponent<MindContainerComponent>(inner);
            slot.Mind = external;
            Assert.That(deletion.IsItemRetirementProtected(root), Is.True);
            slot.Mind = null;
#pragma warning restore RA0002
            Assert.That(deletion.IsItemRetirementProtected(root), Is.False);
            Assert.That(deletion.ProtectionScans, Is.EqualTo(scans));
            e.AddComponent<BankCharacterComponent>(external).User = Guid.NewGuid();
            var links = e.AddComponent<LinkedLifecycleGridParentComponent>(inner);
            Assert.That(deletion.IsItemRetirementProtected(root), Is.False);
            links.LinkedEntities.Add(external);
            Assert.That(deletion.IsItemRetirementProtected(root), Is.True);
            links.LinkedEntities.Clear();
            Assert.That(deletion.IsItemRetirementProtected(root), Is.False);
            Assert.That(deletion.ProtectionScans, Is.GreaterThan(scans));
            e.RemoveComponent<FTLComponent>(external);
        });
        TestContext.Out.WriteLine($"Item protection, 128 checks, 1024 remote slots: full={fullMs:F3} ms, local={localMs:F3} ms");
        await pair.CleanReturnAsync();
    }
}
