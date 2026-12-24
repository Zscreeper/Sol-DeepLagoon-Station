using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AgeCleanupSystem
{
    [Dependency] private ThrusterSystem _droneThrusters = default!;
    private readonly HashSet<EntityUid> _stranded = new();
    private readonly List<EntityUid> _recovered = new();

    public int StrandedDroneCount => _stranded.Count;
    public long DroneThrustLosses { get; private set; }
    public long DroneThrustRecoveries { get; private set; }

    private void InitializeDronePropulsion()
    {
        SubscribeLocalEvent<ThrusterComponent, ComponentStartup>((uid, _, _) =>
        {
            if (TryComp<NpcDroneCleanupComponent>(Transform(uid).GridUid, out var drone))
                RegisterLinearEngine(drone, uid);
        });
        SubscribeLocalEvent<ThrusterComponent, EntParentChangedMessage>(OnEngineMoved);
        SubscribeLocalEvent<ThrusterComponent, ComponentRemove>((uid, _, _) =>
        {
            if (TryComp(uid, out TransformComponent? x) && TryComp<NpcDroneCleanupComponent>(x.GridUid, out var drone))
                drone.LinearEngines.Remove(uid);
        });
        InitializeDroneCombat();
    }

    private void OnEngineMoved(Entity<ThrusterComponent> ent, ref EntParentChangedMessage args)
    {
        if (TryComp<NpcDroneCleanupComponent>(args.OldParent, out var source))
            source.LinearEngines.Remove(ent.Owner);
        if (TryComp<NpcDroneCleanupComponent>(args.Transform.GridUid, out var destination))
            RegisterLinearEngine(destination, ent.Owner);
    }

    private void RegisterLinearEngine(NpcDroneCleanupComponent drone, EntityUid uid)
    {
        if (!TryComp<ThrusterComponent>(uid, out var engine) || engine.Type != ThrusterType.Linear)
            return;
        drone.LinearEngines.Add(uid);
        drone.HadLinearThrusters |= Transform(uid).Anchored;
    }

    // The local index also sees engines which have lost power and are absent
    // from ShuttleComponent.LinearThrusters. Never infer thrust from velocity.
    private bool HasLinearThrust(EntityUid grid, NpcDroneCleanupComponent drone)
    {
        foreach (var uid in drone.LinearEngines)
        {
            if (!TryComp<ThrusterComponent>(uid, out var engine) || engine.Type != ThrusterType.Linear ||
                TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !TryComp(uid, out TransformComponent? x) || x.GridUid != grid || x.ParentUid != grid || !x.Anchored)
                continue;
            drone.HadLinearThrusters = true;
            if (engine.Thrust > 0 && engine.IsOn && _droneThrusters.CanEnable(uid, engine))
                return true;
        }
        return false;
    }

    private bool LostPropulsion(EntityUid grid, NpcDroneCleanupComponent drone)
    {
        if (!SalvageEnabled || !drone.CoresInitialized || drone.Defeated || drone.Cores.Count == 0 ||
            HasLinearThrust(grid, drone) || !drone.HadLinearThrusters)
            return false;
        foreach (var core in drone.Cores)
            if (!TerminatingOrDeleted(core) && !EntityManager.IsQueuedForDeletion(core) && Transform(core).GridUid == grid)
                return true;
        return false;
    }

    internal static bool IsDroneTimer(AgeCleanupKind kind) =>
        kind is AgeCleanupKind.DefeatedDrone or AgeCleanupKind.StrandedDrone;

    // Grid appraisal and cold storage can run before the next ten-second age
    // pass. Route disabled ships by live capabilities, even with no timer yet.
    internal bool UsesDroneCleanup(EntityUid uid) => TryComp<NpcDroneCleanupComponent>(uid, out var drone) &&
        (drone.Defeated || LostPropulsion(uid, drone));

    private bool IsUnclaimedStrandedDrone(EntityUid uid) => TryComp<NpcDroneCleanupComponent>(uid, out var drone) &&
        LostPropulsion(uid, drone) && IsUnclaimedCleanupGrid(uid);

    internal bool IsUnclaimedSalvageDrone(EntityUid uid)
    {
        if (!TryComp<NpcDroneCleanupComponent>(uid, out var drone)) return false;
        if (drone.Defeated) return IsUnclaimedDefeatedDrone(uid);
        // A paused or staging graph can have uninitialised electrical networks.
        // Keep an observed outage resident, but never start one from that state.
        if (MetaData(uid).EntityPaused) return _stranded.Contains(uid);
        return LostPropulsion(uid, drone) && IsUnclaimedCleanupGrid(uid);
    }

    private bool RefreshDronePropulsion(EntityUid uid, NpcDroneCleanupComponent drone)
    {
        if (drone.Defeated || MetaData(uid).EntityPaused) return false;
        if (!LostPropulsion(uid, drone) || !IsUnclaimedCleanupGrid(uid))
        {
            if (_stranded.Contains(uid))
                CancelStrandedTimer(uid, drone);
            return false;
        }
        if (!_stranded.Contains(uid))
        {
            Mark(uid, AgeCleanupKind.StrandedDrone, DroneLifetime);
            DroneThrustLosses++;
        }
        return true;
    }

    private void CancelStrandedTimer(EntityUid uid, NpcDroneCleanupComponent drone)
    {
        if (HasLinearThrust(uid, drone)) DroneThrustRecoveries++;
        RemComp<AgeCleanupComponent>(uid);
    }

    // Check only currently stranded grids each simulation tick. Even a brief
    // recovery between two age passes invalidates the continuous outage.
    private void CheckThrustRecovery()
    {
        if (_stranded.Count == 0) return;
        _recovered.Clear();
        foreach (var uid in _stranded)
        {
            if (TerminatingOrDeleted(uid) || MetaData(uid).EntityPaused) continue;
            if (!TryComp<NpcDroneCleanupComponent>(uid, out var drone) || !LostPropulsion(uid, drone))
                _recovered.Add(uid);
        }
        foreach (var uid in _recovered)
        {
            if (TryComp<NpcDroneCleanupComponent>(uid, out var drone))
                CancelStrandedTimer(uid, drone);
            else
                RemComp<AgeCleanupComponent>(uid);
        }
    }
}
