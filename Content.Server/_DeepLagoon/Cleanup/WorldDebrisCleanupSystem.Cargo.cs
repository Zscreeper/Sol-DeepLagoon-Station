using Content.Shared.Stacks;
using Robust.Shared.Containers;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Server._DeepLagoon.Cleanup;

internal enum CargoScanResult : byte { Pending, Ready, Blocked }

/// <summary>One read-only traversal for either an F7 preview or a retirement. Never reuse a preview as authority to move.</summary>
internal sealed class GridCargoScan
{
    internal readonly record struct Member(EntityUid Uid, EntityUid Parent, string? Container, int Count);
    internal readonly List<EntityUid> Releases = new();
    internal readonly List<EntityUid> Members = new();
    internal readonly Dictionary<EntityUid, Member> Proof = new();
    internal readonly List<Member> Branch = new();
    internal readonly Dictionary<EntityUid, int> BranchSizes = new();
    internal readonly Stack<TransformChildrenEnumerator> Parents = new();
    internal EntityUid Grid;
    internal EntityUid Map;
    internal EntityUid Top;
    internal Component? Owner;
    internal Guid Identity;
    internal bool Foreign;
    internal bool Transferable;
    internal int Publish = -1;
    internal CargoScanResult Result;
    internal int Visited;

    internal bool SameCargo(GridCargoScan other)
    {
        if (Result != CargoScanResult.Ready || other.Result != CargoScanResult.Ready || Grid != other.Grid || Map != other.Map ||
            Identity != other.Identity || !ReferenceEquals(Owner, other.Owner) || Releases.Count != other.Releases.Count ||
            Proof.Count != other.Proof.Count) return false;
        foreach (var (uid, expected) in Proof)
            if (!other.Proof.TryGetValue(uid, out var current) || current != expected) return false;
        return true;
    }
}

public sealed partial class WorldDebrisCleanupSystem
{
    [Dependency] private SharedContainerSystem _cargoContainers = default!;

    private GridCargoScan.Member CargoMember(EntityUid uid) => new(uid, Transform(uid).ParentUid,
        _cargoContainers.TryGetContainingContainer(uid, out var container) ? container.ID : null,
        TryComp<StackComponent>(uid, out var stack) ? stack.Count : 0);

    // Check both membership and cardinality. A replacement, a nested deposit and a
    // stack change all invalidate the proof even if the outer bag did not move.
    internal bool MatchesBranch(GridCargoScan scan, EntityUid top, List<EntityUid> live)
    {
        if (!scan.Proof.TryGetValue(top, out var root) || root.Parent != scan.Grid ||
            !scan.BranchSizes.TryGetValue(top, out var count) || count != live.Count) return false;
        foreach (var uid in live)
            if (!scan.Proof.TryGetValue(uid, out var member) || member != CargoMember(uid)) return false;
        return true;
    }

    internal CargoScanResult ScanCargo(EntityUid grid, bool drone, GridCargoScan scan, long deadline)
    {
        if (scan.Result == CargoScanResult.Blocked) return scan.Result;
        var npc = drone ? CompOrNull<NpcDroneCleanupComponent>(grid) : null;
        var state = drone ? null : CompOrNull<WorldDebrisCleanupComponent>(grid);
        Component? owner = drone ? npc : state;
        var identity = drone ? npc?.StockIdentity : state?.Origin;
        if (owner == null || identity == null || TerminatingOrDeleted(grid) ||
            !TryComp<TransformComponent>(grid, out var transform) || transform.MapUid is not { } map ||
            drone && !_age.InspectDroneMember(grid, npc!, grid, out _))
            return scan.Result = CargoScanResult.Blocked;

        if (scan.Owner == null)
        {
            scan.Grid = grid;
            scan.Map = map;
            scan.Owner = owner;
            scan.Identity = identity.Value;
            scan.Parents.Push(transform.ChildEnumerator);
        }
        else if (scan.Grid != grid || scan.Map != map || !ReferenceEquals(owner, scan.Owner) || scan.Identity != identity)
            return scan.Result = CargoScanResult.Blocked;
        if (scan.Result == CargoScanResult.Ready) return scan.Result;

        var cargo = EntityManager.System<DroneEjectedCargoSystem>();
        // Each cursor is owned by this read-only phase. Never carry it into the
        // transfer phase. If the underlying child set changes, abort the scan.
        for (var step = 0; step < 64 && (step == 0 || Stopwatch.GetTimestamp() < deadline); step++)
        {
            // A deposit may be the last item in a large generated container.
            // Commit the resulting proof under the same deadline as inspection.
            if (scan.Publish >= 0)
            {
                var member = scan.Branch[scan.Publish++];
                scan.Members.Add(member.Uid);
                if (!scan.Proof.TryAdd(member.Uid, member)) return scan.Result = CargoScanResult.Blocked;
                if (scan.Publish == scan.Branch.Count) scan.Publish = -1;
                continue;
            }
            var cursor = scan.Parents.Pop();
            EntityUid uid;
            bool next;
            try { next = cursor.MoveNext(out uid); }
            catch (InvalidOperationException) { return scan.Result = CargoScanResult.Blocked; }
            if (!next)
            {
                cursor.Dispose();
                if (scan.Parents.Count == 0) return scan.Result = CargoScanResult.Ready;
                if (scan.Parents.Count == 1 && scan.Foreign)
                {
                    if (!scan.Transferable || !TryComp<TransformComponent>(scan.Top, out var top) ||
                        top.Anchored || top.ParentUid != grid ||
                        (drone ? !_admin.FloorKind(scan.Top) || !_age.CanSeparateDroneCargo() :
                            Kind(grid, state!) == DebrisCleanupKind.SmallFragment || !_items.CanEjectRoot(scan.Top)))
                        return scan.Result = CargoScanResult.Blocked;
                    scan.Releases.Add(scan.Top);
                    scan.BranchSizes.Add(scan.Top, scan.Branch.Count);
                    scan.Publish = 0;
                }
                continue;
            }

            if (scan.Parents.Count == 0)
            {
                scan.Top = uid;
                scan.Branch.Clear();
                scan.Foreign = false;
                scan.Transferable = TryComp<TransformComponent>(uid, out var root) && !root.Anchored;
            }
            scan.Visited++;
            bool foreign;
            if (!(drone ? _age.InspectDroneMember(grid, npc!, uid, out foreign) :
                InspectDebrisMember(state!, uid, out foreign))) return scan.Result = CargoScanResult.Blocked;
            scan.Foreign |= foreign;
            scan.Transferable = scan.Transferable && scan.Branch.Count < 8192 && cargo.CanEjectMember(uid, !drone);
            if (scan.Transferable) scan.Branch.Add(CargoMember(uid));
            if (scan.Foreign && !scan.Transferable) return scan.Result = CargoScanResult.Blocked;
            scan.Parents.Push(cursor);
            scan.Parents.Push(Transform(uid).ChildEnumerator);
        }
        return CargoScanResult.Pending;
    }
}
