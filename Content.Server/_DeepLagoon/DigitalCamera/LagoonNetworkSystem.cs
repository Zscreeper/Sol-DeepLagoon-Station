using System.Numerics;
using Content.Server._DeepLagoon.Apartments;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared.Emp;
using Content.Shared.Power.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class LagoonNetworkSystem : EntitySystem
{
    private const float StationRadius = 10000f;

    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _stationsByMap = new();
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _beaconsByGrid = new();
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _apcsByGrid = new();
    private readonly HashSet<EntityUid> _longRangeRelays = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<LagoonNetworkStationComponent, ComponentStartup>(OnStationStartup);
        SubscribeLocalEvent<LagoonNetworkStationComponent, ComponentShutdown>(OnStationShutdown);
        SubscribeLocalEvent<LagoonNetworkStationComponent, MapUidChangedEvent>(OnStationMapChanged);
        SubscribeLocalEvent<LagoonNetworkStationComponent, MetaFlagRemoveAttemptEvent>(OnStationFlagRemove);
        SubscribeLocalEvent<LagoonNetworkBeaconComponent, ComponentStartup>(OnBeaconStartup);

        TrackGridDevices<LagoonNetworkBeaconComponent>(_beaconsByGrid, uid => _longRangeRelays.Remove(uid));
        TrackGridDevices<ApcComponent>(_apcsByGrid);
    }

    public bool HasCoverage(EntityUid device)
    {
        if (TerminatingOrDeleted(device))
            return false;

        var transform = Transform(device);
        if (transform.MapUid is not { } map)
            return false;

        if (HasComp<ApartmentGridComponent>(transform.GridUid) || HasComp<ApartmentHubComponent>(transform.GridUid))
            return true;

        if (transform.GridUid is { } ownGrid &&
            TryComp<LagoonNetworkStationComponent>(ownGrid, out var local) && local.GridOnly && HasWorkingApc(ownGrid, local))
            return true;

        var position = _transform.GetWorldPosition(transform);
        if (_stationsByMap.TryGetValue(map, out var stations))
        {
            foreach (var station in stations)
            {
                if (!TryComp<MapGridComponent>(station, out var grid))
                    continue;

                var center = Vector2.Transform(grid.LocalAABB.Center, _transform.GetWorldMatrix(station));
                if (Vector2.DistanceSquared(center, position) <= StationRadius * StationRadius &&
                    TryComp<LagoonNetworkStationComponent>(station, out var network) && !network.GridOnly && HasWorkingApc(station, network))
                    return true;
            }
        }

        // Check the small set of sector relays directly and keep the portable beacon grid search at 1 km.
        const float relayRadius = LagoonNetworkBeaconComponent.RelayRadius;
        foreach (var uid in _longRangeRelays)
        {
            if (TryComp<LagoonNetworkBeaconComponent>(uid, out var relay) && relay.Online &&
                Transform(uid) is { Anchored: true, GridUid: not null } relayTransform && relayTransform.MapUid == map &&
                Vector2.DistanceSquared(position, _transform.GetWorldPosition(relayTransform)) <= relayRadius * relayRadius)
                return true;
        }

        if (_beaconsByGrid.Count == 0)
            return false;

        // The map's grid tree follows moving shuttles. Anchored beacons only need an index within each grid.
        var extent = new Vector2(LagoonNetworkBeaconComponent.Radius);
        var bounds = new Box2(position - extent, position + extent).Enlarged(0.01f);
        var search = (System: this, Position: position, Found: false);
        _map.FindGridsIntersecting(map, bounds, ref search,
            static (EntityUid grid, MapGridComponent _, ref (LagoonNetworkSystem System, Vector2 Position, bool Found) state) =>
            {
                state.Found |= state.System.HasBeaconInRange(grid, state.Position);
                return !state.Found;
            }, approx: true, includeMap: true);
        return search.Found;
    }

    private bool HasBeaconInRange(EntityUid grid, Vector2 position)
    {
        if (!_beaconsByGrid.TryGetValue(grid, out var beacons))
            return false;

        const float radius = LagoonNetworkBeaconComponent.Radius;
        foreach (var beacon in beacons)
        {
            if (TryComp<LagoonNetworkBeaconComponent>(beacon, out var transmitter) && !transmitter.LongRange && transmitter.Online &&
                Transform(beacon) is { Anchored: true, GridUid: var owner } transform && owner == grid &&
                Vector2.DistanceSquared(position, _transform.GetWorldPosition(transform)) <= radius * radius)
                return true;
        }

        return false;
    }

    private bool HasWorkingApc(EntityUid station, LagoonNetworkStationComponent network)
    {
        if (network.WorkingApc is { } known && TryComp<ApcComponent>(known, out var apc) && IsWorkingApc(station, known, apc))
            return true;

        // Share the failed search across devices within a tick. The last working APC is always checked live.
        if (network.LastOfflineCheck == _timing.CurTick || !_apcsByGrid.TryGetValue(station, out var apcs))
            return false;

        network.WorkingApc = null;
        foreach (var candidate in apcs)
        {
            if (!TryComp<ApcComponent>(candidate, out apc) || !IsWorkingApc(station, candidate, apc))
                continue;

            network.WorkingApc = candidate;
            return true;
        }

        network.LastOfflineCheck = _timing.CurTick;
        return false;
    }

    private bool IsWorkingApc(EntityUid station, EntityUid uid, ApcComponent apc)
    {
        return apc.MainBreakerEnabled &&
               Transform(uid) is { Anchored: true, GridUid: var grid } && grid == station &&
               TryComp<PowerNetworkBatteryComponent>(uid, out var supply) && supply.Enabled && supply.CanDischarge &&
               supply.MaxSupply > 0 && TryComp<BatteryComponent>(uid, out var battery) && battery.CurrentCharge > 0 &&
               !HasComp<EmpDisabledComponent>(uid) && !Paused(uid);
    }

    private void OnStationStartup(Entity<LagoonNetworkStationComponent> station, ref ComponentStartup args)
    {
        if (station.Comp.GridOnly)
            return;

        _metadata.AddFlag(station, MetaDataFlags.ExtraTransformEvents);
        AddToIndex(_stationsByMap, Transform(station).MapUid, station);
    }

    private void OnStationShutdown(Entity<LagoonNetworkStationComponent> station, ref ComponentShutdown args)
    {
        if (station.Comp.GridOnly)
            return;

        RemoveFromIndex(_stationsByMap, Transform(station).MapUid, station);
        _metadata.RemoveFlag(station, MetaDataFlags.ExtraTransformEvents);
    }

    private void OnStationMapChanged(Entity<LagoonNetworkStationComponent> station, ref MapUidChangedEvent args)
    {
        if (station.Comp.GridOnly)
            return;

        RemoveFromIndex(_stationsByMap, args.OldMap, station);
        AddToIndex(_stationsByMap, args.NewMap, station);
    }

    private static void OnStationFlagRemove(Entity<LagoonNetworkStationComponent> station, ref MetaFlagRemoveAttemptEvent args)
    {
        if (!station.Comp.GridOnly && station.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ToRemove &= ~MetaDataFlags.ExtraTransformEvents;
    }

    private void OnBeaconStartup(Entity<LagoonNetworkBeaconComponent> beacon, ref ComponentStartup args)
    {
        if (beacon.Comp.LongRange)
            _longRangeRelays.Add(beacon);
    }

    // Anchored machines are direct children of their grid. Keep the index keyed
    // by parent and read Anchored live, including when a wrench changes the
    // mounting without moving the machine to a different parent.
    private void TrackGridDevices<T>(Dictionary<EntityUid, HashSet<EntityUid>> index, Action<EntityUid>? onShutdown = null) where T : IComponent
    {
        SubscribeLocalEvent<T, MapInitEvent>((Entity<T> entity, ref MapInitEvent _) =>
        {
            var transform = Transform(entity);
            if (transform.ParentUid == transform.GridUid)
                AddToIndex(index, transform.GridUid, entity);
        });
        SubscribeLocalEvent<T, ComponentShutdown>((Entity<T> entity, ref ComponentShutdown _) =>
        {
            RemoveFromIndex(index, Transform(entity).ParentUid, entity);
            onShutdown?.Invoke(entity);
        });
        SubscribeLocalEvent<T, EntParentChangedMessage>((Entity<T> entity, ref EntParentChangedMessage args) =>
        {
            RemoveFromIndex(index, args.OldParent, entity);
            if (args.Transform.ParentUid == args.Transform.GridUid)
                AddToIndex(index, args.Transform.GridUid, entity);
        });
    }

    private static void AddToIndex(Dictionary<EntityUid, HashSet<EntityUid>> index, EntityUid? key, EntityUid uid)
    {
        if (key is not { } owner)
            return;

        if (!index.TryGetValue(owner, out var members))
            index.Add(owner, members = new HashSet<EntityUid>());

        members.Add(uid);
    }

    private static void RemoveFromIndex(Dictionary<EntityUid, HashSet<EntityUid>> index, EntityUid? key, EntityUid uid)
    {
        if (key is not { } owner || !index.TryGetValue(owner, out var members))
            return;

        members.Remove(uid);
        if (members.Count == 0)
            index.Remove(owner);
    }
}
