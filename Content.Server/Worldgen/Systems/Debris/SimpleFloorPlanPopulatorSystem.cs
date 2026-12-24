using Content.Server.Worldgen.Components.Debris;
using Content.Server.Worldgen.Tools;
using Content.Shared.Maps;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.Server.Worldgen.Systems.Debris;

/// <summary>
///     This handles populating simple structures, simply using a loot table for each tile.
/// </summary>
public sealed partial class SimpleFloorPlanPopulatorSystem : BaseWorldSystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TurfSystem _turf = default!;

    /// <inheritdoc />
    public override void Initialize()
    {
        SubscribeLocalEvent<SimpleFloorPlanPopulatorComponent, LocalStructureLoadedEvent>(OnFloorPlanBuilt);
    }

    private void OnFloorPlanBuilt(EntityUid uid, SimpleFloorPlanPopulatorComponent component,
        LocalStructureLoadedEvent args)
    {
        var candidates = new List<(Vector2i Indices, string TileType, EntitySpawnCollectionCache Cache)>();
        var grid = Comp<MapGridComponent>(uid);
        var caches = component.Caches;
        using (var enumerator = _map.GetAllTilesEnumerator(uid, grid))
        {
            while (enumerator.MoveNext(out var tile))
            {
                var selector = _turf.GetContentTileDefinition(tile.Value).ID;
                if (caches.TryGetValue(selector, out var cache))
                    candidates.Add((tile.Value.GridIndices, selector, cache));
            }
        }

        // Spawn callbacks can add or remove chunks while populating the grid.
        // Finish enumeration first and recheck each tile before using it.
        var placeables = new List<string?>(4);
        foreach (var (indices, tileType, cache) in candidates)
        {
            if (TerminatingOrDeleted(uid) || grid.Deleted)
                return;
            if (!_map.TryGetTileRef(uid, grid, indices, out var tile) ||
                tile.Tile.IsEmpty || _turf.GetContentTileDefinition(tile).ID != tileType)
                continue;

            var coords = _map.GridTileToLocal(uid, grid, indices);
            placeables.Clear();
            cache.GetSpawns(_random, ref placeables);

            foreach (var proto in placeables)
            {
                if (proto is null)
                    continue;

                if (TerminatingOrDeleted(uid) || grid.Deleted)
                    return;
                Spawn(proto, coords);
            }
        }
    }
}

