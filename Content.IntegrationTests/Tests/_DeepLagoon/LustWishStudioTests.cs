using Content.Shared.VendingMachines;
using System.Collections;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Server._DeepLagoon.LustWish;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Sprite;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LustWishStudioTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    [Test]
    public async Task PortalClothingAndHandsetReachClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { Destructive = true, Connected = true, PreloadClientResources = true });
        var map = await pair.CreateTestMap();
        NetEntity briefsNet = default, handsetNet = default;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var user = e.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
            var briefs = e.SpawnEntity("DLLustWishPortalBriefs", map.GridCoords);
            var handset = e.SpawnEntity("DLLustWishPortalHandset", map.GridCoords);
            briefsNet = e.GetNetEntity(briefs);
            handsetNet = e.GetNetEntity(handset);
            var system = e.System<LustWishEquipmentSystem>();
            Assert.That(e.System<SharedHandsSystem>().TryPickupAnyHand(user, briefs), Is.True);
            using var json = System.Text.Json.JsonDocument.Parse("""{"style":"DLLustWishFishnetBriefs"}""");
            Assert.That(typeof(LustWishEquipmentSystem).GetMethod("PortalCommand", Private)!
                .Invoke(system, [user, briefs, "set_disguise", json.RootElement]), Is.True);
            Assert.That(typeof(LustWishEquipmentSystem).GetMethod("PairPortal", Private)!
                .Invoke(system, [handset, briefs, true]), Is.True);
            Assert.That(e.System<InventorySystem>().TryEquip(user, briefs, "underwearbottom"), Is.True);
        });
        await pair.RunTicksSync(145);
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var clothing = e.GetComponent<Content.Shared.Clothing.Components.ClothingComponent>(e.GetEntity(briefsNet));
            var path = clothing.RsiPath;
            Assert.That(path.ToString(), Does.Contain("FishnetBriefs.rsi"));
            var sprite = e.GetComponent<Robust.Client.GameObjects.SpriteComponent>(e.GetEntity(handsetNet));
            Assert.That(sprite[1].Visible && sprite[3].Visible, Is.True);
            Assert.That(((Robust.Client.GameObjects.SpriteComponent.Layer)sprite[3]).ActualState!.StateId.Name, Is.EqualTo("anus"));
        });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var user = pair.Server.PlayerMan.Sessions.Single().AttachedEntity!.Value;
            Assert.That(e.System<InventorySystem>().TryUnequip(user, "underwearbottom", force: true), Is.True);
        });
        await pair.RunTicksSync(145);
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var sprite = e.GetComponent<Robust.Client.GameObjects.SpriteComponent>(e.GetEntity(handsetNet));
            Assert.That(sprite[1].Visible || sprite[3].Visible, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VariantAndWornStateReplicateToTheClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true, PreloadClientResources = true });
        var map = await pair.CreateTestMap();
        NetEntity itemNet = default, bodyNet = default;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var user = e.SpawnEntity("MobHuman", map.GridCoords);
            var session = pair.Server.PlayerMan.Sessions.Single();
            pair.Server.PlayerMan.SetAttachedEntity(session, user);
            var gear = e.System<LustWishEquipmentSystem>();
            var item = e.SpawnEntity("DLLustWishBinder", map.GridCoords);
            gear.ConfigureStudio(item, 1, "");
            var hands = e.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, item), Is.True);
            Assert.That(hands.IsHolding(user, item, out var hand), Is.True);
            hands.SetActiveHand(user, hand);
            itemNet = e.GetNetEntity(item);
            bodyNet = e.GetNetEntity(user);
            e.System<InteractionPanelSystem>().OpenPanel(user, user);
            typeof(LustWishEquipmentSystem).GetMethod("OnRequest", Private)!.Invoke(gear,
                [new LustWishGearRequestEvent(bodyNet, "attach"), new EntitySessionEventArgs(session)]);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(item).Wearer, Is.Null);
        });
        await pair.RunTicksSync(150);
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var item = e.GetEntity(itemNet);
            var body = e.GetEntity(bodyNet);
            var state = e.GetComponent<LustWishStudioComponent>(item);
            Assert.That(state.State, Is.EqualTo("classic"));
            Assert.That(state.Worn, Is.EqualTo("classic-worn"));
            e.System<Content.Client._DeepLagoon.LustWish.LustWishVisualSystem>().FrameUpdate(0);
            var sprite = e.GetComponent<Robust.Client.GameObjects.SpriteComponent>(body);
            Assert.That(sprite.LayerMapTryGet("lustwish/wrists", out var index), Is.True);
            var layer = (Robust.Client.GameObjects.SpriteComponent.Layer)sprite[index];
            Assert.That(layer.ActualState!.StateId.Name, Is.EqualTo("classic-worn"));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GearMachinesAndReversibleEffects()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var sessions = await pair.Server.AddDummySessions(2);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var coords = new EntityCoordinates(map.Grid, new Vector2(.5f, .5f));
            var user = e.SpawnEntity("MobHuman", coords);
            var target = e.SpawnEntity("MobHuman", coords);
            var system = e.System<LustWishEquipmentSystem>();
            var hands = e.System<SharedHandsSystem>();
            var panels = e.System<InteractionPanelSystem>();
            var inventory = e.System<InventorySystem>();
            var containers = e.System<SharedContainerSystem>();
            foreach (var session in sessions)
                pair.Server.PlayerMan.SetStatus(session, Robust.Shared.Enums.SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], user);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[1], target);

            object Invoke(string method, params object?[] values) =>
                typeof(LustWishEquipmentSystem).GetMethod(method, Private)!.Invoke(system, values)!;
            LustWishStudioComponent Studio(EntityUid id) => e.GetComponent<LustWishStudioComponent>(id);
            EntityUid Spawn(string id) => e.SpawnEntity("DLLustWish" + id, coords);
            void Hold(EntityUid id)
            {
                foreach (var hand in hands.EnumerateHands(user).ToArray())
                    if (hand.HeldEntity != null) hands.TryDrop(user, hand, checkActionBlocker: false);
                Assert.That(hands.TryPickupAnyHand(user, id), Is.True);
                Assert.That(hands.IsHolding(user, id, out var held), Is.True);
                hands.SetActiveHand(user, held);
            }
            void Request(EntityUid who, string op, string slot = "", string value = "") =>
                Invoke("OnRequest", new LustWishGearRequestEvent(e.GetNetEntity(who), op, slot, value), new EntitySessionEventArgs(sessions[0]));
            void Consent(EntityUid who, InteractionPanelConsent state)
            {
                var prefs = e.GetComponent<InteractionPanelPreferencesComponent>(who);
                prefs.Profile = prefs.Profile.WithInteractionPanelConsent(InteractionPanelCategory.Erotic, state);
            }
            void Choose(EntityUid item, string key)
            {
                var c = Studio(item);
                if (c.Furniture)
                    Invoke("RunCommand", user, item, c, key, null);
                else
                {
                    Assert.That(c.ItemActions.ContainsKey(key), Is.True, key);
                    LustWishPlayTests.Press(e, user, item, key);
                }
            }

            Consent(user, InteractionPanelConsent.Yes);
            Consent(target, InteractionPanelConsent.No);
            panels.OpenPanel(user, user);
            var bag = Spawn("Sleepbag");
            Hold(bag);
            Request(user, "attach");
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(bag).Wearer, Is.Null);
            Choose(bag, "Fold");
            Request(user, "attach");
            var effects = e.GetComponent<LustWishWornEffectsComponent>(user);
            Assert.That(effects.HandsBlocked && effects.LegsRestricted, Is.True);
            Choose(bag, "Inflate");
            Assert.That(effects.HandsBlocked && effects.LegsRestricted, Is.True);
            Request(user, "studio-stop");
            Assert.That(effects.HandsBlocked && effects.LegsRestricted, Is.True);
            Assert.That(e.GetComponent<LustWishStudioComponent>(bag).Enabled, Is.False);
            Request(user, "release-all");
            Assert.That(effects.HandsBlocked || effects.LegsRestricted, Is.False);
            Assert.That(e.HasComponent<LustWishSleepbagMovementComponent>(user), Is.False);

            var jewel = Spawn("SynTech");
            Hold(jewel);
            var scale = e.System<SharedScaleVisualsSystem>();
            var initial = scale.GetSpriteScale(user);
            Request(user, "attach");
            Choose(jewel, "Scale");
            Assert.That(scale.GetSpriteScale(user), Is.EqualTo(initial * 1.15f));
            Request(user, "release-all");
            Assert.That(scale.GetSpriteScale(user), Is.EqualTo(initial));

            var test = Spawn("Test");
            Hold(test);
            e.EnsureComponent<BlueMoonPhysiologyComponent>(user).Pregnant = true;
            Choose(test, "Test");
            Assert.That(Studio(test).State, Is.EqualTo("positive"));
            e.GetComponent<BlueMoonPhysiologyComponent>(user).Pregnant = false;
            Assert.That(Studio(test).State, Is.EqualTo("positive"));

            var rope = Spawn("Rope");
            Hold(rope);
            system.ConfigureStudio(rope, 1, "");
            Request(user, "attach");
            Assert.That(effects.LegsRestricted && !effects.HandsBlocked, Is.True);
            Request(user, "release-all");

            var drive = Spawn("Drive");
            var poly = Spawn("Poly");
            var second = Spawn("Poly");
            foreach (var item in new[] { poly, second })
            {
                Hold(item);
                e.EventBus.RaiseLocalEvent(drive, new InteractUsingEvent(user, item, drive, coords));
            }
            Assert.That(containers.GetContainer(drive, "studio-left").Contains(poly), Is.True);
            Assert.That(containers.GetContainer(drive, "studio-right").Contains(second), Is.True);
            var buckles = e.System<SharedBuckleSystem>();
            Assert.That(buckles.TryBuckle(user, user, drive), Is.True);
            Assert.That(e.GetComponent<Content.Shared.Standing.StandingStateComponent>(user).CurrentState, Is.EqualTo(Content.Shared.Standing.StandingState.Lying));
            Choose(drive, "Power");
            Assert.That(Studio(drive).Enabled, Is.True);
            Choose(drive, "Ejectleft");
            Assert.That(Studio(drive).Enabled, Is.False);
            Assert.That(containers.GetContainer(drive, "studio-left").ContainedEntities, Is.Empty);
            Choose(drive, "Power");
            buckles.Unbuckle((user, e.GetComponent<BuckleComponent>(user)), null);
            Assert.That(Studio(drive).Enabled, Is.False);
            Assert.That(Studio(drive).Participant, Is.Null);

            var mask = Spawn("FilterMask");
            var filter = Spawn("Filter");
            Hold(filter);
            e.EventBus.RaiseLocalEvent(mask, new InteractUsingEvent(user, filter, mask, coords));
            Hold(mask);
            Assert.That(inventory.TryEquip(user, mask, "mask"), Is.True);
            Choose(mask, "Scent");
            Invoke("UpdateStudio");
            Assert.That(Studio(filter).Remaining, Is.EqualTo(119));
            Assert.That(inventory.TryUnequip(user, "mask", force: true), Is.True);
            Assert.That(Studio(mask).Enabled, Is.False);

            var invitation = Spawn("Invitation");
            Hold(invitation);
            Invoke("OnSetLabel", new LustWishSetLabelEvent(e.GetNetEntity(invitation), "Alex [color=red] meetup"), new EntitySessionEventArgs(sessions[0]));
            Assert.That(Studio(invitation).Label, Does.Contain("Alex").And.Not.Contain("["));
            var set = Spawn("PortalSet");
            var boxItems = containers.GetContainer(set, "storagebase").ContainedEntities.ToArray();
            Assert.That(boxItems, Has.Length.EqualTo(3));
            var paper = boxItems.Single(i => e.HasComponent<Content.Shared.Paper.PaperComponent>(i));
            Assert.That(e.GetComponent<Content.Shared.Paper.PaperComponent>(paper).Content.Length, Is.GreaterThan(150));
            var briefs = boxItems.Single(i => e.TryGetComponent<LustWishStudioComponent>(i, out var c) && c.Kind == StudioKind.PortalBriefs);
            var remote = boxItems.Single(i => e.TryGetComponent<LustWishStudioComponent>(i, out var c) && c.Kind == StudioKind.PortalHandset);
            var handset = Studio(remote);
            Assert.That(handset.Peer, Is.Null);
            foreach (var piece in boxItems) containers.Remove(piece, containers.GetContainer(set, "storagebase"));
            Hold(remote);
            e.EventBus.RaiseLocalEvent(briefs, new InteractUsingEvent(user, remote, briefs, coords));
            Assert.That(handset.Peer, Is.EqualTo(briefs));
            Hold(briefs);
            Assert.That(inventory.TryEquip(user, briefs, "underwearbottom"), Is.True);
            Hold(remote);
            Assert.That(handset.ItemActions.ContainsKey("Power"), Is.False);
            Assert.That(handset.ItemActions.ContainsKey("Portal"), Is.True);
            Assert.That(handset.Enabled, Is.False);
            Assert.That(inventory.TryUnequip(user, "underwearbottom", force: true), Is.True);
            Assert.That(handset.Enabled, Is.False);
            // Exercise the same physical containers and body clock used by the normal fluid system.
            var feature = Content.Shared._DeepLagoon.BodyCustomization.BodyCustomizationCatalog.Default("breasts");
            feature.Enabled = true;
            e.GetComponent<Content.Shared.Humanoid.HumanoidAppearanceComponent>(user).BodyFeatures = [feature];
            var physiology = e.GetComponent<BlueMoonPhysiologyComponent>(user);
            physiology.LastEmission["breasts"] = pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime - TimeSpan.FromMinutes(5);
            var arousal = e.System<InteractionPanelArousalSystem>();
            var volume = arousal.AvailableFluid(user, "breasts");
            var beaker = e.SpawnEntity("Beaker", coords);
            var solutions = e.System<Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetRefillableSolution(beaker, out _, out var contents), Is.True);
            Assert.That(arousal.CollectFluid(user, "breasts", beaker), Is.True);
            Assert.That((float)contents!.Volume, Is.EqualTo(2f));
            Assert.That(arousal.AvailableFluid(user, "breasts"), Is.EqualTo(volume - 2).Within(.01f));
            Assert.That(arousal.CollectFluid(user, "penis", beaker), Is.False);

            var collector = Spawn("Collector");
            Hold(beaker);
            e.EventBus.RaiseLocalEvent(collector, new InteractUsingEvent(user, beaker, collector, coords));
            Assert.That(buckles.TryBuckle(user, user, collector), Is.True);
            Choose(collector, "part-breasts");
            Choose(collector, "Power");
            Assert.That(Studio(collector).Enabled, Is.True);
            Invoke("UpdateStudio");
            Assert.That((float)contents.Volume, Is.EqualTo(4f));
            Assert.That(e.HasComponent<Content.Shared.Jittering.JitteringComponent>(collector), Is.True);
            var now = pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime;
            physiology.LastEmission["breasts"] = now;
            Invoke("UpdateStudio");
            Assert.That((float)contents.Volume, Is.EqualTo(4f));
            Assert.That(Studio(collector).Enabled, Is.True);
            physiology.LastEmission["breasts"] = now - TimeSpan.FromMinutes(1);
            Invoke("UpdateStudio");
            Assert.That((float)contents.Volume, Is.EqualTo(6f));
            buckles.Unbuckle((user, e.GetComponent<BuckleComponent>(user)), null);
            Assert.That(Studio(collector).Enabled, Is.False);
            var clips = Spawn("Clips");
            Hold(clips);
            Request(user, "attach");
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(clips).Wearer, Is.Null);

            var harness = Spawn("DualHarness");
            Hold(harness);
            Assert.That(inventory.TryEquip(user, harness, "outerClothing"), Is.True);
            Consent(target, InteractionPanelConsent.Yes);
            Invoke("JoinPair", harness, Studio(harness), user, target);
            Assert.That(e.GetComponent<BuckleComponent>(target).BuckledTo, Is.EqualTo(user));
            Invoke("RevokeStudio", target, false);
            Assert.That(e.GetComponent<BuckleComponent>(target).BuckledTo, Is.Null);
            Assert.That(inventory.TryUnequip(user, "outerClothing", force: true), Is.True);

            var collar = Spawn("TagCollar");
            system.ConfigureStudio(collar, 1, "Лагуна");
            Assert.That(Studio(collar).State, Is.EqualTo("flower"));
            Assert.That(Studio(collar).Label, Is.EqualTo("Лагуна"));
            Hold(collar);
            Assert.That(inventory.TryEquip(user, collar, "neck2"), Is.True);
            var clicker = Spawn("Clicker");
            Hold(clicker);
            Request(user, "studio-held");
            Assert.That(Studio(collar).Peer, Is.EqualTo(clicker));
            Choose(collar, "Feedback");
            Choose(clicker, "Click");
            Assert.That(Studio(collar).NextUse, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(inventory.TryUnequip(user, "neck2", force: true), Is.True);
            Assert.That(Studio(collar).Peer, Is.Null);

            var disk = Spawn("StageDisk");
            var outfit = Spawn("MaidUniform");
            Hold(outfit);
            Assert.That(inventory.TryEquip(user, outfit, "jumpsuit"), Is.True);
            Hold(disk);
            Choose(disk, "Save");
            Assert.That(inventory.TryGetSlotEntity(user, "jumpsuit", out _), Is.False);
            Choose(disk, "Change");
            Assert.That(inventory.TryGetSlotEntity(user, "jumpsuit", out var returned), Is.True);
            Assert.That(returned, Is.EqualTo(outfit));

            var machine = Spawn("Sybian");
            var controller = Spawn("Remote");
            Hold(controller);
            foreach (var chair in new[] { machine, drive })
                e.EventBus.RaiseLocalEvent(chair, new InteractUsingEvent(user, controller, chair, coords));
            Assert.That(e.GetComponent<LustWishRemoteComponent>(controller).Channels, Is.EquivalentTo(new[] { machine, drive }));
            // The vendor must reject unlisted variants without reserving stock. The accepted
            // configuration belongs to this single physical product, including on free vending.
            var vendor = e.SpawnEntity("VendingMachineLustWish", coords);
            var power = e.GetComponent<Content.Server.Power.Components.ApcPowerReceiverComponent>(vendor);
            power.NeedsPower = false;
            power.Powered = true;
            var vending = e.System<Content.Server.VendingMachines.VendingMachineSystem>();
            var machineComponent = e.GetComponent<VendingMachineComponent>(vendor);
            machineComponent.RequiresCash = false;
            const string product = "DLLustWishTagCollar";
            var stock = machineComponent.Inventory[product].Amount;
            void Buy(int variant) => vending.AuthorizedVend(vendor, user, InventoryType.Regular, product, machineComponent,
                new VendingMachineEjectMessage(InventoryType.Regular, product, variant, "#E978B4", "Seashell"));
            Buy(99);
            Assert.That(machineComponent.Inventory[product].Amount, Is.EqualTo(stock));
            Buy(1);
            Assert.That(machineComponent.Inventory[product].Amount, Is.EqualTo(stock - 1));
            vending.GetType().GetMethod("EjectItem", Private)!.Invoke(vending, [vendor, machineComponent, false]);
            var delivered = e.EntityQuery<LustWishStudioComponent, LustWishPaletteComponent>()
                .Single(x => x.Item1.Label == "Seashell");
            Assert.That(delivered.Item1.State, Is.EqualTo("flower"));
            Assert.That(delivered.Item2.Color, Is.EqualTo(Robust.Shared.Maths.Color.FromHex("#E978B4")));
            Assert.That(e.GetComponent<LustWishVendorComponent>(vendor).Selection, Is.Null);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], null);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[1], null);
        });
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.ReallyBeIdle();
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }
}
