using System.Linq;
using Content.Server.Popups;
using Content.Server.PowerCell;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.DoAfter;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Server.Electrocution;
using Content.Shared.Verbs;
using Content.Shared.Inventory;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Physics.Components;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private InteractionPanelSystem _panels = default!;
    [Dependency] private InteractionPanelArousalSystem _arousal = default!;
    [Dependency] private LustWishWornEffectsSystem _effects = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private ElectrocutionSystem _electrocution = default!;
    [Dependency] private SharedBatterySystem _battery = default!;
    [Dependency] private PowerCellSystem _cells = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private ISharedAdminLogManager _logs = default!;
    // Portal equipment inherits click-to-insert storage. All InteractUsing subscriptions in
    // this system must have the same ordering, including those for unrelated components.
    private static readonly Type[] BeforeStorage = [typeof(Content.Shared.Storage.EntitySystems.SharedStorageSystem)];
    private TimeSpan _nextUpdate;
    private readonly Dictionary<EntityUid, EntityUid> _watchers = new();
    private readonly Dictionary<EntityUid, LustWishGearStateEvent> _lastStates = new();

    public override void Initialize()
    {
        SubscribeNetworkEvent<LustWishGearRequestEvent>(OnRequest);
        SubscribeLocalEvent<BlueMoonProtectionComponent, BlueMoonProtectionAttachEvent>((uid, _, args) =>
        {
            if (args.Cancelled || args.Handled || args.Target is not { } target) return;
            args.Handled = true;
            Apply(args.User, target, uid, uid, "attach", "penis", "", false, protectionCompleted: true);
        });
        InitializeNativeInventory();
        InitializeStudio();
        InitializeHypnoGlasses();
        SubscribeLocalEvent<LustWishAccessoryComponent, GetVerbsEvent<Verb>>(OnAccessoryEscapeVerb);
        SubscribeLocalEvent<LustWishAccessoryComponent, SignalReceivedEvent>(OnCollarSignal);
        SubscribeNetworkEvent<LustWishSetColorEvent>(OnSetColor);
        SubscribeLocalEvent<LustWishPaletteComponent, LustWishChooseColorEvent>(OnChooseColor);
        SubscribeLocalEvent<LustWishAccessoryComponent, ComponentShutdown>(OnAccessoryShutdown);
        SubscribeLocalEvent<LustWishAccessoryComponent, ClothingGotEquippedEvent>((Entity<LustWishAccessoryComponent> ent, ref ClothingGotEquippedEvent ev) =>
        {
            if (ent.Comp.InventorySlots.Length == 0 || ev.Clothing.InSlot is not { } slot || !ent.Comp.InventorySlots.Contains(slot)) return;
            ent.Comp.Slot = slot; ent.Comp.Wearer = ev.Wearer;
            ApplyWearSettings(ent.Owner, ev.Wearer);
            if (IsJacket(ent.Owner))
                DropHeldItems(ev.Wearer);
            if (ent.Comp.Hypnosis || ent.Comp.Shock)
            {
                var byOther = _inventory.GetSlotActor(ev.Wearer, ent.Owner, out _) is { } actor && actor != ev.Wearer;
                ent.Comp.HypnoEquippedByOther = ent.Comp.Hypnosis && byOther;
                ent.Comp.ShockEquippedByOther = ent.Comp.Shock && byOther;
            }
            if (ent.Comp.Hypnosis)
            {
                ent.Comp.Active = !string.IsNullOrWhiteSpace(ent.Comp.Suggestion);
                ent.Comp.ActiveController = null;
            }
            Refresh(ev.Wearer); SendWatchers(ev.Wearer);
        });
        SubscribeLocalEvent<LustWishAccessoryComponent, ClothingGotUnequippedEvent>((Entity<LustWishAccessoryComponent> ent, ref ClothingGotUnequippedEvent ev) =>
        {
            if (ent.Comp.InventorySlots.Length == 0 || ent.Comp.Wearer != ev.Wearer) return;
            StudioRemoved(ent.Owner, ev.Wearer);
            StopLeash(ent.Comp, false); ent.Comp.Wearer = null; ent.Comp.Active = false;
            ent.Comp.HypnoEquippedByOther = ent.Comp.ShockEquippedByOther = false;
            Refresh(ev.Wearer); SendWatchers(ev.Wearer);
        });
        SubscribeLocalEvent<LustWishWornEffectsComponent, LustWishEscapeEvent>(OnEscape);
        SubscribeLocalEvent<LustWishWornEffectsComponent, GetVerbsEvent<AlternativeVerb>>((Entity<LustWishWornEffectsComponent> ent, ref GetVerbsEvent<AlternativeVerb> ev) =>
        {
            if (ev.User != ent.Owner || !Alive(ent.Owner) || !_blocker.CanConsciouslyPerformAction(ent.Owner)) return;
            ev.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("dl-interaction-panel-tab-gear"), Act = () => _panels.OpenPanel(ent.Owner, ent.Owner) });
        });
        SubscribeLocalEvent<LustWishWornEffectsComponent, EntRemovedFromContainerMessage>((Entity<LustWishWornEffectsComponent> ent, ref EntRemovedFromContainerMessage ev) =>
        {
            if (!TryComp<LustWishAccessoryComponent>(ev.Entity, out var accessory) || accessory.Wearer != ent.Owner) return;
            StudioRemoved(ev.Entity, ent.Owner);
            StopLeash(accessory, false); accessory.Wearer = null; accessory.Active = false;
            accessory.HypnoEquippedByOther = accessory.ShockEquippedByOther = false;

            if (!Terminating(ent.Owner)) Refresh(ent.Owner);
        });
        SubscribeLocalEvent<LustWishRemoteComponent, UseInHandEvent>(OnRemote);
        SubscribeLocalEvent<LustWishKeyComponent, InteractUsingEvent>(OnCopyKey, before: BeforeStorage);
        SubscribeLocalEvent<LustWishPackComponent, UseInHandEvent>(OnPack);
        SubscribeLocalEvent<LustWishWipeComponent, SolutionContainerChangedEvent>((Entity<LustWishWipeComponent> ent, ref SolutionContainerChangedEvent ev) =>
        {
            if (ent.Comp.Used || !_solutions.TryGetSolution(ent.Owner, "absorbed", out _, out var solution) || solution.Volume <= 0) return;
            ent.Comp.Used = true;
            RemCompDeferred<AbsorbentComponent>(ent.Owner);
            var metadata = EntityManager.System<MetaDataSystem>();
            metadata.SetEntityName(ent.Owner, Loc.GetString("dl-lustwish-wipe-used"));
            metadata.SetEntityDescription(ent.Owner, Loc.GetString("dl-lustwish-wipe-used-description"));
        });
        SubscribeLocalEvent<LustWishFurnitureKitComponent, UseInHandEvent>(OnFurniture);
        SubscribeLocalEvent<LustWishFurnitureKitComponent, LustWishBuildEvent>(OnBuild);
        SubscribeLocalEvent<LustWishWornEffectsComponent, ContainerIsRemovingAttemptEvent>((Entity<LustWishWornEffectsComponent> ent, ref ContainerIsRemovingAttemptEvent ev) =>
        {
            var containerId = ev.Container.ID;
            if (!TryComp<LustWishAccessoryComponent>(ev.EntityUid, out var item) || item.Wearer != ent.Owner)
                return;
            if (item.InventorySlots.Length > 0 && _inventory.GetSlotActor(ent.Owner, ev.EntityUid, out _) == null)
            {
                ev.Cancel();
                return;
            }
            if (item.RequiresAssistance)
            {
                var actor = _inventory.GetSlotActor(ent.Owner, ev.EntityUid, out var query);
                if (actor == null || actor == ent.Owner)
                {
                    if (actor != null && !query)
                        RemovalRefusal(ent.Owner, item);
                    ev.Cancel();
                    return;
                }
            }
            if (item.Locked || containerId.StartsWith(LustWishEquipment.ContainerPrefix, StringComparison.Ordinal))
                ev.Cancel();
        });
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => { _watchers.Clear(); _lastStates.Clear(); _scales.Clear(); _jacketEscapes.Clear(); _portalViews.Clear(); _portalStyles.Clear(); _groups.Clear(); _devices.Clear(); });
    }

    private bool Alive(EntityUid uid) => Exists(uid) && TryComp<MobStateComponent>(uid, out var mob) && mob.CurrentState == MobState.Alive;
    private bool Accessible(EntityUid user, EntityUid target) => Alive(user) && Alive(target) &&
        HasComp<HumanoidAppearanceComponent>(target) && _interaction.InRangeAndAccessible(user, target);
    public IEnumerable<(EntityUid Uid, LustWishAccessoryComponent Accessory)> Attached(EntityUid wearer)
    {
        if (TryComp<InventoryComponent>(wearer, out var inventory))
            foreach (var slot in inventory.Slots)
                if (_inventory.TryGetSlotEntity(wearer, slot.Name, out var item, inventory) &&
                    TryComp<LustWishAccessoryComponent>(item, out var accessory) && accessory.Wearer == wearer && accessory.InventorySlots.Contains(slot.Name))
                    yield return (item.Value, accessory);
        foreach (var slot in LustWishEquipment.Slots)
            if (_containers.TryGetContainer(wearer, LustWishEquipment.ContainerPrefix + slot, out var container))
                foreach (var uid in container.ContainedEntities)
                    if (TryComp<LustWishAccessoryComponent>(uid, out var accessory) && accessory.Wearer == wearer)
                        yield return (uid, accessory);
    }
    private EntityUid? At(EntityUid target, string slot) => Attached(target).Where(a => a.Accessory.Slot == slot).Select(a => (EntityUid?)a.Uid).FirstOrDefault();

    private void OnRequest(LustWishGearRequestEvent args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } user || !TryGetEntity(args.Target, out var maybe) || maybe is not { } target ||
            !_panels.CanAccessEquipment(user, target) || !Accessible(user, target)) return;
        if (HandleStudioRequest(user, target, args)) return;
        if (args.Operation is not ("query" or "release-all" or "attach" or "remove" or "escape" or "lock" or "unlock" or
            "pair" or "toggle" or "mode" or "pulse" or "leash" or "unleash")) return;
        if (args.Operation == "query") { _lastStates.Remove(user); _watchers[user] = target; SendState(user, target); return; }
        if (args.Operation == "release-all" && user == target)
        {
            RevokeStudio(user);
            foreach (var (attached, accessory) in Attached(target).ToArray()) { accessory.Locked = false; Detach(user, attached, accessory); }
            SendWatchers(target); return;
        }
        var held = _hands.GetActiveItem(user);
        var item = args.Operation == "attach" ? held : At(target, args.Slot);
        if (item is not { } uid || !Exists(uid)) return;
        if (user == target && TryComp<LustWishAccessoryComponent>(uid, out var worn) &&
            ((args.Operation is "remove" or "escape") && worn.RequiresAssistance ||
             args.Operation == "escape" && worn.Shock && worn.Locked ||
             args.Operation == "toggle" && args.Value != "1" && worn.HypnoEquippedByOther))
        {
            RemovalRefusal(user, worn);
            return;
        }
        if (args.Operation == "remove" || args.Operation == "escape" && (IsJacket(uid) || CompOrNull<LustWishAccessoryComponent>(uid)?.Locked != true))
        {
            if (args.Operation == "remove" || user == target) StartRemoval(user, target, uid);
            return;
        }
        if (args.Operation == "escape")
        {
            if (user != target) return;
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(10), new LustWishEscapeEvent(), user, uid)
            { NeedHand = false, RequireCanInteract = false, MultiplyDelay = false, BreakOnMove = true, BreakOnDamage = true, BlockDuplicate = true });
            return;
        }
        Apply(user, target, uid, held, args.Operation, args.Slot, args.Value, false);
    }

    private bool Apply(EntityUid user, EntityUid target, EntityUid item, EntityUid? held, string operation, string slot, string value, bool remote, bool direct = false, bool protectionCompleted = false, bool equippedAfterDelay = false)
    {
        if (!Alive(user) || !Alive(target) || !Exists(item) || !_blocker.CanConsciouslyPerformAction(user) ||
            (remote ? held is not { } sender || !_hands.IsHolding(user, sender, out _) : held != _hands.GetActiveItem(user))) return false;
        if (!(user == target && operation == "remove") && !_blocker.CanInteract(user, target)) return false;
        if (remote)
        {
            if (held is not { } remoteUid || !TryComp<LustWishRemoteComponent>(remoteUid, out var controller) || controller.Device != item ||
                !RemoteInRange(user, target, controller.Range)) return false;
        }
        else if (!Accessible(user, target) || !direct && !_panels.CanAccessEquipment(user, target)) return false;
        if (!TryComp<LustWishAccessoryComponent>(item, out var accessory)) return false;
        if (operation == "attach")
        {
            if (held != item || accessory.Wearer != null) return false;
            if (!CanWearStudio(item, target, user)) return false;
            if (!equippedAfterDelay && TryComp<LustWishStudioComponent>(item, out var timed))
            {
                if (TimedGear(timed.Kind)) return StartWear(user, target, item, accessory);
                if (accessory.InventorySlots.Length == 0 && HasComp<LustWishPortalDeviceComponent>(item))
                    return StartWear(user, target, item, accessory, 5);
            }
            if (TryComp<BlueMoonProtectionComponent>(item, out var protection) && (protection.Wrapped || !_arousal.CanExposePart(target, accessory.Slot))) return false;
            if (protection != null && !protectionCompleted)
            {
                return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(4),
                    new BlueMoonProtectionAttachEvent(), item, target, item)
                { NeedHand = true, BreakOnMove = true, BreakOnDamage = true, BreakOnHandChange = true, BlockDuplicate = true });
            }
            if (accessory.InventorySlots.Length > 0)
            {
                var nativeSlot = accessory.InventorySlots.FirstOrDefault(s => _inventory.HasSlot(target, s) &&
                    !_inventory.TryGetSlotEntity(target, s, out _) &&
                    (!TryComp<LustWishPortalDeviceComponent>(item, out var portal) || (s == "mask") == (portal.Target == "mouth")));
                if (nativeSlot == null) return false;
                if (!EquipAfterDelay(user, target, item, nativeSlot)) return false;
            }
            else
            {
                if (!LustWishEquipment.Slots.Contains(accessory.Slot) || At(target, accessory.Slot) != null) return false;
                var container = _containers.EnsureContainer<ContainerSlot>(target, LustWishEquipment.ContainerPrefix + accessory.Slot);
                if (!_hands.TryDropIntoContainer(user, item, container)) return false;
                accessory.Wearer = target;
                ApplyWearSettings(item, target);
            }
        }
        else
        {
            if (accessory.Wearer != target || At(target, accessory.Slot) != item || accessory.Slot != slot) return false;
            switch (operation)
            {
                case "remove": StartRemoval(user, target, item); break;
                case "lock": case "unlock":
                    if (!accessory.Lockable || held is not { } key || !TryComp<LustWishKeyComponent>(key, out var keyComp)) return false;
                    if (keyComp.Code == Guid.Empty) keyComp.Code = Guid.NewGuid();
                    if (accessory.KeyCode == Guid.Empty && operation == "lock") accessory.KeyCode = keyComp.Code;
                    if (accessory.KeyCode != keyComp.Code) return false;
                    accessory.Locked = operation == "lock";
                    break;
                case "pair":
                    if (!accessory.Electronic || held is not { } controllerId || !TryComp<LustWishRemoteComponent>(controllerId, out var controller)) return false;
                    PairChannel(controller, item); break;
                case "toggle":
                    if (!accessory.Electronic && !accessory.Hypnosis) return false;
                    accessory.Active = value == "1"; accessory.ActiveController = user;
                    if (TryComp<LustWishStudioComponent>(item, out var studio))
                    {
                        studio.Ticks = 0;
                        studio.Remote = remote ? held : null;
                        SyncStudio(item, studio);
                    }
                    break;
                case "mode":
                    if (!accessory.Electronic || !int.TryParse(value, out var intensity) || intensity is < 1 or > 3) return false;
                    accessory.Intensity = intensity;
                    if (TryComp<LustWishStudioComponent>(item, out var signal)) SyncStudio(item, signal);
                    break;
                case "pulse":
                    if (!TryShock(item, accessory)) return false;
                    break;
                case "leash":
                    if (!(accessory.Slot == "neck" || accessory.InventorySlots.Contains("neck")) || held is not { } leash || !HasComp<LustWishLeashComponent>(leash) || accessory.LeashHolder != null) return false;
                    if (!_pulling.TryStartPull(user, target)) return false;
                    accessory.LeashHolder = user; accessory.Leash = leash; break;
                case "unleash": StopLeash(accessory); break;
                default: return false;
            }
        }
        if (operation == "attach" && TryComp<LustWishStudioComponent>(item, out var attachedStudio))
        {
            EnsureComp<LustWishParticipantComponent>(target);
            SyncStudio(item, attachedStudio);
            if (attachedStudio.Kind is StudioKind.Clips or StudioKind.TailPlug)
                _arousal.AdjustArousal(user, target, 3, bodyPart: attachedStudio.Kind == StudioKind.Clips ? "breasts" : "anus");
        }
        Refresh(target);
        _logs.Add(LogType.Action, LogImpact.Low, $"LustWish {operation}: {ToPrettyString(user):user} -> {ToPrettyString(target):target}, item {ToPrettyString(item):item}");
        SendWatchers(target);
        return true;
    }

    private bool RemoteInRange(EntityUid user, EntityUid target, float range) =>
        Transform(user).Coordinates.TryDistance(EntityManager, Transform(target).Coordinates, out var distance) && distance <= Math.Clamp(range, 1, 64);
    private bool UsePower(EntityUid uid, float charge) => _cells.TryGetBatteryFromSlot(uid, out var cell, out var battery) && _battery.TryUseCharge(cell.Value, charge, battery);

    public void Refresh(EntityUid wearer)
    {
        var c = EnsureComp<LustWishWornEffectsComponent>(wearer);
        var attached = Attached(wearer).ToArray();
        var gear = attached.Select(a => a.Accessory).ToArray();
        foreach (var (uid, accessory) in attached) GrantWornActions(wearer, uid, accessory);
        c.Engravings = attached.OrderBy(a => a.Accessory.Slot, StringComparer.Ordinal)
            .Select(a => CompOrNull<LustWishStudioComponent>(a.Uid))
            .Where(s => s is { IsCollar: true, Label.Length: > 0 })
            .Select(s => s!.Label).ToArray();
        var oldBelt = c.Items.GetValueOrDefault("belt");
        c.Items = attached.ToDictionary(a => a.Accessory.Slot, a => GetNetEntity(a.Uid));
        if (oldBelt != c.Items.GetValueOrDefault("belt")) _panels.RefreshAvailability(wearer);
        c.LeashHolder = gear.Select(a => a.LeashHolder).FirstOrDefault(h => h != null) is { } holder ? GetNetEntity(holder) : null;
        c.HandsBlocked = gear.Any(a => a.RestrictHands); c.LegsRestricted = gear.Any(a => a.RestrictLegs);
        if (c.Items.ContainsKey("bag"))
            EnsureComp<LustWishSleepbagMovementComponent>(wearer);
        else
            RemComp<LustWishSleepbagMovementComponent>(wearer);
        c.Blind = gear.Any(a => a.Blind); c.Deaf = gear.Any(a => a.Deaf);
        var glasses = gear.FirstOrDefault(a => a.Hypnosis);
        c.Focused = glasses?.Active == true;
        RefreshHypnoVision(wearer, glasses);
        Dirty(wearer, c); _effects.Refresh(wearer);
    }

    private void Detach(EntityUid user, EntityUid item, LustWishAccessoryComponent accessory)
    {
        if (accessory.Wearer is not { } wearer) return;
        StudioRemoved(item, wearer);
        StopLeash(accessory, false); accessory.Active = false; accessory.Wearer = null;
        accessory.HypnoEquippedByOther = accessory.ShockEquippedByOther = false;

        if (accessory.InventorySlots.Length > 0)
        {
            _inventory.TryUnequip(user, wearer, accessory.Slot, force: true);
        }
        else if (_containers.TryGetContainer(wearer, LustWishEquipment.ContainerPrefix + accessory.Slot, out var container)) _containers.Remove(item, container);
        Refresh(wearer);
        _hands.TryPickupAnyHand(user, item);
    }

    private void StopLeash(LustWishAccessoryComponent accessory, bool refresh = true)
    {
        if (accessory.Wearer is { } wearer && TryComp<PullableComponent>(wearer, out var pullable) && pullable.Puller == accessory.LeashHolder)
            _pulling.TryStopPull(wearer, pullable);
        accessory.LeashHolder = null; accessory.Leash = null;
        if (refresh && accessory.Wearer is { } body && Exists(body) && !Terminating(body)) Refresh(body);
    }

    private void OnAccessoryShutdown(EntityUid uid, LustWishAccessoryComponent component, ComponentShutdown args)
    {
        if (component.Wearer is not { } wearer) return;
        StopLeash(component, false); component.Wearer = null; component.Active = false;

        if (Exists(wearer) && !Terminating(wearer)) Refresh(wearer);
    }

    private void OnEscape(EntityUid uid, LustWishWornEffectsComponent component, LustWishEscapeEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } item || !TryComp<LustWishAccessoryComponent>(item, out var accessory) || accessory.Wearer != uid) return;
        if (accessory.RequiresAssistance || accessory.Shock && accessory.Locked)
        {
            RemovalRefusal(uid, accessory);
            return;
        }
        args.Handled = true; accessory.Locked = false;
        Detach(uid, item, accessory); SendWatchers(uid);
    }

    private void OnCollarSignal(Entity<LustWishAccessoryComponent> ent, ref SignalReceivedEvent args)
    {
        if (args.Port == "Trigger" && ent.Comp.Shock)
            TryShock(ent.Owner, ent.Comp);
    }

    private bool TryShock(EntityUid item, LustWishAccessoryComponent gear)
    {
        if (!gear.Shock || gear.Wearer is not { } wearer || !Alive(wearer) || At(wearer, gear.Slot) != item ||
            gear.NextPulse > _timing.CurTime || !UsePower(item, 10)) return false;

        gear.NextPulse = _timing.CurTime + TimeSpan.FromSeconds(10);
        // The standard shock emits radial sparks at the source and knocks the wearer down.
        // The contacts touch the neck directly, so insulated gloves cannot stop the pulse.
        _electrocution.TryDoElectrocution(wearer, item, 5, TimeSpan.FromSeconds(2), true, ignoreInsulation: true);
        if (TryComp<DoAfterComponent>(wearer, out var actions))
        {
            // Damage alone misses actions with BreakOnDamage disabled. Callbacks can modify the collection.
            foreach (var id in actions.DoAfters.Keys.ToArray())
                if (actions.DoAfters.TryGetValue(id, out var action) && !action.Cancelled && !action.Completed)
                    _doAfter.Cancel(wearer, id, actions);
        }
        return true;
    }

    private void OnRemote(EntityUid uid, LustWishRemoteComponent component, UseInHandEvent args)
    {
        if (!args.Handled && _hands.IsHolding(args.User, uid, out _) && component.Device is { } selected &&
            TryComp<LustWishStudioComponent>(selected, out var studio) && studio.Furniture)
        {
            args.Handled = true;
            ExecuteHandCommand(args.User, uid, "Power");
            return;
        }
        if (args.Handled || !_hands.IsHolding(args.User, uid, out _) || component.Device is not { } device ||
            !TryComp<LustWishAccessoryComponent>(device, out var accessory) || accessory.Wearer is not { } wearer || !RemoteInRange(args.User, wearer, component.Range)) return;
        args.Handled = true;
        Apply(args.User, wearer, device, uid, "toggle", accessory.Slot, accessory.Active ? "0" : "1", true);
    }

    private void OnCopyKey(EntityUid uid, LustWishKeyComponent component, InteractUsingEvent args)
    {
        if (args.Handled || component.Code != Guid.Empty || !_hands.IsHolding(args.User, args.Used, out _) ||
            !_interaction.InRangeAndAccessible(args.User, uid) || !TryComp<LustWishKeyComponent>(args.Used, out var original) || original.Code == Guid.Empty) return;
        component.Code = original.Code; args.Handled = true;
    }

    private void OnPack(EntityUid uid, LustWishPackComponent component, UseInHandEvent args)
    {
        if (args.Handled || component.Count <= 0 || !_hands.IsHolding(args.User, uid, out _)) return;
        var item = Spawn(component.Contents, Transform(args.User).Coordinates);
        component.Count--; args.Handled = true;
        _hands.TryPickupAnyHand(args.User, item);
        if (component.Count == 0) _popup.PopupEntity(Loc.GetString("dl-lustwish-pack-empty"), uid, args.User);
    }

    private void OnFurniture(EntityUid uid, LustWishFurnitureKitComponent component, UseInHandEvent args)
    {
        if (args.Handled || !_hands.IsHolding(args.User, uid, out _) || !_blocker.CanInteract(args.User, uid) || !CanBuild(args.User, component)) return;
        args.Handled = true;
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, TimeSpan.FromSeconds(3), new LustWishBuildEvent(), uid, used: uid)
            { BreakOnMove = true, BreakOnDamage = true, NeedHand = true, BlockDuplicate = true });
    }

    private bool CanBuild(EntityUid user, LustWishFurnitureKitComponent kit)
    {
        if (kit.AllowOnTable)
            return EntityManager.System<LustWishDancePoleSystem>().CanInstall(user);

        return Transform(user).GridUid != null && !_lookup.GetEntitiesInRange(user, 0.4f)
            .Any(e => e != user && Transform(e).Anchored && (HasComp<Content.Shared.Buckle.Components.StrapComponent>(e) ||
                HasComp<LustWishDancePoleComponent>(e) || TryComp<PhysicsComponent>(e, out var physics) && physics.CanCollide));
    }

    private void OnBuild(EntityUid uid, LustWishFurnitureKitComponent component, LustWishBuildEvent args)
    {
        if (args.Cancelled || args.Handled || !_hands.IsHolding(args.User, uid, out _) || !CanBuild(args.User, component)) return;
        args.Handled = true;
        Spawn(component.Furniture, Transform(args.User).Coordinates);
        RemComp<LustWishFurnitureKitComponent>(uid); QueueDel(uid);
    }

    private void SendState(EntityUid user, EntityUid target)
    {
        if (!TryComp<ActorComponent>(user, out var actor)) return;
        var held = _hands.GetActiveItem(user);
        var portalTool = TryComp<LustWishStudioComponent>(held, out var tool) && IsPortalTool(tool.Kind);
        var entries = Attached(target).Select(a => new LustWishGearEntry(a.Accessory.Slot, Name(a.Uid), a.Accessory.Locked,
            a.Accessory.Active, a.Accessory.Electronic, a.Accessory.Shock, a.Accessory.Hypnosis, a.Accessory.Intensity, HasComp<LustWishPaletteComponent>(a.Uid), a.Accessory.LeashHolder != null,
            portalTool && HasComp<LustWishPortalDeviceComponent>(a.Uid))).ToArray();
        var state = new LustWishGearStateEvent(GetNetEntity(target), entries, held is { } item ? Name(item) : "",
            held is { } accessory && TryComp<LustWishAccessoryComponent>(accessory, out var c) ? c.Slot : "",
            held is { } studio && TryComp<LustWishStudioComponent>(studio, out var settings) && (IsHandTool(settings.Kind) || settings.Kind == StudioKind.Clicker));
        if (_lastStates.TryGetValue(user, out var old) && old.Target == state.Target && old.HeldName == state.HeldName &&
            old.HeldSlot == state.HeldSlot && old.StudioHeld == state.StudioHeld && old.Entries.SequenceEqual(state.Entries)) return;
        _lastStates[user] = state;
        RaiseNetworkEvent(state, actor.PlayerSession);
    }
    private void SendWatchers(EntityUid target)
    {
        foreach (var (user, watched) in _watchers.ToArray()) if (watched == target && Accessible(user, target)) SendState(user, target);
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextUpdate) return;
        _nextUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
        UpdateStudio();
        UpdatePortalDevices();
        foreach (var (user, target) in _watchers.ToArray())
        {
            if (!_panels.CanAccessEquipment(user, target) || !Accessible(user, target)) { _watchers.Remove(user); _lastStates.Remove(user); }
            else SendState(user, target);
        }
        var query = EntityQueryEnumerator<LustWishAccessoryComponent>();
        while (query.MoveNext(out var uid, out var accessory))
        {
            if (accessory.Wearer is not { } wearer) continue;
            if (!Exists(wearer)) { StopLeash(accessory, false); accessory.Wearer = null; accessory.Active = false; continue; }
            if (!Alive(wearer)) { StopLeash(accessory); accessory.Active = false; if (Exists(wearer) && !Terminating(wearer)) Refresh(wearer); continue; }
            if (accessory.LeashHolder is { } holder && (accessory.Leash is not { } leash || !Alive(holder) || !_hands.IsHolding(holder, leash, out _) ||
                !TryComp<PullableComponent>(wearer, out var pullable) || pullable.Puller != holder || !RemoteInRange(holder, wearer, 3))) StopLeash(accessory);
            if (StudioPulse(uid, accessory, wearer)) continue;
            if (accessory.Active && (accessory.ActiveController is { } controller && controller != wearer &&
                !Alive(controller) ||
                accessory.Electronic && !UsePower(uid, accessory.Intensity))) { accessory.Active = false; Refresh(wearer); }
            if (accessory.Active && accessory.Electronic && !accessory.Shock) _arousal.AdjustArousal(wearer, wearer, accessory.Intensity * 2);
        }
    }
}
