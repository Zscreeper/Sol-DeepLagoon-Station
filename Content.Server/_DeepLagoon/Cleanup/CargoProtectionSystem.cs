using Content.Server._DeepLagoon.SpaceChunks;
using Content.Shared.GameTicking;
using Content.Shared.Hands;
using Content.Shared.Interaction;
using Content.Shared.Mind.Components;
using Content.Shared.Movement.Pulling.Events;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Cleanup;

/// <summary>
/// Present on a loose root while a staged retirement owns its return position.
/// A saved marker without a live transaction fails closed, like a failed return.
/// </summary>
[RegisterComponent]
public sealed partial class CargoProtectionComponent : Component
{
    public bool LeftGrid;
    public bool Changed;
    public bool Replenished;
    public List<EntityEventArgs>? Actions;

    public bool Handled => Actions?.Exists(ev => ev is InteractHandEvent { Handled: true } or
        InteractUsingEvent { Handled: true } or ActivateInWorldEvent { Handled: true }) == true;
}

public sealed partial class CargoProtectionSystem : EntitySystem
{
    [Dependency] private SpaceChunkSystem _chunks = default!;

    private readonly HashSet<EntityUid> _guarded = [];
    private readonly HashSet<EntityUid> _moving = [];
    private readonly HashSet<EntityUid> _actions = [];
    internal bool Any => _guarded.Count != 0;
    public int FailedReturnCount => _guarded.Count - _moving.Count;

