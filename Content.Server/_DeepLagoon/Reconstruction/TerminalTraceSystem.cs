using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.UserInterface;

namespace Content.Server._DeepLagoon.Reconstruction;

/// <summary>
/// BUI lifecycle events are facts. A message that survived the general interaction
/// checks is still just a request. Only the owning system can confirm its outcome.
/// Never serialize a BUI payload, credentials, snapshots or background refreshes.
/// </summary>
public sealed partial class TerminalTraceSystem : EntitySystem
{
    [Dependency] private SharedReconstructionSystem _trace = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UserInterfaceComponent, BoundUIOpenedEvent>(OnOpened);
        SubscribeLocalEvent<UserInterfaceComponent, BoundUIClosedEvent>(OnClosed);
        SubscribeLocalEvent<UserInterfaceComponent, BoundUserInterfaceMessageAttempt>(OnRequest);
    }

    private bool Observe(EntityUid uid) => _trace.Enabled &&
        (!TryComp<ActivatableUIComponent>(uid, out var ui) || !ui.AdminOnly);

    private void OnOpened(EntityUid uid, UserInterfaceComponent component, BoundUIOpenedEvent args)
    {
        if (Observe(uid))
            _trace.Record(TraceKind.Open, args.Actor, uid, detail: args.UiKey.GetType().Name);
    }

    private void OnClosed(EntityUid uid, UserInterfaceComponent component, BoundUIClosedEvent args)
    {
        if (Observe(uid))
            _trace.Record(TraceKind.Close, args.Actor, uid, detail: args.UiKey.GetType().Name);
    }

    private void OnRequest(EntityUid uid, UserInterfaceComponent component, ref BoundUserInterfaceMessageAttempt args)
    {
        if (!_trace.Enabled || args.Cancelled || args.Message is OpenBoundInterfaceMessage)
            return;

        var command = Describe(args.Message.GetType().Name);
        if (command != null && Observe(uid))
            _trace.Record(TraceKind.Action, args.Actor, uid, detail: command);
    }

    // Explicit, payload-free fallback for controls without a domain audit event.
    // Do not infer a successful state change from receiving a command.
    public static string? Describe(string message) => message switch
    {
        "ShuttlePortButtonPressedMessage" => "Запрос · подать сигнал с пульта корабля",
        "ThrusterToggleMessage" => "Запрос · переключить двигатель",
        _ => null
    };
}
