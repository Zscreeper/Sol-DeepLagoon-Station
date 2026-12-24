using System;
using System.Numerics;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server._Mono.Cleanup;
using Content.Server.Power.Components;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._DeepLagoon.SpaceEnvironment;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Damage;
using Content.Shared.Projectiles;
using Robust.Server.Physics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class SpaceChunkPersistenceTests
{
    private static EntityUid PoweredDroneEngine(IEntityManager em, SpaceMap map)
    {
        var engine = em.SpawnAttachedTo("DebugThruster", map.GridCoords);
        em.GetComponent<ApcPowerReceiverComponent>(engine).Powered = true;
        var thrusters = em.System<ThrusterSystem>();
        var component = em.GetComponent<ThrusterComponent>(engine);
        Assert.That(thrusters.CanEnable(engine, component), Is.True);
        thrusters.EnableThruster(engine, component);
        return engine;
    }

    [Test]
    public async Task DronePropulsionRequiresPriorLinearEngineAndContinuousOutage()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var age = em.System<AgeCleanupSystem>();
            var core = em.SpawnAttachedTo("NpcDroneAiMedusa", map.GridCoords);
            em.SpawnAttachedTo("DebugGyroscope", map.GridCoords);
            var drone = em.EnsureComponent<NpcDroneCleanupComponent>(map.Grid);
            Assert.That(age.IsDue(map.Grid), Is.False);
            Assert.That(em.HasComponent<AgeCleanupComponent>(map.Grid), Is.False, "A static emplacement never had linear thrust.");
            var first = PoweredDroneEngine(em, map);
            var second = PoweredDroneEngine(em, map);
            var gun = em.SpawnAttachedTo("WeaponTurretShard", map.GridCoords);
            age.RegisterDroneStock(map.Grid.Owner, drone);
            em.DeleteEntity(first);
            Assert.That(age.UsesDroneCleanup(map.Grid.Owner), Is.False);
            Assert.That(age.IsDue(map.Grid), Is.False);
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            var thrusters = em.System<ThrusterSystem>();
            var engine = em.GetComponent<ThrusterComponent>(second);
            Assert.That(engine.Firing, Is.False, "An idle engine still provides a direction of thrust.");
            thrusters.DisableThruster(second, engine);
            Assert.That(thrusters.CanEnable(second, engine), Is.True);
            Assert.That(engine.IsOn, Is.False);
            var maps = em.System<SharedMapSystem>();
            maps.SetPaused(map.MapId, true);
            Assert.That(age.IsUnclaimedSalvageDrone(map.Grid.Owner), Is.False, "Power may not be initialized during staging.");
            Assert.That(age.IsDue(map.Grid), Is.False);
            Assert.That(em.HasComponent<AgeCleanupComponent>(map.Grid), Is.False);
            maps.SetPaused(map.MapId, false);
            Assert.That(age.IsDue(map.Grid), Is.False);
            Assert.That(age.StrandedDroneCount, Is.EqualTo(1), "CanEnable alone cannot provide thrust.");
            thrusters.EnableThruster(second, engine);
            age.Update(0);
            Assert.That(age.StrandedDroneCount, Is.Zero);
            var power = em.GetComponent<ApcPowerReceiverComponent>(second);
            power.Powered = false;
            Assert.That(engine.IsOn, Is.True);
            Assert.That(thrusters.CanEnable(second, engine), Is.False, "Stale IsOn cannot hide a power outage.");
            Assert.That(age.UsesDroneCleanup(map.Grid.Owner), Is.True);
            Assert.That(em.System<GridCleanupSystem>().ShouldCleanupGrid(map.Grid), Is.False);
            var timer = em.GetComponent<AgeCleanupComponent>(map.Grid);
            Assert.That(timer.Kind, Is.EqualTo(AgeCleanupKind.StrandedDrone));
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(15)));
            Assert.That(drone.Defeated, Is.False);
            Assert.That(em.EntityExists(gun), Is.True);
            Assert.That(age.StrandedDroneCount, Is.EqualTo(1));
            timer.Due = TimeSpan.Zero;
            var queue = em.System<StagedMapDeletionSystem>();
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            power.Powered = true;
            DrainPriorityTestQueue(queue);
            Assert.That(em.EntityExists(core), Is.True, "Recovery is checked before the first destructive branch.");
            age.Update(0);
            Assert.That(age.StrandedDroneCount, Is.Zero);
            Assert.That(em.HasComponent<AgeCleanupComponent>(map.Grid), Is.False);
            Assert.That(age.DroneThrustRecoveries, Is.GreaterThanOrEqualTo(1));
            em.DeleteEntity(second);
            Assert.That(age.IsDue(map.Grid), Is.False);
            var restarted = em.GetComponent<AgeCleanupComponent>(map.Grid);
            Assert.That(restarted.Due, Is.EqualTo(now + TimeSpan.FromMinutes(15)));
            restarted.Due = TimeSpan.Zero;
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            em.DeleteEntity(core);
            DrainPriorityTestQueue(queue);
            Assert.That(drone.Defeated, Is.True);
            Assert.That(age.StrandedDroneCount, Is.Zero);
            Assert.That(em.GetComponent<AgeCleanupComponent>(map.Grid).Kind, Is.EqualTo(AgeCleanupKind.DefeatedDrone));
            Assert.That(em.GetComponent<AgeCleanupComponent>(map.Grid).Due, Is.EqualTo(now + TimeSpan.FromMinutes(15)));
            Assert.That(em.EntityExists(gun), Is.True);
        });
    }

    [Test]
    public async Task DronePropulsionSalvageEjectsCargoAndDoesNotRestartOnItsOwnCoreRemoval()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var age = em.System<AgeCleanupSystem>();
            var core = em.SpawnAttachedTo("NpcStationAiRammerStraight", map.GridCoords);
            var engine = PoweredDroneEngine(em, map);
            var drone = em.EnsureComponent<NpcDroneCleanupComponent>(map.Grid);
            age.RegisterDroneStock(map.Grid.Owner, drone);
            var timer = em.EnsureComponent<GridCleanupGridComponent>(map.Grid);
            timer.IgnoreIFF = timer.IgnorePowered = timer.IgnorePrice = true;
            timer.CleanupAccumulator = TimeSpan.MaxValue;
            var queue = em.System<StagedMapDeletionSystem>();
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            em.DeleteEntity(engine);
            DrainPriorityTestQueue(queue);
            Assert.That(em.EntityExists(core), Is.True, "A previously queued generic appraisal cannot bypass the 15 minute rule.");
            Assert.That(age.IsDue(map.Grid), Is.False);
            var cargo = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            var stranded = em.GetComponent<AgeCleanupComponent>(map.Grid);
            stranded.Due = TimeSpan.Zero;
            Assert.That(age.CanScheduleDroneCleanup(map.Grid.Owner), Is.True);
            Assert.That(queue.QueueGridCleanup(map.Grid), Is.True);
            DrainPriorityTestQueue(queue);
            Assert.That(em.EntityExists(core), Is.False);
            Assert.That(em.EntityExists(map.Grid), Is.False);
            Assert.That(em.System<DroneEjectedCargoSystem>().IsTracked(cargo), Is.True);
            Assert.That(age.StrandedDroneCount, Is.Zero);
        });
    }

    [Test]
    public async Task DronePropulsionOnlyPlayerCombatHitsExtendTheDeadlineInEitherDirection()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var age = em.System<AgeCleanupSystem>();
            var core = em.SpawnAttachedTo("NpcDroneAiMedusa", map.GridCoords);
            var engine = PoweredDroneEngine(em, map);
            var drone = em.EnsureComponent<NpcDroneCleanupComponent>(map.Grid);
            age.RegisterDroneStock(map.Grid.Owner, drone);
            em.DeleteEntity(engine);
            Assert.That(age.IsDue(map.Grid), Is.False);
            var timer = em.GetComponent<AgeCleanupComponent>(map.Grid);
            var maps = em.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            maps.SetTile(other, Vector2i.Zero, map.Tile.Tile);
            var gun = em.SpawnAttachedTo("WallSolid", new EntityCoordinates(other.Owner, new Vector2(.5f)));
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            var bolt = em.SpawnAttachedTo(null, new EntityCoordinates(map.MapUid, new Vector2(30)));
            em.EnsureComponent<PhysicsComponent>(bolt);
            em.EnsureComponent<ProjectileComponent>(bolt);
            void Hit(EntityUid shooter, EntityUid target)
            {
                var ev = new ProjectileHitEvent(new DamageSpecifier(), target, shooter);
                em.EventBus.RaiseLocalEvent(bolt, ref ev);
            }
            timer.Due = now + TimeSpan.FromMinutes(1);
            var count = age.DroneCombatHits;
            em.EnsureComponent<NpcDroneCleanupComponent>(other);
            Hit(gun, core);
            Hit(core, gun);
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(1)));
            em.RemoveComponent<NpcDroneCleanupComponent>(other);
            em.EnsureComponent<ShipOwnershipComponent>(other);
            Hit(gun, bolt);
            Assert.That(age.DroneCombatHits, Is.EqualTo(count));
            Hit(core, gun);
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(5)));
            timer.Due = now;
            Hit(gun, core);
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(5)));
            var delta = new DamageSpecifier { DamageDict = { ["Blunt"] = 1 } };
            timer.Due = now;
            em.System<DamageableSystem>().TryChangeDamage(gun, delta, ignoreResistances: true, origin: core);
            Assert.That(timer.Due, Is.EqualTo(now + TimeSpan.FromMinutes(5)));
            Assert.That(age.DroneCombatHits, Is.EqualTo(count + 3));
            Assert.That(drone.Defeated, Is.False);
        });
    }

    [Test]
    public async Task DronePropulsionLiveFragmentKeepsEngineHistoryAndStaysResident()
    {
        await using var pair = await StartHarness();
        await using var disk = await UseDisk(pair);
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid part = default, ordinary = default;
        await pair.Server.WaitAssertion(() =>
        {
            em.EnsureComponent<SpaceEnvironmentComponent>(map.MapUid);
            em.SpawnAttachedTo("NpcDroneAiMedusa", map.GridCoords);
            PoweredDroneEngine(em, map);
            var source = em.EnsureComponent<NpcDroneCleanupComponent>(map.Grid);
            var maps = em.System<SharedMapSystem>();
            var fragment = maps.CreateGridEntity(map.MapId);
            maps.SetTile(fragment, Vector2i.Zero, map.Tile.Tile);
            part = fragment.Owner;
            em.System<SharedTransformSystem>().SetCoordinates(part, new EntityCoordinates(map.MapUid, new Vector2(250)));
            em.SpawnAttachedTo("NpcStationAiRammerStraight", new EntityCoordinates(part, new Vector2(.5f)));
            var split = new PostGridSplitEvent(map.Grid.Owner, part);
            em.EventBus.RaiseLocalEvent(map.Grid.Owner, ref split);
            Assert.That(source.HadLinearThrusters, Is.True);
            Assert.That(em.GetComponent<NpcDroneCleanupComponent>(part).Defeated, Is.False);
            Assert.That(em.GetComponent<AgeCleanupComponent>(part).Kind, Is.EqualTo(AgeCleanupKind.StrandedDrone));
            ordinary = em.SpawnAttachedTo("Crowbar", new EntityCoordinates(map.MapUid, new Vector2(700)));
            ExpireIdle(em);
        });
        await Pump(pair, () => !em.EntityExists(ordinary) && em.System<SpaceChunkSystem>().SleepingRegions > 0);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(part), Is.True);
            Assert.That(em.IsPaused(part), Is.False);
            Assert.That(em.System<SpaceChunkSystem>().IsRetiring(part), Is.False);
        });
        await Finish(pair, disk);
    }
}
