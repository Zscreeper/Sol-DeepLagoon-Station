using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Shared._DeepLagoon.Reconstruction;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.Reconstruction;

// One reader per review room. A single worker advances a cached world; backwards seeks start at a checkpoint.
public sealed partial class TraceReader(string directory)
{
    private readonly TraceWorld _world = new();
    private int _round;
    private long _at, _block, _partial, _overflowAt;
    private readonly Queue<TraceFact> _recent = new();
    private bool _reduced;
    private readonly HashSet<int> _ghosts = new();
    private long _historyId;
    private bool _areaHistory;
    private long _historyBefore;
    private int _offset;

    internal static IEnumerable<TraceFact> Rows(SqliteDataReader row)
    {
        var facts = TraceCodec.Decode((byte[])row[1]);
        if (row.IsDBNull(2)) return facts;
        return Merge(facts, TraceCodec.Decode((byte[])row[2]));
    }
    private static IEnumerable<TraceFact> Merge(IEnumerable<TraceFact> rows, IEnumerable<TraceFact> paths)
    {
        using var e = rows.GetEnumerator();
        var index = 0;
        foreach (var path in paths)
        {
            while (index < path.Count && e.MoveNext()) { yield return e.Current; index++; }
            yield return path with { Count = 0 };
            index++;
        }
        while (e.MoveNext()) yield return e.Current;
    }
    private static long LoadBase(SqliteConnection db, TraceWorld world, long at, CancellationToken cancel = default)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT block,data FROM snapshots WHERE at<=$t ORDER BY block DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$t", at);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return 0;
        foreach (var r in TraceCodec.Decode((byte[])reader[1]))
        {
            cancel.ThrowIfCancellationRequested();
            world.Apply(r);
        }
        return reader.GetInt64(0);
    }
    internal static void Restore(SqliteConnection db, TraceWorld world, long at, CancellationToken cancel = default)
    {
        var block = LoadBase(db, world, at, cancel);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,data,path FROM blocks WHERE id>$b AND first<=$t ORDER BY id";
        cmd.Parameters.AddWithValue("$t", at); cmd.Parameters.AddWithValue("$b", block);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var r in Rows(reader))
                if (r.Time <= at && r.State) world.Apply(r);
        }
    }

    private void Advance(SqliteConnection db, int round, long at)
    {
        var reset = _round != round || _at > at || at - _at > 1800000;
        if (reset)
        {
            // Retain large dictionary buffers across seeks instead of repeatedly allocating
            // a new multi-million-entity table on the large object heap.
            _world.Apply(new(0, 0, TraceKind.Resume));
            _recent.Clear(); _ghosts.Clear(); _overflowAt = 0;
            _block = LoadBase(db, _world, at - 10000);
            _at = 0; _partial = 0; _round = round; _reduced = false;
        }
        using var cmd = db.CreateCommand();
        // A forward cursor stops on the first future block. Filtering solely by first<=at
        // would force SQLite to scan the entire tail of a multi-day archive on every frame.
        cmd.CommandText = "SELECT id,data,path,last,reduced,first FROM blocks WHERE id>$b ORDER BY id";
        cmd.Parameters.AddWithValue("$b", _block);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.GetInt64(5)>at) break;
            if (reader.GetInt32(4) != 0) _reduced = true;
            var partial = reader.GetInt64(3) > at;
            foreach (var r in Rows(reader))
            {
                if (r.Time > at) break;
                if (reader.GetInt64(0) == _partial && r.Time <= _at) continue;
                if (r.Kind == TraceKind.Resume) { _recent.Clear(); _ghosts.Clear(); }
                var recent = r.Time >= at - 10000 && !r.Geometry && r.Kind is not (TraceKind.Log or TraceKind.Spawn or TraceKind.Grid);
                var before = recent && r.Path ? _world.Resolve(r.Subject) : default;
                if ((r.Kind == TraceKind.Spawn && r.Count == (int)TraceShape.Ghost) ||
                    (r.Kind == TraceKind.End && _world.Get(r.Subject).Count == (int)TraceShape.Ghost)) _ghosts.Add(r.Subject);
                if (r.State) _world.Apply(r);
                if (!recent) continue;
                var fact = r;
                if (r.Path)
                {
                    var next = _world.Resolve(r.Subject);
                    if (next.Map != before.Map || next.Map == 0 || Vector2.DistanceSquared(before.Pos, next.Pos) > 2500) continue;
                    fact = r with { Map = next.Map, X = before.Pos.X, Y = before.Pos.Y, EndX = next.Pos.X, EndY = next.Pos.Y };
                }
                else if (r.Kind == TraceKind.Relocate)
                {
                    var next = _world.Resolve(r.Subject);
                    if (next.Map == 0) continue;
                    fact = r with { Map = next.Map, X = next.Pos.X, Y = next.Pos.Y };
                }
                _recent.Enqueue(fact);
                if (_recent.Count > 30000) _overflowAt = _recent.Dequeue().Time;
            }
            if (!partial) { _block = reader.GetInt64(0); _partial = 0; }
            else { _partial = reader.GetInt64(0); break; }
        }
        _at = at;
        while (_recent.TryPeek(out var old) && old.Time < at - 10000) _recent.Dequeue();
    }

    internal static (long Start, long End) Bounds(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT (SELECT first FROM blocks ORDER BY id LIMIT 1),(SELECT last FROM blocks ORDER BY id DESC LIMIT 1)";
        using var r = cmd.ExecuteReader();
        if (!r.Read() || r.IsDBNull(0)) throw new InvalidDataException("Пока нет записей");
        return (r.GetInt64(0), r.GetInt64(1));
    }

    public TraceFrame Read(TraceRequest q, Guid initial = default)
    {
        using var db = TraceArchive.Open(TraceArchive.FileName(directory, q.Round), false);
        var (start, end) = Bounds(db);
        var at = q.At <= 0 ? end : Math.Clamp(q.At, start, end);
        Advance(db, q.Round, at);
        var id = initial != default ? _world.Player(initial) : q.Selected;
        if (initial != default && id == 0)
        {
            using var who = db.CreateCommand();
            who.CommandText = "SELECT entity FROM names WHERE account=$u ORDER BY at DESC LIMIT 1";
            who.Parameters.AddWithValue("$u", initial.ToString("N"));
            id = Convert.ToInt32(who.ExecuteScalar());
        }
        var center = new Vector2(q.X, q.Y); var map = q.Map;
        if (map == 0 || q.Action == TraceAction.Follow || initial != default)
        {
            var focus = id != 0 ? id : _world.FirstPerson();
            if (focus == 0) focus = _world.FirstGrid();
            var pos = _world.Resolve(focus);
            if (pos.Map != 0) { map = pos.Map; center = pos.Pos; }
        }
        var radius = Math.Clamp(q.Radius, 4, 100);
        var frame = new TraceFrame
        {
            Round = q.Round, Map = map, At = at, Start = start, End = end, Selected = id,
            Radius = radius, X = center.X, Y = center.Y, Status = _world.Gap ? "Пробел в записи" : !_world.Ready ? "Идёт сбор начального состояния" :
            _reduced ? "Часть маршрутов удалена при ротации" : "Шаг маршрута ≈ 1 с"
        };
        if (!_world.Gap)
        {
            var markers = _world.Area(map, center, radius).Take(3501).ToArray();
            frame.Truncated = markers.Length > 3500;
            frame.Markers = markers.Take(3500).ToArray();
            if (id != 0)
            {
                frame.Selection = _world.Has(id) ? $"{_world.Name(id)}  #{id}" : $"#{id} · нет на карте";
                var root = _world.Root(id);
                if (root != id) frame.Selection += $"  →  {_world.Name(root)} #{root}";
                var entries = Inventory(id).Take(301).ToArray();
                frame.Inventory = entries.Take(300).Select(x => x.Text).ToArray();
                frame.InventoryIds = entries.Take(300).Select(x => x.Id).ToArray();
                frame.Truncated |= entries.Length > 300;
            }
        }
        if (q.Action != TraceAction.More)
        {
            _areaHistory = q.Action == TraceAction.Area;
            _historyId = 0;
            _historyBefore = long.MaxValue;
            _offset = 0;
        }
        if (_areaHistory)
            frame.Events = AreaHistory(db, frame, center);
        else if (q.Action == TraceAction.Search) frame.Events = Search(db, q.Query);
        else if (q.Action == TraceAction.Chain && q.Link > 0)
            frame.Events = History(db, -q.Link, false);
        else if (q.Action == TraceAction.More && _historyId < 0)
            frame.Events = History(db, _historyId, true);
        else if (q.Action is TraceAction.History or TraceAction.More && id > 0)
            frame.Events = History(db, id, q.Action == TraceAction.More);
        else
        {
            // Keep meaningful events when movement samples are dense. Paths are displayed
            // separately on the map and must not displace a shot or a purchase from the feed.
            var actions = new List<TraceRow>();
            var paths = new List<TraceRow>();
            foreach (var fact in _recent.Reverse())
            {
                if (!Visible(fact,map,center,radius) && !(fact.Map==0 && fact.Kind is TraceKind.Chat or TraceKind.Announcement)
                    && !(id>0 && Involves(fact,id)) && fact.Kind is not (TraceKind.Gap or TraceKind.Resume)) continue;
                if (fact.Path)
                {
                    if (paths.Count < 500) paths.Add(Row(fact));
                    else frame.Truncated = true;
                }
                else if (actions.Count < 500) actions.Add(Row(fact));
                else { frame.Truncated = true; break; }
            }
            frame.Events = Limit(actions.Concat(paths));
            frame.Truncated |= frame.Events.Length < actions.Count + paths.Count || _overflowAt >= at - 10000;
        }
        return frame;
    }

    private static TraceRow[] Limit(IEnumerable<TraceRow> rows)
    {
        var left = 48000;
        var result = new List<TraceRow>();
        foreach (var row in rows)
        {
            if (left <= 0) break;
            var text = row.Text.Length > left ? row.Text[..left] + "…" : row.Text;
            result.Add(row with { Text = text }); left -= text.Length;
        }
        return result.ToArray();
    }
    private static bool Involves(TraceFact f, int id) => f.Subject == id || f.Actor == id || f.TargetEntity == id || f.SourceEntity == id;
    private static bool Visible(TraceFact r, int map, Vector2 c, int radius) =>
        r.Map == map && MathF.Abs(r.X - c.X) <= radius && MathF.Abs(r.Y - c.Y) <= radius;
    private TraceRow Row(TraceFact r)
    {
        if (r.Kind == TraceKind.Log) return new(r.Time, r.Tick, r.Kind, r.Actor, r.Subject, r.Target, 0, 0, 0, 0, 0, 0,
            $"AdminLogs #{r.Count} · {(Content.Shared.Database.LogType)(int)r.Value}", 0, 0);
        var text = r.Detail ?? "";
        if (r.Kind is TraceKind.Spawn or TraceKind.Grid) text = r.Detail ?? "";
        else if (r.Count != 0 || r.Kind is TraceKind.Stack or TraceKind.Ammo) text += $" ×{r.Count}";
        if (r.Value != 0 && r.Kind is not (TraceKind.Move or TraceKind.Relocate or TraceKind.Grid or TraceKind.Spawn))
            text += $" · {r.Value:0.##}";
        var end = r.Kind is TraceKind.Move or TraceKind.Shot or TraceKind.ShotAttempt or TraceKind.Ray or TraceKind.FlightSegment or TraceKind.Projectile or TraceKind.Turn or TraceKind.Impact or TraceKind.Reflect or TraceKind.BlastHit or TraceKind.ShotDenied;
        return new(r.Time, r.Tick, r.Kind, r.Actor, r.Subject, r.TargetEntity, r.SourceEntity, r.Map, r.X, r.Y, end ? r.EndX : r.X, end ? r.EndY : r.Y, text, r.Link, r.Related);
    }

    private IEnumerable<(int Id, string Text)> Inventory(int id, bool publish = false)
    {
        var todo = new Stack<(int Id, int Depth)>();
        var seen = new HashSet<int>();
        todo.Push((id, 0));
        while (todo.TryPop(out var entry))
        {
            if (!seen.Add(entry.Id)) continue;
            if (publish && IsGhost(entry.Id)) continue;
            var amount = _world.Amount(entry.Id); var ammo = _world.Ammo(entry.Id);
            var contents = (amount >= 0 ? $" ×{amount}" : "") + (ammo >= 0 ? $" · боеприпасы {ammo}" : "");
            if (entry.Depth > 0 || contents.Length != 0)
                yield return (entry.Id, new string(' ', Math.Min(32, entry.Depth * 2)) + $"{_world.Slot(entry.Id)} · {_world.Name(entry.Id)} #{entry.Id}{contents}");
            foreach (var child in _world.Children(entry.Id)) todo.Push((child, entry.Depth + 1));
        }
    }

    private TraceRow[] Search(SqliteConnection db, string query)
    {
        using var cmd = db.CreateCommand();
        var isId = int.TryParse(query.TrimStart('#'), out var id);
        cmd.CommandText = isId ? "SELECT entity,name,at FROM names WHERE entity=$s" :
            "SELECT entity,name,at FROM names WHERE instr(search,$s)>0 LIMIT 120";
        cmd.Parameters.AddWithValue("$s", isId ? id : query.Trim().ToLowerInvariant());
        using var r = cmd.ExecuteReader();
        var rows = new List<TraceRow>();
        while (r.Read())
        {
            var entity = r.GetInt32(0); var p = _world.Resolve(entity);
            rows.Add(new(r.GetInt64(2), 0, TraceKind.Spawn, 0, entity, 0, 0, p.Map, p.Pos.X, p.Pos.Y, 0, 0,
                r.IsDBNull(1) ? $"#{entity}" : r.GetString(1), 0, 0));
        }
        return rows.ToArray();
    }

    private TraceRow[] History(SqliteConnection db, long id, bool more)
    {
        if (!more || _historyId != id) { _historyBefore = long.MaxValue; _historyId = id; _offset = 0; }
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            WITH RECURSIVE ids(entity) AS (SELECT $id UNION SELECT a FROM aliases JOIN ids ON b=entity
                UNION SELECT b FROM aliases JOIN ids ON a=entity LIMIT 4096)
            SELECT entity FROM ids
            """;
        cmd.Parameters.AddWithValue("$id", id);
        var ids = new HashSet<long>();
        using (var rr = cmd.ExecuteReader()) while (rr.Read()) ids.Add(rr.GetInt64(0));
        cmd.CommandText = $"SELECT id,data,path FROM blocks WHERE id IN (SELECT block FROM refs WHERE entity IN ({string.Join(',', ids)}) AND block<=$before) ORDER BY id DESC LIMIT 256";
        cmd.Parameters.Clear();
        return HistoryPage(cmd, x => !x.Geometry && (id < 0
            ? x.Link == -id || x.Related == -id
            : ids.Contains(x.Subject) || ids.Contains(x.Actor) || ids.Contains(x.TargetEntity) || ids.Contains(x.SourceEntity)));
    }

    private TraceRow[] AreaHistory(SqliteConnection db, TraceFrame frame, Vector2 center)
    {
        // Only actual events have world coordinates. Movement samples belong to the map overlay.
        // Narrow by occupied 32 m cells first, then test exact bounds inside each candidate block.
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id,data FROM blocks WHERE first <= $at AND id IN (
                SELECT block FROM areas WHERE map=$map AND x BETWEEN $x0 AND $x1
                    AND y BETWEEN $y0 AND $y1 AND block <= $before
            ) ORDER BY id DESC LIMIT 256
            """;
        cmd.Parameters.AddWithValue("$at", frame.At);
        cmd.Parameters.AddWithValue("$map", frame.Map);
        cmd.Parameters.AddWithValue("$x0", TraceFact.Region(center.X - frame.Radius));
        cmd.Parameters.AddWithValue("$x1", TraceFact.Region(center.X + frame.Radius));
        cmd.Parameters.AddWithValue("$y0", TraceFact.Region(center.Y - frame.Radius));
        cmd.Parameters.AddWithValue("$y1", TraceFact.Region(center.Y + frame.Radius));
        return HistoryPage(cmd, x => x.WorldEvent && x.Time <= frame.At &&
            Visible(x, frame.Map, center, frame.Radius));
    }

    private TraceRow[] HistoryPage(SqliteCommand cmd, Func<TraceFact, bool> matches)
    {
        cmd.Parameters.AddWithValue("$before", _historyBefore);
        using var r = cmd.ExecuteReader();
        var result = new List<TraceRow>();
        var budget = 48000;
        while (r.Read())
        {
            var block = r.GetInt64(0);
            var skip = block == _historyBefore ? _offset : 0;
            _offset = skip; _historyBefore = block;
            foreach (var f in TraceCodec.Decode((byte[])r[1]).Reverse().Where(matches).Skip(skip))
            {
                var row = Row(f);
                if (result.Count != 0 && row.Text.Length > budget) return Limit(result);
                _offset++;
                budget -= row.Text.Length;
                result.Add(row);
                if (result.Count >= 100) return Limit(result);
            }
            _offset = 0; _historyBefore = block - 1;
        }
        return Limit(result);
    }
}
