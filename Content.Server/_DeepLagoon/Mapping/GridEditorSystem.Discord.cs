using System.Linq;
using Content.Server._DeepLagoon.DiscordLink;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Shared._NF.Shipyard.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Mapping;

public sealed partial class GridEditorSystem
{
    [Dependency] private DiscordLinkSystem _discord = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private ISharedPlayerManager _players = default!;

    // Keep only this tab's applied deltas. The live draft also contains changes from
    // other editors, players and the simulation, so comparing whole grids is unsafe.
    private sealed class SessionDiff(int round)
    {
        public readonly int Round = round;
        public string Grid = "";
        public string? Owner;
        public readonly Dictionary<string, (GridEditItem? Before, GridEditItem? After)> Items = new();

        public void Merge(GridEditEntry change)
        {
            var before = change.Before;
            var after = change.After;
            var key = (before ?? after!).Id;
            if (Items.Remove(key, out var previous))
                before = previous.Before;

            // Repainting a decal allocates a new ID, even when undoing the edit.
            if (before == null && after == null ||
                before != null && after != null && before with { Id = after.Id } == after)
                return;
            Items[after?.Id ?? key] = (before, after);
        }
    }

    private void AccumulateChanges(Draft draft, List<GridEditEntry> entries)
    {
        var diff = draft.Changes ??= new SessionDiff(_ticker.RoundId);
        DescribeGrid(draft.Grid, diff);
        foreach (var entry in entries)
            diff.Merge(entry);
    }

    // Clipboard imports include nested items absent from normal grid snapshots.
    // Cancel their additions only when this apply actually deletes them with the container.
    private List<(string, EntityUid)>? LiveClipboardContents(Draft draft)
    {
        List<(string, EntityUid)>? result = null;
        if (draft.Changes == null)
            return null;
        foreach (var (id, pair) in draft.Changes.Items)
        {
            if (pair.Before == null && pair.After is { Kind: "entity", Parent: not null } &&
                NetEntity.TryParse(id.AsSpan(2), out var net) && TryGetEntity(net, out var uid) &&
                uid is { } entity && !TerminatingOrDeleted(entity))
                (result ??= []).Add((id, entity));
        }
        return result;
    }

    private void DescribeGrid(EntityUid grid, SessionDiff diff)
    {
        if (TerminatingOrDeleted(grid))
            return;
        diff.Grid = $"{Name(grid)} [{GetNetEntity(grid)}]";
        var ship = CompOrNull<ParkingShuttleComponent>(grid);
        var deed = CompOrNull<ShuttleDeedComponent>(grid);
        var owner = CompOrNull<ShipOwnershipComponent>(grid)?.OwnerUserId.UserId;
        if (owner == null || owner == Guid.Empty)
            owner = ship?.OwnerAccount;
        if (ship == null && deed == null && owner == null && !HasComp<ShuttleComponent>(grid))
        {
            diff.Owner = null;
            return;
        }

        var character = deed?.ShuttleOwner;
        if (string.IsNullOrWhiteSpace(character) || character == "Unknown")
            character = ship?.OwnerAccount == owner ? ship?.OwnerName : null;
        var account = "";
        if (owner is { } id && id != Guid.Empty)
        {
            account = _players.TryGetPlayerData(new NetUserId(id), out var data)
                ? $"{data.UserName} ({id})" : id.ToString();
        }
        diff.Owner = string.Join(" · ", new[] { character, account }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (diff.Owner.Length == 0)
            diff.Owner = "неизвестен";
    }

    private void ReportChanges(ICommonSession player, Draft draft)
    {
        if (draft.Changes is not { Items.Count: > 0 } diff)
            return;
        DescribeGrid(draft.Grid, diff);
        var added = diff.Items.Values.Where(pair => pair.Before == null).Select(pair => pair.After!).ToArray();
        var removed = diff.Items.Values.Count(pair => pair.After == null);
        var prototypes = added.GroupBy(item => (item.Kind, item.Prototype))
            .Select(group => new MappingAuditItem(group.Key.Kind, group.Key.Prototype, group.Count()))
            .OrderByDescending(item => item.Count).ThenBy(item => item.Prototype, StringComparer.Ordinal).ToArray();
        _discord.ReportMapping(new MappingAuditEvent(draft.Token, DateTime.UtcNow, diff.Round, player.Name,
            player.UserId.UserId, "editor", prototypes, diff.Grid, diff.Owner, added.Length, removed,
            diff.Items.Count - added.Length - removed));
    }
}
