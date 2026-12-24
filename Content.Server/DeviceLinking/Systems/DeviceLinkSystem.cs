using System.Linq;
using Content.Server.DeviceLinking.Components;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.DeviceNetwork;
using Content.Shared.DeviceNetwork.Events;
using Content.Shared.DeviceNetwork.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.DeviceLinking.Systems;

public sealed partial class DeviceLinkSystem : SharedDeviceLinkSystem
{
    [Dependency] private DeviceNetworkSystem _deviceNetworkSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DeviceLinkSinkComponent, DeviceNetworkPacketEvent>(OnPacketReceived);
        SubscribeLocalEvent<DeviceLinkSourceComponent, NewLinkEvent>(OnNewLink);
    }

    // Planet capture yields between entities. Keep the temporary link filter scoped
    // to the synchronous serializer call, without allocating a batch for each entity.
    internal void SerializeInternalLinksForEntity(HashSet<EntityUid> entities, EntityUid uid, Action<EntityUid> serialize)
    {
        if (TryComp<DeviceLinkSourceComponent>(uid, out var source))
        {
            var original = source.LinkedPorts;
            foreach (var target in original.Keys)
            {
                if (entities.Contains(target))
                    continue;

                source.LinkedPorts = new();
                try
                {
                    foreach (var (sink, ports) in original)
                    {
                        if (entities.Contains(sink))
                            source.LinkedPorts.Add(sink, ports);
                    }
                    serialize(uid);
                }
                finally
                {
                    source.LinkedPorts = original;
                }
                return;
            }
        }

        serialize(uid);
    }

    internal void SerializeInternalLinks(HashSet<EntityUid> entities, Action serialize, IEnumerable<EntityUid>? sources = null)
    {
        // Multiple external entity keys would all serialize to the same invalid YAML key.
        var originals = new Dictionary<DeviceLinkSourceComponent,
            Dictionary<EntityUid, HashSet<(ProtoId<SourcePortPrototype>, ProtoId<SinkPortPrototype>)>>>();
        try
        {
            foreach (var entity in sources ?? entities)
            {
                if (!TryComp<DeviceLinkSourceComponent>(entity, out var source) ||
                    source.LinkedPorts.Keys.All(entities.Contains))
                    continue;

                originals.Add(source, source.LinkedPorts);
                source.LinkedPorts = source.LinkedPorts.Where(link => entities.Contains(link.Key)).ToDictionary();
            }

            serialize();
        }
        finally
        {
            foreach (var (source, links) in originals)
                source.LinkedPorts = links;
        }
    }

    #region Sending & Receiving
    public override void InvokePort(EntityUid uid, string port, NetworkPayload? data = null, DeviceLinkSourceComponent? sourceComponent = null)
    {
        if (!Resolve(uid, ref sourceComponent) || !sourceComponent.Outputs.TryGetValue(port, out var sinks))
            return;

        foreach (var sinkUid in sinks)
        {
            if (!sourceComponent.LinkedPorts.TryGetValue(sinkUid, out var links))
                continue;

            if (!TryComp<DeviceLinkSinkComponent>(sinkUid, out var sinkComponent))
                continue;

            foreach (var (source, sink) in links)
            {
                if (source == port)
                    InvokeDirect((uid, sourceComponent), (sinkUid, sinkComponent), source, sink, data);
            }
        }
    }

    /// <summary>
    /// Raises an event on or sends a network packet directly to a sink from a source.
    /// </summary>
    private void InvokeDirect(Entity<DeviceLinkSourceComponent> source, Entity<DeviceLinkSinkComponent?> sink, string sourcePort, string sinkPort, NetworkPayload? data)
    {
        if (!Resolve(sink, ref sink.Comp))
            return;

        // Filter before dispatch: the direct (non-network) path carries no payload.
        if (sink.Comp.ActivationOnly && (sourcePort == "Off" || Transform(source).MapID != Transform(sink).MapID ||
            data != null && data.TryGetValue(DeviceNetworkConstants.LogicState, out SignalState state) && state == SignalState.Low))
            return;

        var invokeCounter = GetEffectiveInvokeCounter(sink.Comp);
        if (invokeCounter > sink.Comp.InvokeLimit)
        {
            SetInvokeCounter(sink.Comp, 0);
            var args = new DeviceLinkOverloadedEvent();
            RaiseLocalEvent(sink, ref args);
            RemoveAllFromSink(sink, sink.Comp);
            return;
        }

        SetInvokeCounter(sink.Comp, invokeCounter + 1);

        //Just skip using device networking if the source or the sink doesn't support it
        if (!HasComp<DeviceNetworkComponent>(source) || !TryComp<DeviceNetworkComponent>(sink, out var sinkNetwork))
        {
            var eventArgs = new SignalReceivedEvent(sinkPort, source);
            RaiseLocalEvent(sink, ref eventArgs);
            return;
        }

        var payload = new NetworkPayload()
        {
            [InvokedPort] = sinkPort
        };

        if (data != null)
        {
            //Prevent overriding the invoked port
            data.Remove(InvokedPort);
            foreach (var (key, value) in data)
            {
                payload.Add(key, value);
            }
        }

        // force using wireless network so things like atmos devices are able to send signals
        var network = (int) DeviceNetworkComponent.DeviceNetIdDefaults.Wireless;
        _deviceNetworkSystem.QueuePacket(source, sinkNetwork.Address, payload, sinkNetwork.ReceiveFrequency, network);
    }

    /// <summary>
    /// Helper function that invokes a port with a high/low binary logic signal.
    /// </summary>
    public void SendSignal(EntityUid uid, string port, bool signal, DeviceLinkSourceComponent? comp = null)
    {
        if (!Resolve(uid, ref comp))
            return;

        var data = new NetworkPayload
        {
            [DeviceNetworkConstants.LogicState] = signal ? SignalState.High : SignalState.Low
        };
        InvokePort(uid, port, data, comp);

        comp.LastSignals[port] = signal;
    }

    /// <summary>
    /// Clears the last signals state for linking.
    /// This is not to be confused with sending a low signal, this is the complete absence of anything.
    /// Use if the device is in an invalid state and has no reasonable output signal.
    /// </summary>
    public void ClearSignal(Entity<DeviceLinkSourceComponent?> ent, string port)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        ent.Comp.LastSignals.Remove(port);
    }

    /// <summary>
    /// Checks if the payload has a port defined and if the port is present on the sink.
    /// Raises a <see cref="SignalReceivedEvent"/> containing the payload when the check passes
    /// </summary>
    private void OnPacketReceived(EntityUid uid, DeviceLinkSinkComponent component, DeviceNetworkPacketEvent args)
    {
        if (!args.Data.TryGetValue(InvokedPort, out string? port) || !(component.Ports?.Contains(port) ?? false))
            return;

        // A wireless packet may still be in the queue when the user disconnects the link.
        if (component.ActivationOnly && (!component.LinkedSources.Contains(args.Sender) ||
            args.Data.TryGetValue(DeviceNetworkConstants.LogicState, out SignalState state) && state == SignalState.Low))
            return;

        var eventArgs = new SignalReceivedEvent(port, args.Sender, args.Data);
        RaiseLocalEvent(uid,  ref eventArgs);
    }

    /// <summary>
    /// When linking from a port that currently has a signal being sent, invoke the new link with that signal.
    /// </summary>
    private void OnNewLink(Entity<DeviceLinkSourceComponent> ent, ref NewLinkEvent args)
    {
        if (args.Source != ent.Owner)
            return;

        // Activation-only sinks must never fire from a stored signal during pairing.
        if (HasComp<NoSignalOnLinkComponent>(ent) || CompOrNull<DeviceLinkSinkComponent>(args.Sink)?.ActivationOnly == true)
            return;

        // only do anything if a signal is being sent from a port
        if (!ent.Comp.LastSignals.TryGetValue(args.SourcePort, out var signal))
            return;

        var payload = new NetworkPayload()
        {
            [DeviceNetworkConstants.LogicState] = signal ? SignalState.High : SignalState.Low
        };
        InvokeDirect(ent, args.Sink, args.SourcePort, args.SinkPort, payload);
    }
    #endregion
}
