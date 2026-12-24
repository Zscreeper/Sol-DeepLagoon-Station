using System.Linq;
using Content.Shared._DeepLagoon.Performance;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AdminCleanupSystem
{
    // An evicted snapshot may still be waiting for its last minute of samples.
    // Keep only the minute boundary and text, never the entities or session.
    private readonly Dictionary<int, (double End, string Before)> _waitingComparisons = [];

    private void BeginMeasurement(Operation job)
    {
        _monitor.WatchCleanup(true);
        job.Started = _monitor.CleanupTime;
        job.Submitted = job.Finished = 0;
        job.Before = Minute(_monitor.CleanupSamples, job.Started - 60, job.Started);
        job.After = "";
    }

    private void EndSubmission(Operation job)
    {
        if (job.Started <= 0 || job.Submitted > 0) return;
        job.Submitted = _monitor.CleanupTime;
        CheckPending(job);
    }

    private void CheckPending(Operation job)
    {
        foreach (var target in job.Pending.ToArray())
        {
            // The hull can already be gone while the retirement queue is
            // still returning cargo or arming its final expiry timers.
            if (_deletion.IsPending(target.Retirement ?? target.Uid)) continue;
            if (!Exists(target.Uid))
            {
                target.State = "DELETED";
                job.Confirmed++;
                job.Pending.Remove(target);
            }
            else if (!EntityManager.IsQueuedForDeletion(target.Uid) && !TerminatingOrDeleted(target.Uid))
            {
                target.Retirement = null;
                target.QueuedForDeletion = false;
                Skip(job, target, "удаление отменено очередью");
                job.Pending.Remove(target);
            }
        }
        if (job.Pending.Count == 0 && job.Submitted > 0 && job.Finished == 0)
            job.Finished = _monitor.CleanupTime;
    }

    private void UpdateMeasurements()
    {
        var now = _monitor.CleanupTime;
        foreach (var job in _operations.Values)
        {
            if (job.Pending.Count > 0) CheckPending(job);
            if (job.After.Length == 0 && job.Finished > 0 && now >= job.Finished + 60)
                job.After = Minute(_monitor.CleanupSamples, job.Finished, job.Finished + 60);
        }
        foreach (var (index, pending) in _waitingComparisons.ToArray())
        {
            if (now < pending.End + 60) continue;
            var after = Minute(_monitor.CleanupSamples, pending.End, pending.End + 60);
            _archive[index] = _archive[index] with { Comparison = Comparison(pending.Before, after) };
            _waitingComparisons.Remove(index);
        }
        RefreshSampling();
    }

    internal static string Minute(IEnumerable<PerformanceMonitorSample> source, double from, double until)
    {
        // A TPS interval that crosses the operation cannot be attributed to either side.
        var samples = source.Where(s => s.Time <= until && s.Time - s.WindowSeconds >= from - .001 &&
            s.WindowSeconds > 0).ToArray();
        var duration = samples.Sum(s => s.WindowSeconds);
        if (duration < 45) return "нет свежих данных";
        var tps = samples.Sum(s => s.Tps * s.WindowSeconds) / duration;
        // The monitor can publish the very same phase report on several successive samples.
        // Count each report once and reject windows crossing the action or its queue tail.
        var phases = samples.Where(s => s.SummaryAgeSeconds >= 0 && s.SummaryWindowSeconds > 0 &&
                s.Time - s.SummaryAgeSeconds - s.SummaryWindowSeconds >= from - .01)
            .DistinctBy(s => Math.Round(s.Time - s.SummaryAgeSeconds, 1)).ToArray();
        string Average(Func<PerformanceMonitorSample, double?> select)
        {
            var values = phases.Where(s => select(s) != null).ToArray();
            var span = values.Sum(s => s.SummaryWindowSeconds);
            return span > 0 ? (values.Sum(s => select(s)!.Value * s.SummaryWindowSeconds) / span).ToString("F1") : "—";
        }
        var online = samples.Where(s => s.Online >= 0).Select(s => (double?) s.Online).Average();
        return $"TPS {tps:F1} · тик {Average(s => s.TickMs)} · физика {Average(s => s.PhysicsMs)} · PVS {Average(s => s.GameStateMs)} мс" +
            $" · GC {samples.Sum(s => s.GcPauseMs):F0} мс · онлайн {online?.ToString("F0") ?? "—"}";
    }

    private static string Comparison(string before, string after) =>
        $"До: {before}\nПосле: {(after == "" ? "идёт замер…" : after)}";

    private void Archive(Operation job)
    {
        if (job.Finished > 0 && job.After.Length == 0)
            _waitingComparisons.Add(_archive.Count, (job.Finished, job.Before));
        _archive.Add(Summary(job) with { HasDetails = false });
    }
}
