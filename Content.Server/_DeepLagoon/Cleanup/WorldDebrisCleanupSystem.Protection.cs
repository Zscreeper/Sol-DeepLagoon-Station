using System.Numerics;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server._Mono.Cleanup;
using Content.Server.Destructible;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Components;
using Content.Shared.Weapons.Misc;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class WorldDebrisCleanupSystem
{
    [Dependency] private AdminCleanupSystem _admin = default!;
    [Dependency] private PersonalStorageSystem _storage = default!;
    [Dependency] private LooseItemCleanupSystem _items = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    private readonly List<(EntityUid Map, EntityUid Uid, Box2 Bounds)> _traffic = new();
    private readonly HashSet<EntityUid> _seen = new();
    private GameTick? _trafficTick;

    private Box2 Bounds(EntityUid uid, TransformComponent xform) =>
        TryComp<MapGridComponent>(uid, out var grid)
            ? _transform.GetWorldMatrix(xform).TransformBox(grid.LocalAABB)
            : Box2.CenteredAround(_transform.GetWorldPosition(xform), Vector2.One);

    private void AddTraffic(EntityUid uid)
    {
        if (!_seen.Add(uid) || !TryComp(uid, out TransformComponent? x) ||
            x.MapUid is not { } map || MetaData(uid).EntityPaused || TerminatingOrDeleted(uid)) return;
        var bounds = Bounds(uid, x);
        if (TryComp<PhysicsComponent>(uid, out var body))
            bounds = Box2.Union(bounds, bounds.Translated(_physics.GetMapLinearVelocity(uid, body, x) * 2f));
        _traffic.Add((map, uid, bounds));
    }

    private bool Nearby(EntityUid grid, bool fresh = false)
    {
        // Reuse a single broad phase for all checks in this tick. The active pilot's
        // hull matters even when the owner is absent or the ship is unregistered.
        if (fresh || _trafficTick != _clock.CurTick)
        {
            _trafficTick = _clock.CurTick;
            _traffic.Clear();
            _seen.Clear();
            var players = EntityQueryEnumerator<ActorComponent, TransformComponent>();
            while (players.MoveNext(out var uid, out _, out var x))
            {
                if (HasComp<GhostComponent>(uid)) continue;
                AddTraffic(uid);
                if (x.GridUid is { } ship && !HasComp<WorldDebrisCleanupComponent>(ship)) AddTraffic(ship);
            }
            var ships = EntityQueryEnumerator<ShipOwnershipComponent, MapGridComponent>();
            while (ships.MoveNext(out var ship, out _, out _)) AddTraffic(ship);
        }
        var xform = Transform(grid);
        var bounds = Bounds(grid, xform);
        foreach (var other in _traffic)
        {
            if (other.Map != xform.MapUid || other.Uid == grid) continue;
            var dx = MathF.Max(0, MathF.Max(bounds.Left - other.Bounds.Right, other.Bounds.Left - bounds.Right));
            var dy = MathF.Max(0, MathF.Max(bounds.Bottom - other.Bounds.Top, other.Bounds.Bottom - bounds.Top));
            if (dx * dx + dy * dy <= 128f * 128f) return true;
        }
        return false;
    }

    private bool IsCargo(EntityUid uid, TransformComponent x) => x.Anchored || _admin.FloorKind(uid) ||
        HasComp<DestructibleComponent>(uid) || HasComp<MobStateComponent>(uid) || IsRock(uid) ||
        x.ParentUid == x.GridUid && HasComp<PhysicsComponent>(uid) && Prototype(uid) != null;

    // Manager previews may observe a flyby before automatic polling enters its
    // final grace window. Keep this observation separate from authored timers.
    private readonly Dictionary<EntityUid, TimeSpan> _managerTraffic = new();

    internal bool CanContinue(EntityUid uid, bool checkTraffic = true, bool beforeFirstBranch = false,
        Component? managerTimer = null, bool preview = false)
    {
        if (!Enabled || !TryComp<WorldDebrisCleanupComponent>(uid, out var state) ||
            state.Origin == Guid.Empty || MetaData(uid).EntityPaused || _chunks.IsRetiring(uid) ||
            _chunks.IsStagingMap(Transform(uid).MapUid) ||
            (managerTimer == null ? _clock.CurTime < Due(uid, state) :
                !ReferenceEquals(state, managerTimer) || _clock.CurTime < state.ActivityUntil)) return false;
        // A ship can move after the scan but before the first destructive
        // operation in the same tick. Do not trust the scan's broad phase here.
        if (checkTraffic && Nearby(uid, beforeFirstBranch))
        {
            if (preview)
            {
                _managerTraffic[uid] = _clock.CurTime + Grace + CheckInterval;
                return false;
            }
            state.ClearAfter = _clock.CurTime + Grace + CheckInterval;
            state.Blocked = "nearby";
            return false;
        }
        if (_clock.CurTime < state.ClearAfter ||
            managerTimer != null && _clock.CurTime < _managerTraffic.GetValueOrDefault(uid)) return false;
        if (!_age.IsUnclaimedCleanupGrid(uid) || Linked(uid))
        {
            if (!preview) state.Blocked = "ownership_or_link";
            return false;
        }
        if (!preview) state.Blocked = null;
        return true;
    }

    private bool Linked(EntityUid uid) => HasComp<TetheredComponent>(uid) ||
        TryComp<JointComponent>(uid, out var joints) && joints.JointCount != 0 ||
        TryComp<JointRelayTargetComponent>(uid, out var relay) && relay.Relayed.Count != 0;

    // Validate a whole branch even if its parent is original loot. Deposits inside a
    // generated locker must not get deleted with the locker or split from their bag.
    internal bool SafeBranch(EntityUid grid, EntityUid top, List<EntityUid>? transfers = null)
    {
        if (!TryComp<WorldDebrisCleanupComponent>(grid, out var state)) return false;
        var foreign = false;
        var todo = _inspection;
        todo.Clear();
        todo.Push(top);
        while (todo.TryPop(out var uid))
        {
            if (!InspectDebrisMember(state, uid, out var deposit)) return false;
            var x = Transform(uid);
            if (deposit)
            {
                if (transfers == null) return false;
                foreign = true;
            }
            var children = x.ChildEnumerator;
            while (children.MoveNext(out var child)) todo.Push(child);
        }
        if (!foreign) return true;
        if (Kind(grid, state) == DebrisCleanupKind.SmallFragment || Transform(top).Anchored ||
            Transform(top).ParentUid != grid || !_items.CanEject(top)) return false;
        transfers!.Add(top);
        return true;
    }

    private readonly Stack<EntityUid> _inspection = new();

    private bool InspectDebrisMember(WorldDebrisCleanupComponent state, EntityUid uid, out bool foreign)
    {
        foreign = false;
        if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) || MetaData(uid).EntityPaused ||
            HasComp<AdminCleanupProtectedComponent>(uid) || HasComp<CleanupImmuneComponent>(uid) ||
            EntityManager.System<CargoProtectionSystem>().IsProtected(uid) ||
            HasComp<ApartmentElevatorReservedComponent>(uid) || _storage.IsReserved(uid) ||
            _admin.PlayerEvidence(uid) || Linked(uid) || HasComp<MapGridComponent>(uid))
            return false;
        var x = Transform(uid);
        foreign = IsCargo(uid, x) && (!TryComp<WorldDebrisStockComponent>(uid, out var stock) || stock.Origin != state.Origin);
        return !foreign || !x.Anchored;
    }

    internal void RecordSeparation() => CargoSeparated++;
}
