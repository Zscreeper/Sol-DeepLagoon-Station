#nullable enable
using System;
using System.Numerics;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Shared.Mind.Components;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Misc;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class SpaceItemCleanupTests
{
    private static void Drain(LooseItemCleanupSystem cleanup, long now)
    {
        // A live-reference protection scan may spend an entire update's time budget.
        for (var i = 0; i < 32; i++) cleanup.ProcessDue(now);
    }

    [Test]
    public async Task DriftDoesNotClaimLootOrRenewThrownItemsAndLandingRestoresFloorTimer()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var clock = pair.Server.ResolveDependency<IGameTiming>();
            var cleanup = e.System<LooseItemCleanupSystem>();
            var tf = e.System<SharedTransformSystem>();
            var space = new EntityCoordinates(map.MapUid, new Vector2(500));
            var loot = e.SpawnAttachedTo("Crowbar", space);
            var expiredBefore = cleanup.SpaceExpired;
            var blast = e.SpawnAttachedTo("Screwdriver", space);
            var recovered = e.SpawnAttachedTo("SheetSteel1", map.GridCoords);
            var start = clock.RealTime.Ticks;
            e.System<ThrowingSystem>().TryThrow(blast, Vector2.UnitX, 8, playSound: false);
            tf.SetCoordinates(recovered, space);
            var deadline = e.GetComponent<LooseItemCleanupComponent>(blast).Due;
            var delay = TimeSpan.FromMinutes(5).Ticks;
            Assert.That(deadline, Is.InRange(start + delay, clock.RealTime.Ticks + delay));
            Assert.That(cleanup.SpaceScheduled, Is.EqualTo(2));
            for (var i = 1; i < 50; i++)
            {
                var at = new EntityCoordinates(map.MapUid, new Vector2(500 + i));
                tf.SetCoordinates(loot, at);
                tf.SetCoordinates(blast, at);
            }
            Assert.That(e.HasComponent<LooseItemCleanupComponent>(loot), Is.False);
            Assert.That(cleanup.TrackEjected(blast), Is.True);
            Assert.That(e.GetComponent<LooseItemCleanupComponent>(blast).Due, Is.EqualTo(deadline));
            var landing = clock.RealTime.Ticks;
            tf.SetCoordinates(recovered, map.GridCoords);
            var floor = e.GetComponent<LooseItemCleanupComponent>(recovered);
            Assert.That(floor.InSpace, Is.False);
            Assert.That(floor.Due, Is.GreaterThanOrEqualTo(landing + TimeSpan.FromHours(6).Ticks));
            Assert.That(cleanup.SpaceScheduled, Is.EqualTo(1));
            Drain(cleanup, deadline - 1);
            Assert.That(e.EntityExists(blast), Is.True);
            Drain(cleanup, deadline);
            Assert.That(e.EntityExists(blast), Is.False);
            Assert.That(e.EntityExists(loot) && e.EntityExists(recovered), Is.True);
            Assert.That(cleanup.SpaceScheduled, Is.Zero);
            Assert.That(cleanup.SpaceExpired, Is.EqualTo(expiredBefore + 1));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("ClothingBackpack")]
    [TestCase("CrateGenericSteel")]
    public async Task LoadedCargoExpiresRecursivelyOnlyAfterThirtyMinutes(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var cleanup = e.System<LooseItemCleanupSystem>();
            var clock = pair.Server.ResolveDependency<IGameTiming>();
            var tf = e.System<SharedTransformSystem>();
            var containers = e.System<SharedContainerSystem>();
            var root = e.SpawnAttachedTo(prototype, map.GridCoords);
            var loadedBefore = cleanup.LoadedExpired;
            var inner = e.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var item = e.SpawnAttachedTo("CableApcStack1", map.GridCoords);
            Assert.That(containers.Insert(item, containers.EnsureContainer<Container>(inner, "p1-inner")), Is.True);
            Assert.That(containers.Insert(inner, containers.EnsureContainer<Container>(root, "p1-outer")), Is.True);
            Assert.That(cleanup.CanEject(root), Is.True);
            Assert.That(cleanup.TrackEjected(root), Is.False);
            var start = clock.RealTime.Ticks;
            tf.SetCoordinates(root, new EntityCoordinates(map.MapUid, new Vector2(500)));
            var age = e.GetComponent<LooseItemCleanupComponent>(root);
            var delay = TimeSpan.FromMinutes(30).Ticks;
            Assert.That(age.Due, Is.InRange(start + delay, clock.RealTime.Ticks + delay));
            Assert.That(age.Loaded, Is.True);
            Assert.That(cleanup.LoadedScheduled, Is.EqualTo(1));
            var legacy = e.EnsureComponent<AgeCleanupComponent>(root);
            legacy.Kind = AgeCleanupKind.SpaceDebris;
            legacy.Due = TimeSpan.Zero;
            Assert.That(e.System<AgeCleanupSystem>().IsDue(root), Is.False);
            Drain(cleanup, age.Due - 1);
            Assert.That(e.EntityExists(root) && e.EntityExists(inner) && e.EntityExists(item), Is.True);
            Drain(cleanup, age.Due);
            Assert.That(e.EntityExists(root) || e.EntityExists(inner) || e.EntityExists(item), Is.False);
            Assert.That(cleanup.LoadedScheduled, Is.Zero);
            Assert.That(cleanup.LoadedExpired, Is.EqualTo(loadedBefore + 1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NewDepositsExtendTheDeadlineAndProtectedDescendantsVetoDeletion()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var cleanup = e.System<LooseItemCleanupSystem>();
            var space = new EntityCoordinates(map.MapUid, new Vector2(500));
            var containers = e.System<SharedContainerSystem>();
            var bag = e.SpawnAttachedTo("ClothingBackpack", space);
            var item = e.SpawnAttachedTo("Crowbar", space);
            var storage = containers.EnsureContainer<Container>(bag, "p1-test");
            Assert.That(cleanup.TrackEjected(bag) && cleanup.TrackEjected(item), Is.True);
            var age = e.GetComponent<LooseItemCleanupComponent>(bag);
            var first = age.Due;
            Assert.That(age.Loaded, Is.False);
            Assert.That(containers.Insert(item, storage), Is.True);
            Assert.That(e.GetComponent<LooseItemCleanupComponent>(item).Due, Is.Zero);
            Assert.That(age.Loaded, Is.True);
            Assert.That(age.Due, Is.GreaterThanOrEqualTo(first + TimeSpan.FromMinutes(25).Ticks));
            Drain(cleanup, first);
            Assert.That(e.EntityExists(bag) && e.EntityExists(item), Is.True);
            e.EnsureComponent<PersonalStorageReservedComponent>(item);
            Assert.That(cleanup.CanEject(bag), Is.False);
            Drain(cleanup, age.Due);
            Assert.That(e.EntityExists(bag) && e.EntityExists(item), Is.True);
            e.RemoveComponent<PersonalStorageReservedComponent>(item);
            e.EnsureComponent<AdminCleanupProtectedComponent>(item);
            Drain(cleanup, age.Due + TimeSpan.FromMinutes(1).Ticks);
            Assert.That(e.EntityExists(bag) && e.EntityExists(item), Is.True);
            e.RemoveComponent<AdminCleanupProtectedComponent>(item);
            e.EnsureComponent<MindContainerComponent>(item);
            Drain(cleanup, age.Due + TimeSpan.FromMinutes(2).Ticks);
            Assert.That(e.EntityExists(bag) && e.EntityExists(item), Is.True);
            Assert.That(cleanup.SpaceProtected, Is.GreaterThanOrEqualTo(3));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PreflightAllowsFreeEquipmentButProtectsUnknownBodiesPlayersAndTethers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var cleanup = e.System<LooseItemCleanupSystem>();
            var tf = e.System<SharedTransformSystem>();
            var space = new EntityCoordinates(map.MapUid, new Vector2(500));
            Assert.That(cleanup.CanEject(e.SpawnAttachedTo(null, map.GridCoords)), Is.False);
            Assert.That(cleanup.CanEject(e.SpawnAttachedTo("MobHuman", map.GridCoords)), Is.False);
            var now = pair.Server.ResolveDependency<IGameTiming>().RealTime.Ticks;
            foreach (var id in new[] { "AirCanister", "CableApcStack1", "Thruster", "MachineOreMagnet" })
            {
                var uid = e.SpawnAttachedTo(id, map.GridCoords);
                tf.Unanchor(uid);
                Assert.That(cleanup.CanEject(uid), Is.True, id);
                tf.SetCoordinates(uid, space);
                Assert.That(cleanup.TrackEjected(uid), Is.True, id);
                var age = e.GetComponent<LooseItemCleanupComponent>(uid);
                Assert.That(age.InSpace, Is.True);
                Assert.That(age.Due, Is.GreaterThanOrEqualTo(now + TimeSpan.FromMinutes(5).Ticks));
            }
            var tethered = e.SpawnAttachedTo("Crowbar", space);
            Assert.That(cleanup.TrackEjected(tethered), Is.True);
            e.EnsureComponent<TetheredComponent>(tethered).Tetherer = map.Grid.Owner;
            Assert.That(cleanup.CanEject(tethered), Is.False);
            Drain(cleanup, e.GetComponent<LooseItemCleanupComponent>(tethered).Due);
            Assert.That(e.EntityExists(tethered), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
