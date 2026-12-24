using System;
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.Performance;
using Content.Server._NF.Bank;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class SpaceChunkPersistenceTests
{
    [Test, Explicit("Mixed retirement backlog under a constrained background budget.")]
    public async Task RetirementMixedBacklogBenchmark()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var retirement = em.System<StagedMapDeletionSystem>();
            var maps = em.System<SharedMapSystem>();
            var budget = em.System<AdaptiveLoadSystem>().BackgroundWork;
            DrainPriorityTestQueue(retirement);
            var small = new HashSet<EntityUid>();
            var empty = new HashSet<EntityUid>();
            var smallTicks = new List<int>();
            var emptyTicks = new List<int>();
            var tick = 0;
            void Deleted(Entity<MetaDataComponent> entity)
            {
                if (small.Remove(entity.Owner)) smallTicks.Add(tick);
                if (empty.Remove(entity.Owner)) emptyTicks.Add(tick);
            }

            // Deliberately put the costly trees first. This models queue sizes,
            // not the map contents or CPU time of a production round.
            for (var i = 0; i < 52; i++)
            {
                var root = maps.CreateMap(out _);
                for (var j = 0; j < 80; j++)
                    em.SpawnAttachedTo(null, new EntityCoordinates(root, Vector2.Zero));
                retirement.Queue(root);
            }
            for (var i = 0; i < 224; i++)
            {
                var grid = maps.CreateGridEntity(map.MapId);
                maps.SetTile(grid, Vector2i.Zero, map.Tile.Tile);
                for (var j = 0; j < 4; j++)
                    em.SpawnAttachedTo(null, new EntityCoordinates(grid, new Vector2(.5f)));
                small.Add(grid.Owner);
                retirement.Queue(grid);
            }
            for (var i = 0; i < 179; i++)
            {
                var root = maps.CreateMap(out _, runMapInit: false);
                empty.Add(root);
                retirement.QueueSpaceStagingMap(root);
            }
            em.EntityDeleted += Deleted;
            try
            {
                while (retirement.PendingCount > 0 && tick < 10000)
                {
                    tick++;
                    budget.Begin(true, 1, 38);
                    retirement.Update(0);
                }
                Assert.That(retirement.PendingCount, Is.Zero);
                Assert.That(smallTicks, Has.Count.EqualTo(224));
                Assert.That(emptyTicks, Has.Count.EqualTo(179));
                var small95 = smallTicks[(int)Math.Ceiling(.95 * smallTicks.Count) - 1];
                var empty95 = emptyTicks[(int)Math.Ceiling(.95 * emptyTicks.Count) - 1];
                TestContext.Out.WriteLine($"RETIREMENT_BENCHMARK ticks={tick} small_p95_ticks={small95} empty_p95_ticks={empty95} background_ms={budget.BudgetMilliseconds:F3}");
                Assert.That(empty95, Is.LessThan(30 * 30));
                Assert.That(small95, Is.LessThan(60 * 30));
            }
            finally
            {
                em.EntityDeleted -= Deleted;
                budget.Begin(false, 1, 0);
            }
        });
    }

    [Test]
    public async Task RetirementOverdueTailAdvancesBehindLargeRootsWhileBlockedHeadWaitsForRetry()
    {
        await using var pair = await StartHarness();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var deletion = em.System<StagedMapDeletionSystem>();
            var clock = (GameTiming)pair.Server.ResolveDependency<IGameTiming>();
            var original = clock.TimeBase;
            try
            {
                DrainPriorityTestQueue(deletion);
                var blocked = maps.CreateMap(out _);
                var body = em.SpawnAttachedTo(null, new EntityCoordinates(blocked, Vector2.Zero));
                em.AddComponent<BankCharacterComponent>(body).User = Guid.NewGuid();
                var heavy = Enumerable.Range(0, 6).Select(index => maps.CreateMap(out _)).ToArray();
                foreach (var root in heavy)
                    for (var i = 0; i < 128; i++)
                        em.SpawnAttachedTo(null, new EntityCoordinates(root, Vector2.Zero));
                var tail = maps.CreateMap(out _);
                var roots = (IDictionary)typeof(StagedMapDeletionSystem).GetField("_roots", Private)!.GetValue(deletion)!;
                foreach (var uid in heavy.Prepend(blocked).Append(tail))
                {
                    deletion.Queue(uid);
                    var node = roots[uid]!;
                    var job = node.GetType().GetProperty("Value")!.GetValue(node)!;
                    job.GetType().GetField("Entered")!.SetValue(job, clock.RealTime - TimeSpan.FromMinutes(16));
                }
                var before = deletion.DeletedBranches;
                for (var i = 0; i < 256 && em.EntityExists(tail); i++) deletion.Update(0);
                Assert.That(em.EntityExists(tail), Is.False);
                Assert.That(deletion.DeletedBranches - before, Is.LessThan(6 * 64),
                    "A reserved turn must reach the tail before the normal 64-branch FIFO rotation.");
                Assert.That(em.EntityExists(body), Is.True);
                Assert.That(deletion.DeferredCount, Is.EqualTo(1));
                var lane = deletion.GetQueueMetrics()[(int)RetirementClass.LargeMap];
                Assert.That(lane.OldestSeconds, Is.GreaterThanOrEqualTo(15 * 60));
                em.DeleteEntity(body);
                deletion.Update(0);
                Assert.That(em.EntityExists(blocked), Is.True, "Age cannot bypass RetryAt.");
                clock.TimeBase = (original.Item1 + TimeSpan.FromSeconds(2), original.Item2);
                DrainPriorityTestQueue(deletion);
                Assert.That(em.EntityExists(blocked), Is.False);
            }
            finally
            {
                clock.TimeBase = original;
            }
        });
    }

    [Test]
    public async Task RetirementLiveToggleKeepsFifoAndCountsAtomicDescendants()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var deletion = em.System<StagedMapDeletionSystem>();
            var cfg = pair.Server.ResolveDependency<IConfigurationManager>();
            var old = cfg.GetCVar(RetirementCVars.SplitQueues);
            try
            {
                DrainPriorityTestQueue(deletion);
                var before = deletion.GetQueueMetrics();
                var first = em.System<SharedMapSystem>().CreateMap(out _);
                var parent = em.SpawnAttachedTo(null, new EntityCoordinates(first, Vector2.Zero));
                var leaf = em.SpawnAttachedTo(null, new EntityCoordinates(parent, Vector2.Zero));
                cfg.SetCVar(RetirementCVars.SplitQueues, true);
                deletion.Queue(first);
                deletion.Queue(map.Grid);
                deletion.Queue(map.Grid);
                var queued = deletion.GetQueueMetrics();
                Assert.That(queued[(int)RetirementClass.LargeMap].Pending, Is.EqualTo(1));
                Assert.That(queued[(int)RetirementClass.SmallGridOrDrone].Pending, Is.EqualTo(1));
                cfg.SetCVar(RetirementCVars.SplitQueues, false);
                for (var i = 0; i < 32 && em.EntityExists(first); i++) deletion.Update(0);
                Assert.That(em.EntityExists(first) || em.EntityExists(leaf), Is.False);
                Assert.That(em.EntityExists(map.Grid), Is.True, "Rollback must merge existing ready queues in admission order.");
                cfg.SetCVar(RetirementCVars.SplitQueues, true);
                DrainPriorityTestQueue(deletion);
                Assert.That(em.EntityExists(map.Grid), Is.False);
                var after = deletion.GetQueueMetrics();
                var maps = after[(int)RetirementClass.LargeMap];
                var previous = before[(int)RetirementClass.LargeMap];
                Assert.That(maps.Completed - previous.Completed, Is.EqualTo(1));
                Assert.That(maps.DeletedEntities - previous.DeletedEntities, Is.GreaterThan(maps.Branches - previous.Branches));
                Assert.That(after.Sum(q => q.Pending + q.Deferred), Is.Zero);
                Assert.That(after.All(q => q.BudgetMs <= q.WorkMs && q.WaitP50Seconds <= q.WaitP95Seconds), Is.True);
            }
            finally
            {
                cfg.SetCVar(RetirementCVars.SplitQueues, old);
            }
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RetirementSmallGridBurstIsBoundedAndAllGridsFinish(bool split)
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var deletion = em.System<StagedMapDeletionSystem>();
            var maps = em.System<SharedMapSystem>();
            var cfg = pair.Server.ResolveDependency<IConfigurationManager>();
            var old = cfg.GetCVar(RetirementCVars.SplitQueues);
            try
            {
                DrainPriorityTestQueue(deletion);
                cfg.SetCVar(RetirementCVars.SplitQueues, split);
                var roots = new EntityUid[96];
                for (var i = 0; i < roots.Length; i++)
                {
                    var grid = maps.CreateGridEntity(map.MapId);
                    maps.SetTile(grid, Vector2i.Zero, map.Tile.Tile);
                    roots[i] = grid.Owner;
                    deletion.Queue(grid);
                }
                var remaining = roots.Length;
                var batched = false;
                for (var tick = 0; tick < roots.Length * 4 && remaining > 0; tick++)
                {
                    // This test drives deletion directly, outside the engine tick.
                    em.System<AdaptiveLoadSystem>().BackgroundWork.Begin(false, 1, 5);
                    deletion.Update(0);
                    var next = roots.Count(uid => em.EntityExists(uid));
                    batched |= remaining - next > 1;
                    Assert.That(remaining - next, Is.InRange(0, split ? StagedMapDeletionSystem.MaxSmallFinalizations : 1));
                    remaining = next;
                }
                Assert.That(remaining, Is.Zero);
                Assert.That(batched, Is.EqualTo(split));
                Assert.That(em.EntityExists(map.Grid), Is.True);
                DrainPriorityTestQueue(deletion);
            }
            finally
            {
                cfg.SetCVar(RetirementCVars.SplitQueues, old);
            }
        });
    }

    [Test]
    public async Task RetirementDeferredPromotionPreservesProtectionAndMetrics()
    {
        await using var pair = await StartHarness();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var deletion = em.System<StagedMapDeletionSystem>();
            var clock = (GameTiming)pair.Server.ResolveDependency<IGameTiming>();
            var original = clock.TimeBase;
            try
            {
                DrainPriorityTestQueue(deletion);
                var root = em.System<SharedMapSystem>().CreateMap(out _);
                var player = em.SpawnAttachedTo(null, new EntityCoordinates(root, Vector2.Zero));
                em.AddComponent<BankCharacterComponent>(player).User = Guid.NewGuid();
                deletion.Queue(root);
                deletion.Update(0);
                var deferred = deletion.GetQueueMetrics()[(int)RetirementClass.LargeMap];
                Assert.That(deferred.Deferred, Is.EqualTo(1));
                Assert.That(deferred.BlockReasons.ContainsKey("player_ship_or_inbound_flight"), Is.True);
                deletion.Prioritize(root);
                deletion.Update(0);
                var promoted = deletion.GetQueueMetrics();
                Assert.That(promoted[(int)RetirementClass.Arrival].Deferred, Is.EqualTo(1));
                Assert.That(promoted[(int)RetirementClass.LargeMap].Deferred, Is.Zero);
                Assert.That(em.EntityExists(player), Is.True);
                em.DeleteEntity(player);
                clock.TimeBase = (original.Item1 + TimeSpan.FromSeconds(2), original.Item2);
                DrainPriorityTestQueue(deletion);
                Assert.That(deletion.GetQueueMetrics().Sum(q => q.Deferred), Is.Zero);
                Assert.That(em.EntityExists(root), Is.False);
            }
            finally
            {
                clock.TimeBase = original;
            }
        });
    }
}
