using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server._DV.Mail.Components;
using Content.Server._Mono.Cleanup;
using Content.Server.StationEvents.Components;
using Content.Shared.Body.Organ;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Misc;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Server._DeepLagoon.Cleanup;

/// <summary>
/// Only the ejected root has a deadline. Batch identifies its original contents
/// across same-round SpaceChunks saves without references to items taken away.
/// </summary>
[RegisterComponent]
public sealed partial class DroneEjectedCargoComponent : Component
{
    [DataField] public Guid Batch;
    [DataField] public Guid Round;
    [DataField] public long Due;
    public long Scheduled;
}

public sealed partial class DroneEjectedCargoSystem : EntitySystem
{
    [Dependency] private IGameTiming _clock = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SpaceChunkSystem _chunks = default!;
    [Dependency] private AdminCleanupSystem _cleanup = default!;
    [Dependency] private PersonalStorageSystem _storage = default!;
    [Dependency] private StagedMapDeletionSystem _retirement = default!;

    private Guid _round = Guid.NewGuid();
    private readonly SortedSet<(long At, EntityUid Uid)> _checks = new();
    private enum Inspection { Safe, Protected, Paused }
    public int ScheduledRoots => _checks.Count;
    public long ExpiredRoots { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DroneEjectedCargoComponent, ComponentStartup>((uid, cargo, _) => Schedule(uid, cargo));
        SubscribeLocalEvent<DroneEjectedCargoComponent, ComponentRemove>((uid, cargo, _) => Unschedule(uid, cargo));
        SubscribeLocalEvent<DroneEjectedCargoComponent, EntityUnpausedEvent>(OnUnpaused);
        SubscribeLocalEvent<DroneEjectedCargoComponent, EntParentChangedMessage>(OnParentChanged);
        SubscribeLocalEvent<DroneEjectedCargoComponent, EntGotInsertedIntoContainerMessage>((uid, cargo, _) =>
        {
            if (cargo.Due > 0) RemComp<DroneEjectedCargoComponent>(uid);
        });
        SubscribeLocalEvent<DroneEjectedCargoComponent, JointAddedEvent>((uid, _, _) => RemComp<DroneEjectedCargoComponent>(uid));
        SubscribeLocalEvent<DroneEjectedCargoComponent, PullStartedMessage>((uid, _, args) =>
        {
            if (args.PulledUid == uid) RemComp<DroneEjectedCargoComponent>(uid);
        });
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _checks.Clear();
            ExpiredRoots = 0;
            _round = Guid.NewGuid();
        });
    }

    internal bool IsTracked(EntityUid uid) => TryComp<DroneEjectedCargoComponent>(uid, out var cargo) &&
        cargo.Due > 0 && cargo.Round == _round && _cfg.GetCVar(AgeCleanupCVars.DroneSalvageEnabled);

    internal void Cancel(EntityUid uid)
    {
        if (HasComp<DroneEjectedCargoComponent>(uid)) RemComp<DroneEjectedCargoComponent>(uid);
    }

    internal void RenewStack(EntityUid uid)
    {
        var seconds = _cfg.GetCVar(AgeCleanupCVars.DroneEjectedSeconds);
        if (!float.IsFinite(seconds) || seconds <= 0 ||
            !TryComp<DroneEjectedCargoComponent>(uid, out var cargo) || !IsTracked(uid))
            return;
        Unschedule(uid, cargo);
        cargo.Due = _clock.RealTime.Ticks + TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 86400)).Ticks;
        Schedule(uid, cargo);
    }

    // A letter or an organ can have an independent age timer inside an ejected
    // bag. Such a timer may resume only after the batch is recovered or cancelled.
    internal bool IsInTrackedBatch(EntityUid uid)
    {
        // AgeCleanup also calls this for detached machines and crates. Their legacy
        // debris deadline cannot supersede the real-time deadline of recovered cargo.
        if (TryComp<LooseItemCleanupComponent>(uid, out var item) && item.InSpace &&
            EntityManager.System<LooseItemCleanupSystem>().HasSpaceDeadline(item))
            return true;
        if (!TryComp<DroneEjectedCargoComponent>(uid, out var member) || member.Round != _round)
            return false;
        var batch = member.Batch;
        while (member.Due == 0)
        {
            uid = Transform(uid).ParentUid;
            if (!TryComp(uid, out member) || member.Batch != batch || member.Round != _round)
                return false;
        }
        return _cfg.GetCVar(AgeCleanupCVars.DroneSalvageEnabled);
    }

    internal bool CanEject(EntityUid root, bool ordinary = false) =>
        Inspect(root, new List<EntityUid>(), ordinary: ordinary) == Inspection.Safe;

    internal bool ManagerCargoSafe(EntityUid root, List<EntityUid> branch, Guid? batch = null, bool ordinary = false,
        int maxMembers = 8192) => Inspect(root, branch, batch, ordinary, maxMembers) == Inspection.Safe;

    /// <summary>Called only after cargo has been successfully separated from an NPC wreck.</summary>
    internal void Track(EntityUid uid)
    {
        var seconds = _cfg.GetCVar(AgeCleanupCVars.DroneEjectedSeconds);
        if (!_cfg.GetCVar(AgeCleanupCVars.DroneSalvageEnabled) || !float.IsFinite(seconds) || seconds <= 0 ||
            IsTracked(uid) || !InOpenSpace(uid))
            return;

        var contents = new List<EntityUid>();
        if (Inspect(uid, contents) != Inspection.Safe) return;

        // The transfer from a wreck to a map can synchronously start a normal
        // space deadline. Only the original NPC salvage batch may now expire it.
        EntityManager.System<LooseItemCleanupSystem>().CancelSpace(uid);
        _cleanup.OnSpaceDeadlineChanged(uid);
        var batch = Guid.NewGuid();
        foreach (var member in contents)
        {
            var cargo = EnsureComp<DroneEjectedCargoComponent>(member);
            Unschedule(member, cargo);
            cargo.Batch = batch;
            cargo.Round = _round;
            cargo.Due = member == uid ? _clock.RealTime.Ticks + TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 86400)).Ticks : 0;
            Schedule(member, cargo);
        }
    }

    internal bool InOpenSpace(EntityUid uid) =>
        TryComp(uid, out TransformComponent? x) && x.GridUid == null &&
        x.MapUid is { } map && x.ParentUid == map && !HasComp<MapGridComponent>(map) &&
        TryComp<MapComponent>(map, out var world) && world.MapInitialized &&
        !_chunks.IsStagingMap(map) && !HasComp<ItemStagingComponent>(map) && _cleanup.IsLooseSpaceObject(uid);

    internal bool CanEjectMember(EntityUid uid, bool ordinary) => InspectMember(uid, ordinary) == Inspection.Safe;

    private Inspection InspectMember(EntityUid uid, bool ordinary)
    {
        if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            _chunks.IsRetiring(uid) || _retirement.IsPending(uid) || _cleanup.PlayerEvidence(uid) ||
            HasComp<MapComponent>(uid) || HasComp<MapGridComponent>(uid) || HasComp<LinkedLifecycleGridParentComponent>(uid) ||
            HasComp<MobStateComponent>(uid) || HasComp<MindContainerComponent>(uid) || HasComp<MindComponent>(uid) ||
            HasComp<AdminCleanupProtectedComponent>(uid) || HasComp<CleanupImmuneComponent>(uid) ||
            HasComp<CargoProtectionComponent>(uid) ||
            _storage.IsReserved(uid) || HasComp<ApartmentElevatorReservedComponent>(uid) ||
            HasComp<TetheredComponent>(uid) || TryComp<JointComponent>(uid, out var joint) && joint.JointCount != 0 ||
            TryComp<JointRelayTargetComponent>(uid, out var relay) && relay.Relayed.Count != 0)
            return Inspection.Protected;

        if (MetaData(uid).EntityPaused) return Inspection.Paused;
        if (ordinary && (HasComp<OrganComponent>(uid) || HasComp<MailComponent>(uid) ||
            HasComp<ProjectileComponent>(uid) || IsTracked(uid) ||
            TryComp<PullableComponent>(uid, out var pull) && pull.BeingPulled))
            return Inspection.Protected;
        return Inspection.Safe;
    }

    private Inspection Inspect(EntityUid root, List<EntityUid> contents, Guid? originalBatch = null, bool ordinary = false,
        int maxMembers = 8192)
    {
        maxMembers = Math.Min(8192, maxMembers);
        if (contents.Count >= maxMembers) return Inspection.Protected;
        contents.Add(root);
        for (var i = 0; i < contents.Count; i++)
        {
            var uid = contents[i];
            var inspection = InspectMember(uid, ordinary);
            if (inspection != Inspection.Safe) return inspection;

            if (originalBatch is { } batch && (!TryComp<DroneEjectedCargoComponent>(uid, out var member) ||
                member.Round != _round || member.Batch != batch))
                return Inspection.Protected;

            var children = Transform(uid).ChildEnumerator;
            while (children.MoveNext(out var child))
            {
                if (contents.Count >= maxMembers) return Inspection.Protected;
                contents.Add(child);
            }
        }
        return Inspection.Safe;
    }

    private void OnParentChanged(Entity<DroneEjectedCargoComponent> ent, ref EntParentChangedMessage args)
    {
        // Loading establishes the initial parent, then publishes from the private staging map.
        // Drifting, including crossing a chunk boundary, does not change parent.
        if (args.OldParent is not { } old || !old.IsValid() ||
            _chunks.IsStagingMap(old) || _chunks.IsStagingMap(args.Transform.ParentUid))
            return;
        RemComp<DroneEjectedCargoComponent>(ent.Owner);
    }

    private void OnUnpaused(Entity<DroneEjectedCargoComponent> ent, ref EntityUnpausedEvent args) =>
        Schedule(ent.Owner, ent.Comp);

    private void Unschedule(EntityUid uid, DroneEjectedCargoComponent cargo)
    {
        if (cargo.Scheduled == 0) return;
        _checks.Remove((cargo.Scheduled, uid));
        cargo.Scheduled = 0;
    }

    private void Schedule(EntityUid uid, DroneEjectedCargoComponent cargo)
    {
        if (cargo.Round != _round || cargo.Due <= 0 || cargo.Scheduled == cargo.Due) return;
        Unschedule(uid, cargo);
        cargo.Scheduled = cargo.Due;
        _checks.Add((cargo.Scheduled, uid));
    }

    public override void Update(float frameTime) => ProcessDue(_clock.RealTime.Ticks);

    internal void ProcessDue(long now)
    {
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < 32 && _checks.Count > 0; i++)
        {
            var next = _checks.Min;
            if (next.At > now || i > 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= .25) return;
            _checks.Remove(next);
            var uid = next.Uid;
            if (!TryComp<DroneEjectedCargoComponent>(uid, out var cargo)) continue;
            cargo.Scheduled = 0;
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid)) continue;
            var inspection = MetaData(uid).EntityPaused || _chunks.IsStagingMap(Transform(uid).MapUid) || _chunks.IsRetiring(uid)
                ? Inspection.Paused
                : IsTracked(uid) && InOpenSpace(uid)
                    ? Inspect(uid, new List<EntityUid>(), cargo.Batch)
                    : Inspection.Protected;
            if (inspection == Inspection.Paused)
            {
                // A large restore may unpause the contents several ticks after the bag.
                cargo.Scheduled = now + TimeSpan.FromSeconds(5).Ticks;
                _checks.Add((cargo.Scheduled, uid));
                continue;
            }

            // Check the whole live tree immediately before synchronous deletion. Anything
            // added later, including a nested deposit, cancels the accelerated cleanup.
            // External mind and flight references need not add a component
            // to the cargo. Resolve them live just before recursive deletion.
            if (inspection == Inspection.Safe && !_retirement.IsItemRetirementProtected(uid))
            {
                Del(uid);
                ExpiredRoots++;
            }
            else
                RemComp<DroneEjectedCargoComponent>(uid);
        }
    }
}
