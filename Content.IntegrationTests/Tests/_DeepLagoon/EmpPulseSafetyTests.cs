#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared.Emp;
using Content.Shared.Implants.Components;
using Content.Shared.Tag;
using Content.Shared.Tiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Serilog.Events;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class EmpPulseSafetyTests
{
    private sealed class PulseProbeSystem : EntitySystem
    {
        public Action<EntityUid>? Attempt;
        public Func<EntityUid, bool>? Pulse;

        public override void Initialize()
        {
            SubscribeLocalEvent<TagComponent, EmpAttemptEvent>(OnAttempt);
            SubscribeLocalEvent<TagComponent, EmpPulseEvent>(OnPulse);
        }

        private void OnAttempt(EntityUid uid, TagComponent component, ref EmpAttemptEvent args)
            => Attempt?.Invoke(uid);

        private void OnPulse(EntityUid uid, TagComponent component, ref EmpPulseEvent args)
        {
            if (Pulse?.Invoke(uid) == true)
                args.Affected = args.Disabled = true;
        }
    }

    private sealed class ActivationLog : ILogHandler
    {
        public readonly ConcurrentQueue<string> Messages = new();

        public void Log(string sawmillName, LogEvent message)
        {
            if (sawmillName == "system.trigger" && message.RenderMessage().Contains("EMP implant activation"))
                Messages.Enqueue(message.RenderMessage());
        }
    }

    [Test]
    public async Task DeletedTargetsAndProtectedGridsSkipEmpEffects()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var emp = em.System<SharedEmpSystem>();
            var probe = em.System<PulseProbeSystem>();
            var duration = TimeSpan.FromSeconds(5);
            var target = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<TagComponent>(target);
            var pulses = 0;
            probe.Pulse = uid =>
            {
                if (uid != target)
                    return false;
                pulses++;
                return true;
            };

            var protection = em.EnsureComponent<ProtectedGridComponent>(map.Grid.Owner);
            protection.PreventEmpEvents = true;
            Assert.That(emp.TryEmpEffects(target, 100, duration), Is.False);
            protection.PreventEmpEvents = false;
            em.AddComponent<ApartmentProtectedGridComponent>(map.Grid.Owner);
            Assert.That(emp.DoEmpEffects(target, 100, duration), Is.False);
            em.RemoveComponent<ApartmentProtectedGridComponent>(map.Grid.Owner);

            probe.Attempt = uid =>
            {
                if (uid == target)
                    em.DeleteEntity(uid);
            };
            Assert.That(emp.TryEmpEffects(target, 100, duration), Is.False);
            Assert.That(em.EntityExists(target), Is.False);
            Assert.That(emp.TryEmpEffects(target, 100, duration), Is.False);
            Assert.That(emp.DoEmpEffects(target, 100, duration), Is.False);
            Assert.That(pulses, Is.Zero);

            target = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<TagComponent>(target);
            em.QueueDeleteEntity(target);
            Assert.That(emp.TryEmpEffects(target, 100, duration), Is.False);
            Assert.That(emp.DoEmpEffects(target, 100, duration), Is.False);
            Assert.That(pulses, Is.Zero);

            target = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<TagComponent>(target);
            probe.Attempt = null;
            probe.Pulse = uid =>
            {
                if (uid != target)
                    return false;
                em.QueueDeleteEntity(uid);
                return true;
            };
            Assert.That(emp.TryEmpEffects(target, 100, duration), Is.True);
            Assert.That(em.IsQueuedForDeletion(target), Is.True);
            Assert.That(em.HasComponent<EmpDisabledComponent>(target), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NestedPulseDoesNotReplaceOuterTargets()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var emp = em.System<SharedEmpSystem>();
            var probe = em.System<PulseProbeSystem>();
            var outer = new EntityCoordinates(map.MapUid, 20, 20);
            var inner = new EntityCoordinates(map.MapUid, 40, 40);
            EntityUid Target(EntityCoordinates coordinates)
            {
                var target = em.SpawnAttachedTo(null, coordinates);
                em.EnsureComponent<TagComponent>(target);
                return target;
            }

            var a = Target(outer);
            var b = Target(outer);
            var c = Target(inner);
            var outerHits = new List<EntityUid>();
            var innerHits = 0;
            probe.Pulse = uid =>
            {
                if (uid == c)
                    innerHits++;
                else if (uid == a || uid == b)
                {
                    outerHits.Add(uid);
                    if (outerHits.Count == 1)
                        emp.EmpPulse(inner, 1, 100, TimeSpan.FromSeconds(1));
                }
                return false;
            };

            emp.EmpPulse(outer, 1, 100, TimeSpan.FromSeconds(1));
            Assert.That(outerHits, Is.EquivalentTo(new[] { a, b }));
            Assert.That(innerHits, Is.EqualTo(1));

            var origin = new EntityCoordinates(c, 0, 0);
            probe.Pulse = uid =>
            {
                if (uid == c)
                    em.DeleteEntity(c);
                return false;
            };
            // The first pulse loses its origin during dispatch. The second starts with a stale origin.
            emp.EmpPulse(origin, 1, 100, TimeSpan.FromSeconds(1));
            Assert.That(em.EntityExists(c), Is.False);
            emp.EmpPulse(origin, 1, 100, TimeSpan.FromSeconds(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ImplantLogsPerformerBeforeDispatchAndContinuesAfterTargetDeletion()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, InLobby = true, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var server = pair.Server;
            var em = server.EntMan;
            var session = server.PlayerMan.Sessions.Single();
            var performer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(session, performer);
            var implant = em.SpawnAttachedTo("EmpImplant", map.GridCoords);
            var first = em.SpawnAttachedTo(null, map.GridCoords);
            var second = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<TagComponent>(first);
            em.EnsureComponent<TagComponent>(second);
            var log = new ActivationLog();
            var logger = server.ResolveDependency<ILogManager>().RootSawmill;
            var probe = em.System<PulseProbeSystem>();
            EntityUid? removed = null;
            var hits = 0;
            probe.Pulse = uid =>
            {
                if (uid != first && uid != second)
                    return false;
                Assert.That(log.Messages.Single(), Does.Contain(session.UserId.ToString()).And.Contain("EmpImplant"));
                hits++;
                if (removed == null)
                {
                    removed = uid;
                    em.DeleteEntity(uid);
                }
                return true;
            };
            logger.AddHandler(log);
            try
            {
                var action = new ActivateImplantEvent { Performer = performer };
                em.EventBus.RaiseLocalEvent(implant, action, true);
                Assert.That(action.Handled, Is.True);
                Assert.That(hits, Is.EqualTo(2));
                Assert.That(em.EntityExists(removed), Is.False);
                Assert.That(em.HasComponent<EmpDisabledComponent>(removed == first ? second : first), Is.True);
            }
            finally
            {
                logger.RemoveHandler(log);
                server.PlayerMan.SetAttachedEntity(session, null);
            }
        });
        await pair.CleanReturnAsync();
    }
}
