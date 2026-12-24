using System.IO;
using System.Linq;
using System.Threading;
using Content.Shared.Administration.Logs;
using Content.Shared._DeepLagoon.Reconstruction;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.Reconstruction;

/// <summary>Read-only projection for Logs. Never return arbitrary facts or replay frames.</summary>
internal sealed class ItemLogReader(SqliteConnection db, ItemLogRequest q, CancellationToken cancel)
{
    internal const int PageSize = 50;
    private readonly Dictionary<int, Identity> _names = new();
    private readonly record struct Identity(string Name, string Search, string Prototype, TraceShape Shape);
    private bool _catalog;
    private long _at;
    private string _warning = "";
    private bool Filtered => q.Player.Length + q.Container.Length + q.Ship.Length > 0;
    private string Columns => _catalog ? "name,search,prototype,shape" : "name,search,NULL,NULL";

    public static ItemLogResult? Read(string? root, ItemLogRequest request, CancellationToken token)
    {
        if (root == null) return null;
        var path = TraceArchive.FileName(root, request.Round);
        if (!File.Exists(path)) return null;
        using var connection = TraceArchive.Open(path, false);
        return new ItemLogReader(connection, request, token).Query();
    }

    private ItemLogResult Query()
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('names') WHERE name='prototype'";
        _catalog = (long)cmd.ExecuteScalar()! != 0;
        cancel.ThrowIfCancellationRequested();
        var (start, end) = TraceReader.Bounds(db);
        _at = q.At == 0 ? end : q.At;
        if (_at < start || _at > end || q.From > _at)
            return new() { Status = $"Вне записи · {Time(start)} — {Time(end)} МСК" };

