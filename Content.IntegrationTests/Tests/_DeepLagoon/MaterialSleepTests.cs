#nullable enable
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server.Power.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Stack;
using Content.Shared.Conveyor;
using Content.Shared.Damage;
using Content.Shared.Explosion;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Physics;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Misc;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class MaterialSleepTests
{
    [Test]
    public async Task WedgedMaterialsRemainOrdinaryCargoAndRespondToDirectActions()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var cfg = pair.Server.CfgMan;
            cfg.SetCVar(CVars.SleepAllowed, true);
            cfg.SetCVar(CVars.TimeToSleep, .09f);
            cfg.SetCVar(CVars.PositionIterations, 1);
            cfg.SetCVar(CVars.VelocityIterations, 3);
            cfg.SetCVar(MaterialSleepCVars.Enabled, true);
            var physics = e.System<SharedPhysicsSystem>();
            var rest = e.System<MaterialSleepSystem>();
            var maps = e.System<SharedMapSystem>();
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            var grid = map.Grid.Owner;
            var pos = new EntityCoordinates(grid, .5f, .5f);
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            physics.SetBodyType(grid, BodyType.Dynamic);
            physics.SetFixedRotation(grid, false);
            var rails = MaterialSleepBenchmarks.AddRails(e, grid, 1);

            EntityUid Spawn(string id = "SheetSteel1") => e.SpawnAttachedTo(id, pos);
            PhysicsComponent Body(EntityUid uid) => e.GetComponent<PhysicsComponent>(uid);
            TransformComponent Xform(EntityUid uid) => e.GetComponent<TransformComponent>(uid);
            void Check(double seconds)
            {
                for (var i = 0; i < 32; i++) rest.ProcessDue(now + TimeSpan.FromSeconds(seconds));
            }

            var impulse = Spawn();
            var movement = Spawn("CableApcStack1");
            var count = Spawn("CapacitorStockPart");
            var pickup = Spawn("CapacitorEconomy2");
            var pull = Spawn();
            var magnet = Spawn("SteelOre1");
            var blast = Spawn();
            var blastWithoutThrow = Spawn();
            var collision = Spawn();
            var allowed = new[] { impulse, movement, count, pickup, pull, magnet, blast, blastWithoutThrow, collision };
            var reserved = Spawn();
            var tethered = Spawn();
            var belt = Spawn();
            var unlimited = Spawn();
            var inMotion = Spawn();
            var excluded = new[] { reserved, tethered, belt, unlimited, inMotion };
            for (var i = 0; i < 32; i++) physics.Update(1f / 30);
            foreach (var uid in allowed.Concat(excluded))
            {
                Assert.That(Body(uid).ContactCount, Is.GreaterThanOrEqualTo(2));
                // The load benchmark covers the full 30 s. Make boundary checks deterministic here.
                physics.SetSleepTime(Body(uid), 31);
            }
            e.AddComponent<PersonalStorageReservedComponent>(reserved);
            e.AddComponent<TetheredComponent>(tethered).Tetherer = grid;
            e.EnsureComponent<ConveyedComponent>(belt);
            e.GetComponent<StackComponent>(unlimited).Unlimited = true;
            physics.SetLinearVelocity(inMotion, Vector2.UnitX);
            var age = e.EnsureComponent<LooseItemCleanupComponent>(impulse);
            var deadline = age.Due;
            var position = Xform(impulse).LocalPosition;
            Check(29.99);
            Assert.That(rest.RestingCount, Is.Zero);
            Check(30);
            foreach (var uid in allowed)
            {
                Assert.That(rest.IsResting(uid), Is.True, e.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID);
                Assert.That(Body(uid).Awake, Is.False);
                Assert.That(Body(uid).CanCollide, Is.True);
                Assert.That(Body(uid).BodyType, Is.EqualTo(BodyType.Dynamic));
                Assert.That(Xform(uid).Anchored, Is.False);
            }
            Assert.That(excluded.All(uid => !rest.IsResting(uid) && Body(uid).Awake), Is.True);
            Assert.That(age.Due, Is.EqualTo(deadline));
            Assert.That(Xform(impulse).LocalPosition, Is.EqualTo(position));

            physics.SetLinearVelocity(grid, Vector2.UnitX * 5);
            physics.SetAngularVelocity(grid, .15f);
            for (var i = 0; i < 10; i++) physics.Update(1f / 30);
            Assert.That(allowed.All(rest.IsResting), Is.True);
            Assert.That(Xform(impulse).LocalPosition, Is.EqualTo(position));
            physics.ApplyLinearImpulse(impulse, Vector2.UnitY);
            e.System<SharedTransformSystem>().SetLocalPosition(movement, new Vector2(.51f, .53f));
            e.System<StackSystem>().SetCount(count, 2);
            e.System<ThrowingSystem>().TryThrow(blast, Vector2.UnitY, 8, playSound: false);
            var damage = new DamageSpecifier();
            damage.DamageDict["Blunt"] = 1;
            var explosion = new BeforeExplodeEvent(damage, "Default", []);
            e.EventBus.RaiseLocalEvent(blastWithoutThrow, ref explosion);
            foreach (var uid in new[] { impulse, movement, count, blast, blastWithoutThrow })
                Assert.That(!rest.IsResting(uid) && Body(uid).Awake, Is.True, uid.ToString());

            var machine = e.SpawnAttachedTo("MachineOreMagnet", new EntityCoordinates(grid, 1.5f, .5f));
            var power = e.GetComponent<ApcPowerReceiverComponent>(machine);
            power.NeedsPower = false;
            power.Powered = true;
            e.GetComponent<MagnetPickupComponent>(machine).NextScan = now;
            Assert.That(e.System<ItemToggleSystem>().TryActivate((machine, null)), Is.True);
            e.System<MagnetPickupSystem>().Update(0);
            Assert.That(e.GetComponent<StorageComponent>(machine).Container.ContainedEntities, Does.Contain(magnet));
            Assert.That(rest.IsResting(magnet), Is.False);
            var user = Spawn("MobHuman");
            Assert.That(e.System<SharedHandsSystem>().TryPickup(user, pickup), Is.True);
            Assert.That(rest.IsResting(pickup), Is.False);
            Assert.That(e.System<PullingSystem>().TryStartPull(user, pull), Is.True);
            Assert.That(rest.IsResting(pull), Is.False);
            Assert.That(Body(pull).Awake, Is.True);

            Assert.That(rest.IsResting(collision), Is.True);
            typeof(ShuttleSystem).GetMethod("ThrowEntitiesOnGrid", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(e.System<ShuttleSystem>(), [grid, Xform(grid), Vector2.UnitX * 10]);
            Assert.That(Body(collision).Awake, Is.True);
            Assert.That(rest.IsResting(collision), Is.False);
            Assert.That(rails.Length, Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LosingFloorSupportSplittingAndDisablingReleaseRestingStacks()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var cfg = pair.Server.CfgMan;
            cfg.SetCVar(CVars.SleepAllowed, true);
            cfg.SetCVar(CVars.PositionIterations, 1);
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            var physics = e.System<SharedPhysicsSystem>();
            var rest = e.System<MaterialSleepSystem>();
            var maps = e.System<SharedMapSystem>();
            var grid = map.Grid.Owner;
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var rails = MaterialSleepBenchmarks.AddRails(e, grid, 1);
            var uid = e.SpawnAttachedTo("SheetSteel1", new EntityCoordinates(grid, .5f, .5f));
            var body = e.GetComponent<PhysicsComponent>(uid);
            void Settle()
            {
                for (var i = 0; i < 24; i++) physics.Update(1f / 30);
                physics.SetSleepTime(body, 31);
                rest.ProcessDue(now + TimeSpan.FromSeconds(31));
                Assert.That(rest.IsResting(uid), Is.True);
            }

            Settle();
            cfg.SetCVar(MaterialSleepCVars.Enabled, false);
            Assert.That(rest.IsResting(uid), Is.False);
            Assert.That(body.Awake, Is.True);
            cfg.SetCVar(MaterialSleepCVars.Enabled, true);
            Settle();
            var split = new PostGridSplitEvent(grid, maps.CreateGridEntity(map.MapId).Owner);
            e.EventBus.RaiseLocalEvent(grid, ref split, broadcast: true);
            Assert.That(body.Awake, Is.True);
            Settle();
            // A moving body hits the stack from above. Never apply an impulse to the
            // cargo itself here: this exercises the contact and the real solver.
            var pusher = e.SpawnAttachedTo(null, new EntityCoordinates(grid, .5f, .84f));
            var pusherBody = e.AddComponent<PhysicsComponent>(pusher);
            var box = new PolygonShape();
            box.SetAsBox(.1f, .1f);
            Assert.That(e.System<FixtureSystem>().TryCreateFixture(pusher, box, "pusher",
                hard: true, collisionLayer: (int) CollisionGroup.Impassable, body: pusherBody), Is.True);
            physics.SetBodyType(pusher, BodyType.Dynamic);
            physics.SetCanCollide(pusher, true);
            physics.SetLinearVelocity(pusher, -Vector2.UnitY * 2);
            for (var i = 0; i < 5 && rest.IsResting(uid); i++) physics.Update(1f / 30);
            Assert.That(body.ContactCount, Is.GreaterThanOrEqualTo(3));
            Assert.That(rest.IsResting(uid), Is.False);
            Assert.That(body.Awake && body.CanCollide, Is.True);
            Assert.That(body.BodyType, Is.EqualTo(BodyType.Dynamic));
            Assert.That(e.GetComponent<TransformComponent>(uid).Anchored, Is.False);
            e.DeleteEntity(pusher);
            physics.SetLinearVelocity(uid, Vector2.Zero);
            physics.SetAngularVelocity(uid, 0);
            e.System<SharedTransformSystem>().SetLocalPosition(uid, new Vector2(.5f, .5f));
            Settle();
            e.DeleteEntity(rails[0]);
            Assert.That(body.Awake, Is.True, "Removing a supporting hard contact must wake the cargo.");
            MaterialSleepBenchmarks.AddRail(e, grid, 0, 1);
            Settle();
            maps.SetTile(map.Grid, Vector2i.Zero, Tile.Empty);
            Assert.That(e.GetComponent<TransformComponent>(uid).ParentUid, Is.EqualTo(map.MapUid));
            Assert.That(rest.IsResting(uid), Is.False);
            Assert.That(body.Awake, Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
