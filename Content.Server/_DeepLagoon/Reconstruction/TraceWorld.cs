using System.Linq;
using System.Numerics;
using Content.Shared._DeepLagoon.Reconstruction;

namespace Content.Server._DeepLagoon.Reconstruction;

/// <summary>Worker-only model. Coordinates are local to the grid. A container is a single edge.</summary>
public sealed class TraceWorld
{
    // An inventory query needs ownership and positions, but no tile or spatial index.
    internal bool InventoryOnly { get; init; }
    private readonly Dictionary<int, TraceFact> _objects = new();
    private readonly Dictionary<int, TraceFact> _inside = new(), _amount = new(), _ammo = new(), _users = new();
    private readonly HashSet<int> _occupants = new();
    private readonly Dictionary<int, HashSet<int>> _children = new();
    private readonly Dictionary<int, Dictionary<(int X, int Y), HashSet<(int X, int Y)>>> _floors = new();
    // Conservative extents can grow until the grid is unloaded. Never drop an off-origin grid.
    private readonly Dictionary<int, float> _extents = new();
    private readonly Dictionary<(int Grid, int X, int Y), HashSet<int>> _cells = new();
    private readonly Dictionary<int, HashSet<int>> _grids = new();
    public bool Gap { get; private set; }
    public bool Ready { get; private set; }
    public int Objects => _objects.Count;
    public TraceFact Get(int id) => _objects.GetValueOrDefault(id);
    public string Name(int id) => Get(id).Detail ?? $"#{id}";
    public bool Has(int id) => _objects.ContainsKey(id);
    public IEnumerable<int> Children(int id) => _children.TryGetValue(id, out var set) ? set : Array.Empty<int>();
    public string Slot(int id) => _inside.GetValueOrDefault(id).Detail ?? "";
    public int Owner(int id) => _inside.GetValueOrDefault(id).Target;
    public int Amount(int id) => _amount.TryGetValue(id, out var stack) ? stack.Count : -1;
    public int Ammo(int id) => _ammo.TryGetValue(id, out var ammo) ? ammo.Count : -1;
    public int Player(Guid user) => _users.Values.FirstOrDefault(v => v.User == user).Subject;
    public int FirstPerson() => _users.Keys.FirstOrDefault(k => Has(k));
    public int FirstGrid() => _grids.Values.SelectMany(x => x).FirstOrDefault();
    public int Root(int id)
    {
        for (var n = 0; n < 64 && _inside.TryGetValue(id, out var parent); n++) id = parent.Target;
        return id;
    }

