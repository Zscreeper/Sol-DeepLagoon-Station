using Content.Shared._Mono.ShipRepair;
using Content.Shared._Mono.ShipRepair.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._Mono.ShipRepair;

public sealed partial class ShipRepairSystem
{
    protected override IDisposable? BeginToolRepairAudit(EntityUid tool, ShipRepairDoAfterEvent args)
    {
        var audit = EntityManager.System<ShipRepairAuditSystem>();
        var details = $"do_after_id={args.DoAfter.Id} cancelled_at={args.DoAfter.CancelledTime}";
        if (args.TargetGrid is { } grid && TryComp<MapGridComponent>(grid, out var map))
            details += $" tile_before={audit.Tile(_map.GetTileRef(grid, map, args.TargetGridIndices).Tile.TypeId)}";
        if (args.TargetGrid is { } target && args.RepairId is { } repairId &&
            TryComp<ShipRepairDataComponent>(target, out var data) && TryGetChunk(data, args.TargetGridIndices, out var chunk) &&
            chunk.Entities.TryGetValue(repairId, out var spec) && spec.OriginalEntity is { } reference &&
            TryGetEntity(reference, out var original))
            details += $" previous=[{audit.Describe(original)}]";
        return audit.BeginScope(new("tool", args.User, tool, Details: details, ChargesBefore: audit.Charges(tool)));
    }

    protected override void AuditToolRepair(EntityUid tool, EntityUid user, EntityUid? grid, Vector2i indices,
        int? repairId, int cost, string outcome, string reason, EntityUid? entity = null)
    {
        try
        {
            var audit = EntityManager.System<ShipRepairAuditSystem>();
            var context = audit.Current ?? new ShipRepairAuditContext("tool", user, tool);
            var before = context.ChargesBefore ?? audit.Charges(tool);
            var after = audit.Charges(tool);
            var details = $"tile_indices={indices} repair_id={repairId} charges_requested={cost} " +
                          $"charges_before={before?.ToString() ?? "unlimited"} charges_after={after?.ToString() ?? "unlimited"} " +
                          $"charges_spent={(before - after)?.ToString() ?? "unlimited"} reason={reason}";
            if (grid is { } uid && TryComp<ShipRepairDataComponent>(uid, out var data))
            {
                details += $" snapshot={data.SnapshotVersion}";
                if (TryGetChunk(data, indices, out var chunk))
                {
                    if (repairId is { } id && chunk.Entities.TryGetValue(id, out var spec))
                        details += $" prototype={data.EntityPalette[spec.ProtoIndex]} lineage={spec.RepairLineage} position={spec.LocalPosition} original_reference={spec.OriginalEntity}";
                    else if (repairId == null && audit.Current != null)
                    {
                        var rel = GetRelativeIndices(indices, data.ChunkSize);
                        details += $" tile={audit.Tile(chunk.Tiles[rel.X + rel.Y * data.ChunkSize])}";
                    }
                }
            }
            audit.Write(outcome, grid, entity, details, context);
        }
        catch (Exception error)
        {
            Log.Warning($"SRD tool audit failed: {error.Message}");
        }
    }
}
