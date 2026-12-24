using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.DiscordLink;
using Content.Server.GameTicking;
using Robust.Server.Console;
using Robust.Shared.Placement;
using Robust.Shared.Player;

namespace Content.Server.Placement;

public sealed partial class PlacementLoggerSystem
{
    [Dependency] private DiscordLinkSystem _discord = default!;
    [Dependency] private IServerConsoleHost _console = default!;
    [Dependency] private GameTicker _ticker = default!;

    private void ReportEntities(PlacementEntityEvent ev, ICommonSession actor)
    {
        var groups = ev.Entities.GroupBy(change => (
            Parent: change.Coordinates.EntityId,
            Prototype: CompOrNull<MetaDataComponent>(change.Entity)?.EntityPrototype?.ID ?? "<?>"));
        var items = groups.Select(group => new MappingAuditItem("entity", group.Key.Prototype, group.Count(),
            Location(group.Key.Parent, group.Select(change => change.Coordinates.Position)))).ToArray();
        Report(actor, ev.PlacementEventAction == PlacementEventAction.Create ? "create" : "erase", items);
    }

    private void ReportTiles(PlacementTileEvent ev, ICommonSession actor)
    {
        var prototype = _tileDefinitionManager[ev.Tile.TypeId].ID;
        var items = ev.Grids.Where(change => change.Indices.Count > 0).Select(change =>
            new MappingAuditItem("tile", prototype, change.Indices.Count,
                Location(change.Grid, change.Indices.Select(index => new Vector2(index.X, index.Y))))).ToArray();
        Report(actor, ev.Tile.IsEmpty ? "clearTiles" : "tiles", items);
    }

    private string Location(EntityUid parent, IEnumerable<Vector2> positions)
    {
        var min = new Vector2(float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity);
        foreach (var point in positions)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        static string Format(Vector2 v) => FormattableString.Invariant($"({v.X:0.##}, {v.Y:0.##})");
        var place = TryComp(parent, out MetaDataComponent? meta)
            ? $"{meta.EntityName} [{GetNetEntity(parent)}]" : $"[{parent}]";
        return $"{place} {Format(min)}" + (max == min ? "" : $" … {Format(max)}");
    }

    private void Report(ICommonSession actor, string action, MappingAuditItem[] items)
    {
        if (items.Length > 0)
            _discord.ReportMapping(new MappingAuditEvent(Guid.NewGuid(), DateTime.UtcNow, _ticker.RoundId,
                actor.Name, actor.UserId.UserId, action, items));
    }
}
