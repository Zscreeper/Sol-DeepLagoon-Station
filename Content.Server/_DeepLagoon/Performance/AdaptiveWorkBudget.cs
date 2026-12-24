using System.Diagnostics;

namespace Content.Server._DeepLagoon.Performance;

public enum AdaptiveWorkKind { Generation, NpcPlanning, MapDeletion, Appraisal, CleanupManager, LostFound }

/// <summary>
/// Shared tick-thread deadline for cooperative background work. Each lane owns a
/// small reservation so an earlier queue cannot consume every later queue's slice.
/// Atomic ECS callbacks cannot be preempted; their real overrun is charged, logged
/// by callers where appropriate, and never converted into catch-up work.
/// </summary>
public sealed class AdaptiveWorkBudget(Func<long>? timestamp = null)
{
    private readonly Func<long> _timestamp = timestamp ?? Stopwatch.GetTimestamp;
    // Keep generation and retirement at 1/4 each. The two small maintenance
    // reservations come from planning and appraisal, not from extra tick time.
    private static readonly int[] Shares = [4, 3, 4, 3, 1, 1];
    private static readonly AdaptiveWorkKind[] ProgressOrder =
    [
        AdaptiveWorkKind.Generation, AdaptiveWorkKind.NpcPlanning,
        AdaptiveWorkKind.MapDeletion, AdaptiveWorkKind.CleanupManager,
        AdaptiveWorkKind.Generation, AdaptiveWorkKind.Appraisal,
        AdaptiveWorkKind.MapDeletion, AdaptiveWorkKind.LostFound,
    ];
    private readonly long[] _spent = new long[Shares.Length];
    private readonly bool[] _running = new bool[Shares.Length];
    private readonly double[] _sliceSeconds = new double[Shares.Length];
    private long _sequence;
    private long _allowance, _used, _tickDeadline;
    private bool _enabled;
    public double PreviousMilliseconds { get; private set; }
    public double UsedMilliseconds => _used * 1000.0 / Stopwatch.Frequency;
    public double BudgetMilliseconds => _allowance * 1000.0 / Stopwatch.Frequency;
    public int Deferred { get; private set; }
    // Keep normal one-step progress independent of this condition. Extra grid
    // finalizations also need real headroom in the current simulation tick,
    // even if adaptive throttling is disabled or its trailing average is low.
    internal bool HasBatchHeadroom => _tickDeadline - _timestamp() > Stopwatch.Frequency / 500;

    public void Begin(bool enabled, double factor, double measuredTickMs)
    {
        PreviousMilliseconds = UsedMilliseconds;
        _sequence++;
        _enabled = enabled;
        Array.Clear(_spent); Array.Clear(_running); Array.Clear(_sliceSeconds); _used = 0; Deferred = 0;
        // Remove the previous background share when estimating the core workload.
        // Retain a bounded progress allowance during sustained overload: retired
        // maps and admitted generation jobs must not starve for a whole round.
        var core = Math.Max(0, measuredTickMs - PreviousMilliseconds);
        var milliseconds = Math.Min(4 * factor, Math.Max(.5, 1000.0 / 30 - core - 2));
        _allowance = Math.Max(1, (long)(milliseconds * Stopwatch.Frequency / 1000));
        _tickDeadline = _timestamp() + Stopwatch.Frequency / 30;
    }

    public Slice Acquire(AdaptiveWorkKind kind, double normalSeconds)
    {
        var index = (int)kind;
        var start = _timestamp();
        if (_running[index]) throw new InvalidOperationException("Background lane cannot be re-entered");
        var requested = (long)(normalSeconds * Stopwatch.Frequency);
        var available = !_enabled ? requested : Math.Min(requested,
            Math.Min(_allowance - _used, Math.Min(_allowance * Shares[index] / 16 - _spent[index], _tickDeadline - start)));
        // Even when core simulation has already overrun this tick, give one lane
        // a rotating 0.1 ms progress slice. Generation and retirement keep
        // their four-tick cadence. Other lanes get a turn every eight ticks.
        if (_enabled && available <= 0 && _spent[index] == 0 && ProgressOrder[_sequence % ProgressOrder.Length] == kind)
            available = Math.Min(requested, Math.Max(1, Stopwatch.Frequency / 10000));
        if (available <= 0) { Deferred++; return default; }
        _running[index] = true;
        _sliceSeconds[index] = available / (double)Stopwatch.Frequency;
        return new Slice(this, index, start, available);
    }

    public double SliceSeconds(AdaptiveWorkKind kind) => _sliceSeconds[(int)kind];

    private void Complete(int kind, long start)
    {
        var elapsed = Math.Max(0, _timestamp() - start);
        _spent[kind] += elapsed; _used += elapsed; _running[kind] = false;
        _sliceSeconds[kind] = 0;
    }

    public readonly struct Slice : IDisposable
    {
        private readonly AdaptiveWorkBudget? _owner;
        private readonly int _kind;
        private readonly long _start, _ticks;
        public long Deadline => _start + _ticks;
        public double Seconds => _ticks / (double)Stopwatch.Frequency;
        public bool Granted => _owner != null;
        internal Slice(AdaptiveWorkBudget owner, int kind, long start, long ticks)
        { _owner = owner; _kind = kind; _start = start; _ticks = ticks; }
        public void Dispose() => _owner?.Complete(_kind, _start);
    }
}