    private static void Remove<TKey>(Dictionary<TKey, HashSet<int>> index, TKey key, int id) where TKey : notnull
    {
        if (index.TryGetValue(key, out var group) && group.Remove(id) && group.Count == 0) index.Remove(key);
    }
    private static void Add<TKey>(Dictionary<TKey, HashSet<int>> index, TKey key, int id) where TKey : notnull
    {
        if (!index.TryGetValue(key, out var group)) index[key] = group = new();
        group.Add(id);
    }
    private static int Cell(float f) => (int)MathF.Floor(f / 16);
    private static (int, int, int) Cell(TraceFact f) => (f.Target == 0 ? -f.Map : f.Target, Cell(f.X), Cell(f.Y));
    private void Unindex(TraceFact old)
    {
        if (old.Kind == TraceKind.Grid) Remove(_grids, old.Map, old.Subject);
        else Remove(_cells, Cell(old), old.Subject);
    }
    private void Expand(int grid, float x, float y)
    {
        if (grid <= 0) return;
        var edge = MathF.Max(MathF.Abs(x), MathF.Abs(y)) + 1;
        if (_extents.GetValueOrDefault(grid) < edge) _extents[grid] = edge;
    }
    private void Put(TraceFact f)
    {
        if (InventoryOnly)
        {
            _objects[f.Subject] = f;
            return;
        }
        if (f.Kind != TraceKind.Grid) Expand(f.Target, f.X, f.Y);
        if (_objects.TryGetValue(f.Subject, out var old))
        {
            if (old.Kind == f.Kind && (f.Kind == TraceKind.Grid ? f.Map == old.Map : Cell(f) == Cell(old)))
            {
                _objects[f.Subject] = f;
                return;
            }
            Unindex(old);
        }
        _objects[f.Subject] = f;
        if (f.Kind == TraceKind.Grid) Add(_grids, f.Map, f.Subject);
        else Add(_cells, Cell(f), f.Subject);
    }
    private void Detach(int id)
    {
        _occupants.Remove(id);
        if (_inside.Remove(id, out var old)) Remove(_children, old.Target, id);
    }
    private void IndexOccupant(int id)
    {
        if ((TraceShape)Get(id).Count is TraceShape.Person or TraceShape.Body or TraceShape.Ghost or TraceShape.Npc)
            _occupants.Add(id);
        else _occupants.Remove(id);
    }
    public void Apply(TraceFact f)
    {
        var id = f.Subject;
        switch (f.Kind)
        {
            case TraceKind.Checkpoint: Ready = true; break;
            case TraceKind.Gap: Gap = true; Ready = false; break;
            case TraceKind.Resume:
                _objects.Clear(); _inside.Clear(); _occupants.Clear(); _amount.Clear(); _ammo.Clear(); _users.Clear();
                _children.Clear(); _floors.Clear(); _extents.Clear(); _cells.Clear(); _grids.Clear(); Gap = Ready = false;
                break;
            case TraceKind.Grid:
            case TraceKind.Spawn:
                Put(f);
                if (_inside.ContainsKey(id)) IndexOccupant(id);
                break;
            case TraceKind.Floor:
                if (InventoryOnly) break;
                if (!_floors.TryGetValue(id, out var floor)) _floors[id] = floor = new();
                var cell = (Cell(f.X), Cell(f.Y));
                var key = ((int)f.X, (int)f.Y);
                if (f.Count != 0)
                {
                    if (!floor.TryGetValue(cell, out var chunk)) floor[cell] = chunk = new();
                    chunk.Add(key);
                    Expand(id, f.X, f.Y);
                }
                else if (floor.TryGetValue(cell, out var chunk) && chunk.Remove(key) && chunk.Count == 0)
                    floor.Remove(cell);
                break;
            case TraceKind.Move:
            case TraceKind.Relocate:
                if (_objects.TryGetValue(id, out var item))
                    Put(item with { Map = f.Map, X = f.X, Y = f.Y, Target = f.Target, Value = f.Value, Time = f.Time, Tick = f.Tick });
                break;
            case TraceKind.End:
                if (_objects.Remove(id, out var old) && !InventoryOnly) Unindex(old);
                _amount.Remove(id); _ammo.Remove(id); _users.Remove(id); _floors.Remove(id); _extents.Remove(id); Detach(id);
                if (_children.Remove(id, out var children))
                    foreach (var child in children) { _inside.Remove(child); _occupants.Remove(child); }
                break;
            case TraceKind.Door:
                if (_objects.TryGetValue(id, out var door)) _objects[id] = door with { Source = f.Count };
                break;
            case TraceKind.Insert:
                if (id == f.Target || f.Target == 0) break;
                Detach(id); _inside[id] = f; Add(_children, f.Target, id); IndexOccupant(id); break;
            case TraceKind.Remove: if (Owner(id) == f.Target) Detach(id); break;
            case TraceKind.Stack: _amount[id] = f; break;
            case TraceKind.Ammo: _ammo[id] = f; break;
            case TraceKind.Attach: _users[id] = f; break;
            case TraceKind.Detach: _users.Remove(id); break;
        }
    }

