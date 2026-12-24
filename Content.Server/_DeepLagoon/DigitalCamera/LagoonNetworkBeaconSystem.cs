using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Power;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class LagoonNetworkBeaconSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedContainerSystem _containers = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<NetworkBatteryPostSync>(OnPowerSolved);
        SubscribeLocalEvent<LagoonNetworkBeaconComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<LagoonNetworkBeaconComponent, AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<LagoonNetworkBeaconComponent, EntGotInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<LagoonNetworkBeaconComponent, EntityPausedEvent>(OnPaused);
    }

    private void OnInit(Entity<LagoonNetworkBeaconComponent> beacon, ref ComponentInit args)
    {
        _appearance.SetData(beacon, PowerDeviceVisuals.Powered, false);
    }

    private void OnPowerSolved(NetworkBatteryPostSync args)
    {
        // PowerConsumerReceivedChanged elides small changes that can cross the full-power threshold.
        var beacons = EntityQueryEnumerator<LagoonNetworkBeaconComponent, PowerConsumerComponent, TransformComponent>();
        while (beacons.MoveNext(out var uid, out var beacon, out var power, out var transform))
        {
            var online = transform.Anchored && transform.MapID != MapId.Nullspace &&
                         power.Net is { IsConnectedNetwork: true } && power.ReceivedPower >= power.DrawRate &&
                         !_containers.IsEntityOrParentInContainer(uid, xform: transform);
            SetOnline((uid, beacon), online);
        }
    }

    private void OnAnchorChanged(Entity<LagoonNetworkBeaconComponent> beacon, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored)
            SetOnline(beacon, false);
    }

    private void OnInserted(Entity<LagoonNetworkBeaconComponent> beacon, ref EntGotInsertedIntoContainerMessage args)
    {
        SetOnline(beacon, false);
    }

    private void OnPaused(Entity<LagoonNetworkBeaconComponent> beacon, ref EntityPausedEvent args)
    {
        SetOnline(beacon, false);
    }

    private void SetOnline(Entity<LagoonNetworkBeaconComponent> beacon, bool online)
    {
        if (beacon.Comp.Online == online)
            return;

        beacon.Comp.Online = online;
        _appearance.SetData(beacon, PowerDeviceVisuals.Powered, online);
    }
}
