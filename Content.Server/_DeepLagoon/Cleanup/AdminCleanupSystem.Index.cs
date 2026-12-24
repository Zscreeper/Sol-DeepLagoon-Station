using Content.Server.Shuttles.Components;
using Content.Server.Storage.Components;
using Content.Shared._Mono.ShipGuns;
using Content.Shared._Mono.Ships.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Damage;
using Content.Shared.Item;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AdminCleanupSystem
{
    // One byte per occupied slot counts overlapping component types. Empty
    // pages disappear. A click captures page references only. The first write
    // to a captured page copies it, so no live ECS iterator crosses a tick.
    internal sealed class CandidateIndex
    {
        private const int Size = 1024;
        private sealed class Page(int start)
        {
            public readonly int Start = start;
            public readonly byte[] Slots = new byte[Size];
            public int Count;
            public bool Frozen;
        }

        private readonly Dictionary<int, Page> _pages = [];
        public int Count { get; private set; }

        public void Change(EntityUid uid, int delta)
        {
            var offset = uid.Id & (Size - 1);
            var key = uid.Id - offset;
            if (!_pages.TryGetValue(key, out var page))
            {
                if (delta < 0) return;
                _pages.Add(key, page = new Page(key));
            }
            if (page.Frozen)
            {
                var copy = new Page(key) { Count = page.Count };
                page.Slots.CopyTo(copy.Slots, 0);
                _pages[key] = page = copy;
            }

            ref var n = ref page.Slots[offset];
            if (delta > 0)
            {
                if (n++ == 0) { page.Count++; Count++; }
            }
            else if (n != 0 && --n == 0)
            {
                Count--;
                if (--page.Count == 0) _pages.Remove(key);
            }
        }

        public IEnumerator<EntityUid> Capture()
        {
            var pages = new Page[_pages.Count];
            _pages.Values.CopyTo(pages, 0);
            foreach (var page in pages) page.Frozen = true;
            return Enumerate(pages);
        }

        private static IEnumerator<EntityUid> Enumerate(Page[] pages)
        {
            foreach (var page in pages)
            {
                var offset = 0;
                while (offset < Size)
                {
                    var next = page.Slots.AsSpan(offset).IndexOfAnyExcept((byte)0);
                    if (next < 0) break;
                    offset += next;
                    yield return new EntityUid(page.Start + offset++);
                }
            }
        }
    }

    private readonly CandidateIndex _mobs = new(), _grids = new(), _aged = new(), _space = new(),
        _floor = new(), _drones = new(), _debris = new(), _loose = new();

    [Dependency] private IComponentFactory _componentFactory = default!;
    private readonly Dictionary<CompIdx, (CandidateIndex Main, CandidateIndex? Other)> _indexByType = [];

    private void Track<T>(CandidateIndex index, CandidateIndex? second = null) where T : Component, new() =>
        _indexByType.Add(_componentFactory.GetRegistration<T>().Idx, (index, second));

    private void OnIndexedAdd(AddedComponentEventArgs args) => ChangeIndex(args.ComponentType.Idx, args.BaseArgs.Owner, 1);
    private void OnIndexedRemove(RemovedComponentEventArgs args) => ChangeIndex(args.Idx, args.BaseArgs.Owner, -1);

    private void ChangeIndex(CompIdx type, EntityUid uid, int delta)
    {
        if (!_indexByType.TryGetValue(type, out var indexes)) return;
        indexes.Main.Change(uid, delta);
        indexes.Other?.Change(uid, delta);
    }

    private void InitializeIndex()
    {
        EntityManager.ComponentAdded += OnIndexedAdd;
        EntityManager.ComponentRemoved += OnIndexedRemove;
        Track<MobStateComponent>(_mobs);
        Track<MapGridComponent>(_grids);
        Track<AgeCleanupComponent>(_aged);
        Track<CartridgeAmmoComponent>(_aged);
        Track<LooseItemCleanupComponent>(_space);
        Track<DroneEjectedCargoComponent>(_space);
        Track<NpcDroneCleanupComponent>(_drones);
        Track<WorldDebrisCleanupComponent>(_debris);
        Track<PhysicsComponent>(_loose);
        Track<DamageableComponent>(_loose);
        Track<ItemComponent>(_floor, _loose);
        Track<ThrusterComponent>(_floor);
        Track<GasCanisterComponent>(_floor);
        Track<ShipGunTypeComponent>(_floor);
        Track<ShipGunClassComponent>(_floor);
        Track<StorageComponent>(_floor);
        Track<EntityStorageComponent>(_floor);
        Track<GunComponent>(_floor);

        SubscribeLocalEvent<EntParentChangedMessage>((ref EntParentChangedMessage ev) =>
        {
            if (_running is not { Phase: Phase.Scanning } job) return;
            job.Changed.Add(ev.Entity);
            if (job.Mode == Mode.SpaceCargo)
            {
                if (ev.OldParent is { } old) MarkCargoChanged(job, old);
                MarkCargoChanged(job, ev.Transform.ParentUid);
            }
        });
        SubscribeLocalEvent<MobStateChangedEvent>(ev =>
        {
            if (_running is { Phase: Phase.Scanning } job) job.Changed.Add(ev.Target);
        });
        SubscribeLocalEvent<MetaDataComponent, AnchorStateChangedEvent>((Entity<MetaDataComponent> ent, ref AnchorStateChangedEvent _) =>
        {
            if (_running is { Phase: Phase.Scanning } job) job.Changed.Add(ent.Owner);
        });
    }

    internal void OnManagerStackChanged(EntityUid uid)
    {
        if (_running is { Phase: Phase.Scanning } job) MarkCargoChanged(job, uid);
    }

    internal void OnSpaceDeadlineChanged(EntityUid uid)
    {
        // An existing loose marker may change from inert to timed without
        // changing parent or membership in the index.
        if (_running is { Phase: Phase.Scanning, Mode: Mode.SpaceCargo } job)
            job.Changed.Add(uid);
    }

    private void MarkCargoChanged(Operation job, EntityUid uid)
    {
        for (var depth = 0; depth < 64 && TryComp<TransformComponent>(uid, out var x); depth++)
        {
            if (uid == x.GridUid || uid == x.MapUid) return;
            job.Changed.Add(uid);
            uid = x.ParentUid;
        }
    }

    private void Snapshot(Operation job)
    {
        if (job.Mode == Mode.SleepPaused)
        {
            // The physics registry is already a compact active-only set.
            if (_physics.AwakeBodies.Count > MaximumSnapshot) throw new InvalidOperationException("Слишком много активных тел.");
            var awake = new List<EntityUid>(_physics.AwakeBodies.Count);
            foreach (var (uid, _, _) in _physics.AwakeBodies) awake.Add(uid);
            job.Total = awake.Count;
            job.Cursor = awake.GetEnumerator();
            return;
        }

        var source = job.Mode switch
        {
            Mode.DeadNpcs or Mode.PeacefulNpcs or Mode.Cleanbots => _mobs,
            Mode.Grids or Mode.ParkShips => _grids,
            Mode.Aged => _aged,
            Mode.SpaceCargo => _space,
            Mode.StationFloor or Mode.ShipFloor or Mode.OtherFloor => _floor,
            Mode.CoreDrone or Mode.StrandedDrone => _drones,
            >= Mode.Asteroid => _debris,
            _ => _loose,
        };
        job.Total = source.Count;
        job.Cursor = source.Capture();
    }

    private bool Candidate(Operation job, EntityUid uid)
    {
        if (job.Changed.Contains(uid)) { Count(job.Excluded, "changed_during_scan"); return false; }
        if (TerminatingOrDeleted(uid) || !TryComp<TransformComponent>(uid, out var x)) return false;
        switch (job.Mode)
        {
            case Mode.Cleanbots: return IsCleanbot(uid);
            case Mode.Aged:
                return HasComp<AgeCleanupComponent>(uid) || TryComp<CartridgeAmmoComponent>(uid, out var ammo) && ammo.Spent;
            case Mode.ParkShips:
                return HasComp<ShuttleComponent>(uid) && PlayerShipTrace(uid) && !HasComp<NpcDroneCleanupComponent>(uid);
            case Mode.SpaceCargo:
                return _ejected.IsTracked(uid)
                    ? TryComp<DroneEjectedCargoComponent>(uid, out var cargo) && cargo.Due > 0
                    : TryComp<LooseItemCleanupComponent>(uid, out var item) && _looseItems.HasSpaceDeadline(item);
            case Mode.CoreDrone or Mode.StrandedDrone:
                return TryComp<NpcDroneCleanupComponent>(uid, out var drone) && drone.Defeated == (job.Mode == Mode.CoreDrone);
            case Mode.StationFloor or Mode.ShipFloor or Mode.OtherFloor:
                return !x.Anchored && x.GridUid is { } grid && x.ParentUid == grid && !MetaData(uid).EntityPaused &&
                    FloorGroup(grid) == job.Mode;
            case Mode.Floor or Mode.Space:
                return !x.Anchored && x.MapUid is { } map && (x.ParentUid == map || x.ParentUid == x.GridUid) &&
                    !MetaData(uid).EntityPaused && !HasComp<MapComponent>(uid) && !HasComp<MapGridComponent>(uid);
            default: return true;
        }
    }
}
