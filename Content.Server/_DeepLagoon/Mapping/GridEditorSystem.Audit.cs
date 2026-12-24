using System.Linq;
using Content.Server.Atmos.Piping.Components;
using Content.Shared._DeepLagoon.Mapping;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Mapping;

public sealed partial class GridEditorSystem
{
    private sealed class GridEditAudit(Dictionary<string, GridEditorItem> before, EntityStringRepresentation grid, ICommonSession player)
    {
        public readonly Guid Id = Guid.NewGuid();
        public readonly DateTime Time = DateTime.UtcNow;
        public readonly Dictionary<string, GridEditorItem> Before = before;
        public readonly EntityStringRepresentation Grid = grid;
        public readonly ICommonSession Player = player;
        public readonly Dictionary<string, GridEditEntry> Failures = new();
        public readonly Dictionary<string, string> DecalReplacements = new();
        public readonly HashSet<EntityUid> Installed = new();
        public string Status = "rejected";
        public string? Error;
    }

    private sealed record GridEditEntry(string Action, GridEditItem? Before, GridEditItem? After,
        GridEditItem? Requested = null, string? Error = null)
    {
        public string Describe()
        {
            if (Before == null && After == null)
                return $"{Action} {Requested?.Describe()}: {Error}";
            if (Before != null && After != null)
                return $"{Action} {Before.Describe()} -> {After.Describe()}";
            return $"{Action} {(Before ?? After)?.Describe()}";
        }
    }

    private sealed record GridEditItem(string Id, string Kind, string Prototype, float? X, float? Y,
        object? Properties, string? Parent, string CoordinateSpace)
    {
        public string Describe()
        {
            var id = Kind == "entity" && Id.StartsWith("e:", StringComparison.Ordinal) ? "n" + Id[2..] : Id;
            return FormattableString.Invariant($"{Kind} {Prototype} ({id}) at ({X:R}, {Y:R})");
        }
    }

    private GridEditorItem ReadEditorEntity(EntityUid uid, string id, string prototype, TransformComponent transform)
        => new()
        {
            Id = id, Kind = "entity", Prototype = prototype,
            X = transform.LocalPosition.X, Y = transform.LocalPosition.Y, Rotation = (float) transform.LocalRotation.Degrees,
            Anchored = transform.Anchored,
            Color = TryComp<AtmosPipeColorComponent>(uid, out var pipeColor) ? pipeColor.Color.ToHex() : Color.White.ToHex(),
            PipeLayer = TryComp<Content.Shared.Atmos.Components.AtmosPipeLayersComponent>(uid, out var layers) ? (int) layers.CurrentPipeLayer : -1,
            GasPorts = CaptureGasPorts(uid),
        };

    private static GridEditItem DescribeAuditItem(GridEditorItem item, string? parent = null, string coordinateSpace = "grid")
    {
        static float? Finite(float value) => float.IsFinite(value) ? value : null;

        object? properties = item.Kind switch
        {
            "entity" => new { Rotation = Finite(item.Rotation), item.Anchored, Color = AuditText(item.Color, 9), item.PipeLayer, item.GasPorts },
            "tile" => new { item.Flags, item.Variant, item.Mirror },
            "decal" => new { Rotation = Finite(item.Rotation), Color = AuditText(item.Color, 9), item.Z, item.Cleanable },
            _ => null,
        };
        return new(AuditText(item.Id, 80), AuditText(item.Kind, 16), AuditText(item.Prototype, 200),
            Finite(item.X), Finite(item.Y), properties, parent, coordinateSpace);
    }

    private static string AuditText(string value, int maxLength)
    {
        var text = value.Length > maxLength ? value[..maxLength] : value;
        return text.ReplaceLineEndings(" ");
    }

    // The snapshots come from SynchronizeGrid before and after Apply. This also sees consequences
    // such as a removed floor clearing decals, and sees changes that survived a partially failed edit.
    private void LogGridEdit(Draft draft, GridEditAudit audit)
    {
        var after = draft.Items.ToDictionary(item => item.Id);
        var entries = new List<GridEditEntry>();
        var matched = new HashSet<string>();
        foreach (var (id, before) in audit.Before)
        {
            var afterId = audit.DecalReplacements.GetValueOrDefault(id, id);
            if (after.TryGetValue(afterId, out var current))
            {
                matched.Add(afterId);
                if (!before.Same(current))
                    entries.Add(new("changed", DescribeAuditItem(before), DescribeAuditItem(current)));
                continue;
            }

            var detached = before.Kind == "entity" && NetEntity.TryParse(id.AsSpan(2), out var net) &&
                TryGetEntity(net, out var uid) && uid is { } entity
                ? ReadExtraEntity(draft.Grid, entity)
                : null;
            entries.Add(detached == null
                ? new("removed", DescribeAuditItem(before), null)
                : new("left-grid", DescribeAuditItem(before), detached));
        }

        foreach (var (id, item) in after)
        {
            if (!matched.Contains(id))
                entries.Add(new("added", null, DescribeAuditItem(item)));
        }

        // Native clipboard loads may install contained items that the grid snapshot doesn't list.
        foreach (var entity in audit.Installed)
        {
            if (TerminatingOrDeleted(entity) || after.ContainsKey("e:" + GetNetEntity(entity)))
                continue;

            if (ReadExtraEntity(draft.Grid, entity) is { } item)
                entries.Add(new("added", null, item));
        }

        if (entries.Count > 0 && _discord.MappingAuditEnabled)
            AccumulateChanges(draft, entries);

        var added = entries.Count(entry => entry.Action == "added");
        var removed = entries.Count(entry => entry.Action == "removed");
        var changed = entries.Count - added - removed;
        var operation = audit.Id.ToString("N");
        var status = audit.Status;
        var error = audit.Error;
        var failed = audit.Failures.Count;
        var player = audit.Player;
        var grid = audit.Grid;
        var outcome = status is "applied" or "partial" ? "applied" : status == "interrupted" ? "interrupted" : "rejected";
        _logs.Add(LogType.AdminMessage, LogImpact.High,
            $"{player:actor} {outcome:action} grid editor draft to {grid:grid}: {changed} changed, {removed} removed, {added} added; operation={operation:operation} status={status:status} failed={failed} {error:error}");

        // Keep the text searchable by object ID and bound the number of log rows on a large paste.
        var part = 0;
        foreach (var details in entries.Concat(audit.Failures.Values).Chunk(16))
        {
            part++;
            var description = string.Join("; ", details.Select(entry => entry.Describe()));
            LogStringHandler log = $"{player:actor} grid editor operation={operation:operation} on {grid:grid} part={part}: {description}";
            log.Values["entries"] = details;
            _logs.Add(LogType.AdminMessage, LogImpact.High, ref log);
        }
    }

    private GridEditItem? ReadExtraEntity(EntityUid grid, EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || !TryComp(uid, out TransformComponent? transform) ||
            !TryComp(uid, out MetaDataComponent? metadata))
            return null;

        var item = ReadEditorEntity(uid, "e:" + GetNetEntity(uid), metadata.EntityPrototype?.ID ?? "", transform);
        var onGrid = transform.GridUid == grid;
        if (onGrid)
        {
            var (position, rotation) = _transform.GetRelativePositionRotation(transform, grid);
            item.X = position.X;
            item.Y = position.Y;
            item.Rotation = (float) rotation.Degrees;
        }

        return DescribeAuditItem(item, GetNetEntity(transform.ParentUid).ToString(), onGrid ? "grid" : "parent");
    }
}