    public IEnumerable<TraceFact> Snapshot(long time)
    {
        foreach (var o in _objects.Values) yield return o;
        foreach (var o in _inside.Values) yield return o;
        foreach (var o in _amount.Values) yield return o;
        foreach (var o in _ammo.Values) yield return o;
        foreach (var o in _users.Values) yield return o;
        foreach (var (grid, chunks) in _floors)
            foreach (var tiles in chunks.Values)
                foreach (var (x, y) in tiles) yield return new(time, 0, TraceKind.Floor, Subject: grid, X: x, Y: y, Count: 1);
        if (Gap) yield return new(time, 0, TraceKind.Gap);
        if (Ready) yield return new(time, 0, TraceKind.Checkpoint);
    }

    public (int Map, Vector2 Pos) Resolve(int id)
    {
        var o = Get(Root(id));
        if (o.Target == 0) return (o.Map, new(o.X, o.Y));
        var grid = Get(o.Target);
        return (grid.Map, Vector2.Transform(new(o.X, o.Y), Matrix3x2.CreateRotation(grid.Value)) + new Vector2(grid.X, grid.Y));
    }

    public IEnumerable<TraceMarker> Area(int map, Vector2 center, float radius, bool floors = true)
    {
        foreach (var id in _occupants)
        {
            var resolved = Resolve(id);
            if (resolved.Map != map || MathF.Abs(resolved.Pos.X-center.X)>radius || MathF.Abs(resolved.Pos.Y-center.Y)>radius)
                continue;
            var occupant = Get(id);
            yield return new(id, (TraceShape)occupant.Count, resolved.Pos.X, resolved.Pos.Y, occupant.Value,
                $"{Name(id)} · внутри #{Owner(id)}", 0, Owner(id));
        }
        var candidates = _grids.GetValueOrDefault(map);
        foreach (var gridId in candidates == null ? Enumerable.Repeat(0, 1) : candidates.Prepend(0))
        {
            var grid = Get(gridId);
            var origin = new Vector2(grid.X, grid.Y);
            var local = Vector2.Transform(center - origin, Matrix3x2.CreateRotation(-grid.Value));
            var rotation = Matrix3x2.CreateRotation(grid.Value);
            var r = radius * 1.42f;
            if (gridId != 0 && MathF.Abs(origin.X - center.X) <= radius && MathF.Abs(origin.Y - center.Y) <= radius)
                yield return new(gridId, TraceShape.Grid, grid.X, grid.Y, grid.Value, Name(gridId), 0, 0);
            if (gridId != 0 && MathF.Max(MathF.Abs(local.X), MathF.Abs(local.Y)) > r + _extents.GetValueOrDefault(gridId))
                continue;
            var key = gridId == 0 ? -map : gridId;
            for (var x = Cell(local.X - r); x <= Cell(local.X + r); x++)
                for (var y = Cell(local.Y - r); y <= Cell(local.Y + r); y++)
                {
                    if (!_cells.TryGetValue((key, x, y), out var ids)) continue;
                    foreach (var id in ids)
                    {
                        if (_inside.ContainsKey(id)) continue;
                        var obj = Get(id);
                        var p = Vector2.Transform(new(obj.X, obj.Y), rotation) + origin;
                        if (MathF.Abs(p.X - center.X) > radius || MathF.Abs(p.Y - center.Y) > radius) continue;
                        yield return new(id, (TraceShape)obj.Count, p.X, p.Y, grid.Value + obj.Value, Name(id),
                            obj.Count == (int)TraceShape.Door ? obj.Source : Amount(id), gridId);
                    }
                }
            if (!floors || !_floors.TryGetValue(gridId, out var chunks)) continue;
            for (var cx = Cell(local.X - r); cx <= Cell(local.X + r); cx++)
                for (var cy = Cell(local.Y - r); cy <= Cell(local.Y + r); cy++)
                {
                    if (!chunks.TryGetValue((cx, cy), out var tiles)) continue;
                    foreach (var (x, y) in tiles)
                    {
                        var p = Vector2.Transform(new(x + .5f, y + .5f), rotation) + origin;
                        if (MathF.Abs(p.X - center.X) <= radius && MathF.Abs(p.Y - center.Y) <= radius)
                            yield return new(0, TraceShape.Floor, p.X, p.Y, grid.Value, "", 0, gridId);
                    }
                }
        }
    }
}
