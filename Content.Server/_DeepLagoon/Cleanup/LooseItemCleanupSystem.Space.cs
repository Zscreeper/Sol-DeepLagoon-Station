using Content.Server._DeepLagoon.Performance;
using Content.Server.Construction.Components;
using Content.Shared.Item;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Throwing;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class LooseItemCleanupSystem
{
    [Dependency] private DroneEjectedCargoSystem _cargo = default!;
    [Dependency] private CargoProtectionSystem _protection = default!;
    [Dependency] private StagedMapDeletionSystem _retirement = default!;

    private static readonly long SpaceLifetime = TimeSpan.FromMinutes(5).Ticks;
    private static readonly long LoadedLifetime = TimeSpan.FromMinutes(30).Ticks;

    /// <summary>Resident roots only. LoadedScheduled is a subset of SpaceScheduled.</summary>
    public int SpaceScheduled { get; private set; }
    public int LoadedScheduled { get; private set; }
    public long SpaceExpired { get; private set; }
    public long LoadedExpired { get; private set; }
    public long SpaceProtected { get; private set; }

    private void InitializeSpaceItems()
    {
        SubscribeLocalEvent<EntParentChangedMessage>(OnEquipmentMoved);
        SubscribeLocalEvent<LooseItemCleanupComponent, EntParentChangedMessage>(OnSpaceParent);
        SubscribeLocalEvent<ThrownEvent>(OnThrown);
        SubscribeLocalEvent<PhysicsComponent, PullStoppedMessage>((uid, _, ev) =>
        {
            if (ev.PulledUid == uid) TrackEjected(uid);
        });
        SubscribeLocalEvent<LooseItemCleanupComponent, PullStartedMessage>((uid, age, ev) =>
        {
            if (ev.PulledUid == uid) CancelSpace(uid, age);
        });
        SubscribeLocalEvent<EntInsertedIntoContainerMessage>(OnDeposit);
    }

    private void OnThrown(ref ThrownEvent ev)
    {
        // Includes explosion throws, which have no user. Never renew a running clock
        // just because a second blast changed an already drifting object's velocity.
        if (!_protection.Touch(ev.Thrown, user: ev.User)) TrackEjected(ev.Thrown);
    }

    private void OnEquipmentMoved(ref EntParentChangedMessage args)
    {
        // An item detached from a mount may never pass through a container.
        // The root's own movement is handled separately by its guard.
        if (_protection.Any && args.OldParent is { } source && source.IsValid() &&
            HasComp<ItemComponent>(args.Entity) && !_chunks.IsStagingMap(args.Transform.MapUid))
        {
            _protection.TouchBranch(source);
            _protection.TouchBranch(args.Transform.ParentUid);
        }
        if (args.Transform.ParentUid != args.Transform.MapUid || args.Transform.GridUid != null ||
            args.OldParent is not { } old || !old.IsValid() || !HasComp<MapGridComponent>(old) ||
            HasComp<ItemComponent>(args.Entity) || !HasComp<PhysicsComponent>(args.Entity) || _chunks.IsStagingMap(old))
            return;
        TrackEjected(args.Entity);
    }

    private void OnSpaceParent(Entity<LooseItemCleanupComponent> ent, ref EntParentChangedMessage args)
    {
        if (!ent.Comp.InSpace || args.OldParent is not { } old || !old.IsValid() ||
            _chunks.IsStagingMap(old) || _chunks.IsStagingMap(args.Transform.ParentUid))
            return;
        if (args.Transform.GridUid != null || args.Transform.ParentUid != args.Transform.MapUid)
            CancelSpace(ent.Owner, ent.Comp);
    }

    private void OnDeposit(EntInsertedIntoContainerMessage ev)
    {
        if (SpaceScheduled == 0 && _cargo.ScheduledRoots == 0 && !_protection.Any) return;
        if (!_protection.Any && Transform(ev.Container.Owner).GridUid != null) return;
        // A storage listener can eject a rejected item synchronously before
        // this broadcast reaches us. That failed insertion was not a deposit.
        if (ev.Container.Contains(ev.Entity)) Replenished(ev.Container.Owner);
    }

    private bool LiveChange(EntityUid uid, TransformComponent x) =>
        x.MapUid is { } map && MetaData(uid) is { EntityPaused: false, EntityLifeStage: EntityLifeStage.MapInitialized } &&
        !_chunks.IsStagingMap(map) && !_chunks.IsRetiring(uid) && !EntityManager.IsQueuedForDeletion(uid);

    private void Replenished(EntityUid uid)
    {
        if (SpaceScheduled == 0 && _cargo.ScheduledRoots == 0 && !_protection.Any) return;
        // Transform hierarchies are acyclic. Follow them all the way to the
        // outermost loose root, including non-storage intermediary item slots.
        while (TryComp(uid, out TransformComponent? x))
        {
            if (!_protection.Any && x.GridUid != null) return;
            if (!LiveChange(uid, x)) return;
            if (_protection.Touch(uid, replenished: true)) return;
            if (x.ParentUid == x.MapUid && x.GridUid == null)
            {
                if (_cargo.IsTracked(uid) ||
                    TryComp<LooseItemCleanupComponent>(uid, out var age) && HasSpaceDeadline(age))
                    RenewLoaded(uid);
                return;
            }
            if (x.ParentUid == x.GridUid || !x.ParentUid.IsValid()) return;
            uid = x.ParentUid;
        }
    }

    // Transfer a replenished NPC batch to ordinary cargo rules. A protected
    // deposit may veto final deletion, but must never keep the shorter clock.
    internal void RenewLoaded(EntityUid uid)
    {
        _cargo.Cancel(uid);
        RenewSpace(uid, EnsureComp<LooseItemCleanupComponent>(uid), loaded: true);
    }

    internal bool HasSpaceDeadline(LooseItemCleanupComponent age) =>
        age.InSpace && age.Round == _round && age.Due > 0;

    /// <summary>Read-only preflight for a direct, unanchored cargo branch before a grid retires.</summary>
    public bool CanEject(EntityUid uid) => CanEjectRoot(uid) && _cargo.CanEject(uid, ordinary: true);

    internal bool CanEjectRoot(EntityUid uid)
    {
        if (!TryComp(uid, out TransformComponent? x) || x.Anchored || x.MapUid == null ||
            x.ParentUid != x.MapUid && x.ParentUid != x.GridUid ||
            (MetaData(uid).Flags & MetaDataFlags.InContainer) != 0 ||
            !_cleanup.FloorKind(uid) && !HasComp<MachineComponent>(uid) &&
            !(MetaData(uid).EntityPrototype != null && TryComp<PhysicsComponent>(uid, out var body) &&
              body.BodyType == BodyType.Dynamic))
            return false;
        return true;
    }

    /// <summary>Explicit ejection from a wreck or asteroid counts as an interaction. Idempotent.</summary>
    public bool TrackEjected(EntityUid uid)
    {
        if (!TryComp(uid, out TransformComponent? x) || x.GridUid != null || x.ParentUid != x.MapUid ||
            MetaData(uid).EntityLifeStage != EntityLifeStage.MapInitialized || !_cargo.InOpenSpace(uid) ||
            !CanEject(uid))
            return false;
        var age = EnsureComp<LooseItemCleanupComponent>(uid);
        if (!HasSpaceDeadline(age)) RenewSpace(uid, age);
        return true;
    }

    internal void CancelSpace(EntityUid uid, LooseItemCleanupComponent? age = null)
    {
        if (!Resolve(uid, ref age, false) || !age.InSpace) return;
        Unschedule(uid, age);
        age.InSpace = age.Loaded = false;
        age.Due = 0;
    }

    private void RenewSpace(EntityUid uid, LooseItemCleanupComponent age, bool loaded = false)
    {
        _cleanup.OnSpaceDeadlineChanged(uid);
        Unschedule(uid, age);
        age.Round = _round;
        age.InSpace = true;
        age.Loaded = loaded || _cleanup.FullStorage(uid);
        age.Due = _clock.RealTime.Ticks + (age.Loaded ? LoadedLifetime : SpaceLifetime);
        Schedule(uid, age, age.Due);
    }

    private void ProcessSpace(EntityUid uid, LooseItemCleanupComponent age, TransformComponent x, long now)
    {
        if (age.Due > now)
        {
            Schedule(uid, age, age.Due);
            return;
        }
        if (MetaData(uid).EntityPaused || _chunks.IsStagingMap(x.MapUid) || _chunks.IsRetiring(uid))
        {
            Schedule(uid, age, now + Retry);
            return;
        }
        if (x.GridUid != null || x.ParentUid != x.MapUid || _cargo.IsTracked(uid))
        {
            CancelSpace(uid, age);
            return;
        }
        // Re-read every descendant and external mind/flight reference immediately
        // before recursive deletion. A reservation can appear after a drop.
        if (!_cargo.InOpenSpace(uid) || !CanEject(uid) || _retirement.IsItemRetirementProtected(uid))
        {
            SpaceProtected++;
            Schedule(uid, age, now + Retry);
            return;
        }
        if (!age.Loaded && _cleanup.FullStorage(uid))
        {
            RenewSpace(uid, age);
            return;
        }
        var loaded = age.Loaded;
        Del(uid);
        SpaceExpired++;
        if (loaded) LoadedExpired++;
    }
}
