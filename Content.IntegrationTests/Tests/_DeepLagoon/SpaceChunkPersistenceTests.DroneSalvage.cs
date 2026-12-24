using System;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Performance;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Storage;
using Robust.Server.Physics;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class SpaceChunkPersistenceTests
{
    private static AgeCleanupComponent DefeatDrone(IEntityManager em, SpaceMap map)
    {
        var core = em.SpawnAttachedTo("NpcDroneAiMedusa", map.GridCoords);
        var drone = em.EnsureComponent<NpcDroneCleanupComponent>(map.Grid);
        em.System<AgeCleanupSystem>().RegisterDroneStock(map.Grid.Owner, drone);
        em.DeleteEntity(core);
        return em.GetComponent<AgeCleanupComponent>(map.Grid);
    }

    [Test]
    public async Task DroneSalvageCableDropsInheritOnlyFromTheOriginalWiring()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var tf = em.System<SharedTransformSystem>();
            var cable = em.SpawnAttachedTo("CableApcExtension", map.GridCoords);
            var timer = DefeatDrone(em, map);
            Assert.That(em.GetComponent<TransformComponent>(cable).Anchored, Is.True);
            tf.Unanchor(cable);
            var original = DroneGraph(em, map.Grid.Owner).Single(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "CableApcStack1");
            var identity = em.GetComponent<NpcDroneCleanupComponent>(map.Grid).StockIdentity;
            Assert.That(em.GetComponent<NpcDroneStockComponent>(original).Identity, Is.EqualTo(identity));
            em.DeleteEntity(cable);
            timer.Due = TimeSpan.Zero;
            Assert.That(em.System<AgeCleanupSystem>().IsDue(map.Grid), Is.True);
            var addition = em.SpawnAttachedTo("CableApcExtension", map.GridCoords);
            tf.Unanchor(addition);
            em.DeleteEntity(addition);
            Assert.That(em.System<AgeCleanupSystem>().IsDue(map.Grid), Is.False);
        });
    }

    [Test]
    public async Task DroneSalvageLargeDepositYieldsBeforeHullRemovalAndRechecksClaim()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var timer = DefeatDrone(em, map);
            var cargo = Enumerable.Range(0, 20).Select(_ => em.SpawnAttachedTo("Crowbar", map.GridCoords)).ToList();
            cargo.Add(em.SpawnAttachedTo("AirCanister", map.GridCoords));
            timer.Due = TimeSpan.Zero;
            var age = em.System<AgeCleanupSystem>();
            Assert.That(age.IsDue(map.Grid), Is.False);
            var queue = em.System<StagedMapDeletionSystem>();
            DrainPriorityTestQueue(queue);
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            var tracked = em.System<DroneEjectedCargoSystem>();
            for (var i = 0; i < 128 && queue.CargoInTransit == 0; i++) queue.Update(0);
            var separated = queue.CargoInTransit;
            var returns = queue.CargoReturned;
            Assert.That(separated, Is.InRange(1, AgeCleanupSystem.MaxEjectionsPerStep));
            Assert.That(cargo.Any(tracked.IsTracked), Is.False);
            em.EnsureComponent<ShipOwnershipComponent>(map.Grid);
            DrainPriorityTestQueue(queue);
            Assert.That(em.EntityExists(map.Grid), Is.True);
            Assert.That(cargo.All(uid => em.EntityExists(uid)), Is.True);
            Assert.That(queue.CargoReturned - returns, Is.EqualTo(separated));
            Assert.That(queue.CargoInTransit, Is.Zero);
            Assert.That(cargo.All(uid => em.GetComponent<TransformComponent>(uid).ParentUid == map.Grid.Owner), Is.True);
            em.RemoveComponent<ShipOwnershipComponent>(map.Grid);
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            DrainPriorityTestQueue(queue);
            Assert.That(em.EntityExists(map.Grid), Is.False);
            Assert.That(cargo.All(tracked.IsTracked), Is.True);
        });
    }

    [Test]
    public async Task DroneSalvageActivitySetsAFloorAndSplitInheritsTheClock()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var timer = DefeatDrone(em, map);
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            var age = em.System<AgeCleanupSystem>();
            age.SalvageActivity(bag);
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(15)));
            timer.Due = now + TimeSpan.FromMinutes(1);
            var nearby = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            em.System<SharedTransformSystem>().SetCoordinates(nearby, new EntityCoordinates(map.MapUid, new Vector2(100)));
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(1)));
            var click = new StorageItemClickedEvent(nearby, bag);
            em.EventBus.RaiseLocalEvent(bag, ref click);
            age.SalvageActivity(bag);
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(5)));
            var maps = em.System<SharedMapSystem>();
            var part = maps.CreateGridEntity(map.MapId);
            maps.SetTile(part, Vector2i.Zero, map.Tile.Tile);
            var split = new PostGridSplitEvent(map.Grid.Owner, part.Owner);
            em.EventBus.RaiseLocalEvent(map.Grid.Owner, ref split);
            var inherited = em.GetComponent<AgeCleanupComponent>(part);
            Assert.That(inherited.Since, Is.EqualTo(timer.Since));
            Assert.That(inherited.Due, Is.EqualTo(timer.Due));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DroneSalvageReturnedTrophyIsReleasedButMovedNpcDebrisIsNot(bool hand)
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var age = em.System<AgeCleanupSystem>();
            var original = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            var timer = DefeatDrone(em, map);
            var debris = em.SpawnAttachedTo("CableApcStack1", map.GridCoords);
            age.InheritDroneStock(original, debris);
            em.System<SharedTransformSystem>().SetCoordinates(debris, new EntityCoordinates(map.Grid.Owner, .65f, .65f));
            Assert.That(em.HasComponent<LooseItemCleanupComponent>(debris), Is.True);
            timer.Due = TimeSpan.Zero;
            Assert.That(age.IsDue(map.Grid), Is.True);
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            if (hand)
            {
                var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var hands = em.System<SharedHandsSystem>();
                Assert.That(hands.TryPickup(user, original), Is.True);
                Assert.That(hands.TryDrop(user, original, map.GridCoords), Is.True);
                em.DeleteEntity(user);
            }
            else
            {
                var storage = em.GetComponent<StorageComponent>(bag).Container;
                Assert.That(em.System<SharedContainerSystem>().Insert(original, storage), Is.True);
                Assert.That(em.System<SharedContainerSystem>().Remove(original, storage, destination: map.GridCoords), Is.True);
            }
            Assert.That(em.GetComponent<NpcDroneStockComponent>(original).Identity, Is.EqualTo(Guid.Empty));
            Assert.That(timer.Due, Is.GreaterThan(TimeSpan.Zero));
            em.DeleteEntity(bag);
            timer.Due = TimeSpan.Zero;
            Assert.That(age.IsDue(map.Grid), Is.False);
            Assert.That(age.CanScheduleDroneCleanup(map.Grid), Is.True);
            Assert.That(em.GetComponent<TransformComponent>(original).ParentUid, Is.EqualTo(map.Grid.Owner));
            var deletion = em.System<StagedMapDeletionSystem>();
            Assert.That(deletion.QueueGridCleanup(map.Grid), Is.True);
            DrainPriorityTestQueue(deletion);
            Assert.That(em.EntityExists(map.Grid), Is.False);
            Assert.That(em.EntityExists(debris), Is.False);
            Assert.That(em.GetComponent<TransformComponent>(original).ParentUid, Is.EqualTo(map.MapUid));
            Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(original), Is.True);
        });
    }

    [Test]
    public async Task DroneSalvageValidatesWholePlanAndEjectsForeignBagIntact()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var age = em.System<AgeCleanupSystem>();
            var timer = DefeatDrone(em, map);
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var tool = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            var storage = em.GetComponent<StorageComponent>(bag).Container;
            Assert.That(em.System<SharedContainerSystem>().Insert(tool, storage), Is.True);
            var flag = em.SpawnAttachedTo("BannerNanotrasen", map.GridCoords);
            var tf = em.System<SharedTransformSystem>();
            if (!em.GetComponent<TransformComponent>(flag).Anchored) tf.AnchorEntity(flag);
            Assert.That(em.GetComponent<TransformComponent>(flag).Anchored, Is.True);
            timer.Due = TimeSpan.Zero;
            var queue = em.System<StagedMapDeletionSystem>();
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            DrainPriorityTestQueue(queue);
            Assert.That(queue.CargoInTransit, Is.Zero);
            Assert.That(em.GetComponent<TransformComponent>(bag).GridUid, Is.EqualTo(map.Grid.Owner));
            em.DeleteEntity(flag);
            var cfg = pair.Server.ResolveDependency<IConfigurationManager>();
            var enabled = cfg.GetCVar(AgeCleanupCVars.DroneSalvageEnabled);
            try
            {
                cfg.SetCVar(AgeCleanupCVars.DroneSalvageEnabled, false);
                Assert.That(age.CanScheduleDroneCleanup(map.Grid), Is.False);
                cfg.SetCVar(AgeCleanupCVars.DroneSalvageEnabled, true);
                Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
                DrainPriorityTestQueue(queue);
                Assert.That(em.GetComponent<TransformComponent>(bag).ParentUid, Is.EqualTo(map.MapUid));
                Assert.That(em.GetComponent<TransformComponent>(tool).ParentUid, Is.EqualTo(bag));
                Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(bag), Is.True);
                Assert.That(em.EntityExists(map.Grid), Is.False);
            }
            finally
            {
                cfg.SetCVar(AgeCleanupCVars.DroneSalvageEnabled, enabled);
            }
        });
    }
}
