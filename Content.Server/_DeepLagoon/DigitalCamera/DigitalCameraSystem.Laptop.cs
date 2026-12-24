using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Hands.Components;
using Content.Shared.Item;
using Content.Shared.PowerCell.Components;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private SharedItemSystem _items = default!;

    private const float LaptopChargePerSecond = 0.4f;
    private static readonly ProtoId<ItemSizePrototype> OpenLaptopSize = "Huge";

    private readonly Dictionary<EntityUid, TimeSpan> _poweredLaptops = new();
    private readonly List<EntityUid> _laptopTicks = new();

    private void InitializeLaptops()
    {
        SubscribeLocalEvent<LagoonLaptopComponent, ComponentInit>(OnLaptopInit);
        SubscribeLocalEvent<LagoonLaptopComponent, ComponentShutdown>(OnLaptopShutdown);
        SubscribeLocalEvent<LagoonLaptopComponent, GetVerbsEvent<InteractionVerb>>(OnLaptopVerbs);
        SubscribeLocalEvent<LagoonLaptopComponent, ContainerGettingInsertedAttemptEvent>(OnLaptopInsertAttempt);
        SubscribeLocalEvent<LagoonLaptopComponent, EntGotInsertedIntoContainerMessage>(OnLaptopInserted);
        SubscribeLocalEvent<LagoonLaptopComponent, PowerCellChangedEvent>(OnLaptopCellChanged);
    }

    private void OnLaptopInit(Entity<LagoonLaptopComponent> ent, ref ComponentInit args)
        => _appearance.SetData(ent, LagoonLaptopVisuals.Open, ent.Comp.Open);

    private void OnLaptopShutdown(Entity<LagoonLaptopComponent> ent, ref ComponentShutdown args)
        => _poweredLaptops.Remove(ent);

    internal bool CanControlLaptop(EntityUid laptop, EntityUid actor)
    {
        if (!CanControl(actor, laptop) || Transform(laptop).MapID == MapId.Nullspace)
            return false;

        if (_containers.TryGetContainingContainer(laptop, out var container))
            return container.Owner == actor && _hands.IsHolding(actor, laptop);

        return !_containers.IsEntityOrParentInContainer(laptop) && _interaction.InRangeAndAccessible(actor, laptop);
    }

    private void OnLaptopVerbs(Entity<LagoonLaptopComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !CanControlLaptop(ent, args.User))
            return;

        var user = args.User;
        var open = !ent.Comp.Open;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString(open ? "dl-laptop-open-lid" : "dl-laptop-close-lid"),
            Act = () => TrySetLaptopLid(ent, user, open),
        });
    }

    internal bool TrySetLaptopLid(EntityUid laptop, EntityUid user, bool open)
    {
        if (!TryComp<LagoonLaptopComponent>(laptop, out var lid) ||
            !TryComp<ItemComponent>(laptop, out var item) || !CanControlLaptop(laptop, user))
            return false;

        if (lid.Open == open)
            return true;

        lid.Open = open;
        if (open)
            lid.ClosedSize = item.Size;

        _items.SetSize(laptop, open ? OpenLaptopSize : lid.ClosedSize, item);
        _appearance.SetData(laptop, LagoonLaptopVisuals.Open, open);

        if (open)
        {
            if (HasCameraPower(laptop))
                _poweredLaptops.TryAdd(laptop, _timing.CurTime);
        }
        else
        {
            StopLinkedTube(laptop, "lid_closed");
            CloseSession(laptop);
            if (_poweredLaptops.Remove(laptop, out var lastDraw))
                DrawLaptopCharge(laptop, _timing.CurTime - lastDraw);
        }

        return true;
    }

    private void OnLaptopInsertAttempt(Entity<LagoonLaptopComponent> ent, ref ContainerGettingInsertedAttemptEvent args)
    {
        if (ent.Comp.Open &&
            (!TryComp<HandsComponent>(args.Container.Owner, out var hands) ||
             !_hands.TryGetHand(args.Container.Owner, args.Container.ID, out var hand, hands) ||
             hand.Container != args.Container))
            args.Cancel();
    }

    private void OnLaptopInserted(Entity<LagoonLaptopComponent> ent, ref EntGotInsertedIntoContainerMessage args)
    {
        if (_sessions.TryGetValue(ent, out var session) && !CanControlLaptop(ent, session.Actor))
            CloseSession(ent);
    }

    private void OnLaptopCellChanged(EntityUid laptop, LagoonLaptopComponent component, PowerCellChangedEvent args)
    {
        // The power-cell system also sends this event on ordinary charge changes.
        if (component.Open && !args.Ejected && HasCameraPower(laptop))
        {
            _poweredLaptops.TryAdd(laptop, _timing.CurTime);
            return;
        }

        _poweredLaptops.Remove(laptop);
        StopLinkedTube(laptop, "computer_power");
        CloseSession(laptop);
    }

    private void UpdateLaptops(TimeSpan now)
    {
        _laptopTicks.Clear();
        _laptopTicks.AddRange(_poweredLaptops.Keys);
        foreach (var laptop in _laptopTicks)
        {
            if (!_poweredLaptops.TryGetValue(laptop, out var lastDraw) || now - lastDraw < BatteryUpdateInterval)
                continue;

            if (TerminatingOrDeleted(laptop) || !HasCameraPower(laptop))
            {
                _poweredLaptops.Remove(laptop);
                CloseSession(laptop);
                continue;
            }

            _poweredLaptops[laptop] = now;
            DrawLaptopCharge(laptop, now - lastDraw);
        }
    }

    private void DrawLaptopCharge(EntityUid laptop, TimeSpan elapsed)
    {
        if (elapsed > TimeSpan.Zero && _powerCell.TryGetBatteryFromSlot(laptop, out var battery) && battery.CurrentCharge > 0)
            _powerCell.TryUseCharge(laptop, Math.Min((float) elapsed.TotalSeconds * LaptopChargePerSecond, battery.CurrentCharge));
    }
}
