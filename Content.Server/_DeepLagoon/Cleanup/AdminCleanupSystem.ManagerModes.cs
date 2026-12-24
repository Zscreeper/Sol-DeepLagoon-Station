using System.Linq;
using Content.Server._DeepLagoon.SpaceEnvironment;
using Content.Server._NF.Shuttles.Components;
using Content.Server.Shuttles.Components;
using Content.Server.Storage.Components;
using Content.Shared._Mono.ShipGuns;
using Content.Shared._Mono.Ships.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Item;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Stacks;
using Content.Shared.Station.Components;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AdminCleanupSystem
{
    [Dependency] private LooseItemCleanupSystem _looseItems = default!;
    [Dependency] private DroneEjectedCargoSystem _ejected = default!;
    [Dependency] private WorldDebrisCleanupSystem _worldDebris = default!;
    private readonly HashSet<EntityUid> _managerProtected = [];

    private readonly record struct CargoMember(EntityUid Uid, EntityUid Parent, string? Container, int Units);
    private sealed record ManagerProof(EntityUid Parent, Component? Timer, long Deadline, Guid Origin, CargoMember[] Contents, GridCargoScan? Grid = null);

    private Mode? FloorGroup(EntityUid grid)
    {
        if (_age.HasShipClaim(grid) || PlayerShipTrace(grid)) return Mode.ShipFloor;
        if (HasComp<NpcDroneCleanupComponent>(grid) || HasComp<WorldDebrisCleanupComponent>(grid)) return null;
        if (HasComp<StationMemberComponent>(grid) || _initialGrids.Contains(grid) ||
            HasComp<ForceAnchorComponent>(grid) || HasComp<SpaceJunkExclusionComponent>(grid)) return Mode.StationFloor;
        // ShuttleSystem adds ShuttleComponent to every non-map grid, including
        // unpowered fragments. Require actual vessel data or an installed engine.
        return HasComp<VesselComponent>(grid) ||
            TryComp<ShuttleComponent>(grid, out var shuttle) && shuttle.LinearThrusters.Any(group => group.Count != 0)
            ? Mode.ShipFloor : Mode.OtherFloor;
    }

    private bool StepCargo(Operation job, EntityUid uid, long deadline)
    {
        if (job.Mode < Mode.CoreDrone) return true;
        if (job.Cargo == null)
        {
            job.Cargo = new GridCargoScan();
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                InspectManagerTarget(job, MakeTarget(uid), job.Phase == Phase.Applying) != null)
            {
                job.Cargo.Result = CargoScanResult.Blocked;
                return true;
            }
        }
        return _worldDebris.ScanCargo(uid, job.Mode is Mode.CoreDrone or Mode.StrandedDrone,
            job.Cargo, deadline) != CargoScanResult.Pending;
    }

    private void InspectManager(Operation job, EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
        {
            Count(job.Excluded, "missing_or_retiring");
            return;
        }
        var target = MakeTarget(uid);
        if (InspectManagerTarget(job, target, false) is { } rejection)
            Count(job.Excluded, rejection);
        else
            job.Targets.Add(target);
    }

    private string? InspectManagerTarget(Operation job, Target target, bool applying)
    {
        var mode = job.Mode;
        var uid = target.Uid;
        if (FrozenOrRetiring(uid) is { } frozen) return frozen;
        if (PlayerEvidence(uid)) return "player_or_offline_character";
        if (_cargoProtection.IsProtected(uid)) return "cargo_protected";
        if (applying ? mode < Mode.CoreDrone ? _deletion.IsItemRetirementProtected(uid) : _deletion.IsRetirementProtected(uid)
                     : _managerProtected.Contains(uid))
            return "игрок, корабль или входящий рейс";
        var x = Transform(uid);
        if (x.MapUid == null) return "nullspace";
        if (mode < Mode.CoreDrone) return InspectManagerItem(mode, target, x);

        if (!HasComp<MapGridComponent>(uid) || HasComp<MapComponent>(uid)) return "не грид";
        var scan = job.Cargo!;
        TimeSpan due;
        Component timer;
        Guid origin;
        if (mode is Mode.CoreDrone or Mode.StrandedDrone)
        {
            var kind = mode == Mode.CoreDrone ? AgeCleanupKind.DefeatedDrone : AgeCleanupKind.StrandedDrone;
            if (!TryComp<AgeCleanupComponent>(uid, out var age) || age.Kind != kind ||
                !TryComp<NpcDroneCleanupComponent>(uid, out var drone) || HasComp<WorldDebrisCleanupComponent>(uid))
                return "состояние дрона изменилось";
            if (_clock.CurTime < age.ActivityUntil) return "недавний бой или разбор";
            if (!_age.CanContinueDroneCleanup(uid, false, age)) return "дрон или груз под защитой";
            due = age.Due;
            timer = age;
            origin = drone.StockIdentity;
        }
        else
        {
            if (!TryComp<WorldDebrisCleanupComponent>(uid, out var state) || HasComp<NpcDroneCleanupComponent>(uid))
                return "нет подтверждённого происхождения";
            var expected = _worldDebris.Kind(uid, state) switch
            {
                DebrisCleanupKind.Asteroid => Mode.Asteroid,
                DebrisCleanupKind.Depleted => Mode.Depleted,
                DebrisCleanupKind.Wreck => Mode.Wreck,
                _ => Mode.Fragment,
            };
            if (mode != expected) return "другая категория обломков";
            if (_clock.CurTime < state.ActivityUntil) return "недавняя активность";
            if (!_worldDebris.CanContinue(uid, beforeFirstBranch: applying, managerTimer: state, preview: !applying))
                return "близость корабля, игрока или защита грида";
            due = _worldDebris.Due(uid, state);
            timer = state;
            origin = state.Origin;
        }

        // Preflight and final checks use live grid state. While pending the
        // caller keeps its position on this UID and resumes the same walk.
        if (scan.Result == CargoScanResult.Blocked) return "защищённый груз";
        if (scan.Result == CargoScanResult.Pending) return null;
        target.Early = due > _clock.CurTime;
        var activity = timer switch
        {
            AgeCleanupComponent droneTimer => $"в этом состоянии {Math.Max(0, (_clock.CurTime - droneTimer.Since).TotalSeconds):F0} с",
            WorldDebrisCleanupComponent debris => $"без работы {Math.Max(0, (_clock.CurTime - debris.LastActivity).TotalSeconds):F0} с",
            _ => "",
        };
        target.Info = $"Грид {GetNetEntity(uid)} · {activity} · {ManagerTime(due - _clock.CurTime)} · " +
            $"отделить груз ({scan.Releases.Count}), разобрать поэтапно";
        target.Evidence = new ManagerProof(x.ParentUid, timer, due.Ticks, origin,
            [], scan);
        return null;
    }

    private CargoMember CaptureCargo(EntityUid uid) => new(uid, Transform(uid).ParentUid,
        _containers.TryGetContainingContainer(uid, out var container) ? container.ID : null,
        TryComp<StackComponent>(uid, out var stack) ? stack.Count : 0);

    private static string ManagerTime(TimeSpan remaining) => remaining <= TimeSpan.Zero
        ? "срок наступил" : $"при проверке оставалось {Math.Ceiling(remaining.TotalSeconds)} с";

    private string? InspectManagerItem(Mode mode, Target target, TransformComponent x)
    {
        var uid = target.Uid;
        var members = new List<EntityUid>();
        long due;
        Component? timer = null;
        Guid batch = default;
        string location;
        if (mode == Mode.SpaceCargo)
        {
            if (!_ejected.InOpenSpace(uid)) return "вне открытого космоса";
            if (_ejected.IsTracked(uid))
            {
                var drone = Comp<DroneEjectedCargoComponent>(uid);
                if (!_ejected.ManagerCargoSafe(uid, members, drone.Batch)) return "груз дрона изменился или защищён";
                timer = drone;
                batch = drone.Batch;
                due = drone.Due;
                location = "Груз дрона";
            }
            else
            {
                if (!TryComp<LooseItemCleanupComponent>(uid, out var item) || !_looseItems.HasSpaceDeadline(item))
                    return "подобрано или нет срока выброса";
                if (!_looseItems.CanEject(uid) || !_ejected.ManagerCargoSafe(uid, members)) return "защищённый груз";
                timer = item;
                due = item.Due;
                location = "Космос";
            }
        }
        else
        {
            if (x.GridUid is not { } grid || FloorGroup(grid) != mode) return "грид или его категория изменились";
            if (EntityRejection(Mode.Floor, uid) is { } rejection) return rejection;
            if (!_ejected.ManagerCargoSafe(uid, members)) return "защищённый груз";
            due = _looseItems.FloorDeadline(uid, grid);
            location = $"Грид {GetNetEntity(grid)} {Name(grid)}";
        }

        if (TryComp<PullableComponent>(uid, out var pull) && pull.BeingPulled) return "сейчас перетаскивают";
        var cargo = new CargoMember[members.Count];
        for (var i = 0; i < members.Count; i++)
        {
            var member = members[i];
            cargo[i] = CaptureCargo(member);
            if (mode == Mode.SpaceCargo && member != uid &&
                (HasComp<ItemComponent>(member) || HasComp<EntityStorageComponent>(member))) target.Contents++;
        }
        Array.Sort(cargo, (a, b) => a.Uid.CompareTo(b.Uid));
        target.Early = due > _clock.RealTime.Ticks;
        var lifetime = due == 0 ? "без таймера" : ManagerTime(TimeSpan.FromTicks(due) - _clock.RealTime);
        target.Info = $"{location} · {lifetime} · " +
            (target.Contents == 0 ? "удалить" : $"удалить вместе с содержимым ({target.Contents})");
        target.Evidence = new ManagerProof(x.ParentUid, timer, due, batch, cargo);
        return null;
    }

    private bool ApplyManager(Operation job, Target target)
    {
        var uid = target.Uid;
        var current = MakeTarget(uid);
        if (InspectManagerTarget(job, current, true) is { } rejection)
        {
            Skip(job, target, rejection);
            return false;
        }
        if (target.Evidence is not ManagerProof a || current.Evidence is not ManagerProof b ||
            a.Parent != b.Parent || !ReferenceEquals(a.Timer, b.Timer) || a.Deadline != b.Deadline ||
            a.Origin != b.Origin || a.Grid != null && (b.Grid == null || !a.Grid.SameCargo(b.Grid)) ||
            !a.Contents.AsSpan().SequenceEqual(b.Contents))
        {
            Skip(job, target, "груз или срок изменились");
            return false;
        }
        if (job.Mode >= Mode.CoreDrone)
        {
            if (a.Timer == null || !_deletion.QueueManagerCleanup(uid, a.Timer, b.Grid))
            {
                Skip(job, target, "очередь отклонила удаление");
                return false;
            }
            target.Retirement = uid;
            target.State = "DELETE QUEUED";
            return true;
        }
        Del(uid);
        target.State = "REMOVED";
        job.Deleted++;
        return true;
    }
}