        var list = q.View switch
        {
            ItemLogView.Inventory => Inventory(),
            ItemLogView.History => History(),
            _ => Search()
        };
        var rows = list.Skip(q.Offset).Take(PageSize + 1).ToList();
        var more = rows.Count > PageSize;
        if (more) rows.RemoveAt(PageSize);
        var status = q.View is ItemLogView.History or ItemLogView.Inventory ? Label(q.Entity) + " · " : "";
        status += Time(_at) + " МСК";
        if (q.View is ItemLogView.History or ItemLogView.Inventory && _warning.Length == 0)
        {
            cmd.CommandText = "SELECT id FROM blocks WHERE first<=$at ORDER BY id DESC LIMIT 1";
            cmd.Parameters.AddWithValue("$at", _at);
            var (owners, grid) = AtEvent(q.Entity, (long)cmd.ExecuteScalar()!, int.MaxValue);
            status += Location(owners, grid);
        }
        if (rows.Count == 0 && _warning.Length == 0)
            status += q.View == ItemLogView.Inventory ? " · нет содержимого по фильтру" : " · совпадений нет";
        if (!_catalog) status += " · старый архив без прототипов";
        if (_warning.Length != 0) status += " · " + _warning;
        return new() { Rows = rows.ToArray(), Status = status, At = _at, More = more };
    }

    private static string Time(long at) => DateTimeOffset.FromUnixTimeMilliseconds(at).AddHours(3).ToString("dd.MM.yyyy HH:mm:ss.fff");
    private static string Short(string? s, int max = 100) => s == null ? "" : s.Length > max ? s[..max] + "…" : s;
    private static Identity Metadata(SqliteDataReader row) => new(row.IsDBNull(0) ? "" : row.GetString(0),
        row.IsDBNull(1) ? "" : row.GetString(1), row.IsDBNull(2) ? "" : row.GetString(2),
        row.IsDBNull(3) ? TraceShape.Unknown : (TraceShape)row.GetInt32(3));

    private Identity Lookup(int id)
    {
        if (_names.TryGetValue(id, out var value)) return value;
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM names WHERE entity=$id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        var result = r.Read() ? Metadata(r) : new Identity("", "", "", TraceShape.Unknown);
        if (_names.Count < 4096) _names[id] = result;
        return result;
    }

    private string Label(int id)
    {
        var name = Lookup(id).Name;
        return name.Length == 0 ? $"#{id}" : $"{Short(name, 64)} #{id}";
    }

    private bool Matches(int id, string text)
    {
        if (text.Length == 0) return true;
        if (id <= 0) return false;
        if (int.TryParse(text.TrimStart('#'), out var number)) return id == number;
        var meta = Lookup(id);
        return meta.Search.Contains(text, StringComparison.OrdinalIgnoreCase) ||
               meta.Prototype.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private TraceWorld? Snapshot()
    {
        var world = new TraceWorld { InventoryOnly = true };
        TraceReader.Restore(db, world, _at, cancel);
        if (world.Ready && !world.Gap) return world;
        _warning = world.Gap ? "Пробел в записи, состав неизвестен" : "Начальное состояние ещё не собрано";
        return null;
    }

    private static List<int> Owners(TraceWorld world, int id)
    {
        var result = new List<int>();
        while ((id = world.Owner(id)) > 0 && result.Count < 64 && !result.Contains(id)) result.Add(id);
        return result;
    }

    private bool Accept(List<int> chain, int grid, int actor, int target)
    {
        if (!Matches(grid, q.Ship)) return false;
        if (q.Container.Length != 0 && !Matches(target, q.Container) && !chain.Any(id => Matches(id, q.Container))) return false;
        return q.Player.Length == 0 || Matches(actor, q.Player) ||
            chain.Append(target).Any(id => id > 0 &&
                Lookup(id).Shape is TraceShape.Person or TraceShape.Body or TraceShape.Unknown && Matches(id, q.Player));
    }

    private string Location(List<int> chain, int grid)
    {
        var text = string.Join(" → ", chain.Take(8).Select(Label));
        if (chain.Count > 8) text += " → …";
        if (grid > 0) text += (text.Length == 0 ? "" : " → ") + Label(grid);
        return text.Length == 0 ? "" : " · " + text;
    }

    private IEnumerable<ItemLogRow> Search()
    {
        var world = Filtered ? Snapshot() : null;
        if (Filtered && world == null) yield break;
        using var cmd = db.CreateCommand();
        var numeric = int.TryParse(q.Search.TrimStart('#'), out var uid);
        var match = numeric ? "entity=$s" : "(instr(search,$s)>0" + (_catalog ? " OR instr(lower(prototype),$s)>0" : "") + ")";
        var shapes = !_catalog ? "" : q.View == ItemLogView.Items
            ? $" AND (shape IS NULL OR shape IN ({(int)TraceShape.Item},{(int)TraceShape.Equipment}))"
            : $" AND (shape IS NULL OR shape IN ({(int)TraceShape.Person},{(int)TraceShape.Body},{(int)TraceShape.Npc},{(int)TraceShape.Item},{(int)TraceShape.Equipment},{(int)TraceShape.Obstacle}))";
        cmd.CommandText = $"SELECT {Columns},entity,at FROM names WHERE at<=$at AND {match}{shapes} ORDER BY entity DESC";
        cmd.Parameters.AddWithValue("$at", _at);
        cmd.Parameters.AddWithValue("$s", numeric ? uid : q.Search.ToLowerInvariant());
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            cancel.ThrowIfCancellationRequested();
            var id = r.GetInt32(4);
            var meta = Metadata(r);
            var suffix = "";
            if (world != null)
            {
                if (!world.Has(id)) continue;
                var chain = Owners(world, id);
                var grid = world.Get(world.Root(id)).Target;
                if (!Accept(chain, grid, meta.Shape is TraceShape.Person or TraceShape.Body ? id : 0, 0)) continue;
                suffix = Location(chain, grid);
            }
            var proto = meta.Prototype == "" ? "" : " · " + Short(meta.Prototype);
            yield return new(id, r.GetInt64(5), $"{Short(meta.Name)} #{id}{proto}{suffix}");
        }
    }

    private IEnumerable<ItemLogRow> Inventory()
    {
        var world = Snapshot();
        if (world == null) yield break;
        if (!world.Has(q.Entity))
        {
            _warning = "Объект отсутствует в этот момент";
            yield break;
        }
        var grid = world.Get(world.Root(q.Entity)).Target;
        var seen = new HashSet<int> { q.Entity };
        var pending = new Stack<(int Id, int Depth)>();
        void Push(int parent, int depth)
        {
            foreach (var child in world.Children(parent).OrderDescending()) pending.Push((child, depth));
        }
        Push(q.Entity, 0);
        while (pending.TryPop(out var entry))
        {
            cancel.ThrowIfCancellationRequested();
            var (id, depth) = entry;
            if (!seen.Add(id)) continue;
            Push(id, depth + 1);
            if (!Accept(Owners(world, id), grid, 0, world.Owner(id))) continue;
            var count = world.Amount(id);
            var ammo = world.Ammo(id);
            var info = (count < 0 ? "" : $" ×{count}") + (ammo < 0 ? "" : $" · боеприпасы {ammo}");
            var prefix = new string(' ', Math.Min(depth, 16) * 3);
            yield return new(id, _at, $"{prefix}{Short(world.Slot(id), 48)} · {Label(id)}{info}", world.Owner(id));
        }
    }

    // Bound the working set when looking up earlier holders. refs omits movement samples,
    // but contains every container edge and change of grid (Relocate).
    private readonly Dictionary<long, TraceFact[]> _blocks = new();
    private TraceFact[] Block(long id)
    {
        if (_blocks.TryGetValue(id, out var cached)) return cached;
        cancel.ThrowIfCancellationRequested();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT data FROM blocks WHERE id=$b";
        cmd.Parameters.AddWithValue("$b", id);
        var facts = TraceCodec.Decode((byte[])cmd.ExecuteScalar()!).ToArray();
        if (_blocks.Count >= 12) _blocks.Remove(_blocks.Keys.First());
        _blocks[id] = facts;
        return facts;
    }

    private (int Parent, int Grid) Relation(int entity, long block, int index)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT block FROM refs WHERE entity IN ($e,0) AND block<=$b ORDER BY block DESC LIMIT 64";
        cmd.Parameters.AddWithValue("$e", entity);
        cmd.Parameters.AddWithValue("$b", block);
        using var reader = cmd.ExecuteReader();
        var outside = false;
        int? grid = null;
        while (reader.Read())
        {
            cancel.ThrowIfCancellationRequested();
            var id = reader.GetInt64(0);
            var events = Block(id);
            for (var i = id == block ? Math.Min(index, events.Length - 1) : events.Length - 1; i >= 0; i--)
            {
                var f = events[i];
                if (f.Time > _at) continue;
                if (f.Kind is TraceKind.Gap or TraceKind.Resume) return default;
                if (f.Subject != entity) continue;
                switch (f.Kind)
                {
                    case TraceKind.End: return default;
                    case TraceKind.Insert when !outside: return (f.Target, 0);
                    case TraceKind.Remove: outside = true; break;
                    case TraceKind.Relocate: grid ??= f.Target; break;
                    case TraceKind.Spawn: return (0, grid ?? f.Target);
                }
                if (outside && grid.HasValue) return (0, grid.Value);
            }
        }
        _warning = "Часть связей не установлена";
        return (0, grid ?? 0);
    }

    private string? Action(TraceFact f) => f.Kind switch
    {
        TraceKind.Spawn => "Первое наблюдение",
        TraceKind.End => "Удаление",
        TraceKind.Relocate when f.Map > 0 && Lookup(f.Subject).Shape == TraceShape.Item => "Смена положения",
        TraceKind.Pickup => "Взяли в руки",
        TraceKind.Drop => "Выбросили",
        TraceKind.Insert => "Внутри · " + Short(f.Detail),
        TraceKind.Remove => "Извлекли · " + Short(f.Detail),
        TraceKind.Transfer => "Перенос · " + Short(f.Detail),
        TraceKind.Stack => $"Количество ×{f.Count}",
        TraceKind.Ammo => $"Боеприпасы {f.Count}/{f.Value}",
        TraceKind.Split => $"Разделение ×{f.Count}",
        TraceKind.Merge => $"Объединение ×{f.Count}",
        TraceKind.Craft => "Изготовление · " + Short(f.Detail),
        TraceKind.Consume => "Расход · " + Short(f.Detail),
        TraceKind.Origin => "Происхождение · " + Short(f.Detail),
        TraceKind.Store => "Сохранение · " + Short(f.Detail),
        TraceKind.Restore => "Восстановление · " + Short(f.Detail),
        TraceKind.Alias => "Смена UID",
        TraceKind.Action when f.Detail is "бросок" or "попадание при броске" or "конец броска"
            or "начало перетаскивания" or "конец перетаскивания" => f.Detail,
        _ => null
    };

    private (List<int> Owners, int Grid) AtEvent(int subject, long block, int index)
    {
        var chain = new List<int>();
        while (subject > 0 && chain.Count < 32)
        {
            var (parent, ship) = Relation(subject, block, index);
            if (parent == 0) return (chain, ship);
            if (chain.Contains(parent)) break;
            chain.Add(parent);
            subject = parent;
        }
        return (chain, 0);
    }

    private IEnumerable<ItemLogRow> History()
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            WITH RECURSIVE ids(entity) AS (SELECT $id UNION SELECT a FROM aliases JOIN ids ON b=entity
                UNION SELECT b FROM aliases JOIN ids ON a=entity LIMIT 4096)
            SELECT entity FROM ids
            """;
        cmd.Parameters.AddWithValue("$id", q.Entity);
        var ids = new HashSet<int>();
        using (var rr = cmd.ExecuteReader()) while (rr.Read()) ids.Add(rr.GetInt32(0));
        cmd.Parameters.Clear();
        cmd.CommandText = $"""
            SELECT id FROM blocks WHERE id IN (SELECT block FROM refs WHERE entity IN (0,{string.Join(',', ids)}))
                AND first <= $at AND last >= $from ORDER BY id DESC
            """;
        cmd.Parameters.AddWithValue("$at", _at);
        cmd.Parameters.AddWithValue("$from", q.From);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var block = r.GetInt64(0);
            var events = Block(block);
            for (var i = events.Length - 1; i >= 0; i--)
            {
                var f = events[i];
                if (f.Time > _at || f.Time < q.From) continue;
                if (f.Kind is TraceKind.Gap or TraceKind.Resume)
                {
                    _warning = "Есть пробел в записи";
                    yield return new(0, f.Time, f.Kind == TraceKind.Gap ? "Начало пропуска" : "Запись возобновлена");
                    continue;
                }
                if (!ids.Contains(f.Subject) && !ids.Contains(f.Actor) && !ids.Contains(f.SourceEntity) && !ids.Contains(f.TargetEntity)) continue;
                if (Action(f) is not { } action) continue;
                var (chain, grid) = AtEvent(f.Subject, block, f.Kind is TraceKind.Remove or TraceKind.End ? i - 1 : i);
                if (!Accept(chain, grid, f.Actor, f.TargetEntity)) continue;
                var text = $"{action} · {Label(f.Subject)}";
                if (f.Actor > 0) text += " · кто: " + Label(f.Actor);
                if (f.TargetEntity > 0 && !chain.Contains(f.TargetEntity)) text += " · цель: " + Label(f.TargetEntity);
                if (f.SourceEntity > 0) text += " · источник: " + Label(f.SourceEntity);
                text += Location(chain, grid);
                // Never pass off a grid-relative pose as world coordinates, or a route sample as an event.
                if (f.WorldEvent)
                    text += FormattableString.Invariant($" · карта {f.Map} ({f.X:R}, {f.Y:R})");
                else if (f.Map > 0 && f.Kind is TraceKind.Spawn or TraceKind.Relocate && Lookup(f.Subject).Shape == TraceShape.Item)
                    text += f.Target > 0
                        ? FormattableString.Invariant($" · на гриде #{f.Target} ({f.X:R}, {f.Y:R})")
                        : FormattableString.Invariant($" · карта {f.Map} ({f.X:R}, {f.Y:R})");
                var related = f.Subject != q.Entity ? f.Subject : f.TargetEntity > 0 ? f.TargetEntity : f.SourceEntity;
                yield return new(f.Subject, f.Time, text, related);
            }
        }
    }
}
