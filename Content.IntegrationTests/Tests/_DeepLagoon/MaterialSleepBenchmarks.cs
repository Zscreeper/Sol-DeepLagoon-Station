#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Shuttles.Components;
using Content.Server._DeepLagoon.Performance;
using Robust.Shared.Timing;
using Content.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Content.Server._Mono.Cleanup;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.IntegrationTests.Tests._DeepLagoon;

/// <summary>Run separately in Release. Timings cover physics updates only, not spawning or reporting.</summary>
[TestFixture, NonParallelizable]
public sealed partial class MaterialSleepBenchmarks
{
    private sealed partial class WakeProbe : EntitySystem
    {
        public readonly HashSet<EntityUid> Cargo = [];
        public int Wakes, Sleeps;
        public string? FirstWake;

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<PhysicsWakeEvent>(OnWake);
            SubscribeLocalEvent<PhysicsSleepEvent>(OnSleep);
        }

        private void OnSleep(ref PhysicsSleepEvent ev)
        {
            if (Cargo.Contains(ev.Entity)) Sleeps++;
        }

        private void OnWake(ref PhysicsWakeEvent ev)
        {
            if (!Cargo.Contains(ev.Entity)) return;
            Wakes++;
            // Capture the first caller, not one allocating stack trace per item.
            FirstWake ??= string.Join(" > ", new System.Diagnostics.StackTrace(false).GetFrames()
                .Select(frame => frame.GetMethod()).SkipWhile(m => m?.Name != "SetAwake")
                .Take(8).Select(m => $"{m?.DeclaringType?.Name}.{m?.Name}"));
        }
    }

    // Opposing static fixtures create two simultaneous hard contacts on the same deck.
    internal static EntityUid[] AddRails(IEntityManager e, EntityUid grid, int side)
        => Enumerable.Range(0, side + 1).Select(x => AddRail(e, grid, x, side)).ToArray();

    internal static EntityUid AddRail(IEntityManager e, EntityUid grid, int x, int side)
    {
        var rail = e.SpawnAttachedTo(null, new EntityCoordinates(grid, x, side / 2f));
        var body = e.AddComponent<PhysicsComponent>(rail);
        var shape = new PolygonShape();
        shape.SetAsBox(.31f, side / 2f);
        Assert.That(e.System<FixtureSystem>().TryCreateFixture(rail, shape, "rail",
            hard: true, collisionLayer: (int) CollisionGroup.Impassable, body: body), Is.True);
        e.System<SharedPhysicsSystem>().SetCanCollide(rail, true, body: body);
        return rail;
    }

    [Explicit("Load benchmark, run isolated in Release.")]
    [TestCase("wedged", 1000)]
    [TestCase("station", 1000)]
    [TestCase("idle", 1000)]
    [TestCase("moving", 1000)]
    [TestCase("rotating", 1000)]
    [TestCase("wreck", 1000)]
    [TestCase("pile", 5000)]
    public async Task OrdinarySleep(string scenario, int count)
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
            var physics = e.System<SharedPhysicsSystem>();
            var maps = e.System<SharedMapSystem>();
            var probe = e.System<WakeProbe>();
            var grid = map.Grid.Owner;
            var hull = e.GetComponent<PhysicsComponent>(grid);
            var side = scenario == "pile" ? 1 : 10;
            for (var y = 0; y < side; y++)
            for (var x = 0; x < side + (scenario == "wedged" ? 1 : 0); x++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            if (scenario is "idle" or "moving" or "rotating" or "pile")
                e.EnsureComponent<ShuttleComponent>(grid);
            if (scenario == "wreck")
                e.EnsureComponent<GridCleanupGridComponent>(grid);
            physics.SetBodyType(grid, scenario == "station" ? BodyType.Static : BodyType.Dynamic);
            physics.SetFixedRotation(grid, false);
            var rails = scenario == "wedged" ? AddRails(e, grid, side) : Array.Empty<EntityUid>();
            var items = new (EntityUid Id, PhysicsComponent Body, TransformComponent Transform)[count];
            string[] samples = ["SteelOre1", "SheetSteel1", "CapacitorEconomy2", "CableApcStack1", "CapacitorStockPart"];
            for (var i = 0; i < count; i++)
            {
                var coords = new EntityCoordinates(grid, i % side + .5f, i / side % side + .5f);
                var uid = e.SpawnAttachedTo(samples[i % samples.Length], coords);
                items[i] = (uid, e.GetComponent<PhysicsComponent>(uid), e.GetComponent<TransformComponent>(uid));
                physics.WakeBody(uid, body: items[i].Body);
                probe.Cargo.Add(uid);
            }

            void Tick()
            {
                if (scenario is "moving" or "wreck")
                    physics.SetLinearVelocity(grid, new Vector2(8, 0), body: hull);
                if (scenario is "rotating" or "wreck")
                    physics.SetAngularVelocity(grid, .25f, body: hull);
                physics.Update(1f / 30f);
            }

            void Measure(string stage)
            {
                var times = new double[90];
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < times.Length; i++)
                {
                    var start = Stopwatch.GetTimestamp();
                    Tick();
                    times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Array.Sort(times);
                TestContext.Out.WriteLine($"MATERIAL_SLEEP scenario={scenario} count={count} stage={stage} " +
                    $"positer={cfg.GetCVar(CVars.PositionIterations)} awake={items.Count(i => i.Body.Awake)} " +
                    $"over_threshold={items.Count(i => i.Body.Awake && i.Body.SleepTime >= .09f)} " +
                    $"contacts={items.Sum(i => i.Body.ContactCount)} colliding={items.Count(i => i.Body.CanCollide)} " +
                    $"on_grid={items.Count(i => i.Transform.ParentUid == grid)} sleeps={probe.Sleeps} wakes={probe.Wakes} " +
                    $"mean_ms={times.Average():F3} p95_ms={times[85]:F3} peak_ms={times[^1]:F3} main_thread_bytes={bytes} " +
                    $"first_wake={probe.FirstWake ?? "none"}");
                probe.Sleeps = probe.Wakes = 0;
                probe.FirstWake = null;
            }

            for (var i = 0; i < 15; i++) Tick();
            Measure("ordinary");
            if (scenario == "wedged")
            {
                Assert.That(items.Count(i => i.Body.Awake && i.Body.SleepTime >= .09f), Is.GreaterThan(count * .9));
                var rest = e.System<MaterialSleepSystem>();
                // Advance real solver time. The server clock is stopped during WaitAssertion,
                // so drive the regular budgeted deadline checks with the corresponding timestamp.
                for (var i = 0; i < 900; i++) Tick();
                var due = pair.Server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromSeconds(34);
                for (var i = 0; i < count && rest.RestingCount < count; i++)
                    rest.ProcessDue(due);
                Measure("assisted");
                TestContext.Out.WriteLine("MATERIAL_REMAINDER rails=" + string.Join(",",
                    rails.Select((r, i) => $"{i}@{e.GetComponent<TransformComponent>(r).ParentUid}")) +
                    $" grid={grid} by_column=" + string.Join(",", items.Where(i => i.Body.Awake)
                        .GroupBy(i => (int) Math.Floor(i.Transform.LocalPosition.X))
                        .Select(g => $"{g.Key}={g.Count()}")) +
                    " by_kind=" + string.Join(",", items.Where(i => i.Body.Awake)
                        .GroupBy(i => e.GetComponent<MetaDataComponent>(i.Id).EntityPrototype?.ID)
                        .Select(g => $"{g.Key}={g.Count()} max_w={g.Max(i => Math.Abs(i.Body.AngularVelocity))} min_sleep={g.Min(i => i.Body.SleepTime)}")));
                Assert.That(rails.All(r => e.GetComponent<TransformComponent>(r).ParentUid == grid), Is.True);
                Assert.That(rest.RestingCount, Is.EqualTo(count));
                Assert.That(items.All(i => !i.Body.Awake && i.Body.CanCollide && i.Body.ContactCount > 0), Is.True);
            }
            // Compare an explicit call to the regular engine sleep path. Continue the
            // manoeuvre to detect wakes due solely to moving the parent grid.
            foreach (var (uid, body, _) in items)
                if (body.Awake && body.LinearVelocity.LengthSquared() <= .0001f && MathF.Abs(body.AngularVelocity) <= .005f)
                    physics.SetAwake((uid, body), false);
            Measure("after_sleep");
            Assert.That(items.Count(i => i.Transform.ParentUid == grid), Is.EqualTo(count));
            Assert.That(items.Any(i => i.Transform.Anchored), Is.False);
            probe.Cargo.Clear();
        });
        await pair.CleanReturnAsync();
    }
}
