using System;
using System.Numerics;
using System.Reflection;
using Content.Server.Physics.Controllers;
using Content.Shared.Damage.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Movement;

[TestFixture, NonParallelizable]
public sealed class SleepingMoverTest
{
    [Test]
    public async Task SettledSleepersResumeOnInputImpulseGridChangeAndRelay()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid passenger = default;
        EntityUid nextGrid = default;
        await pair.Server.WaitAssertion(() =>
        {
            var controller = em.System<MoverController>();
            var physics = em.System<SharedPhysicsSystem>();
            void Step()
            {
                controller.UpdateAfterSolve(false, 1f / 30f);
                controller.UpdateBeforeSolve(false, 1f / 30f);
            }

            Entity<InputMoverComponent> Sleeper()
            {
                var uid = em.SpawnEntity(null, map.GridCoords);
                var mover = em.AddComponent<InputMoverComponent>(uid);
                var body = em.AddComponent<PhysicsComponent>(uid);
                physics.SetBodyType(uid, BodyType.KinematicController, body: body);
                physics.SetBodyStatus(uid, body, BodyStatus.OnGround);
                Assert.That(em.System<FixtureSystem>().TryCreateFixture(uid, new PhysShapeCircle(.1f), "body",
                    hard: true, collisionLayer: 1, body: body), Is.True);
                physics.SetAwake((uid, body), false);
                Step();
                Step();
                Assert.That(body.Awake, Is.False);
                Assert.That(controller.UsedMobMovement[uid], Is.True);
                return (uid, mover);
            }

            var walker = Sleeper();
            controller.SetVelocityDirection(walker, Direction.East, 0, true);
            controller.SetVelocityDirection(walker, Direction.East, ushort.MaxValue / 2, false);
            Step();
            var walkerBody = em.GetComponent<PhysicsComponent>(walker);
            Assert.That(walker.Comp.HeldMoveButtons, Is.EqualTo(MoveButtons.None));
            Assert.That(walkerBody.Awake, Is.True, "A press and release in the same tick still moves the sleeper.");
            Assert.That(walkerBody.LinearVelocity.X, Is.Positive);

            var pushed = Sleeper();
            var pushedBody = em.GetComponent<PhysicsComponent>(pushed);
            physics.ApplyLinearImpulse(pushed, new Vector2(1f, 0f), body: pushedBody);
            var impulseSpeed = pushedBody.LinearVelocity.X;
            Assert.That(impulseSpeed, Is.Positive);
            Step();
            Assert.That(pushedBody.LinearVelocity.X, Is.Positive);
            Assert.That(pushedBody.LinearVelocity.X, Is.LessThan(impulseSpeed), "Movement friction resumes on the impulse.");

            var driver = Sleeper();
            var target = Sleeper();
            controller.SetRelay(driver, target);
            driver.Comp.TargetRelativeRotation = Angle.FromDegrees(45);
            Step();
            Assert.That(target.Comp.RelativeRotation, Is.EqualTo(driver.Comp.RelativeRotation));
            Assert.That(target.Comp.RelativeRotation, Is.Not.EqualTo(Angle.Zero));
            Assert.That(target.Comp.TargetRelativeRotation, Is.EqualTo(driver.Comp.TargetRelativeRotation));
            // Same entry point as the direction keybind, before the driver resolves its relay target.
            typeof(SharedMoverController).GetMethod("HandleDirChange", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(controller, [driver.Owner, Direction.East, (ushort)0, true]);
            Step();
            Assert.That(driver.Comp.HeldMoveButtons, Is.EqualTo(MoveButtons.None));
            Assert.That(target.Comp.HeldMoveButtons, Is.EqualTo(MoveButtons.Right));
            Assert.That(em.GetComponent<PhysicsComponent>(target).LinearVelocity.LengthSquared(), Is.Positive);

            var resting = Sleeper();
            var stamina = em.AddComponent<StaminaComponent>(resting);
            Step();
            stamina.SpeedBoostExhausted = true;
            Step();
            Assert.That(stamina.SpeedBoostExhausted, Is.False, "Stamina recovery continues while asleep.");

            passenger = Sleeper();
            var maps = em.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            nextGrid = grid.Owner;
            var transforms = em.System<SharedTransformSystem>();
            maps.SetTile(grid, Vector2i.Zero, map.Tile.Tile);
            transforms.SetLocalPosition(nextGrid, new Vector2(20, 0));
            transforms.SetCoordinates(passenger, new Robust.Shared.Map.EntityCoordinates(nextGrid, .5f, .5f));
            physics.SetAwake((passenger, em.GetComponent<PhysicsComponent>(passenger)), false);
            Assert.That(em.GetComponent<InputMoverComponent>(passenger).RelativeEntity, Is.EqualTo(map.Grid.Owner));
        });
        await pair.RunTicksSync(90);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(nextGrid));
            Assert.That(em.GetComponent<InputMoverComponent>(passenger).RelativeEntity, Is.EqualTo(nextGrid),
                "The relative frame updates once the grid-change delay expires, even without input.");
            em.DeleteEntity(map.MapUid);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IdleBodySkipsPreparationButInputAndExternalMotionStillRun()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var controller = em.System<MoverController>();
            var uid = em.SpawnEntity(null, map.GridCoords);
            var mover = em.AddComponent<InputMoverComponent>(uid);
            var body = em.AddComponent<PhysicsComponent>(uid);
            var physics = em.System<SharedPhysicsSystem>();
            physics.SetBodyType(uid, BodyType.KinematicController, body: body);
            physics.SetBodyStatus(uid, body, BodyStatus.OnGround);
            Assert.That(em.System<FixtureSystem>().TryCreateFixture(uid, new PhysShapeCircle(.1f), "body",
                hard: true, collisionLayer: 1, body: body), Is.True);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(SharedMoverController);
            var capture = type.GetField("CaptureMoverBranches", flags)!;
            var counters = type.GetField("MoverBranches", flags)!;
            var run = type.GetMethod("HandleMobMovement", flags)!;
            void Run() => run.Invoke(controller, [new Entity<InputMoverComponent>(uid, mover), 1f / 60f]);
            long Count(string name) => (long)counters.FieldType.GetField(name)!.GetValue(counters.GetValue(controller))!;
            var oldCapture = capture.GetValue(controller);
            var oldCounters = counters.GetValue(controller);
            try
            {
                capture.SetValue(controller, true);
                counters.SetValue(controller, Activator.CreateInstance(counters.FieldType));
                physics.SetAwake(uid, body, false);
                var position = em.GetComponent<TransformComponent>(uid).LocalPosition;
                Run();
                Assert.That(Count("SleepingIdle"), Is.EqualTo(1));
                Assert.That(Count("Prepared"), Is.Zero);
                Assert.That(body.Awake, Is.False);
                Assert.That(em.GetComponent<TransformComponent>(uid).LocalPosition, Is.EqualTo(position));

                mover.HeldMoveButtons = MoveButtons.Right;
                Run();
                Assert.That(Count("Prepared"), Is.EqualTo(1));
                Assert.That(body.LinearVelocity.X, Is.GreaterThan(0));
                Assert.That(body.Awake, Is.True);

                mover.HeldMoveButtons = MoveButtons.None;
                mover.WishDir = Vector2.Zero;
                physics.SetLinearVelocity(uid, Vector2.Zero, body: body);
                em.System<SharedTransformSystem>().SetLocalRotation(map.Grid, Angle.FromDegrees(90));
                physics.SetAwake(uid, body, false);
                Run();
                Assert.That(mover.GridVelocityRotation, Is.Null,
                    "A sleeping zero-velocity body must not keep a stale grid frame for a future impulse.");
                physics.SetLinearVelocity(uid, new Vector2(2, 0), body: body);
                Run();
                Assert.That(Count("Prepared"), Is.EqualTo(2), "Externally moving bodies must still apply friction.");
                Assert.That(body.LinearVelocity.X, Is.GreaterThan(0));
                Assert.That(body.LinearVelocity.Y, Is.EqualTo(0).Within(.001f),
                    "Grid rotation while asleep must not turn a newly applied external velocity.");

                physics.SetLinearVelocity(uid, Vector2.Zero, body: body);
                physics.SetAwake(uid, body, false);
                mover.WishDir = Vector2.Zero;
                mover.LastInputTick = pair.Server.ResolveDependency<IGameTiming>().CurTick;
                mover.CurTickWalkMovement = new Vector2(.5f, 0);
                Run();
                Assert.That(Count("Prepared"), Is.EqualTo(3), "A released sub-tick input must not be discarded.");
            }
            finally
            {
                capture.SetValue(controller, oldCapture);
                counters.SetValue(controller, oldCounters);
            }
        });
        await pair.CleanReturnAsync();
    }
}
