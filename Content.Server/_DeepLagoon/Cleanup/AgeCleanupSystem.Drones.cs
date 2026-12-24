using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server._DeepLagoon.SpaceEnvironment;
using Content.Server._Mono.Cleanup;
using Content.Server._Mono.GridClaimer;
using Content.Server._NF.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Content.Shared.Weapons.Misc;
using Robust.Server.Physics;
using Robust.Shared.Map.Components;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AgeCleanupSystem
{
    internal bool IsKeptGrid(EntityUid uid) => HasComp<AdminCleanupProtectedComponent>(uid) ||
        EntityManager.System<AdminCleanupSystem>().IsManuallyKept(uid) ||
        TryComp<ClaimableGridComponent>(uid, out var claim) && claim.Claimed;

    internal bool HasShipClaim(EntityUid uid) => HasComp<ShipOwnershipComponent>(uid) ||
        HasComp<ParkingShuttleComponent>(uid) || HasComp<ParkingStagingSnapshotComponent>(uid) ||
        HasComp<RecoveryShipOwnerComponent>(uid) || HasComp<RecoveryShipIdentityComponent>(uid) ||
        HasComp<ShuttleDeedComponent>(uid);

    // Rechecked before each destructive branch. Keep these tests local to the
    // grid; staged retirement also checks occupants, inbound flights and links.
    internal bool IsUnclaimedCleanupGrid(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            !HasComp<MapGridComponent>(uid) || HasComp<MapComponent>(uid) ||
            !TryComp<TransformComponent>(uid, out var transform) || transform.MapUid is not { } map ||
            transform.ParentUid != map || HasComp<MapGridComponent>(map) ||
            HasComp<CleanupImmuneComponent>(uid) || IsKeptGrid(uid) ||
            HasComp<StationMemberComponent>(uid) || HasComp<ApartmentProtectedGridComponent>(uid) ||
            HasComp<ForceAnchorComponent>(uid) || HasComp<SpaceJunkExclusionComponent>(uid) ||
            HasShipClaim(uid) || HasComp<FTLComponent>(uid) ||
            HasComp<TetheredComponent>(uid) || HasPlayerTow(uid))
            return false;

        var ports = EntityManager.System<DockingSystem>().GetDockPorts(uid);
        for (var i = 0; i < ports.Count; i++)
            if (ports[i].Comp.DockedWith != null)
                return false;
        return true;
    }

    internal bool IsUnclaimedDefeatedDrone(EntityUid uid)
    {
        if (!TryComp<NpcDroneCleanupComponent>(uid, out var drone) || !drone.CoresInitialized || !drone.Defeated)
            return false;
        foreach (var core in drone.Cores)
            if (!TerminatingOrDeleted(core))
                return false;
        return IsUnclaimedCleanupGrid(uid);
    }

    // Called only by the original spawner, never by component startup. On load
    // and grid split the graph may already contain player cargo.
    internal void RegisterDroneStock(EntityUid root, NpcDroneCleanupComponent drone)
    {
        if (drone.StockIdentity != Guid.Empty)
            return;

        drone.StockIdentity = Guid.NewGuid();
        var cleanup = EntityManager.System<AdminCleanupSystem>();
        var pending = new Stack<EntityUid>();
        pending.Push(root);
        while (pending.TryPop(out var uid))
        {
            if (uid != root && (Transform(uid).Anchored || HasComp<Content.Server.Destructible.DestructibleComponent>(uid) ||
                cleanup.FloorKind(uid)))
                EnsureComp<NpcDroneStockComponent>(uid).Identity = drone.StockIdentity;
            var children = Transform(uid).ChildEnumerator;
            while (children.MoveNext(out var child))
                pending.Push(child);
        }
        drone.StructuresRegistered = true;
    }

    // Once dismantling starts, newly attached cargo invalidates the staged
    // removal. The remaining graph need only be scanned before the first cut.
    internal bool CanContinueDroneCleanup(EntityUid uid, bool beforeFirstBranch, Component? managerTimer = null) =>
        TryComp<AgeCleanupComponent>(uid, out var age) && !MetaData(uid).EntityPaused &&
        (managerTimer == null ? _clock.CurTime >= age.Due :
            SalvageEnabled && ReferenceEquals(age, managerTimer) && _clock.CurTime >= age.ActivityUntil) &&
        (age.Kind == AgeCleanupKind.DefeatedDrone && IsUnclaimedDefeatedDrone(uid) ||
         age.Kind == AgeCleanupKind.StrandedDrone && IsUnclaimedStrandedDrone(uid)) &&
        (!beforeFirstBranch || !ContainsProtectedContents(uid, age.Kind));

    private void LostDroneCore(EntityUid grid, EntityUid core, NpcDroneCleanupComponent drone)
    {
        // Shutdown and reparenting can both report a single loss. Never
        // restart the clock or infer defeat from an unregistered component.
        if (!drone.Cores.Remove(core) || !drone.CoresInitialized || drone.Defeated)
            return;
        foreach (var other in drone.Cores)
            if (!TerminatingOrDeleted(other))
                return;
        drone.Defeated = true;
        // If the scheduler itself just dismantled the last core, it has already
        // waited out the full deadline. A player killing it between slices must
        // instead get a fresh wreck timer, even if a retirement was queued.
        if (EntityManager.System<StagedMapDeletionSystem>().DeletingDroneBranch == core &&
            TryComp<AgeCleanupComponent>(grid, out var retiring) && retiring.Kind == AgeCleanupKind.StrandedDrone)
        {
            retiring.Kind = AgeCleanupKind.DefeatedDrone;
            _stranded.Remove(grid);
            return;
        }
        var activity = TimeSpan.Zero;
        if (_stranded.Contains(grid) && TryComp<AgeCleanupComponent>(grid, out var stranded))
        {
            activity = stranded.ActivityUntil;
            RemComp<AgeCleanupComponent>(grid);
        }
        if (IsUnclaimedCleanupGrid(grid))
        {
            Mark(grid, AgeCleanupKind.DefeatedDrone, DroneLifetime);
            Comp<AgeCleanupComponent>(grid).ActivityUntil = activity;
        }
    }

    internal void OnDroneGridSplit(Entity<NpcDroneCleanupComponent> source, ref PostGridSplitEvent args)
    {
        // At this point all anchored and loose entities of this fragment have
        // moved. Only a known NPC hull can confer provenance on a fresh grid.
        if (args.OldGrid != source.Owner || !source.Comp.CoresInitialized ||
            !source.Comp.Defeated && source.Comp.Cores.Count == 0 ||
            !IsUnclaimedCleanupGrid(source.Owner) || !IsUnclaimedCleanupGrid(args.Grid) ||
            HasComp<NpcDroneCleanupComponent>(args.Grid))
            return;

        var fragment = EnsureComp<NpcDroneCleanupComponent>(args.Grid);
        fragment.StockIdentity = source.Comp.StockIdentity;
        fragment.StructuresRegistered = source.Comp.StructuresRegistered;
        fragment.HadLinearThrusters |= source.Comp.HadLinearThrusters;
        // Startup rebuilds the core list from the new grid. In particular a
        // fragment carrying a live core must not inherit the wreck's timer.
        if (fragment.CoresInitialized && fragment.Cores.Count == 0)
        {
            fragment.Defeated = true;
            Mark(args.Grid, AgeCleanupKind.DefeatedDrone, DroneLifetime);
            if (source.Comp.Defeated && TryComp<AgeCleanupComponent>(source.Owner, out var original) &&
                original.Kind == AgeCleanupKind.DefeatedDrone)
            {
                var age = Comp<AgeCleanupComponent>(args.Grid);
                age.Since = original.Since;
                age.Due = original.Due;
                age.ActivityUntil = original.ActivityUntil;
            }
        }
        else
            RefreshDronePropulsion(args.Grid, fragment);
    }
}
