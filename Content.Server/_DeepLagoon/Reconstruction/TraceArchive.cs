using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Content.Shared._DeepLagoon.Reconstruction;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.Reconstruction;

/// <summary>Single producer on the tick thread, bounded storage. No writer task ever reads a live entity.</summary>
public sealed class TraceArchive : IAsyncDisposable
{
    internal sealed class Page
    {
        public readonly TraceFact[] Rows = new TraceFact[1024];
        public int Used, Round, Chars;
        public long End;
    }

    private readonly ConcurrentQueue<Page> _pool = new();
    private readonly Channel<Page> _queue;
    private readonly Task _writer;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _root;
    private readonly long _limit;
    private readonly Func<bool>? _reserveCheck;
    private Page? _page;
    private long _lost, _committed, _committedAt, _pauseAt, _last, _bytes, _pauses;
    private volatile string _fault = "";
    private int _paused;
    public long Lost => Interlocked.Read(ref _lost);
    public long Pauses => Interlocked.Read(ref _pauses);
    public long LastCommitted => Interlocked.Read(ref _committedAt);
    public long Written => Interlocked.Read(ref _committed);
    public long Bytes => Interlocked.Read(ref _bytes);
    public bool Paused => Volatile.Read(ref _paused) != 0;
    public string Fault => _fault;
    public int Backlog => _queue.Reader.Count;
    public string Root => _root;
    public Task Completion => _writer;

