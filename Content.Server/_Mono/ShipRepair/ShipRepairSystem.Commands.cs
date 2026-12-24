using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared._Mono.ShipRepair.Components;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Mono.ShipRepair;
public sealed partial class ShipRepairSystem
{
    [Dependency] private IConsoleHost _conHost = default!;

    public void InitCommands()
    {
        _conHost.RegisterCommand("repairgrid", "Repair a grid to snapshot", "repairgrid <uid>",
            RepairGridCmd);
        _conHost.RegisterCommand("snapshotgrid", "Snapshot a grid's current data for repair", "snapshotgrid <uid>",
            SnapshotGridCmd);
    }

    [AdminCommand(AdminFlags.Admin)]
    public void RepairGridCmd(IConsoleShell shell, string argstr, string[] args)
    {
        var audit = EntityManager.System<ShipRepairAuditSystem>();
        using var auditScope = audit.BeginScope(new("repairgrid", shell.Player?.AttachedEntity,
            User: shell.Player?.UserId.UserId ?? Guid.Empty));
        if (args.Length != 1)
        {
            audit.Write("rejected", null, null, "reason=invalid-arguments");
            shell.WriteError("Usage: repairgrid <uid>");
            return;
        }
        if (!EntityUid.TryParse(args[0], out var uid))
        {
            audit.Write("rejected", null, null, "reason=invalid-grid-uid");
            shell.WriteError("Couldn't parse entity.");
            return;
        }

        if (!TryComp<MapGridComponent>(uid, out var grid))
        {
            audit.Write("rejected", uid, null, "reason=not-a-grid");
            shell.WriteError("Entity is not a grid.");
            return;
        }

        if (!TryComp<ShipRepairDataComponent>(uid, out var data))
        {
            audit.Write("rejected", uid, null, "reason=no-blueprint");
            shell.WriteError("Entity does not have a repair snapshot.");
            return;
        }

        var tileSet = new List<(Vector2i, Tile)>();
        var changedTiles = new List<(Vector2i Indices, int Before, int After)>();
        foreach (var (chunkPos, chunk) in data.Chunks)
        {
            for (var x = 0; x < data.ChunkSize; x++)
            {
                for (var y = 0; y < data.ChunkSize; y++)
                {
                    var idx = x + y * data.ChunkSize;
                    var tileToPlace = chunk.Tiles[idx];
                    if (tileToPlace != Tile.Empty.TypeId)
                    {
                        tileSet.Add((chunkPos * data.ChunkSize + new Vector2i(x, y), new Tile(tileToPlace)));
                        var indices = chunkPos * data.ChunkSize + new Vector2i(x, y);
                        var previous = _map.GetTileRef(uid, grid, indices).Tile.TypeId;
                        if (previous != tileToPlace) changedTiles.Add((indices, previous, tileToPlace));
                    }
                }
            }
        }
        _map.SetTiles(uid, grid, tileSet);
        foreach (var (indices, before, after) in changedTiles)
            audit.Write("tile-restored", uid, null,
                $"tile_indices={indices} tile_before={audit.Tile(before)} tile_after={audit.Tile(after)} charges_spent=0 snapshot={data.SnapshotVersion}");

        var lineages = EntityManager.System<ShipRepairLineageSystem>();
        using var reconstruction = lineages.BeginBatch();
        foreach (var chunk in data.Chunks.Values)
        {
            foreach (var (_, spec) in chunk.Entities)
            {
                var coords = new EntityCoordinates(uid, spec.LocalPosition);

                if (lineages.TryFindCurrent(spec, out var original))
                {
                    var origXform = Transform(original);
                    if (origXform.Coordinates.TryDistance(EntityManager, coords, out var distance) && distance <= 0.01f)
                        continue;
                }

                var protoId = data.EntityPalette[spec.ProtoIndex];
                if (!lineages.TryReconstruct(uid, spec, protoId, out _, out var error))
                {
                    audit.Write("rejected", uid, null,
                        $"reason={error} prototype={protoId} lineage={spec.RepairLineage} blueprint_position={spec.LocalPosition}");
                    shell.WriteError(Loc.GetString(error));
                    return;
                }
            }
        }
        reconstruction.Commit();
        audit.Write("command-completed", uid, null, $"snapshot={data.SnapshotVersion} changed_tiles={changedTiles.Count}");

        Dirty(uid, data);
    }

    [AdminCommand(AdminFlags.Admin)]
    public void SnapshotGridCmd(IConsoleShell shell, string argstr, string[] args)
    {
        if (!EntityUid.TryParse(args[0], out var uid))
        {
            shell.WriteError("Couldn't parse entity.");
            return;
        }

        GenerateRepairData(uid);
    }
}
