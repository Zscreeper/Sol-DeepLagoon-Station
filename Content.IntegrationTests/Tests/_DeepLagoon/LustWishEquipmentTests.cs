using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Server._DeepLagoon.LustWish;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Server.DeviceLinking.Systems;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.DoAfter;
using Content.Shared.Inventory;
using Content.Shared.Stunnable;
using Content.Shared.Alert;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Clothing.Components;
using Content.Shared.Electrocution;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Interaction;
using Content.Shared.Power.Components;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Maths;
using Robust.Shared.IoC;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LustWishEquipmentTests
{
    private static void Request(LustWishEquipmentSystem system, ICommonSession session, EntityUid target,
        string operation, string slot = "", string value = "") =>
        typeof(LustWishEquipmentSystem).GetMethod("OnRequest", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(system, [new LustWishGearRequestEvent(IoCManager.Resolve<IEntityManager>().GetNetEntity(target), operation, slot, value), new EntitySessionEventArgs(session)]);

    private static void Hold(SharedHandsSystem hands, EntityUid user, EntityUid item)
    {
        foreach (var hand in hands.EnumerateHands(user).ToArray())
            if (hand.HeldEntity != null) hands.TryDrop(user, hand, checkActionBlocker: false);
        Assert.That(hands.TryPickupAnyHand(user, item), Is.True);
        Assert.That(hands.IsHolding(user, item, out var held), Is.True);
        hands.SetActiveHand(user, held);
    }

    [Test]
    public async Task HypnoSettingsFollowTheGlassesAndOnlyReachTheWearerWhenActive()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        NetEntity bodyNet = default, itemNet = default;
        const string phrase = "Помни [bold]о маяке[/bold]";
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var coords = new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f));
            var body = e.SpawnEntity("MobHuman", coords);
            var session = pair.Server.PlayerMan.Sessions.Single();
            pair.Server.PlayerMan.SetAttachedEntity(session, body);
            bodyNet = e.GetNetEntity(body);
            var item = e.SpawnEntity("DLLustWishHypnoGlasses", coords);
            itemNet = e.GetNetEntity(item);
            var gear = e.System<LustWishEquipmentSystem>();
            var glasses = e.GetComponent<LustWishAccessoryComponent>(item);
            var alerts = e.System<AlertsSystem>();
            var save = typeof(LustWishEquipmentSystem).GetMethod("OnSetHypnoSettings", BindingFlags.NonPublic | BindingFlags.Instance)!;
            void Set(HypnoHue hue, string text) => save.Invoke(gear,
                [new SetHypnoSettingsEvent(itemNet, hue, text), new EntitySessionEventArgs(session)]);

            Set(HypnoHue.Pink, "on the ground");
            Assert.That(glasses.Suggestion, Is.Empty);
            Hold(e.System<SharedHandsSystem>(), body, item);
            Assert.That(glasses.SettingsAction, Is.Not.Null);
            var configure = new LustWishHypnoSettingsActionEvent { Performer = body };
            Set((HypnoHue) 255, "invalid");
            Set(HypnoHue.Pink, new string('x', 121));
            Set(HypnoHue.Pink, "line\nbreak");
            Assert.That(glasses.HypnoHue, Is.EqualTo(HypnoHue.Violet));
            Assert.That(glasses.Suggestion, Is.Empty);
            Set(HypnoHue.Navy, new string('x', 120));
            Assert.That(glasses.Suggestion.Length, Is.EqualTo(120));
            Set(HypnoHue.Turquoise, "  " + phrase + " ");
            e.EventBus.RaiseLocalEvent(item, configure);
            Assert.That(configure.Handled, Is.True);
        });
        await pair.RunTicksSync(15);
        await pair.Client.WaitAssertion(() =>
        {
            var settings = pair.Client.EntMan.System<Content.Client._DeepLagoon.LustWish.HypnoGlassesSystem>();
            var window = (Robust.Client.UserInterface.CustomControls.DefaultWindow) settings.GetType()
                .GetField("_settings", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(settings);
            Assert.That(window, Is.Not.Null);
            var box = window.Contents.Children.OfType<Robust.Client.UserInterface.Controls.BoxContainer>().Single();
            Assert.That(box.Children.OfType<Robust.Client.UserInterface.Controls.LineEdit>().Single().Text, Is.EqualTo(phrase));
        });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var body = e.GetEntity(bodyNet);
            var item = e.GetEntity(itemNet);
            var alerts = e.System<AlertsSystem>();
            var session = pair.Server.PlayerMan.Sessions.Single();
            Assert.That(e.System<Content.Shared.Inventory.InventorySystem>().TryEquip(body, item, "eyes", silent: true), Is.True);
            typeof(LustWishEquipmentSystem).GetMethod("OnSetHypnoSettings", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(e.System<LustWishEquipmentSystem>(), [new SetHypnoSettingsEvent(itemNet, HypnoHue.Pink, "stale window"), new EntitySessionEventArgs(session)]);
            var vision = e.GetComponent<HypnoVisionComponent>(body);
            Assert.That(vision.Hue, Is.EqualTo(HypnoHue.Turquoise));
            Assert.That(vision.Active, Is.True, "Equipping configured goggles activates hypnosis without opening the panel");
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(body).Focused, Is.True);
            Assert.That(vision.Suggestion, Is.EqualTo(phrase));
            Assert.That(alerts.IsShowingAlert(body, HypnoVisionComponent.AlertId), Is.True);
        });
        await pair.RunTicksSync(30);
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var body = e.GetEntity(bodyNet);
            var vision = e.GetComponent<HypnoVisionComponent>(body);
            Assert.That(vision.SendOnlyToOwner && vision.Active, Is.True);
            Assert.That(vision.Suggestion, Is.EqualTo(phrase));
            var settings = e.System<Content.Client._DeepLagoon.LustWish.HypnoGlassesSystem>();
            e.System<Content.Client._DeepLagoon.LustWish.LustWishStudioSystem>().FrameUpdate(0);
            Assert.That(settings.GetType().GetField("_settings", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(settings), Is.Null, "Equipping closes the editor");
            Assert.That(e.System<AlertsSystem>().IsShowingAlert(body, HypnoVisionComponent.AlertId), Is.True);
            var item = e.GetEntity(itemNet);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(item).Suggestion, Is.Empty);
            var icon = e.GetComponent<Robust.Client.GameObjects.SpriteComponent>(item);
            var palette = e.GetComponent<LustWishPaletteComponent>(item);
            Assert.That(palette.Color, Is.EqualTo(Color.FromHex("#DC7EF4")));
            var layer = icon.LayerMapGet("lustwish-hypno-display");
            Content.Client._DeepLagoon.LustWish.LustWishVisualSystem.ApplyPalette(icon, palette.Color, null);
            Assert.That(icon[layer].Color, Is.EqualTo(Color.White));
            Content.Client._DeepLagoon.LustWish.LustWishVisualSystem.ApplyPalette(icon, Color.Cyan, null);
            Assert.That(icon[layer].Color, Is.EqualTo(Color.Cyan));
            var display = (Robust.Client.GameObjects.SpriteComponent.Layer) icon[layer];
            Assert.That(display.ShaderPrototype?.Id, Is.EqualTo("DLHypnoLensDye"));
            Content.Client._DeepLagoon.LustWish.LustWishVisualSystem.ApplyPalette(icon, palette.Color, null);
            Assert.That(display.ShaderPrototype, Is.Null);
        });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var body = e.GetEntity(bodyNet);
            var item = e.GetEntity(itemNet);
            var session = pair.Server.PlayerMan.Sessions.Single();
            var gear = e.System<LustWishEquipmentSystem>();
            var alerts = e.System<AlertsSystem>();
            e.System<InteractionPanelSystem>().OpenPanel(body, body);
            Request(gear, session, body, "toggle", "eyes", "0");
            gear.Refresh(body);
            Assert.That(e.GetComponent<HypnoVisionComponent>(body).Active, Is.False);
            Assert.That(alerts.IsShowingAlert(body, HypnoVisionComponent.AlertId), Is.False);
            Request(gear, session, body, "remove", "eyes");
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var body = e.GetEntity(bodyNet);
            var item = e.GetEntity(itemNet);
            var session = pair.Server.PlayerMan.Sessions.Single();
            var gear = e.System<LustWishEquipmentSystem>();
            var alerts = e.System<AlertsSystem>();
            Hold(e.System<SharedHandsSystem>(), body, item);
            Request(gear, session, body, "attach");
            Assert.That(e.GetComponent<HypnoVisionComponent>(body).Suggestion, Is.EqualTo(phrase));
            Assert.That(alerts.IsShowingAlert(body, HypnoVisionComponent.AlertId), Is.True);
            Request(gear, session, body, "remove", "eyes");
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var body = e.GetEntity(bodyNet);
            var item = e.GetEntity(itemNet);
            var session = pair.Server.PlayerMan.Sessions.Single();
            var gear = e.System<LustWishEquipmentSystem>();
            var alerts = e.System<AlertsSystem>();
            Assert.That(e.HasComponent<HypnoVisionComponent>(body), Is.False);
            Assert.That(alerts.IsShowingAlert(body, HypnoVisionComponent.AlertId), Is.False);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(item).Suggestion, Is.EqualTo(phrase));
            Hold(e.System<SharedHandsSystem>(), body, item);
            typeof(LustWishEquipmentSystem).GetMethod("OnSetHypnoSettings", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(gear, [new SetHypnoSettingsEvent(itemNet, HypnoHue.Pink, "  "), new EntitySessionEventArgs(session)]);
            Request(gear, session, body, "attach");
            Assert.That(e.GetComponent<HypnoVisionComponent>(body).Active, Is.False);
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(body).Focused, Is.False);
            Assert.That(alerts.IsShowingAlert(body, HypnoVisionComponent.AlertId), Is.False);
            Request(gear, session, body, "toggle", "eyes", "1");
            Assert.That(e.GetComponent<HypnoVisionComponent>(body).Active, Is.True);
            Assert.That(alerts.IsShowingAlert(body, HypnoVisionComponent.AlertId), Is.False);
            e.DeleteEntity(item);
            Assert.That(e.HasComponent<HypnoVisionComponent>(body), Is.False);
        });
        await pair.RunTicksSync(15);
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            Assert.That(e.HasComponent<HypnoVisionComponent>(e.GetEntity(bodyNet)), Is.False);
            Assert.That(e.System<AlertsSystem>().IsShowingAlert(e.GetEntity(bodyNet), HypnoVisionComponent.AlertId), Is.False);
        });
        await pair.Server.WaitPost(() => pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), null));
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HypnoGlassesAppliedBySomeoneElseAllowHelpAndEmergencyExits()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var sessions = await pair.Server.AddDummySessions(2);
        EntityUid helper = default, wearer = default, item = default;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var coords = new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f));
            helper = e.SpawnEntity("MobHuman", coords);
            wearer = e.SpawnEntity("MobHuman", coords);
            item = e.SpawnEntity("DLLustWishHypnoGlasses", coords);
            foreach (var session in sessions)
                pair.Server.PlayerMan.SetStatus(session, Robust.Shared.Enums.SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], helper);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[1], wearer);
            foreach (var body in new[] { helper, wearer })
            {
                // The test grid has no breathable atmosphere during the escape timer.
                e.RemoveComponent<Content.Server.Body.Components.RespiratorComponent>(body);
                e.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(body);
                e.RemoveComponent<Content.Server.Temperature.Components.TemperatureComponent>(body);
                var prefs = e.GetComponent<InteractionPanelPreferencesComponent>(body);
                prefs.Profile = prefs.Profile.WithInteractionPanelConsent(InteractionPanelCategory.Erotic, InteractionPanelConsent.Yes);
            }
            var inventory = e.System<Content.Shared.Inventory.InventorySystem>();
            var hands = e.System<SharedHandsSystem>();
            var glasses = e.GetComponent<LustWishAccessoryComponent>(item);
            var gear = e.System<LustWishEquipmentSystem>();
            Hold(hands, helper, item);
            Assert.That(inventory.TryEquip(helper, wearer, item, "eyes", silent: true), Is.True);
            Assert.That(glasses.HypnoEquippedByOther, Is.True);
            Assert.That(glasses.Active, Is.False, "Blank glasses are still protected but do not switch on");
            Assert.That(inventory.TryUnequip(wearer, "eyes", silent: true), Is.False);
            Assert.That(inventory.TryUnequip(helper, wearer, "eyes", silent: true), Is.False);
            Assert.That(glasses.HypnoEquippedByOther, Is.True);
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var inventory = e.System<Content.Shared.Inventory.InventorySystem>();
            var hands = e.System<SharedHandsSystem>();
            var glasses = e.GetComponent<LustWishAccessoryComponent>(item);
            var gear = e.System<LustWishEquipmentSystem>();
            Assert.That(glasses.HypnoEquippedByOther, Is.False);
            glasses.Suggestion = "Test";
            Hold(hands, wearer, item);
            Assert.That(inventory.TryEquip(wearer, item, "eyes", silent: true), Is.True);
            Assert.That(glasses.HypnoEquippedByOther, Is.False);
            Assert.That(inventory.TryUnequip(wearer, "eyes", silent: true), Is.False);
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var inventory = e.System<Content.Shared.Inventory.InventorySystem>();
            var hands = e.System<SharedHandsSystem>();
            var glasses = e.GetComponent<LustWishAccessoryComponent>(item);
            var gear = e.System<LustWishEquipmentSystem>();
            Hold(hands, helper, item);
            e.System<InteractionPanelSystem>().OpenPanel(helper, wearer);
            e.System<InteractionPanelSystem>().OpenPanel(wearer, wearer);
            Request(gear, sessions[0], wearer, "attach");
            Assert.That(glasses.HypnoEquippedByOther && glasses.Active, Is.True);
            Request(gear, sessions[1], wearer, "toggle", "eyes", "0");
            Request(gear, sessions[1], wearer, "remove", "eyes");
            Request(gear, sessions[1], wearer, "escape", "eyes");
            Assert.That(glasses.Active, Is.True);
            Assert.That(glasses.Wearer, Is.EqualTo(wearer));
            var containers = e.System<SharedContainerSystem>();
            Assert.That(containers.TryGetContainer(wearer, "eyes", out var slot), Is.True);
            Assert.That(containers.Remove(item, slot), Is.False);
        });
        await pair.RunTicksSync(650);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var glasses = e.GetComponent<LustWishAccessoryComponent>(item);
            Assert.That(glasses.Wearer, Is.EqualTo(wearer), "Timed escape cannot remove another player's goggles");
            var gear = e.System<LustWishEquipmentSystem>();
            var inventory = e.System<Content.Shared.Inventory.InventorySystem>();
            e.System<InteractionPanelSystem>().OpenPanel(wearer, wearer);
            glasses.Locked = true;
            Request(gear, sessions[1], wearer, "release-all");
            Assert.That(inventory.TryGetSlotEntity(wearer, "eyes", out _), Is.False);
            // Set up the emergency case independently of the helper's condition after the time skip.
            Assert.That(inventory.TryEquip(helper, wearer, item, "eyes", silent: true, force: true), Is.True);
            Assert.That(glasses.HypnoEquippedByOther && glasses.Active, Is.True);
            glasses.Locked = true;
            var mittens = e.SpawnEntity("DLLustWishMittens", new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f)));
            Assert.That(inventory.TryEquip(wearer, mittens, "gloves", silent: true, force: true), Is.True);
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(wearer).HandsBlocked, Is.True);
            var verbs = e.System<SharedVerbSystem>();
            var name = Loc.GetString("dl-hypno-ooc-escape");
            Assert.That(verbs.GetLocalVerbs(item, helper, typeof(Verb)).Any(v => v.Text == name), Is.False);
            var escape = verbs.GetLocalVerbs(item, wearer, typeof(Verb)).Single(v => v.Text == name);
            verbs.ExecuteVerb(escape, wearer, item);
            Assert.That(inventory.TryGetSlotEntity(wearer, "eyes", out _), Is.False);
            Assert.That(glasses.Locked || glasses.Active || glasses.HypnoEquippedByOther, Is.False);
            Assert.That(e.HasComponent<HypnoVisionComponent>(wearer), Is.False);
            Assert.That(e.System<AlertsSystem>().IsShowingAlert(wearer, HypnoVisionComponent.AlertId), Is.False);
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(wearer).HandsBlocked, Is.True);
            foreach (var session in sessions)
                pair.Server.PlayerMan.SetAttachedEntity(session, null);
        });
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.ReallyBeIdle();
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShockCollarMultitoolSignalsAndAssistedRemoval()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid helper = default, wearer = default, tool = default, collar = default, basic = default, advanced = default;
        var charge = 0f;
        LustWishAccessoryComponent Gear() => e.GetComponent<LustWishAccessoryComponent>(collar);
        DeviceLinkSystem Links() => e.System<DeviceLinkSystem>();
        float Charge()
        {
            Assert.That(e.System<Content.Server.PowerCell.PowerCellSystem>().TryGetBatteryFromSlot(collar, out _, out var battery), Is.True);
            return battery!.CurrentCharge;
        }

        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            helper = e.SpawnEntity("MobHuman", map.GridCoords);
            wearer = e.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), helper);
            tool = e.SpawnEntity("Multitool", map.GridCoords);
            collar = e.SpawnEntity("DLLustWishShockCollar", map.GridCoords);
            basic = e.SpawnEntity("RemoteSignaller", map.GridCoords);
            advanced = e.SpawnEntity("RemoteSignallerAdvanced", map.GridCoords);
            charge = Charge();
            Hold(e.System<SharedHandsSystem>(), helper, tool);
            e.System<SharedInteractionSystem>().UserInteraction(helper, map.GridCoords, collar);
            Assert.That(e.GetComponent<NetworkConfiguratorComponent>(tool).ActiveDeviceLink, Is.EqualTo(collar),
                "Multitool use must reach the configurator instead of trying to insert the tool into storage");
        });
        await pair.RunSeconds(.6f);
        await pair.Server.WaitAssertion(() =>
        {
            e.System<SharedInteractionSystem>().UserInteraction(helper, map.GridCoords, basic);
            Assert.That(e.GetComponent<NetworkConfiguratorComponent>(tool).DeviceLinkTarget, Is.EqualTo(basic));
            Links().LinkDefaults(helper, basic, collar);
            Assert.That(Links().GetLinks(basic, collar), Has.Count.EqualTo(1));
            Links().InvokePort(basic, "Pressed");
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Charge(), Is.EqualTo(charge), "A loose collar ignores pulses");
            var inv = e.System<InventorySystem>();
            Assert.That(inv.TryEquip(wearer, e.SpawnEntity("ClothingHandsGlovesColorYellow", map.GridCoords), "gloves", silent: true), Is.True);
            Hold(e.System<SharedHandsSystem>(), helper, collar);
            Assert.That(inv.TryEquip(helper, wearer, collar, "neck", silent: true), Is.True);
            Assert.That(Gear().ShockEquippedByOther, Is.True);
            Assert.That(inv.TryUnequip(wearer, "neck", silent: true), Is.False);
            var id = Gear().RemoveAction!.Value;
            var action = e.GetComponent<InstantActionComponent>(id);
            e.System<SharedActionsSystem>().PerformAction(wearer, null, id, action, action.Event, TimeSpan.Zero);
            Assert.That(e.GetComponent<DoAfterComponent>(wearer).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishRemoveAccessoryEvent), Is.False);

            var toggle = e.SpawnEntity("SignalSwitch", map.GridCoords);
            Links().SendSignal(toggle, "Status", true);
            Links().SaveLinks(helper, toggle, collar, [("Status", "Trigger"), ("Off", "Trigger")]);
            Links().InvokePort(toggle, "Off");
            Links().SendSignal(toggle, "Status", false);
            Links().LinkDefaults(helper, advanced, collar);
            Links().SendSignal(advanced, "Pressed", false);
            var far = new EntityCoordinates(map.Grid, new Vector2(100, 0));
            e.System<SharedTransformSystem>().SetCoordinates(basic, far);
            e.System<SharedTransformSystem>().SetCoordinates(advanced, far);
            Links().InvokePort(basic, "Pressed");
        });
        await pair.RunTicksSync(6);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Charge(), Is.EqualTo(charge), "Linking a high output, switching it off and a pulse beyond 90 m must be harmless");
            Assert.That(e.System<SharedDoAfterSystem>().TryStartDoAfter(new DoAfterArgs(e, wearer,
                TimeSpan.FromSeconds(30), new LustWishEscapeEvent(), wearer, collar)
            {
                NeedHand = false, RequireCanInteract = false, BreakOnDamage = false, BreakOnMove = false,
            }), Is.True);
            Links().SendSignal(advanced, "Pressed", true);
        });
        await pair.RunTicksSync(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Charge(), Is.EqualTo(charge - 10), "Advanced signallers reach beyond 90 m");
            Assert.That(e.GetComponent<DamageableComponent>(wearer).Damage.DamageDict["Shock"].Float(), Is.EqualTo(5));
            Assert.That(e.HasComponent<KnockedDownComponent>(wearer), Is.True);
            Assert.That(e.GetComponent<DoAfterComponent>(wearer).DoAfters.Values.Any(d => !d.Cancelled && !d.Completed), Is.False);
            Assert.That(e.EntityQuery<MetaDataComponent>().Count(m => m.EntityPrototype?.ID == "ESEffectSparks"), Is.GreaterThanOrEqualTo(4));
            Links().InvokePort(advanced, "Pressed");
        });
        await pair.RunSeconds(2.4f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Charge(), Is.EqualTo(charge - 10), "Repeated signals must respect cooldown");
            Assert.That(e.HasComponent<KnockedDownComponent>(wearer), Is.False);
            Assert.That(e.System<InventorySystem>().TryUnequip(helper, wearer, "neck", silent: true), Is.False);
            Assert.That(Gear().Wearer, Is.EqualTo(wearer));
        });
        await pair.RunSeconds(2.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Gear().Wearer, Is.Null);
            Assert.That(Gear().ShockEquippedByOther, Is.False);
            Hold(e.System<SharedHandsSystem>(), helper, collar);
            Assert.That(e.System<InventorySystem>().TryEquip(helper, collar, "neck", silent: true), Is.True);
            Assert.That(Gear().ShockEquippedByOther, Is.False);
            Assert.That(Links().GetLinks(advanced, collar), Has.Count.EqualTo(1));
            Assert.That(Links().GetLinks(basic, collar), Has.Count.EqualTo(1));
        });
        await pair.RunSeconds(5.7f);
        await pair.Server.WaitAssertion(() =>
        {
            var transform = e.System<SharedTransformSystem>();
            transform.SetCoordinates(basic, map.GridCoords);
            transform.SetCoordinates(advanced, map.GridCoords);
            Links().InvokePort(advanced, "Pressed");
            Links().SaveLinks(helper, advanced, collar, []);
            Assert.That(Links().GetLinks(advanced, collar), Is.Empty);
            Links().InvokePort(advanced, "Pressed");
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Charge(), Is.EqualTo(charge - 10));
            Hold(e.System<SharedHandsSystem>(), helper, basic);
            e.EventBus.RaiseLocalEvent(basic, new UseInHandEvent(helper));
        });
        await pair.RunTicksSync(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Charge(), Is.EqualTo(charge - 20));
            Assert.That(e.HasComponent<ElectrocutedComponent>(helper), Is.True);
        });
        await pair.RunSeconds(2.4f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.System<InventorySystem>().TryUnequip(helper, "neck", silent: true), Is.False);
            Assert.That(Gear().Wearer, Is.EqualTo(helper));
        });
        await pair.RunSeconds(2.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Gear().Wearer, Is.Null);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), null);
            e.DeleteEntity(map.MapUid);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PanelAndNativeGearSkipPromptsButEnforceKeysAndRestrictions()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var sessions = await pair.Server.AddDummySessions(2);
        EntityUid escapeTarget = default, escapeItem = default;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var coords = new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f));
            var user = e.SpawnEntity("MobHuman", coords);
            var target = e.SpawnEntity("MobHuman", coords);
            foreach (var session in sessions)
                pair.Server.PlayerMan.SetStatus(session, Robust.Shared.Enums.SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], user);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[1], target);
            var gear = e.System<LustWishEquipmentSystem>();
            var panels = e.System<InteractionPanelSystem>();
            var hands = e.System<SharedHandsSystem>();
            void Consent(EntityUid body, InteractionPanelConsent value)
            {
                var c = e.GetComponent<InteractionPanelPreferencesComponent>(body);
                c.Profile = c.Profile.WithInteractionPanelConsent(InteractionPanelCategory.Erotic, value);
            }
            var collar = e.SpawnEntity("DLLustWishCollar", coords);
            Hold(hands, user, collar);
            var accessory = e.GetComponent<LustWishAccessoryComponent>(collar);
            Request(gear, sessions[0], target, "attach");
            Assert.That(accessory.Wearer, Is.Null, "An unopened panel cannot authorize equipment operations");
            Consent(target, InteractionPanelConsent.No);
            var inventory = e.System<Content.Shared.Inventory.InventorySystem>();
            Assert.That(inventory.TryEquip(user, target, collar, "neck", silent: true), Is.True);
            Assert.That(accessory.Wearer, Is.EqualTo(target));
            Consent(target, InteractionPanelConsent.Ask);
            Assert.That(inventory.TryUnequip(user, target, "neck", silent: true, force: true), Is.True);
            Assert.That(accessory.Wearer, Is.Null);
            panels.OpenPanel(user, target);
            Consent(user, InteractionPanelConsent.No);
            Consent(target, InteractionPanelConsent.No);
            Hold(hands, user, collar);
            Request(gear, sessions[0], target, "attach");
            Assert.That(accessory.Wearer, Is.EqualTo(target), "Panel clicks ignore No for both participants");
            Request(gear, sessions[0], target, "remove", "neck");
            Assert.That(accessory.Wearer, Is.EqualTo(target));
            panels.OpenPanel(target, target);
            Request(gear, sessions[1], target, "release-all");
            Assert.That(accessory.Wearer, Is.Null);
            Assert.That(e.System<Content.Shared.Inventory.InventorySystem>().TryGetSlotEntity(target, "neck", out _), Is.False);
            Hold(hands, user, collar);
            Consent(target, InteractionPanelConsent.Ask);
            Request(gear, sessions[0], target, "attach");
            Assert.That(accessory.Wearer, Is.EqualTo(target), "Panel clicks execute without an Ask prompt");
            var originalKey = e.SpawnEntity("DLLustWishKey", coords);
            Hold(hands, user, originalKey);
            Request(gear, sessions[0], target, "lock", "neck");
            Assert.That(accessory.Locked, Is.True);
            var containers = e.System<SharedContainerSystem>();
            Assert.That(containers.TryGetContainer(target, "neck", out var container), Is.True);
            Assert.That(containers.Remove(collar, container), Is.False, "Generic container removal must not bypass the accessory lock");
            var wrongKey = e.SpawnEntity("DLLustWishKey", coords);
            Hold(hands, user, wrongKey);
            Request(gear, sessions[0], target, "unlock", "neck");
            Assert.That(accessory.Locked, Is.True);
            var copy = e.SpawnEntity("DLLustWishKey", coords);
            Hold(hands, user, originalKey);
            e.EventBus.RaiseLocalEvent(copy, new InteractUsingEvent(user, originalKey, copy, coords));
            Assert.That(e.GetComponent<LustWishKeyComponent>(copy).Code, Is.EqualTo(accessory.KeyCode));
            Hold(hands, user, copy);
            Request(gear, sessions[0], target, "unlock", "neck");
            Assert.That(accessory.Locked, Is.False);
            typeof(LustWishEquipmentSystem).GetMethod("OnSetColor", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(gear, [new LustWishSetColorEvent(e.GetNetEntity(collar), "#AC70D4"), new EntitySessionEventArgs(sessions[1])]);
            Assert.That(e.GetComponent<LustWishPaletteComponent>(collar).Color, Is.EqualTo(Color.FromHex("#AC70D4")));
            typeof(LustWishEquipmentSystem).GetMethod("OnSetColor", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(gear, [new LustWishSetColorEvent(e.GetNetEntity(collar), "invalid"), new EntitySessionEventArgs(sessions[1])]);
            Assert.That(e.GetComponent<LustWishPaletteComponent>(collar).Color, Is.EqualTo(Color.FromHex("#AC70D4")));
            var leash = e.SpawnEntity("DLLustWishLeash", coords);
            Hold(hands, user, leash);
            Request(gear, sessions[0], target, "leash", "neck");
            Assert.That(accessory.LeashHolder, Is.EqualTo(user));
            Assert.That(e.GetComponent<Content.Shared.Movement.Pulling.Components.PullableComponent>(target).Puller, Is.EqualTo(user));
            Consent(target, InteractionPanelConsent.No);
            typeof(LustWishEquipmentSystem).GetField("_nextUpdate", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gear, TimeSpan.Zero);
            gear.Update(0);
            Assert.That(accessory.LeashHolder, Is.EqualTo(user), "Equipment updates must not undo panel clicks because of No");
            Request(gear, sessions[0], target, "unleash", "neck");
            Assert.That(accessory.LeashHolder, Is.Null);
            Assert.That(e.GetComponent<Content.Shared.Movement.Pulling.Components.PullableComponent>(target).Puller, Is.Null);
            panels.OpenPanel(target, target);
            Request(gear, sessions[1], target, "release-all");
            var mittens = e.SpawnEntity("DLLustWishMittens", coords);
            Hold(hands, target, mittens);
            Request(gear, sessions[1], target, "attach");
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(target).HandsBlocked, Is.True);
            Assert.That(e.System<ActionBlockerSystem>().CanInteract(target, target), Is.False);
            Request(gear, sessions[1], target, "release-all");
            Assert.That(e.System<ActionBlockerSystem>().CanInteract(target, target), Is.True);
            var hood = e.SpawnEntity("DLLustWishSensoryHood", coords);
            Hold(hands, target, hood);
            Request(gear, sessions[1], target, "attach");
            var effects = e.GetComponent<LustWishWornEffectsComponent>(target);
            Assert.That(effects.Blind && effects.Deaf, Is.True);
            Request(gear, sessions[1], target, "release-all");
            Assert.That(effects.Blind || effects.Deaf, Is.False);
            var glasses = e.SpawnEntity("DLLustWishHypnoGlasses", coords);
            Hold(hands, target, glasses);
            Request(gear, sessions[1], target, "attach");
            Request(gear, sessions[1], target, "toggle", "eyes", "1");
            Assert.That(effects.Focused, Is.True);
            e.DeleteEntity(glasses);
            Assert.That(effects.Focused, Is.False, "Deleting an accessory clears its effects");
            var shock = e.SpawnEntity("DLLustWishShockCollar", coords);
            Hold(hands, user, shock);
            Request(gear, sessions[0], target, "attach");
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(shock).Wearer, Is.EqualTo(target));
            Hold(hands, user, originalKey);
            Request(gear, sessions[0], target, "lock", "neck");
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(shock).Locked, Is.True);
            var remote = e.SpawnEntity("DLLustWishRemote", coords);
            Hold(hands, user, remote);
            Request(gear, sessions[0], target, "pair", "neck");
            Request(gear, sessions[0], target, "toggle", "neck", "1");
            typeof(LustWishEquipmentSystem).GetField("_nextUpdate", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gear, TimeSpan.Zero);
            gear.Update(0);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(shock).Active, Is.True, "No must not deactivate equipment started through the panel");
            Request(gear, sessions[0], target, "toggle", "neck", "0");
            Assert.That(e.System<Content.Server.PowerCell.PowerCellSystem>().TryGetBatteryFromSlot(shock, out var cell, out var battery), Is.True);
            var before = battery!.CurrentCharge;
            void Pulse() => LustWishPlayTests.Press(e, user, remote, "Pulse");
            e.System<SharedTransformSystem>().SetCoordinates(user, new EntityCoordinates(map.Grid, new Vector2(5.5f, 0.5f)));
            Pulse();
            Assert.That(e.HasComponent<ElectrocutedComponent>(target), Is.True);
            Assert.That(battery.CurrentCharge, Is.EqualTo(before - 10));
            Pulse();
            Assert.That(battery.CurrentCharge, Is.EqualTo(before - 10), "Repeated pulses respect cooldown");
            e.System<SharedTransformSystem>().SetCoordinates(user, new EntityCoordinates(map.Grid, new Vector2(40.5f, 0.5f)));
            e.EventBus.RaiseLocalEvent(remote, new UseInHandEvent(user));
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(shock).Active, Is.False, "Remote range must be checked before effects");
            escapeTarget = target; escapeItem = shock;
        });
        await pair.RunSeconds(2.4f);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            e.System<InteractionPanelSystem>().OpenPanel(escapeTarget, escapeTarget);
            Request(e.System<LustWishEquipmentSystem>(), sessions[1], escapeTarget, "escape", "neck");
        });
        await pair.RunSeconds(9.5f);
        await pair.Server.WaitAssertion(() => Assert.That(pair.Server.EntMan.GetComponent<LustWishAccessoryComponent>(escapeItem).Wearer, Is.EqualTo(escapeTarget)));
        await pair.RunSeconds(1f);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var gear = e.GetComponent<LustWishAccessoryComponent>(escapeItem);
            Assert.That(gear.Wearer, Is.EqualTo(escapeTarget), "Timed escape cannot remove another player's shock collar");
            Assert.That(gear.ShockEquippedByOther && gear.Locked, Is.True);
            var verbs = e.System<SharedVerbSystem>();
            var name = Loc.GetString("dl-hypno-ooc-escape");
            var escape = verbs.GetLocalVerbs(escapeItem, escapeTarget, typeof(Verb)).Single(v => v.Text == name);
            verbs.ExecuteVerb(escape, escapeTarget, escapeItem);
            Assert.That(gear.Wearer, Is.Null);
            Assert.That(gear.Locked || gear.ShockEquippedByOther, Is.False);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], null);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[1], null);
        });
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.ReallyBeIdle();
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RemoteUsesBatteryAndPacksAndFurnitureHaveFiniteOutputs()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var sessions = await pair.Server.AddDummySessions(1);
        EntityUid user = default, device = default, kit = default, wipe = default, cell = default;
        float charge = 0;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var coords = new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f));
            user = e.SpawnEntity("MobHuman", coords);
            pair.Server.PlayerMan.SetStatus(sessions[0], Robust.Shared.Enums.SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], user);
            var hands = e.System<SharedHandsSystem>();
            var gear = e.System<LustWishEquipmentSystem>();
            e.System<InteractionPanelSystem>().OpenPanel(user, user);
            device = e.SpawnEntity("DLLustWishRemoteMassager", coords);
            Hold(hands, user, device);
            Request(gear, sessions[0], user, "attach");
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(device).Wearer, Is.EqualTo(user));
            var remote = e.SpawnEntity("DLLustWishRemote", coords);
            Hold(hands, user, remote);
            Request(gear, sessions[0], user, "pair", "torso");
            Assert.That(e.GetComponent<LustWishRemoteComponent>(remote).Device, Is.EqualTo(device));
            e.EventBus.RaiseLocalEvent(remote, new UseInHandEvent(user));
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(device).Active, Is.True);
            Assert.That(e.System<Content.Server.PowerCell.PowerCellSystem>().TryGetBatteryFromSlot(device, out var battery, out var c), Is.True);
            cell = battery!.Value; charge = c!.CurrentCharge;
        });
        await pair.RunTicksSync(90);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            Assert.That(e.GetComponent<BatteryComponent>(cell).CurrentCharge, Is.LessThan(charge));
            Assert.That(e.GetComponent<InteractionPanelArousalComponent>(user).Current, Is.GreaterThan(0));
            var containers = e.System<SharedContainerSystem>();
            containers.TryGetContainer(device, "cell_slot", out var container);
            Assert.That(containers.Remove(cell, container!), Is.True);
        });
        await pair.RunTicksSync(90);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(device).Active, Is.False);
            var hands = e.System<SharedHandsSystem>();
            var coords = e.GetComponent<TransformComponent>(user).Coordinates;
            var pack = e.SpawnEntity("DLLustWishWipePack", coords);
            Hold(hands, user, pack);
            for (var i = 0; i < 5; i++) e.EventBus.RaiseLocalEvent(pack, new UseInHandEvent(user));
            Assert.That(e.GetComponent<LustWishPackComponent>(pack).Count, Is.Zero);
            var wipes = e.EntityQuery<LustWishWipeComponent>().ToArray();
            Assert.That(wipes, Has.Length.EqualTo(4));
            wipe = wipes[0].Owner;
            var solutions = e.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(wipe, "absorbed", out var solution, out _), Is.True);
            solutions.TryAddReagent(solution!.Value, "Water", 10, out _);
            Assert.That(e.GetComponent<LustWishWipeComponent>(wipe).Used, Is.True);
            kit = e.SpawnEntity("DLLustWishXStandKit", coords);
            Hold(hands, user, kit);
            e.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
        });
        await pair.RunTicksSync(210);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            Assert.That(e.EntityExists(kit), Is.False);
            Assert.That(e.HasComponent<Content.Shared.Fluids.AbsorbentComponent>(wipe), Is.False);
            Assert.That(e.EntityQuery<Content.Shared.Buckle.Components.StrapComponent>().Count(s => e.GetComponent<MetaDataComponent>(s.Owner).EntityPrototype?.ID == "DLLustWishXStand"), Is.EqualTo(1));
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], null);
        });
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.ReallyBeIdle();
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }
    [Test]
    public async Task AttachedSpritesAndClothingTintReachTheClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        EntityUid body = default;
        NetEntity bodyNet = default, collarNet = default, costumeNet = default;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var coords = new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f));
            body = e.SpawnEntity("MobHuman", coords);
            var session = pair.Server.PlayerMan.Sessions.Single();
            pair.Server.PlayerMan.SetAttachedEntity(session, body);
            var collar = e.SpawnEntity("DLLustWishCollar", coords);
            Hold(e.System<SharedHandsSystem>(), body, collar);
            e.System<InteractionPanelSystem>().OpenPanel(body, body);
            Assert.That(e.System<Content.Shared.Inventory.InventorySystem>().TryEquip(body, collar, "neck", silent: true), Is.True, "A collar uses the normal neck inventory slot");
            var palette = e.GetComponent<LustWishPaletteComponent>(collar);
            Assert.That(palette.ColorAction, Is.Not.Null, "Wearing the collar grants the native color action");
            var choose = new LustWishChooseColorEvent { Performer = body };
            e.EventBus.RaiseLocalEvent(collar, choose);
            Assert.That(choose.Handled, Is.True);
            var setColor = typeof(LustWishEquipmentSystem).GetMethod("OnSetColor", BindingFlags.NonPublic | BindingFlags.Instance)!;
            setColor.Invoke(e.System<LustWishEquipmentSystem>(), [new LustWishSetColorEvent(e.GetNetEntity(collar), "#AC70D4"), new EntitySessionEventArgs(session)]);
            Assert.That(palette.Color, Is.EqualTo(Color.FromHex("#AC70D4")));
            setColor.Invoke(e.System<LustWishEquipmentSystem>(), [new LustWishSetColorEvent(e.GetNetEntity(collar), "#217F93"), new EntitySessionEventArgs(session)]);
            Assert.That(palette.Color, Is.EqualTo(Color.FromHex("#217F93")), "The wheel accepts colors outside the old presets");
            setColor.Invoke(e.System<LustWishEquipmentSystem>(), [new LustWishSetColorEvent(e.GetNetEntity(collar), "#AC70D4"), new EntitySessionEventArgs(session)]);
            var inventory = e.System<Content.Shared.Inventory.InventorySystem>();
            foreach (var (prototype, slot) in new[] { ("DLLustWishHeadphones", "ears"), ("DLLustWishHeadphones", "head"),
                ("DLLustWishHeadphones", "neck2"), ("DLLustWishSensoryHood", "head"), ("DLLustWishHypnoGlasses", "eyes"), ("DLLustWishLeash", "belt"), ("DLLustWishMittens", "gloves") })
            {
                var clothing=e.SpawnEntity(prototype, coords);
                Assert.That(inventory.TryEquip(body,clothing,slot,silent:true), Is.True, prototype+" -> "+slot);
                if (e.TryGetComponent<LustWishAccessoryComponent>(clothing,out var accessory)) Assert.That(accessory.Wearer, Is.EqualTo(body));
                Assert.That(inventory.TryUnequip(body,slot,silent:true,force:true), Is.True);
                e.DeleteEntity(clothing);
            }
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(body).HandsBlocked, Is.False, "Native unequip clears restrictions");
            var costume = e.SpawnEntity("DLLustWishColorMaid", coords);
            var tint = e.GetComponent<LustWishPaletteComponent>(costume);
            Assert.That(tint.Color, Is.EqualTo(Color.FromHex("#242429")));
            Assert.That(tint.TrimColor, Is.EqualTo(Color.White));
            Hold(e.System<SharedHandsSystem>(), body, costume);
            costumeNet = e.GetNetEntity(costume);
            setColor.Invoke(e.System<LustWishEquipmentSystem>(), [new LustWishSetColorEvent(costumeNet, "#AC70D4", "#217F93"), new EntitySessionEventArgs(session)]);
            setColor.Invoke(e.System<LustWishEquipmentSystem>(), [new LustWishSetColorEvent(costumeNet, "#FFFFFF", "invalid"), new EntitySessionEventArgs(session)]);
            Assert.That(tint.Color, Is.EqualTo(Color.FromHex("#AC70D4")), "Invalid trim must reject the entire update.");
            Assert.That(tint.TrimColor, Is.EqualTo(Color.FromHex("#217F93")));
            Assert.That(inventory.TryEquip(body, costume, "jumpsuit", silent: true, force: true), Is.True);
            setColor.Invoke(e.System<LustWishEquipmentSystem>(), [new LustWishSetColorEvent(costumeNet, "#FFFFFF", "#333333"), new EntitySessionEventArgs(session)]);
            Assert.That(tint.Color, Is.EqualTo(Color.FromHex("#AC70D4")), "A dress can only be dyed in hand.");
            setColor.Invoke(e.System<LustWishEquipmentSystem>(), [new LustWishSetColorEvent(e.GetNetEntity(collar), "#FFFFFF", "#123456"), new EntitySessionEventArgs(session)]);
            Assert.That(palette.TrimColor, Is.Null, "Clients cannot add a dye channel.");
            bodyNet = e.GetNetEntity(body); collarNet = e.GetNetEntity(collar);
        });
        await pair.RunTicksSync(30);
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var picker = typeof(Content.Client._DeepLagoon.LustWish.LustWishColorSystem).GetField("_window", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(e.System<Content.Client._DeepLagoon.LustWish.LustWishColorSystem>());
            Assert.That(picker, Is.Not.Null, "The action opens the player's color wheel");
            var bodyClient = e.GetEntity(bodyNet);
            var collarClient = e.GetEntity(collarNet);
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(bodyClient).Items["neck"], Is.EqualTo(collarNet));
            Assert.That(e.HasComponent<LustWishAccessoryComponent>(collarClient), Is.True);
            e.System<Content.Client._DeepLagoon.LustWish.LustWishVisualSystem>().FrameUpdate(0);
            var sprite = e.GetComponent<Robust.Client.GameObjects.SpriteComponent>(bodyClient);
            Assert.That(sprite.AllLayers.Any(l => l.RsiState.ToString() == "equipped-NECK" && l.Color == Color.FromHex("#AC70D4")), Is.True);
            Assert.That(sprite.AllLayers.Any(l => l.RsiState.ToString() == "equipped-INNERCLOTHING" && l.Color == Color.FromHex("#AC70D4")), Is.True,
                "The native uniform layer must use the imported equipped state and current tint");
            Assert.That(sprite.AllLayers.Any(l => l.RsiState.ToString() == "trim-equipped-INNERCLOTHING" && l.Color == Color.FromHex("#217F93")), Is.True);
        });
        foreach (var enabled in new[] { false, true })
        {
            await pair.Server.WaitAssertion(() =>
            {
                var e = pair.Server.EntMan;
                var dress = e.GetEntity(costumeNet);
                e.System<SharedVerbSystem>().GetLocalVerbs(dress, body, typeof(Verb))
                    .Single(v => v.Text == Loc.GetString("dl-clothing-adaptation")).Act!();
            });
            await pair.RunTicksSync(10);
            await pair.Client.WaitAssertion(() =>
            {
                var e = pair.Client.EntMan;
                Assert.That(e.GetComponent<ClothingComponent>(e.GetEntity(costumeNet)).AdaptationEnabled, Is.EqualTo(enabled));
                Assert.That(e.GetComponent<ClothingComponent>(e.GetEntity(collarNet)).AdaptationEnabled, Is.True);
                var sprite = e.GetComponent<Robust.Client.GameObjects.SpriteComponent>(e.GetEntity(bodyNet));
                Assert.That(sprite.AllLayers.Count(l => l.RsiState.ToString() == "trim-equipped-INNERCLOTHING"
                    && l.Color == Color.FromHex("#217F93")), Is.EqualTo(1));
            });
        }
        await pair.Server.WaitAssertion(() =>
        {
            var e=pair.Server.EntMan;
            var collar=e.GetEntity(collarNet);
            Assert.That(e.System<Content.Shared.Inventory.InventorySystem>().TryUnequip(body,"neck",silent:true,force:true), Is.True);
            var session=pair.Server.PlayerMan.Sessions.Single();
            typeof(LustWishEquipmentSystem).GetMethod("OnSetColor",BindingFlags.NonPublic|BindingFlags.Instance)!
                .Invoke(e.System<LustWishEquipmentSystem>(),[new LustWishSetColorEvent(collarNet,"#217F93"),new EntitySessionEventArgs(session)]);
            Assert.That(e.GetComponent<LustWishPaletteComponent>(collar).Color, Is.EqualTo(Color.FromHex("#AC70D4")), "A stale color wheel cannot recolor an item after unequipping it");
        });
        await pair.Server.WaitPost(() => pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), null));
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.ReallyBeIdle();
        await pair.CleanReturnAsync();
    }

}
