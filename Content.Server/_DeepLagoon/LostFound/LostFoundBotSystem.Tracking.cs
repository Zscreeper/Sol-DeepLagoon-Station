using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Hands;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Mind.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Stacks;
using Robust.Shared.Containers;
using Robust.Shared.Maths;

namespace Content.Server._DeepLagoon.LostFound;

[RegisterComponent, UnsavedComponent]
public sealed partial class LostFoundCandidateComponent : Component;

public sealed partial class LostFoundBotSystem
{
    private sealed class Candidate(LostFoundZoneComponent zone, Vector2i tile, TimeSpan due)
    {
        public readonly LostFoundZoneComponent Zone = zone;
        public readonly Vector2i Tile = tile;
        public readonly TimeSpan Due = due;
        public bool Ready;
    }

    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(5);
    private readonly Dictionary<EntityUid, EntityUid> _holderMinds = new();
    private readonly Dictionary<EntityUid, Candidate> _items = new();
    private readonly SortedSet<(TimeSpan Due, EntityUid Item)> _schedule = new();
    private readonly List<(EntityUid Item, HandledEntityEventArgs Action)> _actions = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<LostFoundZoneComponent, ComponentStartup>((_, zone, _) => zone.IndexAreas());
        SubscribeLocalEvent<LostFoundZoneComponent, ComponentShutdown>(ShutdownZone);
        SubscribeLocalEvent<ItemComponent, GotEquippedHandEvent>(OnHeld);
        SubscribeLocalEvent<ItemComponent, ComponentRemove>((uid, _, _) =>
        {
            _holderMinds.Remove(uid);
            Forget(uid);
        });
        SubscribeLocalEvent<ItemComponent, EntGotInsertedIntoContainerMessage>((uid, _, _) => Forget(uid));
        SubscribeLocalEvent<ItemComponent, MapInitEvent>((uid, _, _) =>
        {
            // The service opens after map initialization. Unmoved starting props are not litter.
            var x = Transform(uid);
            if (TryComp<LostFoundZoneComponent>(x.ParentUid, out var zone) && zone.Bot.IsValid())
                Track(uid, x);
        });
        SubscribeLocalEvent<LostFoundCandidateComponent, StackCountChangedEvent>((uid, _, _) => Touch(uid));
        SubscribeLocalEvent<LostFoundCandidateComponent, EntInsertedIntoContainerMessage>((uid, _, _) => Touch(uid));
        SubscribeLocalEvent<LostFoundCandidateComponent, EntRemovedFromContainerMessage>((uid, _, _) => Touch(uid));
        SubscribeLocalEvent<LostFoundCandidateComponent, BoundUIOpenedEvent>((uid, _, _) => Touch(uid));
        SubscribeLocalEvent<LostFoundCandidateComponent, BoundUIClosedEvent>((uid, _, _) => Touch(uid));
        SubscribeLocalEvent<LostFoundCandidateComponent, InteractUsingEvent>((uid, _, ev) => CheckAction(uid, ev));
        SubscribeLocalEvent<LostFoundCandidateComponent, ActivateInWorldEvent>((uid, _, ev) => CheckAction(uid, ev));
        SubscribeLocalEvent<LostFoundCandidateComponent, InteractHandEvent>((uid, _, ev) => CheckAction(uid, ev));
        SubscribeLocalEvent<LostFoundCandidateComponent, PullStartedMessage>((uid, _, ev) =>
        {
            if (uid == ev.PulledUid) Forget(uid);
        });
        SubscribeLocalEvent<LostFoundCandidateComponent, PullStoppedMessage>((uid, _, ev) =>
        {
            if (uid == ev.PulledUid) Track(uid, Transform(uid), true);
        });
        SubscribeLocalEvent<LostFoundCandidateComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _holderMinds.Clear();
            _actions.Clear();
            _schedule.Clear();
            _items.Clear();
            Waiting = 0;
            Status = "Нет зоны уборки";
            _nextStep = default;
        });
    }

    private void ShutdownZone(EntityUid grid, LostFoundZoneComponent zone, ComponentShutdown args)
    {
        var remove = new List<EntityUid>();
        foreach (var (uid, item) in _items)
            if (item.Zone == zone) remove.Add(uid);
        foreach (var uid in remove) Forget(uid);
        if (!TerminatingOrDeleted(zone.Bot)) _steering.Unregister(zone.Bot);
        zone.Tiles.Clear();
        zone.Ready.Clear();
    }

    private void OnHeld(Entity<ItemComponent> item, ref GotEquippedHandEvent ev)
    {
        Forget(item);
        // Ownership follows the character who actually handled this item. Bodies can
        // change occupants before collection, and a departed mind still owns its grace period.
        if (CompOrNull<MindContainerComponent>(ev.User)?.Mind is { } mind)
            _holderMinds[item] = mind;
        else
            _holderMinds.Remove(item);
    }

    internal void OnItemMoved(Entity<ItemComponent> ent, ref MoveEvent ev)
    {
        if (ev.OnlyRotation || !ev.OldPosition.EntityId.IsValid() ||
            ev.Entity.Comp2.EntityLifeStage != EntityLifeStage.MapInitialized)
            return;
        if (ev.ParentChanged || ev.Component.ParentUid == ev.Component.GridUid)
            Track(ent, ev.Component);
    }

    // Other subscribers can handle the interaction after this callback. A failed
    // attempt must not postpone collection, even when repeated once per tick.
    private void CheckAction(EntityUid uid, HandledEntityEventArgs action)
    {
        if (_items.ContainsKey(uid)) _actions.Add((uid, action));
    }

    private void Touch(EntityUid uid)
    {
        if (TryComp(uid, out TransformComponent? x) && HasComp<LostFoundZoneComponent>(x.ParentUid))
            Track(uid, x, true);
    }

    private static Vector2i Tile(TransformComponent x) => x.LocalPosition.Floored();

    private void Track(EntityUid uid, TransformComponent x, bool restart = false)
    {
        if (!TryComp<LostFoundZoneComponent>(x.ParentUid, out var zone) || x.ParentUid != x.GridUid ||
            x.Anchored || !zone.Tiles.ContainsKey(Tile(x)) || TerminatingOrDeleted(uid) ||
            (MetaData(uid).Flags & MetaDataFlags.InContainer) != 0)
        {
            Forget(uid);
            return;
        }

        var tile = Tile(x);
        var due = _clock.RealTime + Grace;
        if (_items.TryGetValue(uid, out var previous))
        {
            if (!restart && previous.Zone == zone)
            {
                if (previous.Tile == tile) return;
                // A nudge can change the destination without renewing the deadline.
                due = previous.Due;
            }
            Forget(uid);
        }
        EnsureComp<LostFoundCandidateComponent>(uid);
        _items.Add(uid, new Candidate(zone, tile, due));
        _schedule.Add((due, uid));
    }

    private void Forget(EntityUid uid)
    {
        if (!_items.Remove(uid, out var item)) return;
        if (!item.Ready)
        {
            _schedule.Remove((item.Due, uid));
            return;
        }
        Waiting--;
        if (item.Zone.Ready.TryGetValue(item.Tile, out var group) && group.Remove(uid) && group.Count == 0)
            item.Zone.Ready.Remove(item.Tile);
    }

    private void OnExamine(EntityUid uid, LostFoundCandidateComponent item, ExaminedEvent args)
    {
        if (!_items.TryGetValue(uid, out var candidate) || !_storage.CanStore(uid))
            return;
        var left = candidate.Due - _clock.RealTime;
        args.PushMarkup(Loc.GetString(left > TimeSpan.Zero ? "dl-finder-countdown" : "dl-finder-due",
            ("time", TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(left.TotalSeconds))).ToString(@"mm\:ss"))));
    }

    private bool CanCollect(EntityUid uid, Candidate item) =>
        !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
        TryComp(uid, out TransformComponent? x) && x.ParentUid == x.GridUid && Tile(x) == item.Tile &&
        TryComp<LostFoundZoneComponent>(x.ParentUid, out var zone) && zone == item.Zone &&
        !x.Anchored && (!TryComp<PullableComponent>(uid, out var pull) || !pull.BeingPulled) &&
        _storage.CanStore(uid);

    private void FlushInteractions()
    {
        foreach (var (uid, action) in _actions)
            if (action.Handled && _items.ContainsKey(uid)) Touch(uid);
        _actions.Clear();
    }

    internal void PromoteDue(TimeSpan now)
    {
        FlushInteractions();
        // Bound tree inspections even when many simultaneous drops reach five minutes.
        for (var n = 0; n < 8 && _schedule.Count != 0 && _schedule.Min.Due <= now; n++)
        {
            var next = _schedule.Min;
            var uid = next.Item;
            _schedule.Remove(next);
            var item = _items[uid];
            if (!CanCollect(uid, item))
            {
                _items.Remove(uid);
                continue;
            }
            if (!item.Zone.Ready.TryGetValue(item.Tile, out var group))
                item.Zone.Ready.Add(item.Tile, group = new HashSet<EntityUid>());
            group.Add(uid);
            item.Ready = true;
            Waiting++;
        }
    }
}