    internal IEnumerable<EntityUid> FailedReturns()
    {
        if (FailedReturnCount == 0) yield break;
        foreach (var uid in _guarded)
            if (!_moving.Contains(uid) && !TerminatingOrDeleted(uid))
                yield return uid;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CargoProtectionComponent, ComponentStartup>((uid, _, _) => _guarded.Add(uid));
        SubscribeLocalEvent<CargoProtectionComponent, ComponentRemove>((uid, _, _) =>
        {
            _guarded.Remove(uid);
            _moving.Remove(uid);
            _actions.Remove(uid);
        });
        SubscribeLocalEvent<CargoProtectionComponent, EntParentChangedMessage>(OnParentChanged);
        SubscribeLocalEvent<CargoProtectionComponent, EntGotInsertedIntoContainerMessage>((uid, _, _) => Touch(uid));
        SubscribeLocalEvent<CargoProtectionComponent, GotEquippedHandEvent>(OnHeld);
        SubscribeLocalEvent<CargoProtectionComponent, PullStartedMessage>((uid, _, ev) =>
        {
            if (uid == ev.PulledUid) Touch(uid, user: ev.PullerUid);
        });
        SubscribeLocalEvent<CargoProtectionComponent, JointAddedEvent>((uid, _, _) => Touch(uid));
        SubscribeLocalEvent<CargoProtectionComponent, BoundUIOpenedEvent>((uid, _, ev) => Touch(uid, user: ev.Actor));
        SubscribeLocalEvent<CargoProtectionComponent, InteractHandEvent>((uid, guard, ev) => Action(uid, guard, ev.User, ev));
        SubscribeLocalEvent<CargoProtectionComponent, InteractUsingEvent>((uid, guard, ev) => Action(uid, guard, ev.User, ev));
        SubscribeLocalEvent<CargoProtectionComponent, ActivateInWorldEvent>((uid, guard, ev) => Action(uid, guard, ev.User, ev));
        SubscribeLocalEvent<EntRemovedFromContainerMessage>(ev => TouchBranch(ev.Container.Owner));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _guarded.Clear();
            _moving.Clear();
            _actions.Clear();
        });
    }

    internal bool IsProtected(EntityUid uid) => HasComp<CargoProtectionComponent>(uid);

    internal bool IsBranchProtected(EntityUid uid)
    {
        if (!Any) return false;
        while (TryComp(uid, out TransformComponent? x))
        {
            if (IsProtected(uid)) return true;
            if (!x.ParentUid.IsValid() || x.ParentUid == x.MapUid || x.ParentUid == x.GridUid) break;
            uid = x.ParentUid;
        }
        return false;
    }

    internal void Begin(EntityUid uid)
    {
        AddComp<CargoProtectionComponent>(uid);
        _moving.Add(uid);
    }

    internal bool IsUntouched(EntityUid uid)
    {
        if (!_moving.Contains(uid) || !TryComp<CargoProtectionComponent>(uid, out var guard)) return false;
        if (guard.Handled) guard.Changed = true;
        return !guard.Changed;
    }

    // Called after returning the item. OnMoved ignored both legs, preserving any
    // existing floor deadline and the item's provenance.
    internal void Release(EntityUid uid)
    {
        if (IsProtected(uid)) RemComp<CargoProtectionComponent>(uid);
    }

    internal void Keep(EntityUid uid)
    {
        // A failed settlement may already have released the guard before
        // an exception in a timer callback. Recover a durable guard as well.
        if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid)) return;
        EnsureComp<CargoProtectionComponent>(uid);
        _moving.Remove(uid);
    }

    internal void Finish(EntityUid uid, bool drone)
    {
        if (!TryComp<CargoProtectionComponent>(uid, out var guard) || TerminatingOrDeleted(uid)) return;
        var replenished = guard.Replenished;
        Release(uid);
        if (EntityManager.IsQueuedForDeletion(uid) || !TryComp(uid, out TransformComponent? x) || x.MapUid == null ||
            (MetaData(uid).Flags & MetaDataFlags.InContainer) != 0)
            return;

        var items = EntityManager.System<LooseItemCleanupSystem>();
        if (x.GridUid != null)
        {
            items.ResumeFloor(uid, x);
            return;
        }
        if (x.ParentUid != x.MapUid) return;
        if (replenished) items.RenewLoaded(uid);
        else if (drone) EntityManager.System<DroneEjectedCargoSystem>().Track(uid);
        else items.TrackEjected(uid);
    }

    private bool Player(EntityUid? uid) => uid is { } user && (HasComp<ActorComponent>(user) ||
        TryComp<MindContainerComponent>(user, out var mind) && mind.HasMind);

    private void OnHeld(Entity<CargoProtectionComponent> ent, ref GotEquippedHandEvent args) =>
        Touch(ent.Owner, user: args.User);

    internal bool Touch(EntityUid uid, bool replenished = false, EntityUid? user = null)
    {
        if (!Any || !TryComp<CargoProtectionComponent>(uid, out var guard) ||
            MetaData(uid) is not { EntityPaused: false, EntityLifeStage: EntityLifeStage.MapInitialized } ||
            _chunks.IsStagingMap(Transform(uid).MapUid))
            return false;
        // A changed shipment cannot be safely rolled back. Once rollback has
        // failed, only a deliberate player action forfeits the permanent guard.
        // A blast, automated conveyor, joint or stack merge is not a claim.
        if (!_moving.Contains(uid) && !Player(user)) return true;
        guard.Changed = true;
        guard.Replenished |= replenished;
        if (!_moving.Contains(uid)) Finish(uid, drone: false);
        return true;
    }

    internal void TouchBranch(EntityUid uid)
    {
        if (!Any) return;
        while (TryComp(uid, out TransformComponent? x))
        {
            if (Touch(uid) || !x.ParentUid.IsValid() || x.ParentUid == x.MapUid || x.ParentUid == x.GridUid) return;
            uid = x.ParentUid;
        }
    }

    private void OnParentChanged(Entity<CargoProtectionComponent> ent, ref EntParentChangedMessage ev)
    {
        if (!_moving.Contains(ent.Owner) || ev.OldParent is not { } old || !old.IsValid()) return;
        if (!ent.Comp.LeftGrid && ev.Transform.ParentUid == ev.Transform.MapUid)
        {
            ent.Comp.LeftGrid = true;
            return;
        }
        Touch(ent.Owner);
    }

    private void Action(EntityUid uid, CargoProtectionComponent guard, EntityUid user, EntityEventArgs ev)
    {
        if (!Player(user)) return;
        // A later subscriber may handle the event. An unsuccessful click must not
        // forfeit protection or prevent an otherwise safe rollback.
        (guard.Actions ??= []).Add(ev);
        _actions.Add(uid);
    }

    public override void Update(float frameTime)
    {
        if (_actions.Count == 0) return;
        foreach (var uid in _actions)
        {
            if (!TryComp<CargoProtectionComponent>(uid, out var guard) || guard.Actions == null) continue;
            if (guard.Handled)
            {
                guard.Changed = true;
                if (!_moving.Contains(uid)) Finish(uid, drone: false);
            }
            guard.Actions.Clear();
        }
        _actions.Clear();
    }
}
