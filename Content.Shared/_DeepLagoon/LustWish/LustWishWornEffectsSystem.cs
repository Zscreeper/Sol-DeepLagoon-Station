using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Storage;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Interaction.Events;
using Content.Shared.Interaction;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Item;
using Content.Shared.Humanoid;
using Content.Shared.DragDrop;
using Content.Shared.Inventory.Events;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.LustWish;

public sealed partial class LustWishWornEffectsSystem : EntitySystem
{
    [Dependency] private BlindableSystem _blindable = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;

    [Dependency] private SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        // Leave the click unhandled so the multitool receives AfterInteract on the collar.
        SubscribeLocalEvent<LustWishAccessoryComponent, StorageInteractUsingAttemptEvent>(
            (Entity<LustWishAccessoryComponent> ent, ref StorageInteractUsingAttemptEvent ev) =>
            {
                if (ent.Comp.Shock && HasComp<NetworkConfiguratorComponent>(ev.Used))
                    ev.Cancelled = true;
            });
        SubscribeLocalEvent<LustWishStudioComponent, CanDropDraggedEvent>(
            (Entity<LustWishStudioComponent> ent, ref CanDropDraggedEvent ev) =>
            {
                if (ent.Comp.Kind == StudioKind.Massager && _hands.IsHolding(ev.User, ent.Owner, out _) &&
                    HasComp<HumanoidAppearanceComponent>(ev.Target))
                    ev.Handled = ev.CanDrop = true;
            });
        SubscribeLocalEvent<HumanoidAppearanceComponent, CanDropDraggedEvent>(
            (Entity<HumanoidAppearanceComponent> ent, ref CanDropDraggedEvent ev) =>
            {
                if (ent.Owner == ev.Target || ev.User != ent.Owner && ev.User != ev.Target ||
                    !HasComp<HumanoidAppearanceComponent>(ev.Target)) return;
                if (CompOrNull<LustWishWornEffectsComponent>(ent.Owner)?.Items.ContainsKey("double") == true ||
                    CompOrNull<LustWishWornEffectsComponent>(ev.Target)?.Items.ContainsKey("double") == true)
                    ev.Handled = ev.CanDrop = true;
            });
        SubscribeLocalEvent<LustWishWornEffectsComponent, CanSeeAttemptEvent>((EntityUid uid, LustWishWornEffectsComponent c, CanSeeAttemptEvent ev) => { if (c.Blind) ev.Cancel(); });
        SubscribeLocalEvent<LustWishWornEffectsComponent, PickupAttemptEvent>((EntityUid uid, LustWishWornEffectsComponent c, PickupAttemptEvent ev) => { if (c.HandsBlocked) ev.Cancel(); });
        SubscribeLocalEvent<LustWishWornEffectsComponent, UseAttemptEvent>((EntityUid uid, LustWishWornEffectsComponent c, UseAttemptEvent ev) => { if (c.HandsBlocked) ev.Cancel(); });
        SubscribeLocalEvent<LustWishWornEffectsComponent, AttackAttemptEvent>((EntityUid uid, LustWishWornEffectsComponent c, AttackAttemptEvent ev) => { if (c.HandsBlocked) ev.Cancel(); });
        SubscribeLocalEvent<LustWishWornEffectsComponent, InteractionAttemptEvent>((EntityUid uid, LustWishWornEffectsComponent c, ref InteractionAttemptEvent ev) => { if (c.HandsBlocked && !ev.IsTableClimb) ev.Cancelled = true; });
        SubscribeLocalEvent<LustWishWornEffectsComponent, IsEquippingAttemptEvent>((uid, c, ev) =>
        {
            if (ev.Equipee == uid && (c.Items.ContainsKey("bag") || Jacket(c) != null)) ev.Cancel();
        });
        SubscribeLocalEvent<LustWishWornEffectsComponent, IsUnequippingAttemptEvent>((uid, c, ev) =>
        {
            // The jacket itself has a separate timed escape in the inventory system.
            if (ev.Unequipee != uid) return;
            var jacket = Jacket(c);
            if ((c.Items.ContainsKey("bag") || jacket != null) && ev.Equipment != jacket) ev.Cancel();
        });
        SubscribeLocalEvent<LustWishWornEffectsComponent, RefreshMovementSpeedModifiersEvent>((EntityUid uid, LustWishWornEffectsComponent c, RefreshMovementSpeedModifiersEvent ev) => { if (c.LegsRestricted) ev.ModifySpeed(0.5f); if (c.Focused) ev.ModifySpeed(0.9f); });
        SubscribeLocalEvent<LustWishWornEffectsComponent, AfterAutoHandleStateEvent>((EntityUid uid, LustWishWornEffectsComponent c, ref AfterAutoHandleStateEvent ev) => Refresh(uid));
    }

    private EntityUid? Jacket(LustWishWornEffectsComponent c)
    {
        if (c.HandsBlocked && c.Items.TryGetValue("outerClothing", out var item) &&
            TryGetEntity(item, out var uid) && TryComp<LustWishStudioComponent>(uid, out var studio) &&
            studio.Kind == StudioKind.LatexJacket)
            return uid;

        return null;
    }

    public void Refresh(EntityUid wearer)
    {
        _blindable.UpdateIsBlind(wearer);
        _speed.RefreshMovementSpeedModifiers(wearer);
    }
}
