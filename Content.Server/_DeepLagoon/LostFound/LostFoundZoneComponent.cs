using Robust.Shared.Maths;

namespace Content.Server._DeepLagoon.LostFound;

/// <summary>Opt-in grid-local pickup areas. Docked grids never inherit this component.</summary>
[RegisterComponent]
public sealed partial class LostFoundZoneComponent : Component
{
    [DataField] public Vector2i Terminal;
    [DataField] public Vector2i Home;
    [DataField] public Dictionary<string, List<Box2i>> Areas = new();

    public EntityUid TerminalUid;
    public EntityUid Bot;
    internal TimeSpan? MissingTerminal;
    internal TimeSpan? MissingBot;
    internal TimeSpan? Stalled;
    internal Vector2i? Target;
    internal readonly Stack<Vector2i> Route = new();
    internal TimeSpan NextDispatch;
    internal Vector2i LastTile;
    internal TimeSpan LastProgress;
    internal TimeSpan Dispatched;
    internal readonly Dictionary<Vector2i, string> Tiles = new();
    internal readonly Dictionary<Vector2i, TimeSpan> Retry = new();
    internal readonly Dictionary<Vector2i, HashSet<EntityUid>> Ready = new();

    internal void IndexAreas()
    {
        Tiles.Clear();
        foreach (var (name, boxes) in Areas)
        foreach (var box in boxes)
        for (var y = box.Bottom; y < box.Top; y++)
        for (var x = box.Left; x < box.Right; x++)
            Tiles[new Vector2i(x, y)] = name;
    }
}