    public TraceArchive(string root, long limit = 50_000_000_000L, int capacity = 64, Func<bool>? reserveCheck = null)
    {
        _root = Path.GetFullPath(root);
        _limit = limit;
        _reserveCheck = reserveCheck;
        _queue = Channel.CreateBounded<Page>(new BoundedChannelOptions(capacity)
        { SingleWriter = true, SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        for (var i = 0; i <= capacity; i++) _pool.Enqueue(new());
        _writer = Task.Run(Run);
    }

    public bool TryWrite(int round, in TraceFact row)
    {
        if (Paused || round <= 0) return false;
        if (_page != null && _page.Round != round)
        {
            Flush();
            if (_page != null) return false;
        }
        if (_page == null)
        {
            if (!_pool.TryDequeue(out _page)) { Pause(row.Time); return false; }
            _page.Round = round;
        }
        _page.Rows[_page.Used++] = row;
        _page.End = _last = row.Time;
        _page.Chars += row.Detail?.Length ?? 0;
        if (_page.Used == _page.Rows.Length || _page.Chars >= 131072) Flush();
        return !Paused;
    }

    private void Pause(long at)
    {
        Interlocked.CompareExchange(ref _pauseAt, at, 0);
        if (Interlocked.Exchange(ref _paused, 1)==0) Interlocked.Increment(ref _pauses);
    }

    public bool Resume(int round, long now, uint tick)
    {
        if (!Paused || _fault.Length > 0 || _pool.Count < 2) return false;
        if (_page != null) { Flush(); if (_page != null) return false; }
        var start = Interlocked.Exchange(ref _pauseAt, 0);
        Volatile.Write(ref _paused, 0);
        return TryWrite(round, new(start, tick, TraceKind.Gap, Detail: "Запись приостановлена")) &&
               TryWrite(round, new(now, tick, TraceKind.Resume, Detail: "Восстановление состояния"));
    }

    public void Flush()
    {
        if (_page == null) return;
        if (!_queue.Writer.TryWrite(_page)) { Pause(_last); return; }
        _page = null;
    }
    public void Complete()
    {
        Flush();
        if (_page != null) { Interlocked.Add(ref _lost, _page.Used); _page = null; }
        _queue.Writer.TryComplete();
        _stop.CancelAfter(TimeSpan.FromSeconds(15));
    }
    public async ValueTask DisposeAsync()
    {
        Complete();
        await _writer.ConfigureAwait(false);
        _stop.Dispose();
    }

    public static string FileName(string root, int round) => Path.Combine(root, $"trace-{round:D8}.db");

    internal static SqliteConnection Open(string path, bool write)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false, Mode = write ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly,
            DefaultTimeout = 2,
        }.ToString());
        try
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA application_id";
            const long archiveId = 0x444C5250; // DLRP
            var owner = (long)cmd.ExecuteScalar()!;
            if (owner != archiveId)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sqlite_schema";
                if (!write || owner != 0 || (long)cmd.ExecuteScalar()! != 0)
                    throw new InvalidDataException("Файл не является архивом реконструкции.");
                cmd.CommandText = $"PRAGMA auto_vacuum=INCREMENTAL; PRAGMA application_id={archiveId}";
                cmd.ExecuteNonQuery();
            }
            cmd.CommandText = write ? """
                PRAGMA auto_vacuum=INCREMENTAL; PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;
                PRAGMA wal_autocheckpoint=1024; PRAGMA user_version=1;
                CREATE TABLE IF NOT EXISTS blocks(id INTEGER PRIMARY KEY, first INTEGER, last INTEGER, data BLOB, path BLOB, reduced INTEGER DEFAULT 0);
                CREATE INDEX IF NOT EXISTS time_idx ON blocks(last);
                CREATE INDEX IF NOT EXISTS removable_paths ON blocks(id) WHERE path IS NOT NULL;
                CREATE TABLE IF NOT EXISTS snapshots(block INTEGER PRIMARY KEY, at INTEGER, data BLOB);
                CREATE TABLE IF NOT EXISTS areas(map INTEGER,x INTEGER,y INTEGER,block INTEGER,PRIMARY KEY(map,x,y,block)) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS refs(entity INTEGER,block INTEGER,PRIMARY KEY(entity,block)) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS names(entity INTEGER PRIMARY KEY,name TEXT,account TEXT,at INTEGER,search TEXT);
                CREATE INDEX IF NOT EXISTS user_idx ON names(account);
                CREATE TABLE IF NOT EXISTS aliases(a INTEGER,b INTEGER,PRIMARY KEY(a,b)) WITHOUT ROWID;
                CREATE INDEX IF NOT EXISTS alias_reverse ON aliases(b);
                """ : "PRAGMA query_only=ON;";
            cmd.ExecuteNonQuery();
            if (write)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('names') WHERE name='prototype'";
                if ((long)cmd.ExecuteScalar()! == 0)
                {
                    cmd.CommandText = "ALTER TABLE names ADD COLUMN prototype TEXT; ALTER TABLE names ADD COLUMN shape INTEGER;";
                    cmd.ExecuteNonQuery();
                }
            }
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private bool Reserve()
    {
        if (_reserveCheck != null) return _reserveCheck();
        return HasSpace(_root);
    }

    internal static bool HasSpace(string root)
    {
        var drive = DriveInfo.GetDrives().Where(d => d.IsReady &&
            (root + Path.DirectorySeparatorChar).StartsWith(d.RootDirectory.FullName.TrimEnd(Path.DirectorySeparatorChar) +
                Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            .MaxBy(d => d.Name.Length);
        return drive != null && drive.AvailableFreeSpace > drive.TotalSize * .15 + 64_000_000L;
    }

    private async Task Run()
    {
        SqliteConnection? db = null;
        var round = -1;
        var checkpoint = 0L;
        var nextMaintenance = 0L;
        var world = new TraceWorld();
        try
        {
            await foreach (var page in _queue.Reader.ReadAllAsync(_stop.Token).ConfigureAwait(false))
            {
                while (true)
                {
                    try
                    {
                        if (round != page.Round || db == null)
                        {
                            db?.Dispose(); db = null;
                            if (!Directory.Exists(_root)) throw new IOException("Отсутствует каталог архива");
                            if (!Reserve()) throw new IOException("Резерв HDD");
                            db = Open(FileName(_root, page.Round), true);
                            round = page.Round; checkpoint = nextMaintenance = 0;
                            world = new();
                            TraceReader.Restore(db, world, long.MaxValue);
                        }
                        if (page.End >= nextMaintenance)
                        {
                            Maintain(db, round);
                            if (!Reserve()) throw new IOException("Резерв HDD");
                            nextMaintenance = page.End + 15000;
                        }
                        var save = page.End >= checkpoint && checkpoint > 0;
                        Store(db, page, world, save);
                        if (checkpoint == 0 || save) checkpoint = page.End + 1800000;
                        Interlocked.Add(ref _committed, page.Used);
                        Interlocked.Exchange(ref _committedAt, page.End);
                        _fault = "";
                        break;
                    }
                    catch (Exception e)
                    {
                        _fault = e is IOException ? "HDD недоступен или достигнут резерв 15%" : e.GetType().Name;
                        Pause(page.Rows[0].Time);
                        db?.Dispose(); db = null;
                        if (_queue.Reader.Completion.IsCompleted || _stop.IsCancellationRequested)
                        { Interlocked.Add(ref _lost, page.Used); return; }
                        await Task.Delay(3000, _stop.Token).ConfigureAwait(false);
                    }
                }
                Array.Clear(page.Rows, 0, page.Used); page.Used = page.Chars = 0;
                _pool.Enqueue(page);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally { db?.Dispose(); }
    }

    private static void Store(SqliteConnection db, Page page, TraceWorld world, bool snapshot)
    {
        var rows = new ArraySegment<TraceFact>(page.Rows, 0, page.Used);
        var first = rows[0].Time;
        var refs = new HashSet<long>();
        var areas = new HashSet<(int Map, int X, int Y)>();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO blocks(first,last,data,path) VALUES($a,$b,$d,$p); SELECT last_insert_rowid()";
        cmd.Parameters.AddWithValue("$a", first); cmd.Parameters.AddWithValue("$b", page.End);
        cmd.Parameters.AddWithValue("$d", TraceCodec.Encode(rows.Where(r => !r.Path), first));
        cmd.Parameters.AddWithValue("$p", rows.Any(r => r.Path) ? TraceCodec.Encode(rows.Select((r, i) => r with { Count = i }).Where(r => r.Path), first) : DBNull.Value);
        var block = (long)cmd.ExecuteScalar()!;
        cmd.Parameters.Clear();
        cmd.CommandText = """
            INSERT INTO names(entity,name,account,at,search,prototype,shape) VALUES($e,$n,$u,$t,$s,$p,$k)
            ON CONFLICT(entity) DO UPDATE SET prototype=coalesce(excluded.prototype,prototype),
                shape=coalesce(excluded.shape,shape),name=coalesce(excluded.name,name),account=coalesce(excluded.account,account),search=CASE WHEN instr(search,excluded.search)>0 THEN search ELSE substr(search || ' ' || excluded.search,1,512) END;
            """;
        var search = cmd.Parameters.Add("$s", SqliteType.Text);
        var e = cmd.Parameters.Add("$e", SqliteType.Integer); var n = cmd.Parameters.Add("$n", SqliteType.Text);
        var u = cmd.Parameters.Add("$u", SqliteType.Text); var t = cmd.Parameters.Add("$t", SqliteType.Integer);
        var proto = cmd.Parameters.Add("$p", SqliteType.Text);
        var shape = cmd.Parameters.Add("$k", SqliteType.Integer);
        cmd.Prepare();
        foreach (var r in rows)
        {
            if (r.State) world.Apply(r);
            if (r.Path || r.Geometry) continue;
            if (r.WorldEvent) areas.Add((r.Map, TraceFact.Region(r.X), TraceFact.Region(r.Y)));
            if (r.Kind is TraceKind.Gap or TraceKind.Resume) refs.Add(0);
            if (r.Subject > 0) refs.Add(r.Subject);
            if (r.Actor > 0) refs.Add(r.Actor);
            if (r.TargetEntity > 0) refs.Add(r.TargetEntity);
            if (r.SourceEntity > 0) refs.Add(r.SourceEntity);
            // Positive keys are ECS ids, negative keys are operation groups.
            if (r.Link > 0) refs.Add(-r.Link);
            if (r.Related > 0) refs.Add(-r.Related);
            if (r.Kind is TraceKind.Spawn or TraceKind.Grid or TraceKind.Attach)
            {
                proto.Value = (object?)r.Prototype ?? DBNull.Value;
                shape.Value = r.Kind == TraceKind.Attach ? DBNull.Value : r.Count;
                search.Value = (r.Detail ?? "").ToLowerInvariant();
                e.Value = r.Subject; n.Value = r.Kind == TraceKind.Attach ? DBNull.Value : (object?)r.Detail ?? DBNull.Value;
                u.Value = r.User == default ? DBNull.Value : r.User.ToString("N"); t.Value = r.Time;
                cmd.ExecuteNonQuery();
            }
            if (r.Kind == TraceKind.Alias && r.Subject > 0 && r.Target > 0)
            {
                using var alias = db.CreateCommand(); alias.Transaction = tx;
                alias.CommandText = "INSERT OR IGNORE INTO aliases VALUES($a,$b)";
                alias.Parameters.AddWithValue("$a", r.Subject); alias.Parameters.AddWithValue("$b", r.Target);
                alias.ExecuteNonQuery();
            }
        }
        cmd.Parameters.Clear();
        cmd.CommandText = "INSERT INTO refs VALUES($e,$b)";
        cmd.Parameters.AddWithValue("$b", block); e = cmd.Parameters.Add("$e", SqliteType.Integer); cmd.Prepare();
        foreach (var id in refs) { e.Value = id; cmd.ExecuteNonQuery(); }
        if (areas.Count > 0)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO areas VALUES($m,$x,$y,$b)";
            cmd.Parameters.AddWithValue("$b", block);
            var map = cmd.Parameters.Add("$m", SqliteType.Integer);
            var x = cmd.Parameters.Add("$x", SqliteType.Integer);
            var y = cmd.Parameters.Add("$y", SqliteType.Integer);
            cmd.Prepare();
            foreach (var region in areas)
            {
                map.Value = region.Map;
                x.Value = region.X;
                y.Value = region.Y;
                cmd.ExecuteNonQuery();
            }
        }
        if (snapshot)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO snapshots VALUES($b,$t,$data)";
            cmd.Parameters.AddWithValue("$b", block); cmd.Parameters.AddWithValue("$t", page.End);
            cmd.Parameters.AddWithValue("$data", TraceCodec.Encode(world.Snapshot(page.End), page.End));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private void Maintain(SqliteConnection db, int current)
    {
        var files = new DirectoryInfo(_root).EnumerateFiles("trace-*.db").Where(f =>
            f.Name == Path.GetFileName(FileName(_root, current)) ||
            (int.TryParse(f.Name.AsSpan(6, f.Name.Length - 9), out var n) && n > 0 && f.FullName == FileName(_root, n)))
            .OrderBy(f => f.LastWriteTimeUtc).ToArray();
        long Size(FileInfo f) => new[] { "", "-wal", "-shm" }.Sum(s => new FileInfo(f.FullName + s) is { Exists: true } fi ? fi.Length : 0L);
        var bytes = files.Sum(Size);
        foreach (var file in files)
        {
            if (bytes <= _limit) break;
            if (file.FullName == FileName(_root, current) || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            try { using var owned = Open(file.FullName, false); }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or UnauthorizedAccessException) { continue; }
            var size = Size(file);
            foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(file.FullName + suffix);
            bytes -= size;
        }
        if (bytes > _limit)
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                UPDATE blocks SET path=NULL,reduced=1 WHERE id IN (SELECT id FROM blocks WHERE path IS NOT NULL ORDER BY id LIMIT 256);
                PRAGMA incremental_vacuum(4096);
                """;
            cmd.ExecuteNonQuery();
        }
        Interlocked.Exchange(ref _bytes, bytes);
    }
}
