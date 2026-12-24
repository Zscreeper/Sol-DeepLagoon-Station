using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Server._Mono.Cleanup;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server;
using Robust.Shared;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using FrameEventArgs = Robust.Shared.Timing.FrameEventArgs;

namespace Content.IntegrationTests.Tests._DeepLagoon;

/// <summary>
/// Paired, unpaced server measurement in one world. Dummy channels exercise PVS and
/// acknowledge immediately. They incur neither UDP traffic nor client rendering.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class ReconstructionLoadTest
{
    private static int Option(string name, int fallback, int min, int max)
    {
        var value = int.Parse(Environment.GetEnvironmentVariable("DL_RECON_LOAD_" + name) ?? fallback.ToString());
        Assert.That(value, Is.InRange(min, max), name);
        return value;
    }

    private static double P99(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Ceiling(sorted.Length * 0.99) - 1];
    }

    private readonly record struct ViewStats(int Frames, int Advances, int MaxMarkers, int MaxPacketBytes,
        long TotalPacketBytes, double MeanMs, double P99Ms);

    // Same cached reader as the review room, following the first player at the last committed
    // timestamp. Pack the shared frame once off the game thread. No EUI delivery or rendering.
    private static async Task<ViewStats> ReadLive(TraceArchive archive, int round, int body, int interval,
        CancellationToken stop)
    {
        var reader = new TraceReader(archive.Root);
        var follow = new TraceRequest(TraceAction.Follow) { Round = round, Selected = body };
        var samples = new List<double>();
        var maxMarkers = 0;
        var maxPacket = 0;
        var packetBytes = 0L;
        var advances = 0;
        var last = 0L;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        try
        {
            do
            {
                if (archive.Written == 0) continue;
                var start = Stopwatch.GetTimestamp();
                var frame = reader.Read(follow);
                var packet = TracePacket.Pack(frame);
                samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                maxPacket = Math.Max(maxPacket, packet.Length);
                packetBytes += packet.Length;
                if (last != 0 && frame.At > last) advances++;
                last = frame.At;
                maxMarkers = Math.Max(maxMarkers, frame.Markers.Length);
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        return samples.Count == 0 ? default : new(samples.Count, advances, maxMarkers, maxPacket, packetBytes,
            samples.Average(), P99(samples));
    }

    [Test, Explicit("Run alone in Release. Compare the same 200 dummy sessions with recording off/on, then on/off.")]
    public async Task PairedSessions()
    {
        var count = Option("SESSIONS", 200, 2, 512);
        var grids = Option("GRIDS", 4, 1, 128);
        var preheat = Option("PREHEAT", 300, 0, 3600);
        var warmup = Option("WARMUP", 120, 10, 3600);
        var viewMs = Option("VIEW_MS", 0, 0, 60000);
        var ticks = Option("TICKS", 300, 30, 108000);
        var transfers = Option("TRANSFERS", 2, 1, count);
        var fireInterval = Option("FIRE_INTERVAL", 15, 0, 3600);
        var burst = Option("BURST", 0, 0, 4096);
        var pairs = Option("PAIRS", 2, 1, 10);
        double deltaMeanMs, deltaP99Ms;
        var workers = Option("WORKERS", 6, 1, 32);
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var sessions = await server.AddDummySessions(count);
        foreach (var session in sessions)
            await PoolManager.WaitUntil(server, () => session.Status == SessionStatus.InGame, 600);

        var bodies = new EntityUid[count];
        var bags = new EntityUid[count];
        var pens = new EntityUid[count];
        var origins = new EntityCoordinates[count];
        var destinations = new BaseContainer[count];
        var targets = new bool[count];
        var samples = new double[ticks];
        var off = new List<double>();
        var on = new List<double>();
        var step = 0;
        var changed = 0;
        var fires = 0;
        var failures = 0;
        var inactive = 0;
        var enabled = false;
        var peakQueue = 0;
        var maxQueue = 0;
        var totalLost = 0L;
        var totalWritten = 0L;
        object loop = null;
        EventInfo tick = null;
        EventHandler<FrameEventArgs> capture = null;
        ReconstructionSystem trace = null;
        TraceArchive journal = null;
        var directory = Directory.CreateTempSubdirectory("DL-reconstruction-");
        try
        {
            await server.WaitAssertion(() =>
            {
                server.ResolveDependency<ILogManager>().RootSawmill.Level = LogLevel.Warning;
                server.CfgMan.SetCVar(CVars.ThreadParallelCount, workers);
                server.CfgMan.SetCVar(CVars.NetPVS, true);
                server.CfgMan.SetCVar(CVars.NetPvsAsync, true);
                server.ResolveDependency<IRobustRandom>().SetSeed(240);
                var em = server.EntMan;
                trace = em.System<ReconstructionSystem>();
                Assert.That(trace.Journal, Is.Null, "The benchmark must never write to a configured production archive.");
                var loader = em.System<MapLoaderSystem>();
                var maps = em.System<SharedMapSystem>();
                var transforms = em.System<SharedTransformSystem>();
                var inventory = em.System<InventorySystem>();
                var containers = em.System<SharedContainerSystem>();
                var guns = em.System<GunSystem>();
                for (var side = 0; side < grids; side++)
                {
                    Assert.That(loader.TryLoadGrid(map.MapId, new ResPath("/Maps/_Mono/POI/hokkaido.yml"),
                        out var grid, offset: new Vector2(1676 + 400 * (side % 16), 5505 + 400 * (side / 16))), Is.True);
                    var (uid, gridComp) = grid!.Value;
                    em.EnsureComponent<CleanupImmuneComponent>(uid);
                    var free = new List<Vector2>();
                    foreach (var tile in maps.GetAllTiles(uid, gridComp))
                    {
                        var anchored = maps.GetAnchoredEntities(uid, gridComp, tile.GridIndices);
                        if (!anchored.MoveNext())
                            free.Add(new Vector2(tile.GridIndices.X + 0.5f, tile.GridIndices.Y + 0.5f));
                    }
                    free.Sort((a, b) => a.X == b.X ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
                    var first = side * count / grids;
                    var size = (side + 1) * count / grids - first;
                    Assert.That(free.Count, Is.GreaterThanOrEqualTo(size));
                    for (var j = 0; j < size; j++)
                    {
                        var i = first + j;
                        origins[i] = new EntityCoordinates(uid, free[j * free.Count / size]);
                        bodies[i] = em.SpawnAttachedTo("MobHuman", origins[i]);
                        server.PlayerMan.SetAttachedEntity(sessions[i], bodies[i]);
                        bags[i] = em.SpawnAttachedTo("ClothingBackpack", origins[i]);
                        pens[i] = em.SpawnAttachedTo("Pen", origins[i]);
                        Assert.That(inventory.TryEquip(bodies[i], bags[i], "back", force: true), Is.True);
                        destinations[i] = em.GetComponent<StorageComponent>(bags[i]).Container;
                        Assert.That(containers.Insert(pens[i], destinations[i]), Is.True);
                    }
                }
                // A fixed firing range outside the crew area prevents progressive damage
                // to the measured world. This drives server raycasts and the shot pipeline.
                var range = new EntityCoordinates(map.MapUid, 1800, 4600);
                var gun = em.SpawnAttachedTo("WeaponLaserPistolNF", range);
                var weapon = em.GetComponent<GunComponent>(gun);
                var host = server.ResolveDependency<IBaseServer>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                loop = host.GetType().GetField("_mainLoop", flags)!.GetValue(host)!;
                var timing = host.GetType().GetField("_tickTiming", flags)!.GetValue(host)!;
                var start = timing.GetType().GetField("_start", flags)!;
                var players = timing.GetType().GetField("_players", flags)!;
                tick = loop.GetType().GetEvent("Tick")!;
                capture = (_, _) =>
                {
                    if (step >= ticks) return;
                    for (var i = 0; i < count; i++)
                        transforms.SetLocalPosition(bodies[i], origins[i].Position + new Vector2(0.18f * MathF.Sin((step + i) * 0.2f), 0));
                    for (var n = 0; n < transfers; n++)
                    {
                        var i = ((step + Math.Max(preheat, warmup)) * transfers + n) % count;
                        var dest = targets[i] ? i : (i + 1) % count;
                        if (!containers.Insert(pens[i], destinations[dest]))
                            failures++;
                        else
                        {
                            targets[i] = !targets[i];
                            if (step >= 0) changed++;
                        }
                    }
                    // Repeated creation and removal exercise the live ECS hooks, independently
                    // of the map loading and the baseline scan before the measured interval.
                    if (burst > 0 && step % 50 == 0)
                    {
                        for (var n = 0; n < burst; n++)
                        {
                            var at = range.Offset(new Vector2(n % 64, 32 + n / 64));
                            em.QueueDeleteEntity(em.SpawnAttachedTo("Pen", at));
                        }
                    }
                    if (fireInterval > 0 && step % fireInterval == 0)
                    {
                        var ray = em.SpawnAttachedTo("RedLaser", range);
                        guns.Shoot(gun, weapon, ray, range, range.Offset(Vector2.UnitX * 8), out _, gun);
                        if (step >= 0) fires++;
                    }
                    if (step >= 0)
                    {
                        samples[step] = Stopwatch.GetElapsedTime((long)start.GetValue(timing)!).TotalMilliseconds;
                        if ((int)players.GetValue(timing)! != count || trace.Enabled != enabled)
                            inactive++;
                        if (journal != null)
                            peakQueue = Math.Max(peakQueue, journal.Backlog);
                    }
                    step++;
                };
                tick.AddEventHandler(loop, capture);
            });

            // Exclude initial world settling, JIT and PVS population from the first control.
            if (preheat > 0)
            {
                step = -preheat;
                await server.WaitRunTicks(preheat);
                Assert.That(failures, Is.Zero);
            }
            for (var run = 0; run < pairs * 2; run++)
            {
                enabled = run % 4 is 1 or 2;
                step = -warmup;
                changed = fires = failures = inactive = peakQueue = 0;
                await server.WaitAssertion(() =>
                {
                    if (enabled)
                    {
                        trace.StartRecording(directory.FullName, run + 1, () => true);
                        journal = trace.Journal;
                        foreach (var body in bodies) trace.Observe(body);
                    }
                    Assert.That(trace.Enabled, Is.EqualTo(enabled));
                });
                await server.WaitRunTicks(warmup);
                using var stop = new CancellationTokenSource();
                var reading = enabled && viewMs != 0;
                var round = run + 1;
                var viewer = reading
                    ? Task.Run(() => ReadLive(journal, round, (int)bodies[0], viewMs, stop.Token))
                    : Task.FromResult(default(ViewStats));
                var allocated = GC.GetTotalAllocatedBytes(true);
                var paused = GC.GetTotalPauseDuration();
                var wall = Stopwatch.GetTimestamp();
                double wallMs, pauseMs;
                long allocatedBytes;
                ViewStats view;
                try
                {
                    await server.WaitRunTicks(ticks);
                    wallMs = Stopwatch.GetElapsedTime(wall).TotalMilliseconds;
                    pauseMs = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
                    allocatedBytes = GC.GetTotalAllocatedBytes(true) - allocated;
                }
                finally
                {
                    stop.Cancel();
                    view = await viewer;
                }
                if (reading)
                {
                    Assert.That(view.Frames, Is.Positive, "No live frames during the measured interval.");
                    Assert.That(view.MaxMarkers, Is.Positive, "The viewer never resolved the player area.");
                    Assert.That(view.TotalPacketBytes, Is.Positive);
                }
                Assert.That(step, Is.EqualTo(ticks));
                Assert.That(changed, Is.EqualTo(transfers * ticks));
                Assert.That(failures, Is.Zero);
                Assert.That(inactive, Is.Zero);
                Assert.That(samples, Is.All.GreaterThan(0));
                long bytes = 0;
                if (enabled)
                {
                    await server.WaitPost(trace.StopRecording);
                    await journal.Completion.WaitAsync(TimeSpan.FromSeconds(30));
                    var prefix = Path.GetFileName(TraceArchive.FileName(directory.FullName, round));
                    bytes = directory.EnumerateFiles(prefix + "*").Sum(file => file.Length);
                    maxQueue = Math.Max(maxQueue, peakQueue);
                    totalLost += journal.Lost;
                    totalWritten += journal.Written;
                    Assert.That(journal.Fault, Is.Empty);
                    Assert.That(journal.Paused, Is.False);
                    Assert.That(journal.Pauses, Is.Zero);
                    Assert.That(journal.Lost, Is.Zero);
                    Assert.That(journal.Written, Is.GreaterThanOrEqualTo(changed * 2));
                }
                (enabled ? on : off).AddRange(samples);
                TestContext.Out.WriteLine("RECON_PASS " + JsonSerializer.Serialize(new
                {
                    run, enabled, count, grids, workers, preheat, warmup, ticks, changed, fires, wallMs, viewMs, view,
                    meanMs = samples.Average(), p99Ms = P99(samples), throughputTps = ticks * 1000 / wallMs,
                    pauseMs, allocatedBytes, peakQueue, lost = journal?.Lost ?? 0, written = journal?.Written ?? 0, bytes,
                }));
                journal = null;
            }
            deltaMeanMs = on.Average() - off.Average();
            deltaP99Ms = P99(on) - P99(off);
            TestContext.Out.WriteLine("RECON_PAIRED " + JsonSerializer.Serialize(new
            {
                count, grids, pairs, viewMs, transfers, fireInterval, burst, samples = off.Count, offMeanMs = off.Average(), onMeanMs = on.Average(),
                offP99Ms = P99(off), onP99Ms = P99(on), deltaMeanMs, deltaP99Ms,
                peakQueue = maxQueue, lost = totalLost, written = totalWritten,
                directoryBytes = directory.EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length),
                withinBudget = deltaMeanMs <= 0.15 && deltaP99Ms <= 0.5,
            }));
        }
        finally
        {
            await server.WaitPost(() =>
            {
                if (capture != null) tick.RemoveEventHandler(loop, capture);
                if (journal != null && trace.Journal != null) trace.StopRecording();
            });
            if (journal != null) await journal.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            directory.Delete(recursive: true);
        }
        await pair.CleanReturnAsync();
        if (Environment.GetEnvironmentVariable("DL_RECON_LOAD_STRICT") == "1")
        {
            Assert.That(deltaMeanMs, Is.LessThanOrEqualTo(0.15));
            Assert.That(deltaP99Ms, Is.LessThanOrEqualTo(0.5));
        }
    }
}
