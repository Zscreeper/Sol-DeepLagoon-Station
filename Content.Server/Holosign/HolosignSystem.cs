using Content.Shared.Examine;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Server.Popups;
using Robust.Shared.Map;
using Content.Shared.Coordinates.Helpers;
using Content.Server.PowerCell;
using Content.Shared.Interaction;
using Content.Shared.Power.Components;
using Content.Shared.Storage;

namespace Content.Server.Holosign;

public sealed partial class HolosignSystem : EntitySystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private PowerCellSystem _powerCell = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HolosignProjectorComponent, BeforeRangedInteractEvent>(OnBeforeInteract);
        SubscribeLocalEvent<HolosignProjectorComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<HolosignProjectorComponent, LustWishProjectEvent>(OnProjected);
    }

    private void OnExamine(EntityUid uid, HolosignProjectorComponent component, ExaminedEvent args)
    {
        // TODO: This should probably be using an itemstatus
        // TODO: I'm too lazy to do this rn but it's literally copy-paste from emag.
        _powerCell.TryGetBatteryFromSlot(uid, out var battery);
        var charges = UsesRemaining(component, battery);
        var maxCharges = MaxUses(component, battery);

        using (args.PushGroup(nameof(HolosignProjectorComponent)))
        {
            args.PushMarkup(Loc.GetString("limited-charges-charges-remaining", ("charges", charges)));

            if (charges > 0 && charges == maxCharges)
            {
                args.PushMarkup(Loc.GetString("limited-charges-max-charges"));
            }
        }
    }

    private void OnBeforeInteract(EntityUid uid, HolosignProjectorComponent component, BeforeRangedInteractEvent args)
    {

        if (args.Handled || !args.CanReach || HasComp<StorageComponent>(args.Target))
            return;

        if (TryComp<LustWishStudioComponent>(uid, out var studio) && studio.Kind == StudioKind.Privacy)
        {
            args.Handled = true;
            if (!_hands.IsHolding(args.User, uid, out _)) return;
            if (args.Target is { } sign && !TerminatingOrDeleted(sign) &&
                MetaData(sign).EntityPrototype?.ID == "DLLustWishAdvisory" &&
                _interaction.InRangeAndAccessible(args.User, sign))
            {
                studio.Signs.Remove(sign);
                QueueDel(sign);
                return;
            }
            if (!HasRoom(studio, args.User) ||
                !_powerCell.HasCharge(uid, component.ChargeUse, user: args.User)) return;
            var ev = new LustWishProjectEvent(GetNetCoordinates(args.ClickLocation), component.SignProto.Id);
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, TimeSpan.FromSeconds(3), ev, uid, used: uid)
            {
                NeedHand = true, BreakOnMove = true, BreakOnDamage = true, MultiplyDelay = false, CancelDuplicate = false,
            });
            return;
        }

        if (!_powerCell.TryUseCharge(uid, component.ChargeUse, user: args.User)) return;
        Project(component, args.ClickLocation);
        args.Handled = true;
    }

    private bool HasRoom(LustWishStudioComponent studio, EntityUid user)
    {
        studio.Signs.RemoveAll(sign => TerminatingOrDeleted(sign) || EntityManager.IsQueuedForDeletion(sign));
        if (studio.Signs.Count < 3) return true;
        _popup.PopupEntity(Loc.GetString("dl-studio-projection-limit"), user, user);
        return false;
    }

    private void OnProjected(EntityUid uid, HolosignProjectorComponent component, LustWishProjectEvent args)
    {
        if (args.Cancelled || args.Handled || args.Sign != component.SignProto.Id ||
            !TryComp<LustWishStudioComponent>(uid, out var studio) || studio.Kind != StudioKind.Privacy ||
            !_hands.IsHolding(args.User, uid, out _) || !HasRoom(studio, args.User)) return;

        args.Handled = true;
        var location = GetCoordinates(args.Location);
        if (!location.IsValid(EntityManager) || !_interaction.InRangeUnobstructed(args.User, location) ||
            !_powerCell.TryUseCharge(uid, component.ChargeUse, user: args.User)) return;

        studio.Signs.Add(Project(component, location));
    }

    private EntityUid Project(HolosignProjectorComponent component, EntityCoordinates location)
    {
        var sign = Spawn(component.SignProto, location.SnapToGrid(EntityManager));
        var xform = Transform(sign);
        if (!xform.Anchored)
            _transform.AnchorEntity(sign, xform);
        return sign;
    }

    private int UsesRemaining(HolosignProjectorComponent component, BatteryComponent? battery = null)
    {
        if (battery == null ||
            component.ChargeUse == 0f) return 0;

        return (int) (battery.CurrentCharge / component.ChargeUse);
    }

    private int MaxUses(HolosignProjectorComponent component, BatteryComponent? battery = null)
    {
        if (battery == null ||
            component.ChargeUse == 0f) return 0;

        return (int) (battery.MaxCharge / component.ChargeUse);
    }
}
