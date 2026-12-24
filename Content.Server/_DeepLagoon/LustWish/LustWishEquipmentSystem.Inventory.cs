using System.Linq;
using Content.Shared.Actions;
using Content.Shared.Verbs;
using Content.Shared.Interaction;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.DoAfter;
using static Content.Shared._DeepLagoon.LustWish.StudioKind;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    private readonly Dictionary<EntityUid, DoAfterId> _jacketEscapes = new();

    private static bool TimedGear(StudioKind kind) =>
        kind is LatexJacket or Binder or Clips or TailPlug or StudioKind.Double;

    private bool IsJacket(EntityUid item) =>
        TryComp<LustWishStudioComponent>(item, out var studio) && studio.Kind == LatexJacket;

    private void InitializeNativeInventory()
    {
        SubscribeLocalEvent<LustWishAccessoryComponent, LustWishChangeEvent>((item, _, ev) =>
        {
            if (ev.Equip)
                Apply(ev.User, ev.Target, item, item, "attach", "", "", false, direct: true);
            else
                StartRemoval(ev.User, ev.Target, item);
        });
        SubscribeLocalEvent<LustWishAccessoryComponent, BeforeRangedInteractEvent>((item, gear, ev) =>
        {
            if (ev.Handled || !ev.CanReach || ev.Target != ev.User || gear.Wearer != null) return;
            // A ready handset is a hand tool. Do not start its five-second mounting action on a self-click.
            if (TryComp<LustWishStudioComponent>(item, out var studio) && (studio.Kind is Strap or Massager ||
                studio.Kind == PortalHandset && studio.Peer is { } briefs && PortalReady(item, briefs)))
            {
                ev.Handled = true;
                UseStudioTool(ev.User, ev.User, item, studio);
                return;
            }

            ev.Handled = Apply(ev.User, ev.User, item, item, "attach", "", "", false, direct: true) ||
                         studio?.Kind == TailPlug;
        });
        SubscribeLocalEvent<LustWishAccessoryComponent, LustWishRemoveActionEvent>((item, gear, ev) =>
        {
            if (ev.Handled || gear.Wearer != ev.Performer || gear.RemoveAction != ev.Action.Owner) return;
            ev.Handled = true;
            StartRemoval(ev.Performer, ev.Performer, item);
        });
        SubscribeLocalEvent<LustWishAccessoryComponent, LustWishRemoveAccessoryEvent>((item, gear, ev) =>
        {
            if (ev.Cancelled || ev.Handled || ev.Target is not { } target ||
                gear.WearRevision != ev.Revision || !CanRemoveAccessory(ev.User, target, item, gear)) return;
            ev.Handled = true;
            Detach(ev.User, item, gear);
            SendWatchers(target);
        });
        SubscribeLocalEvent<LustWishAccessoryComponent, LustWishWearEvent>((item, _, ev) =>
        {
            if (ev.Cancelled || ev.Handled || ev.Target is not { } target) return;
            ev.Handled = true;
            Apply(ev.User, target, item, item, "attach", "", "", false, direct: true, equippedAfterDelay: true);
        });
        SubscribeLocalEvent<LustWishAccessoryComponent, LustWishRemoveJacketEvent>((item, gear, ev) =>
        {
            if (ev.User == ev.Target)
                _jacketEscapes.Remove(item);
            if (ev.Cancelled || ev.Handled || ev.Target is not { } target ||
                !CanRemoveJacket(ev.User, target, item, gear)) return;
            ev.Handled = true;
            Detach(ev.User, item, gear);
            SendWatchers(target);
        });
    }

    private void GrantWornActions(EntityUid wearer, EntityUid item, LustWishAccessoryComponent gear)
    {
        if (!TryComp<InstantActionComponent>(gear.RemoveAction, out var remove) || remove.AttachedEntity != wearer)
            _actions.AddAction(wearer, ref gear.RemoveAction, "ActionLustWishRemove", item);

        if (TryComp<LustWishStudioComponent>(item, out var studio))
            UpdateHandActions(wearer, item, studio);

        if (TryComp<LustWishPaletteComponent>(item, out var palette) &&
            (!TryComp<InstantActionComponent>(palette.ColorAction, out var action) || action.AttachedEntity != wearer))
        {
            _actions.AddAction(wearer, ref palette.ColorAction, "ActionLustWishChooseColor", item);
            Dirty(item, palette);
        }
    }

    private void RemovalRefusal(EntityUid wearer, LustWishAccessoryComponent gear) =>
        _popup.PopupEntity(Loc.GetString(gear.Shock ? "dl-lustwish-shock-refusal" : "dl-hypno-refusal"), wearer, wearer);

    private void OnAccessoryEscapeVerb(EntityUid uid, LustWishAccessoryComponent gear, GetVerbsEvent<Verb> args)
    {
        // An OOC exit must remain available even with bound hands, a locked item or no interaction access.
        var user = args.User;
        if ((!gear.Hypnosis && !gear.Shock) || gear.Wearer != user)
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("dl-hypno-ooc-escape"),
            Act = () =>
            {
                if (gear.Wearer != user || At(user, gear.Slot) != uid)
                    return;
                gear.Locked = false;
                Detach(user, uid, gear);
                SendWatchers(user);
            },
        });
    }

    private bool CanRemoveAccessory(EntityUid user, EntityUid target, EntityUid item, LustWishAccessoryComponent gear)
    {
        if (gear.Wearer != target || At(target, gear.Slot) != item || gear.Locked || !Accessible(user, target) ||
            !_blocker.CanConsciouslyPerformAction(user) || user != target && !_blocker.CanInteract(user, target))
            return false;
        if (user == target && gear.RequiresAssistance) { RemovalRefusal(user, gear); return false; }
        return gear.InventorySlots.Length == 0 || _inventory.CanUnequip(user, target, gear.Slot, out _);
    }

    private void StartRemoval(EntityUid user, EntityUid target, EntityUid item)
    {
        if (IsJacket(item)) { StartJacketRemoval(user, target, item); return; }
        if (!TryComp<LustWishAccessoryComponent>(item, out var gear) || !CanRemoveAccessory(user, target, item, gear))
            return;
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(2),
            new LustWishRemoveAccessoryEvent { Revision = gear.WearRevision }, item, target, item)
        {
            NeedHand = user != target, RequireCanInteract = user != target, MultiplyDelay = false,
            BreakOnMove = true, BreakOnDamage = true, CancelDuplicate = false,
        });
    }

    private bool StartWear(EntityUid user, EntityUid target, EntityUid item, LustWishAccessoryComponent gear, int seconds = 2)
    {
        if (!_hands.IsHolding(user, item, out _) || At(target, gear.Slot) != null ||
            IsJacket(item) && (!_inventory.CanEquip(user, target, item, gear.Slot, out _) ||
                _inventory.TryGetSlotEntity(target, gear.Slot, out _)))
            return false;

        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(seconds),
            new LustWishWearEvent(), item, target, item)
        {
            NeedHand = true, BreakOnMove = true, BreakOnDamage = true, MultiplyDelay = false,
            CancelDuplicate = false,
        });
    }

    private bool EquipAfterDelay(EntityUid user, EntityUid target, EntityUid item, string slot)
    {
        if (!TryComp<LustWishStudioComponent>(item, out var studio) || studio.Kind != LatexJacket)
            return _inventory.TryEquip(user, target, item, slot);

        studio.CompletingEquip = true;
        try { return _inventory.TryEquip(user, target, item, slot); }
        finally { studio.CompletingEquip = false; }
    }

    private bool CanRemoveJacket(EntityUid user, EntityUid target, EntityUid item, LustWishAccessoryComponent gear) =>
        IsJacket(item) && gear.Wearer == target && At(target, gear.Slot) == item &&
        Accessible(user, target) && _blocker.CanConsciouslyPerformAction(user) &&
        (user == target || !gear.Locked && _blocker.CanInteract(user, target));

    private void StartJacketRemoval(EntityUid user, EntityUid target, EntityUid item)
    {
        if (!TryComp<LustWishAccessoryComponent>(item, out var gear) || !CanRemoveJacket(user, target, item, gear))
            return;

        var self = user == target;
        if (_doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(self ? 120 : 2),
            new LustWishRemoveJacketEvent(), item, target, item)
        {
            NeedHand = !self, RequireCanInteract = !self, MultiplyDelay = false,
            BreakOnMove = true, MovementThreshold = self ? 0.01f : 0.3f,
            CancelDuplicate = false, BreakOnDamage = !self,
        }, out var id) && self)
            _jacketEscapes[item] = id.Value;
    }

    private void DropHeldItems(EntityUid wearer)
    {
        foreach (var hand in _hands.EnumerateHands(wearer).ToArray())
            if (hand.HeldEntity != null)
                _hands.TryDrop(wearer, hand, checkActionBlocker: false);
    }
}
