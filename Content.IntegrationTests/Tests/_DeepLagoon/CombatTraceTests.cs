using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Server.Projectiles;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Moq;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class CombatTraceTests
{
    [Test]
    public void AccelerationDoesNotCreateFakeTurns()
    {
        Assert.That(CombatTraceSystem.ChangedCourse(new Vector2(3, 4), new Vector2(9, 12)), Is.False);
        Assert.That(CombatTraceSystem.ChangedCourse(Vector2.UnitX, -Vector2.UnitX), Is.True);
        Assert.That(CombatTraceSystem.ChangedCourse(Vector2.UnitX, Vector2.UnitY), Is.True);
        Assert.That(CombatTraceSystem.ChangedCourse(Vector2.Zero, Vector2.UnitY), Is.True);
    }

    [Test]
    public async Task ServerDischargesCorrelatePhysicalHitsRaysAndDelayedExplosions()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var trace = em.System<CombatTraceSystem>();
            // Isolate capture from the archive and its round/lobby policy.
            var field = typeof(CombatTraceSystem).GetField("_trace", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var original = field.GetValue(trace);
            var sink = new Mock<SharedReconstructionSystem>();
            sink.SetupGet(s => s.Enabled).Returns(true);
            long next = 0;
            sink.Setup(s => s.NewLink()).Returns(() => ++next);
            field.SetValue(trace, sink.Object);
            try
            {
                var origin = map.GridCoords;
                var gun = em.SpawnAttachedTo("WeaponLaserPistolNF", origin);
                var target = em.SpawnAttachedTo("MobHuman", origin.Offset(Vector2.UnitX * 4));
                var uid = em.SpawnAttachedTo("BulletPistol", origin);
                var guns = em.System<GunSystem>();
                guns.ShootProjectile(uid, Vector2.UnitX, Vector2.Zero, gun);
                em.System<SharedTransformSystem>().SetLocalPosition(uid, origin.Position + Vector2.UnitX * 4);
                var component = em.GetComponent<ProjectileComponent>(uid);
                var body = em.GetComponent<PhysicsComponent>(uid);
                var blast = trace.QueueBlast(uid);
                em.System<ProjectileSystem>().ProjectileCollide((uid, component, body), target);
                em.DeleteEntity(uid);
                Assert.That(blast.Parent, Is.EqualTo(1));
                var from = em.System<SharedTransformSystem>().GetMapCoordinates(gun);
                trace.Detonated(blast, uid, from, "Default", 10);

                var ray = em.SpawnAttachedTo("RedLaser", origin);
                guns.Shoot(gun, em.GetComponent<GunComponent>(gun), ray,
                    origin, origin.Offset(-Vector2.UnitX * 8), out _, gun);
                for (var i = 0; i < 10; i++)
                    trace.Denied(gun, gun, origin, "нет питания");
                trace.Denied(gun, gun, origin, "перезарядка");

                var records = sink.Invocations.Where(i => i.Method.Name == nameof(SharedReconstructionSystem.Record))
                    .Select(i => (Kind: (TraceKind) i.Arguments[0], Id: (long) i.Arguments[8], Parent: (long) i.Arguments[11]))
                    .ToArray();
                var first = records.Where(r => r.Id == 1).Select(r => r.Kind).ToArray();
                Assert.That(first, Is.EqualTo(new[]
                    { TraceKind.Shot, TraceKind.Projectile, TraceKind.FlightSegment, TraceKind.Impact, TraceKind.Damage, TraceKind.ShotEnd }));
                Assert.That(records.Single(r => r.Kind == TraceKind.Explosion).Parent, Is.EqualTo(1));
                var rayId = records.Single(r => r.Kind == TraceKind.Ray).Id;
                Assert.That(rayId, Is.GreaterThan(1));
                Assert.That(records.Count(r => r.Kind == TraceKind.ShotEnd && r.Id == rayId), Is.EqualTo(1));
                Assert.That(records.Count(r => r.Kind == TraceKind.ShotDenied), Is.EqualTo(2));
            }
            finally
            {
                field.SetValue(trace, original);
            }
        });
        await pair.CleanReturnAsync();
    }
}
