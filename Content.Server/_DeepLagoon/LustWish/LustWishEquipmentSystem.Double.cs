using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.Humanoid;
using Content.Shared.Standing;
using Content.Shared.Strip;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    [Dependency] private SharedTransformSystem _studioTransform = default!;

    private void InitializeDouble()
    {
        SubscribeLocalEvent<HumanoidAppearanceComponent, DragDropDraggedEvent>(OnDoubleDrag,
            before: [typeof(SharedStrippableSystem)]);
        SubscribeLocalEvent<LustWishStudioComponent, LustWishSeatEvent>(OnSeated);
        SubscribeLocalEvent<LustWishParticipantComponent, UnstrappedEvent>(
            (Entity<LustWishParticipantComponent> ent, ref UnstrappedEvent ev) =>
            {
                if (ent.Comp.Harness is { } item && TryComp<LustWishStudioComponent>(item, out var c) &&
                    c.Kind == StudioKind.Double && c.Participant == ev.Buckle.Owner) StopStudio(item, c);
            });
    }

    private bool CanSeat(EntityUid carrier, EntityUid rider, EntityUid item)
    {
        return !TerminatingOrDeleted(item) && Wearer(item) == carrier && Accessible(carrier, rider) &&
            !HasComp<StrapComponent>(carrier) && !HasComp<StrapComponent>(rider) &&
            TryComp<BuckleComponent>(rider, out var passenger) && !passenger.Buckled &&
            TryComp<BuckleComponent>(carrier, out var host) && !host.Buckled &&
            !_studioStanding.IsDown(carrier) && _blocker.CanConsciouslyPerformAction(carrier) &&
            _blocker.CanConsciouslyPerformAction(rider);
    }

    [Dependency] private StandingStateSystem _studioStanding = default!;

    private void OnDoubleDrag(EntityUid dragged, HumanoidAppearanceComponent body, ref DragDropDraggedEvent ev)
    {
        var user = ev.User;
        var target = ev.Target;
        if (ev.Handled || dragged == target || user != dragged && user != target || !HasComp<HumanoidAppearanceComponent>(target)) return;
        var carrier = At(target, "double") != null ? target : dragged;
        var rider = carrier == dragged ? target : dragged;
        if (At(carrier, "double") is not { } item || !TryComp<LustWishStudioComponent>(item, out var c) ||
            c.Kind != StudioKind.Double) return;
        ev.Handled = true;
        if (!CanSeat(carrier, rider, item)) return;
        var other = user == carrier ? rider : carrier;
        var start = Transform(other).Coordinates;
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(3),
            new LustWishSeatEvent(), item, other, item)
        {
            NeedHand = false, BreakOnMove = true, MovementThreshold = .01f, BreakOnDamage = true,
            CancelDuplicate = false, MultiplyDelay = false, AttemptFrequency = AttemptFrequency.EveryTick,
            ExtraCheck = () => Exists(other) && _studioTransform.InRange(Transform(other).Coordinates, start, .01f) &&
                Wearer(item) == carrier,
        });
    }

    private void OnSeated(EntityUid item, LustWishStudioComponent c, LustWishSeatEvent ev)
    {
        if (ev.Cancelled || ev.Handled || c.Kind != StudioKind.Double || c.Participant != null ||
            ev.Target is not { } other || Wearer(item) is not { } carrier || carrier != ev.User && carrier != other) return;
        var rider = carrier == ev.User ? other : ev.User;
        if (!CanSeat(carrier, rider, item)) return;
        ev.Handled = true;
        EnsureComp<LustWishParticipantComponent>(rider);
        EnsureComp<LustWishParticipantComponent>(carrier).Harness = item;
        c.Controller = carrier;
        c.Participant = rider;
        EnsureComp<StrapComponent>(carrier);
        _buckles.ConfigureFacingSeat(carrier);
        if (!_buckles.TryBuckle(rider, ev.User, carrier)) { StopStudio(item, c); return; }
        // The passenger's local rotation is relative to the moving carrier.
        _studioTransform.SetLocalRotation(rider, Angle.FromDegrees(180));
        c.Enabled = true;
        SyncStudio(item, c);
        Refresh(carrier);
    }
}
