using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Database;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Prometheus;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogManager
{
    private const int MaxRoundsCached = 3;
    private const int LogListInitialSize = 30_000;
    private const int MaxLogsPerCachedRound = 50_000;
    private const long MaxBytesPerCachedRound = 32L * 1024 * 1024;

    private readonly int _logTypes = Enum.GetValues<LogType>().Length;

    // AdminLogsEui searches on worker threads while new logs arrive on the simulation thread.
    private readonly object _cacheGate = new();
    private readonly Dictionary<int, List<SharedAdminLog>> _roundsLogCache = new(MaxRoundsCached);
    private readonly Dictionary<int, long> _roundsLogCacheBytes = new(MaxRoundsCached);
    private readonly Queue<int> _roundsLogCacheQueue = new();

    private static readonly Gauge CacheRoundCount = Metrics.CreateGauge(
        "admin_logs_cache_round_count",
        "How many rounds are in cache.");

    private static readonly Gauge CacheLogCount = Metrics.CreateGauge(
        "admin_logs_cache_log_count",
        "How many logs are in cache.");

    // TODO ADMIN LOGS cache previous {MaxRoundsCached} rounds on startup
    public void CacheNewRound()
    {
        lock (_cacheGate) CacheNewRoundLocked();
    }

    private void CacheNewRoundLocked()
    {
        List<SharedAdminLog>? list = null;

        _roundsLogCacheQueue.Enqueue(_currentRoundId);
        if (_roundsLogCacheQueue.Count > MaxRoundsCached)
        {
            var oldestRound = _roundsLogCacheQueue.Dequeue();
            _roundsLogCacheBytes.Remove(oldestRound);
            if (_roundsLogCache.Remove(oldestRound, out var oldestList))
            {
                list = oldestList;
                list.Clear();
            }
        }

        list ??= new List<SharedAdminLog>(LogListInitialSize);

        _roundsLogCache.Add(_currentRoundId, list);
        _roundsLogCacheBytes[_currentRoundId] = 0;
        CacheRoundCount.Set(_roundsLogCache.Count);
        CacheLogCount.Set(0);
    }

    private void CacheLog(AdminLog log)
    {
        lock (_cacheGate)
        {
            if (!_roundsLogCache.ContainsKey(_currentRoundId))
                return;
            var players = log.Players.Select(player => player.PlayerUserId).ToArray();
            CacheLogLocked(new SharedAdminLog(log.Id, log.Type, log.Impact, log.Date, log.Message, players));
        }
    }

    private void CacheLog(SharedAdminLog log)
    {
        lock (_cacheGate) CacheLogLocked(log);
    }

    private void CacheLogLocked(SharedAdminLog log)
    {
        if (!_roundsLogCache.TryGetValue(_currentRoundId, out var cache))
            return;

        // A cached round must be complete. Once it exceeds either budget, release the
        // entire cache and use the durable database; a partial cache would hide old logs.
        var bytes = _roundsLogCacheBytes.GetValueOrDefault(_currentRoundId)
            + 96L + 2L * log.Message.Length + 16L * log.Players.Length;
        if (cache.Count >= MaxLogsPerCachedRound || bytes > MaxBytesPerCachedRound)
        {
            _roundsLogCache.Remove(_currentRoundId);
            _roundsLogCacheBytes.Remove(_currentRoundId);
            CacheRoundCount.Set(_roundsLogCache.Count);
            CacheLogCount.Set(0);
            return;
        }

        cache.Add(log);
        _roundsLogCacheBytes[_currentRoundId] = bytes;
        CacheLogCount.Set(cache.Count);
    }

    private void CacheLogs(IEnumerable<SharedAdminLog> logs)
    {
        lock (_cacheGate)
        {
            foreach (var log in logs)
            {
                CacheLogLocked(log);
                if (!_roundsLogCache.ContainsKey(_currentRoundId))
                    break;
            }
        }
    }

    public void CollectMemoryDiagnostics(Action<string, long> add)
    {
        lock (_cacheGate)
        {
            add("admin_logs.cached_rounds", _roundsLogCache.Count);
            add("admin_logs.cached_records", _roundsLogCache.Values.Sum(cache => (long) cache.Count));
            add("admin_logs.cache_estimated_bytes", _roundsLogCacheBytes.Values.Sum());
        }
        add("admin_logs.queued", _logQueue.Count);
        add("admin_logs.pre_round_queued", _preRoundLogQueue.Count);
    }

    private bool TryGetCache(int roundId, [NotNullWhen(true)] out List<SharedAdminLog>? cache)
    {
        return _roundsLogCache.TryGetValue(roundId, out cache);
    }

    private bool TrySearchCache(LogFilter? filter, [NotNullWhen(true)] out List<SharedAdminLog>? results)
    {
        lock (_cacheGate) return TrySearchCacheLocked(filter, out results);
    }

    private bool TrySearchCacheLocked(LogFilter? filter, [NotNullWhen(true)] out List<SharedAdminLog>? results)
    {
        if (filter?.Round == null || !TryGetCache(filter.Round.Value, out var cache))
        {
            results = null;
            return false;
        }

        // TODO ADMIN LOGS a better heuristic than linq spaghetti
        var query = cache.AsEnumerable();

        query = filter.DateOrder switch
        {
            DateOrder.Ascending => query,
            DateOrder.Descending => query.Reverse(),
            _ => throw new ArgumentOutOfRangeException(nameof(filter),
                $"Unknown {nameof(DateOrder)} value {filter.DateOrder}")
        };

        if (filter.Search != null)
        {
            query = query.Where(log => log.Message.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.Types != null && filter.Types.Count != _logTypes)
        {
            query = query.Where(log => filter.Types.Contains(log.Type));
        }

        if (filter.Impacts != null)
        {
            query = query.Where(log => filter.Impacts.Contains(log.Impact));
        }

        if (filter.Before != null)
        {
            query = query.Where(log => log.Date < filter.Before);
        }

        if (filter.After != null)
        {
            query = query.Where(log => log.Date > filter.After);
        }

        if (filter.IncludePlayers)
        {
            if (filter.AnyPlayers != null)
            {
                query = query.Where(log =>
                    filter.AnyPlayers.Any(filterPlayer => log.Players.Contains(filterPlayer)) ||
                    log.Players.Length == 0 && filter.IncludeNonPlayers);
            }

            if (filter.AllPlayers != null)
            {
                query = query.Where(log =>
                    filter.AllPlayers.All(filterPlayer => log.Players.Contains(filterPlayer)) ||
                    log.Players.Length == 0 && filter.IncludeNonPlayers);
            }
        }
        else
        {
            query = query.Where(log => log.Players.Length == 0);
        }

        if (filter.LastLogId is { } cursor)
            query = filter.DateOrder == DateOrder.Descending
                ? query.Where(log => log.Id < cursor)
                : query.Where(log => log.Id > cursor);
        else if (filter.LogsSent != 0)
            query = query.Skip(filter.LogsSent);

        if (filter.Limit != null)
        {
            query = query.Take(filter.Limit.Value);
        }

        // TODO ADMIN LOGS array pool
        results = query.ToList();
        return true;
    }
}
