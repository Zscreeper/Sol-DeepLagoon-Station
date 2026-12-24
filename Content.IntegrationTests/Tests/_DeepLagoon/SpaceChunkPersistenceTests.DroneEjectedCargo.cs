using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server.Stack;
using Content.Shared._DeepLagoon.SpaceEnvironment;
using Content.Shared.Mind.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class SpaceChunkPersistenceTests
{
    [Test]
    public async Task DroneEjectedCargoDriftDoesNotExtendDeadlineAndNormalItemsKeepFiveMinutes()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var clock = pair.Server.ResolveDependency<IGameTiming>();
            var cargo = em.System<DroneEjectedCargoSystem>();
            var tf = em.System<SharedTransformSystem>();
            var space = new EntityCoordinates(map.MapUid, new Vector2(500));
            var item = em.SpawnEntity("Screwdriver", map.GridCoords);
            var ordinary = em.SpawnEntity("Crowbar", map.GridCoords);
            cargo.Track(item);
            Assert.That(cargo.IsTracked(item), Is.False);
            var start = clock.RealTime.Ticks;
            tf.SetCoordinates(item, space);
            tf.SetCoordinates(ordinary, space);
            cargo.Track(item);
            var due = em.GetComponent<DroneEjectedCargoComponent>(item).Due;
            Assert.That(due, Is.InRange(start + TimeSpan.FromMinutes(10).Ticks,
                clock.RealTime.Ticks + TimeSpan.FromMinutes(10).Ticks));
            for (var i = 1; i < 50; i++)
                tf.SetCoordinates(item, new EntityCoordinates(map.MapUid, new Vector2(500 + i)));
            Assert.That(em.GetComponent<DroneEjectedCargoComponent>(item).Due, Is.EqualTo(due));
            Assert.That(cargo.IsTracked(ordinary), Is.False);
            var ordinaryDue = em.GetComponent<LooseItemCleanupComponent>(ordinary).Due;
            Assert.That(ordinaryDue, Is.InRange(start + TimeSpan.FromMinutes(5).Ticks,
                clock.RealTime.Ticks + TimeSpan.FromMinutes(5).Ticks));
            Assert.That(em.GetComponent<LooseItemCleanupComponent>(item).InSpace, Is.False);
            cargo.ProcessDue(due - 1);
            Assert.That(em.EntityExists(item), Is.True);
            cargo.ProcessDue(due);
            Assert.That(em.EntityExists(item), Is.False);
            Assert.That(em.EntityExists(ordinary), Is.True);
            em.System<LooseItemCleanupSystem>().ProcessDue(ordinaryDue);
            Assert.That(em.EntityExists(ordinary), Is.False);
        });
    }

    [Test]
    public async Task DroneEjectedCargoRecoveryAndNewContentsCancelExpiry()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var cargo = em.System<DroneEjectedCargoSystem>();
            var tf = em.System<SharedTransformSystem>();
            var containers = em.System<SharedContainerSystem>();
            var space = new EntityCoordinates(map.MapUid, new Vector2(500));
            var bag = em.SpawnEntity("ClothingBackpack", space);
            var storage = containers.EnsureContainer<Container>(bag, "drone-test");
            var item = em.SpawnEntity("Crowbar", space);
            cargo.Track(item);
            Assert.That(containers.Insert(item, storage), Is.True);
            Assert.That(cargo.IsTracked(item), Is.False);
            Assert.That(containers.Remove(item, storage, destination: space), Is.True);
            Assert.That(cargo.IsTracked(item), Is.False);
            cargo.Track(item);
            tf.SetCoordinates(item, map.GridCoords);
            tf.SetCoordinates(item, space);
            Assert.That(cargo.IsTracked(item), Is.False);

            var inner = em.SpawnEntity("ClothingBackpack", space);
            var nested = containers.EnsureContainer<Container>(inner, "drone-test");
            Assert.That(containers.Insert(inner, storage), Is.True);
            cargo.Track(bag);
            Assert.That(cargo.IsTracked(bag), Is.True);
            var beforeDeposit = em.GetComponent<DroneEjectedCargoComponent>(bag).Due;
            Assert.That(containers.Insert(item, nested), Is.True);
            cargo.ProcessDue(beforeDeposit);
            Assert.That(cargo.IsTracked(bag), Is.False);
            Assert.That(em.GetComponent<LooseItemCleanupComponent>(bag).Due, Is.GreaterThan(beforeDeposit));
            Assert.That(em.EntityExists(item), Is.True);
            Assert.That(em.EntityExists(bag), Is.True);

            var stack = em.SpawnEntity("SheetSteel1", space);
            Assert.That(containers.Insert(stack, nested), Is.True);
            cargo.Track(bag);
            var beforeMerge = em.GetComponent<DroneEjectedCargoComponent>(bag).Due;
            em.System<StackSystem>().SetCount(stack, 3);
            cargo.ProcessDue(beforeMerge);
            Assert.That(cargo.IsTracked(bag), Is.False);
            Assert.That(em.GetComponent<LooseItemCleanupComponent>(bag).Due, Is.GreaterThan(beforeMerge));
            Assert.That(em.EntityExists(stack), Is.True);

            cargo.Track(bag);
            em.EnsureComponent<MindContainerComponent>(item);
            Assert.That(cargo.CanEject(bag), Is.False);
            cargo.ProcessDue(em.GetComponent<DroneEjectedCargoComponent>(bag).Due);
            Assert.That(em.EntityExists(item), Is.True);
            Assert.That(cargo.IsTracked(bag), Is.False);
        });
    }

    [Test]
    public async Task DroneEjectedCargoRechecksPauseReservationsAndFeatureSwitch()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var cfg = pair.Server.ResolveDependency<IConfigurationManager>();
            var cargo = em.System<DroneEjectedCargoSystem>();
            var meta = em.System<MetaDataSystem>();
            var item = em.SpawnEntity("Screwdriver", new EntityCoordinates(map.MapUid, new Vector2(500)));
            cargo.Track(item);
            var due = em.GetComponent<DroneEjectedCargoComponent>(item).Due;
            meta.SetEntityPaused(item, true);
            cargo.ProcessDue(due);
            Assert.That(em.EntityExists(item), Is.True);
            Assert.That(cargo.IsTracked(item), Is.True);
            meta.SetEntityPaused(item, false);
            em.EnsureComponent<PersonalStorageReservedComponent>(item);
            cargo.ProcessDue(due);
            Assert.That(em.EntityExists(item), Is.True);
            Assert.That(cargo.IsTracked(item), Is.False);
            em.RemoveComponent<PersonalStorageReservedComponent>(item);
            cargo.Track(item);
            var enabled = cfg.GetCVar(AgeCleanupCVars.DroneSalvageEnabled);
            try
            {
                cfg.SetCVar(AgeCleanupCVars.DroneSalvageEnabled, false);
                cargo.ProcessDue(em.GetComponent<DroneEjectedCargoComponent>(item).Due);
                Assert.That(em.EntityExists(item), Is.True);
                cargo.Track(item);
                Assert.That(em.HasComponent<DroneEjectedCargoComponent>(item), Is.False);
            }
            finally
            {
                cfg.SetCVar(AgeCleanupCVars.DroneSalvageEnabled, enabled);
            }
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DroneEjectedCargoColdRestorePreservesContentsAndRealTimeDeadline(bool replenish)
    {
        await using var pair = await StartHarness();
        await using var disk = await UseDisk(pair);
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var location = new EntityCoordinates(map.MapUid, new Vector2(500));
        var chunks = em.System<SpaceChunkSystem>();
        EntityUid original = default;
        long due = 0;
        await pair.Server.WaitAssertion(() =>
        {
            em.DeleteEntity(map.Grid);
            em.EnsureComponent<SpaceEnvironmentComponent>(map.MapUid);
            original = em.SpawnEntity("ClothingBackpack", location);
            var item = em.SpawnEntity("Screwdriver", location);
            em.System<MetaDataSystem>().SetEntityName(original, "DL-cold-ejected-bag");
            em.System<MetaDataSystem>().SetEntityName(item, "DL-cold-ejected-tool");
            var containers = em.System<SharedContainerSystem>();
            var container = containers.EnsureContainer<Container>(original, "drone-test");
            Assert.That(containers.Insert(item, container), Is.True);
            em.System<DroneEjectedCargoSystem>().Track(original);
            due = em.GetComponent<DroneEjectedCargoComponent>(original).Due;
            if (replenish)
            {
                var extra = em.SpawnAttachedTo("SheetSteel1", location);
                Assert.That(containers.Insert(extra, container), Is.True);
                var extended = em.GetComponent<LooseItemCleanupComponent>(original);
                Assert.That(extended.Loaded && extended.Due > due, Is.True);
                due = extended.Due;
            }
            ExpireIdle(em);
        });
        await Pump(pair, () => !em.EntityExists(original) && chunks.SleepingRegions > 0);
        await pair.Server.WaitAssertion(() => Assert.That(chunks.PrepareArrival(location, 64), Is.False));
        await Pump(pair, () => chunks.SleepingRegions == 0 && !em.IsPaused(Named(em, "DL-cold-ejected-bag")) &&
                              !em.IsPaused(Named(em, "DL-cold-ejected-tool")));
        await pair.Server.WaitAssertion(() =>
        {
            var bag = Named(em, "DL-cold-ejected-bag");
            var item = Named(em, "DL-cold-ejected-tool");
            var cargo = em.System<DroneEjectedCargoSystem>();
            var loose = em.System<LooseItemCleanupSystem>();
            Assert.That(cargo.IsTracked(bag), Is.EqualTo(!replenish));
            Assert.That(replenish ? em.GetComponent<LooseItemCleanupComponent>(bag).Due :
                em.GetComponent<DroneEjectedCargoComponent>(bag).Due, Is.EqualTo(due));
            if (replenish) loose.ProcessDue(due - 1);
            else cargo.ProcessDue(due - 1);
            Assert.That(em.EntityExists(item), Is.True);
            if (replenish) loose.ProcessDue(due);
            else cargo.ProcessDue(due);
            Assert.That(em.EntityExists(bag), Is.False);
            Assert.That(em.EntityExists(item), Is.False);
        });
        await Finish(pair, disk);
    }
}
