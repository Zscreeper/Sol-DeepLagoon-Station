using Content.Shared.Atmos.Components;
using Content.Shared._DeepLagoon.Reconstruction;

namespace Content.Shared.Atmos.Consoles;

public abstract partial class SharedAtmosAlertsComputerSystem : EntitySystem
{
    [Dependency] private SharedReconstructionSystem _trace = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AtmosAlertsComputerComponent, AtmosAlertsComputerDeviceSilencedMessage>(OnDeviceSilencedMessage);
    }

    private void OnDeviceSilencedMessage(EntityUid uid, AtmosAlertsComputerComponent component, AtmosAlertsComputerDeviceSilencedMessage args)
    {
        var changed = args.SilenceDevice
            ? component.SilencedDevices.Add(args.AtmosDevice)
            : component.SilencedDevices.Remove(args.AtmosDevice);
        if (changed && _trace.Enabled)
        {
            TryGetEntity(args.AtmosDevice, out var device);
            _trace.Record(TraceKind.Action, args.Actor, uid, device,
                detail: args.SilenceDevice ? "Сигнал датчика отключён" : "Сигнал датчика включён");
        }

        Dirty(uid, component);
    }
}
