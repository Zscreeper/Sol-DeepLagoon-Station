using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Shared.Actions;
using Robust.Client.UserInterface.Controls;
using System.Text.Json;
using Content.Client.Humanoid;
using Content.Client._DeepLagoon.BodyCustomization;
using Content.Client._DeepLagoon.LustWish;
using Content.Client._DeepLagoon.Tattoos;
using Content.Client._DeepLagoon.VendingMachines;
using Content.Server.Nutrition.EntitySystems;
using Content.Server.Speech.Components;
using Content.Server._DeepLagoon.LustWish;
using Content.Shared.Clothing.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Movement.Events;
using Content.Shared.Preferences;
using Content.Shared.Verbs;
using Content.Shared._DeepLagoon.BodyCustomization;
using Content.Shared._DeepLagoon.LustWish;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using FrameImage = SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LustWishAppearanceTests
{
    [Test]
    public async Task LargeItemActionsDoNotResizeNeighbouringHotbarSlots()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true, PreloadClientResources = true });
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var actions = e.System<Content.Client.Actions.ActionsSystem>();
            var item = e.SpawnEntity("DLLustWishHypnoGlasses", MapCoordinates.Nullspace);
            var row = new ActionButtonContainer { Rows = 1 };
            foreach (var id in new[] { "ActionCombatModeToggle", "ActionLustWishChooseColor", "ActionLustWishHypnoSettings", "ActionLustWishLevel", "ActionLustWishPower" })
            {
                var button = new ActionButton(e);
                row.AddChild(button);
                var action = e.SpawnEntity(id, MapCoordinates.Nullspace);
                if (id != "ActionCombatModeToggle")
                    e.GetComponent<InstantActionComponent>(action).EntityIcon = item;
                button.UpdateData(action, actions);
            }

            void CheckSizes()
            {
                // The test row is outside the UI tree, so run the layout pass explicitly.
                foreach (var child in row.Children)
                    child.InvalidateMeasure();
                row.InvalidateMeasure();
                row.Measure(new Vector2(1024));
                row.Arrange(UIBox2.FromDimensions(Vector2.Zero, row.DesiredSize));
                Assert.That(row.DesiredSize.Y, Is.EqualTo(64f));
                foreach (var child in row.Children)
                    Assert.That(child.Size, Is.EqualTo(new Vector2(64)));
            }

            CheckSizes();
            var plus = row[3];
            var icon = plus.Children.OfType<TextureRect>().Single(c => c != plus.Button && c.Visible);
            Assert.That(icon.Texture, Is.Not.Null);
            Assert.That(icon.CanShrink, Is.True);
            Assert.That(icon.Stretch, Is.EqualTo(TextureRect.StretchMode.KeepAspectCentered));
            e.GetComponent<InstantActionComponent>(plus.ActionId!.Value).ItemIconStyle = ItemActionIconStyle.BigItem;
            plus.UpdateIcons();
            CheckSizes();
            Assert.That(plus.Children.OfType<TextureRect>().Single(c => c != plus.Button && c.Visible).Size,
                Is.EqualTo(new Vector2(32)));
            row.ClearActionData();
            CheckSizes();
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CatalogueAndWornLayersUseTheSameDyeChannels()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true, PreloadClientResources = true });
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var inventory = e.System<InventorySystem>();
            var body = e.SpawnEntity("MobHumanDummy", MapCoordinates.Nullspace);
            e.System<HumanoidAppearanceSystem>().LoadProfile(body, HumanoidCharacterProfile.DefaultWithSpecies("Human"));
            var sprite = e.GetComponent<SpriteComponent>(body);
            var black = Color.FromHex("#242429");
            var paint = Color.FromHex("#E74570");
            var cases = new[]
            {
                ("Collar", "#242429"), ("ThinChoker", "#242429"), ("Choker", "#242429"),
                ("KinkCollar", "#D5DAE2"), ("SpikeCollar", "#FFFFFF"), ("CrossCollar", "#D5DAE2"),
                ("CowCollar", "#FFD05A"), ("BellCollar", "#FFD05A"), ("ColorMaid", "#242429"),
                ("KittyEars", "#FFFFFF"),
            };
            var catalogue = new VendingMachineTguiData(e);
            using var batch = JsonDocument.Parse(catalogue.BuildIcons(cases.Select(c => "DLLustWish" + c.Item1)));
            var icons = batch.RootElement.GetProperty("data").GetProperty("iconBatch").GetProperty("icons").EnumerateArray()
                .ToDictionary(icon => icon.GetProperty("id").GetString()!);
            foreach (var (name, hex) in cases)
            {
                var id = "DLLustWish" + name;
                var item = e.SpawnEntity(id, MapCoordinates.Nullspace);
                var palette = e.GetComponent<LustWishPaletteComponent>(item);
                var icon = e.GetComponent<SpriteComponent>(item);
                var layers = icons[id].GetProperty("layers").EnumerateArray().ToArray();
                var (slots, trim) = name switch
                {
                    "ColorMaid" => (new[] { "jumpsuit" }, "#FFFFFF"),
                    "KittyEars" => (new[] { "head" }, "#FF9090"),
                    _ => (new[] { "neck", "neck2", "neck3" }, (string) null),
                };
                var strap = trim == null && hex != "#242429";
                var main = strap ? 1 : 0;
                Assert.That(palette.Color, Is.EqualTo(Color.FromHex(hex)), id);
                Assert.That(layers, Has.Length.EqualTo(strap || trim != null ? 2 : 1), id);
                Assert.That(layers[main].GetProperty("color").GetString(), Is.EqualTo(hex).IgnoreCase, id);
                if (strap) Assert.That(layers[0].GetProperty("color").GetString(), Is.EqualTo("#242429"), id);
                if (trim != null)
                {
                    Assert.That(palette.TrimColor, Is.EqualTo(Color.FromHex(trim)), id);
                    Assert.That(layers[1].GetProperty("color").GetString(), Is.EqualTo(trim).IgnoreCase, id);
                }
                foreach (var slot in slots)
                {
                    Assert.That(inventory.TryEquip(body, item, slot, force: true), Is.True, id + slot);
                    palette.Color = paint;
                    if (trim != null) palette.TrimColor = Color.Cyan;
                    e.System<LustWishVisualSystem>().FrameUpdate(0);
                    Assert.That(sprite[sprite.LayerMapGet(slot + "-" + main)].Color, Is.EqualTo(paint), id + slot);
                    Assert.That(icon[main].Color * icon.Color, Is.EqualTo(paint), id);
                    if (strap || trim != null)
                    {
                        var fixedOrTrim = strap ? 0 : 1;
                        var expected = strap ? black : Color.Cyan;
                        Assert.That(sprite[sprite.LayerMapGet(slot + "-" + fixedOrTrim)].Color, Is.EqualTo(expected), id);
                        Assert.That(icon[fixedOrTrim].Color * icon.Color, Is.EqualTo(expected), id);
                    }
                    Assert.That(inventory.TryUnequip(body, slot, force: true, reparent: false), Is.True);
                }
                e.DeleteEntity(item);
            }
            e.DeleteEntity(body);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OpenGarmentsFitCompressedBodyAndHarnessLeavesItUnchanged()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var inventory = e.System<InventorySystem>();
            var body = e.SpawnEntity("MobHumanDummy", MapCoordinates.Nullspace);
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithSex(Sex.Female);
            foreach (var (part, size) in new[] { ("breasts", "j"), ("butt", "4"), ("belly", "3") })
            {
                var feature = BodyCustomizationCatalog.Default(part);
                feature.Enabled = true;
                feature.Size = size;
                feature.SecondaryEnabled = part == "breasts";
                profile.Appearance.BodyFeatures.Add(feature);
            }
            e.System<HumanoidAppearanceSystem>().LoadProfile(body, profile);
            var sprite = e.GetComponent<SpriteComponent>(body);
            SpriteComponent.Layer Layer(string key) => (SpriteComponent.Layer) sprite[sprite.LayerMapGet(key)];
            const string bust = "dl-body/breasts/FRONT";
            const string detail = "dl-body/breasts/SECONDARY";
            var gloves = e.SpawnEntity("ClothingHandsGlovesCombat", MapCoordinates.Nullspace);
            Assert.That(inventory.TryEquip(body, gloves, "gloves", force: true), Is.True);
            Assert.That(sprite.LayerMapGet("gloves-0"), Is.LessThan(sprite.LayerMapGet(bust)));
            foreach (var name in new[] { "LatexHalfSuit", "LatexSuit", "Corset", "MaidUniform", "LatexMaid",
                         "BunnySuitWhite", "BunnySuit", "Loincloth", "ClothLoincloth", "Chaps", "StageOutfit", "ColorClubSuit" })
            {
                var slot = name == "Corset" ? "outerClothing" : "jumpsuit";
                var item = e.SpawnEntity("DLLustWish" + name, MapCoordinates.Nullspace);
                Assert.That(inventory.TryEquip(body, item, slot, force: true), Is.True, name);
                Assert.That(e.System<ClothingBodyFitSystem>().CoverageRevision(body, Layer(slot + "-0")), Is.Positive, name);
                foreach (var feature in profile.Appearance.BodyFeatures)
                {
                    var skin = Layer($"dl-body/{feature.Part}/FRONT");
                    Assert.That(skin.Visible, Is.True, name);
                    var expected = name == "Corset" && feature.Part == "breasts"
                        ? feature : BodyCustomizationCatalog.ForClothing(feature)!;
                    Assert.That(skin.ActualState.StateId.Name, Is.EqualTo(BodyCustomizationCatalog.SpriteState(expected, "FRONT")), name);
                }
                Assert.That(sprite.LayerMapGet("gloves-0"), Is.LessThan(sprite.LayerMapGet(bust)), name);
                Assert.That(sprite.LayerMapGet(bust), Is.LessThan(sprite.LayerMapGet(detail)), name);
                if (name == "Corset")
                {
                    Assert.That(sprite.LayerMapGet(bust), Is.GreaterThan(sprite.LayerMapGet("outerClothing-0")));
                    foreach (var (topSlot, prototype) in new[] { ("underweartop", "ClothingUnderTopBraLace"),
                                 ("jumpsuit", "ClothingUniformJumpsuitEngineering") })
                    {
                        var top = e.SpawnEntity(prototype, MapCoordinates.Nullspace);
                        Assert.That(inventory.TryEquip(body, top, topSlot, force: true), Is.True);
                        Assert.That(sprite.LayerMapGet(detail), Is.LessThan(sprite.LayerMapGet(topSlot + "-0")));
                        Assert.That(Layer(topSlot + "-0").Visible, Is.True);
                        Assert.That(inventory.TryUnequip(body, topSlot, force: true, reparent: false), Is.True);
                        Assert.That(sprite.LayerMapGet(bust), Is.GreaterThan(sprite.LayerMapGet("outerClothing-0")));
                        Assert.That(Layer(bust).ActualState.StateId.Name, Is.EqualTo("breasts_pair_j_0_FRONT"));
                        e.DeleteEntity(top);
                    }
                }
                if (name is "Loincloth" or "ClothLoincloth" or "StageOutfit" or "ColorClubSuit" or "BunnySuit")
                {
                    var sources = new List<FrameImage>();
                    FrameImage Read(RSI.State state, int dir, int frame)
                    {
                        var image = TattooSpriteFrames.Read(state, dir, frame);
                        sources.Add(image);
                        return image;
                    }
                    try
                    {
                        var garment = Layer("jumpsuit-0");
                        var fit = e.System<ClothingBodyFitSystem>();
                        using var pixels = fit.ReadCoverageFrame(body, sprite, "jumpsuit-0", garment, 0, Read, out _);
                        var pad = (pixels.Width - 32) / 2;
                        bool Covered(int x, int y) => pixels[x + pad, y + pad].A != 0;
                        int Width(int y) => Enumerable.Range(0, 32).Count(x => Covered(x, y));
                        if (name is "Loincloth" or "ClothLoincloth")
                        {
                            Assert.That(Width(19), Is.EqualTo(2), name + " ties");
                            Assert.That(Width(23), Is.EqualTo(3), name + " centre panel");
                        }
                        else
                        {
                            // Size J fits as I. Follow its contour exactly at the outer edges
                            // while leaving the space between the two separate cups open.
                            var shape = Read(Layer(bust).ActualState!, 0, 0);
                            for (var y = 14; y <= 19; y++)
                            {
                                var chest = Enumerable.Range(0, 32).Where(x => shape[x, y].A != 0).ToArray();
                                var cloth = Enumerable.Range(0, 32).Where(x => Covered(x, y)).ToArray();
                                Assert.That(cloth.First(), Is.EqualTo(chest.First()), $"{name} left edge at {y}");
                                Assert.That(cloth.Last(), Is.EqualTo(chest.Last()), $"{name} right edge at {y}");
                            }
                            Assert.That(Covered(10, 16) && Covered(20, 16), Is.True, name + " cup coverage");
                            Assert.That(Covered(15, 16), Is.EqualTo(name == "BunnySuit"), name + " neckline");
                            Assert.That(Width(13), Is.EqualTo(name == "BunnySuit" ? 2 : 4), name + " straps");
                            Assert.That(Width(24), Is.EqualTo(1), name + " tapered hem follows the hips");
                            Assert.That(Width(25), Is.Zero, name);
                            if (name != "BunnySuit")
                            {
                                using var rear = fit.ReadCoverageFrame(body, sprite, "jumpsuit-0", garment, 1, Read, out _);
                                var offset = (rear.Width - 32) / 2;
                                Assert.That(Enumerable.Range(0, 32).Count(x => rear[x + offset, 22 + offset].A != 0),
                                    Is.EqualTo(1), name + " rear string");
                            }
                        }
                    }
                    finally
                    {
                        foreach (var image in sources) image.Dispose();
                    }
                }
                Assert.That(inventory.TryUnequip(body, slot, force: true, reparent: false), Is.True);
                e.DeleteEntity(item);
            }
            var harness = e.SpawnEntity("DLLustWishHarness", MapCoordinates.Nullspace);
            Assert.That(inventory.TryEquip(body, harness, "jumpsuit", force: true), Is.True);
            Assert.That(sprite.LayerMapTryGet("jumpsuit-0", out _), Is.False);
            foreach (var feature in profile.Appearance.BodyFeatures)
            {
                var skin = Layer($"dl-body/{feature.Part}/FRONT");
                Assert.That(skin.Visible, Is.True);
                Assert.That(skin.ActualState.StateId.Name, Is.EqualTo(BodyCustomizationCatalog.SpriteState(feature, "FRONT")));
            }
            var coat = e.SpawnEntity("ClothingOuterCoatLab", MapCoordinates.Nullspace);
            Assert.That(inventory.TryEquip(body, coat, "outerClothing", force: true), Is.True);
            Assert.That(Layer("dl-body/butt/FRONT").Visible, Is.False);
            e.DeleteEntity(body);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LingerieHasIndependentDyesAndUsesUnderwearSlots()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true, PreloadClientResources = true });
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var inventory = e.System<InventorySystem>();
            var pack = pair.Client.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>()
                .Index<Content.Shared.VendingMachines.VendingMachineInventoryPrototype>("DLLustWishInventory");
            var ids = pack.Categories.Single(c => c.Name.Id == "dl-lustwish-vending-lingerie").Items;
            Assert.That(ids, Has.Count.EqualTo(14));
            var body = e.SpawnEntity("MobHumanDummy", MapCoordinates.Nullspace);
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithSex(Sex.Female);
            foreach (var (part, size) in new[] { ("breasts", "j"), ("butt", "4"), ("belly", "3") })
            {
                var feature = BodyCustomizationCatalog.Default(part);
                feature.Enabled = true;
                feature.Size = size;
                profile.Appearance.BodyFeatures.Add(feature);
            }
            e.System<HumanoidAppearanceSystem>().LoadProfile(body, profile);
            var sprite = e.GetComponent<SpriteComponent>(body);
            var black = Color.FromHex("#36353B");
            var shoes = e.SpawnEntity("ClothingShoesColorBlack", MapCoordinates.Nullspace);
            Assert.That(inventory.TryEquip(body, shoes, "shoes", force: true), Is.True);
            using var batch = JsonDocument.Parse(new VendingMachineTguiData(e).BuildIcons(ids.Select(id => id.ToString())));
            var icons = batch.RootElement.GetProperty("data").GetProperty("iconBatch").GetProperty("icons").EnumerateArray()
                .ToDictionary(icon => icon.GetProperty("id").GetString()!);
            foreach (var entry in ids)
            {
                var id = entry.ToString();
                var garter = id.StartsWith("DLLustWishGarter");
                var slot = id.EndsWith("Bra") ? "underweartop" : id.EndsWith("Briefs") ? "underwearbottom" : "socks";
                var item = e.SpawnEntity(id, MapCoordinates.Nullspace);
                var tint = e.GetComponent<LustWishPaletteComponent>(item);
                Assert.That(tint.Color, Is.EqualTo(black), id);
                Assert.That(tint.TrimColor, Is.EqualTo(garter ? black : (Color?) null), id);
                var layers = icons[id].GetProperty("layers").EnumerateArray().ToArray();
                Assert.That(layers, Has.Length.EqualTo(garter ? 2 : 1), id);
                foreach (var layer in layers)
                    Assert.That(layer.GetProperty("color").GetString(), Is.EqualTo("#36353B").IgnoreCase, id);
                Assert.That(inventory.TryEquip(body, item, slot, force: true), Is.True, id);
                tint.Color = Color.Cyan;
                if (garter) tint.TrimColor = Color.Red;
                e.System<LustWishVisualSystem>().FrameUpdate(0);
                var icon = e.GetComponent<SpriteComponent>(item);
                for (var i = 0; i < layers.Length; i++)
                {
                    var worn = (SpriteComponent.Layer) sprite[sprite.LayerMapGet(slot + "-" + i)];
                    var expected = i == 0 ? Color.Cyan : Color.Red;
                    Assert.That(worn.Color, Is.EqualTo(expected), id);
                    Assert.That(worn.ActualState!.StateId.ToString(), Does.Not.Contain("reptilian"), id);
                    Assert.That(icon[i].Color * icon.Color, Is.EqualTo(expected), id);
                    if (garter || id.EndsWith("Tights"))
                        Assert.That(e.System<ClothingBodyFitSystem>().CoverageRevision(body, worn), Is.Positive, id);
                }
                if (slot == "socks")
                {
                    var toes = sprite.LayerMapGet(garter ? "socks-2" : "socks-1");
                    Assert.That(toes, Is.GreaterThan(sprite.LayerMapGet(HumanoidVisualLayers.RFoot)), id);
                    Assert.That(toes, Is.LessThan(sprite.LayerMapGet("shoes")), id);
                    Assert.That(sprite[toes].Color, Is.EqualTo(Color.Cyan), id);
                }
                Assert.That(inventory.TryGetSlotEntity(body, "shoes", out var equipped) && equipped == shoes, Is.True);
                Assert.That(inventory.TryUnequip(body, slot, force: true, reparent: false), Is.True);
                e.DeleteEntity(item);
            }
            foreach (var species in new[] { "Reptilian", "Vulpkanin", "Tajaran", "Feroxi" })
            {
                var definition = pair.Client.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>()
                    .Index<Content.Shared.Humanoid.Prototypes.SpeciesPrototype>(species);
                var doll = e.SpawnEntity(definition.DollPrototype, MapCoordinates.Nullspace);
                var hose = e.SpawnEntity("DLLustWishGarterThin", MapCoordinates.Nullspace);
                var appearance = e.System<HumanoidAppearanceSystem>();
                var animal = HumanoidCharacterProfile.DefaultWithSpecies(species);
                appearance.LoadProfile(doll, animal);
                Assert.That(inventory.TryEquip(doll, hose, "socks", force: true), Is.True, species);
                var layers = e.GetComponent<SpriteComponent>(doll);
                foreach (var straight in new[] { false, true, false })
                {
                    animal.Appearance.PlantigradeLegs = straight;
                    appearance.LoadProfile(doll, animal);
                    for (var i = 0; i < 3; i++)
                    {
                        var state = layers[layers.LayerMapGet("socks-" + i)].RsiState.ToString();
                        Assert.That(state!.EndsWith("-reptilian"), Is.EqualTo(!straight), $"{species} / {state}");
                    }
                }
                e.DeleteEntity(doll);
            }
            foreach (var id in new[] { "ClothingUnderTopBraFishnet", "ClothingUnderBottomLatex", "ClothingUnderSocksFishnet" })
            {
                var original = e.SpawnEntity(id, MapCoordinates.Nullspace);
                Assert.That(e.HasComponent<LustWishPaletteComponent>(original), Is.False);
                e.DeleteEntity(original);
            }
            e.DeleteEntity(body);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MolotCatalogSpeechAndAdaptationOwnership()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var inventory = e.System<InventorySystem>();
            var hands = e.System<SharedHandsSystem>();
            var verbs = e.System<SharedVerbSystem>();
            var food = e.System<FoodSystem>();
            var coords = new EntityCoordinates(map.Grid, new System.Numerics.Vector2(.5f, .5f));
            var body = e.SpawnEntity("MobHuman", coords);
            var other = e.SpawnEntity("MobHuman", coords);
            var catalog = pair.Server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>()
                .Index<Content.Shared.VendingMachines.VendingMachineInventoryPrototype>("DLLustWishInventory");
            foreach (var id in new[] { "DLLustWishStripperGreen", "DLLustWishStripperPink", "DLLustWishStripperBlack",
                         "DLLustWishNunRobe", "ClothingHeadHatHoodNunHood", "DLLustWishPerformerColor",
                         "DLLustWishPerformer", "ClothingEyesBlindfold", "ClothingMaskMuzzle", "DLLustWishShockCollar",
                         "DLLustWishBallGag", "DLLustWishMouthRing", "DLLustWishBlindfold" })
                Assert.That(catalog.StartingInventory[id], Is.Positive, id);

            var hat = e.SpawnEntity("ClothingHeadHatHoodNunHood", coords);
            var clothing = e.GetComponent<ClothingComponent>(hat);
            Verb? Toggle(EntityUid user) => verbs.GetLocalVerbs(hat, user, typeof(Verb))
                .SingleOrDefault(v => v.Text == Loc.GetString("dl-clothing-adaptation"));
            Assert.That(clothing.AdaptationEnabled, Is.True);
            Assert.That(Toggle(body), Is.Null);
            Assert.That(hands.TryPickupAnyHand(body, hat), Is.True);
            var held = Toggle(body);
            Assert.That(held, Is.Not.Null);
            held!.Act!();
            Assert.That(clothing.AdaptationEnabled, Is.False);
            Assert.That(hands.TryDrop(body, hat), Is.True);
            held.Act!();
            Assert.That(clothing.AdaptationEnabled, Is.False, "A stale verb cannot modify a dropped item.");
            Assert.That(inventory.TryEquip(other, hat, "head", force: true), Is.True);
            Assert.That(Toggle(body), Is.Null);
            Assert.That(clothing.AdaptationEnabled, Is.False);
            Toggle(other)!.Act!();
            Assert.That(clothing.AdaptationEnabled, Is.True);

            foreach (var name in new[] { "BallGag", "MouthRing" })
            {
                var mask = e.SpawnEntity("DLLustWish" + name, coords);
                Assert.That(inventory.TryEquip(body, mask, "mask", force: true), Is.True);
                Assert.That(food.IsMouthBlocked(body), Is.EqualTo(name == "BallGag"));
                Assert.That(e.System<Content.Server._DeepLagoon.InteractionPanel.InteractionPanelArousalSystem>()
                    .CanExposePart(body, "mouth"), Is.EqualTo(name == "MouthRing"));
                Assert.That(e.HasComponent<MumbleAccentComponent>(body), Is.True);
                Assert.That(verbs.GetLocalVerbs(mask, body, typeof(AlternativeVerb))
                    .Any(v => v.Text == Loc.GetString("accent-clothing-component-toggle")), Is.False);
                Assert.That(inventory.TryUnequip(body, "mask", force: true, reparent: false), Is.True);
                Assert.That(food.IsMouthBlocked(body), Is.False);
                Assert.That(e.HasComponent<MumbleAccentComponent>(body), Is.False);
                e.DeleteEntity(mask);
            }
            e.DeleteEntity(body);
            e.DeleteEntity(other);
        });
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AdaptationTogglesWornLayersWithoutReequipping()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan;
            var inventory = e.System<InventorySystem>();
            var fit = e.System<ClothingBodyFitSystem>();
            void Toggle(EntityUid wearer, EntityUid item) =>
                e.System<SharedVerbSystem>().GetLocalVerbs(item, wearer, typeof(Verb), force: true)
                    .Single(v => v.Text == Loc.GetString("dl-clothing-adaptation")).Act!();
            var body = e.SpawnEntity("MobHumanDummy", MapCoordinates.Nullspace);
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithSex(Sex.Female);
            foreach (var (part, size) in new[] { ("breasts", "j"), ("butt", "4"), ("belly", "3") })
            {
                var feature = BodyCustomizationCatalog.Default(part);
                feature.Enabled = true;
                feature.Size = size;
                profile.Appearance.BodyFeatures.Add(feature);
            }
            e.System<HumanoidAppearanceSystem>().LoadProfile(body, profile);
            var sprite = e.GetComponent<SpriteComponent>(body);
            SpriteComponent.Layer Layer(string key) => (SpriteComponent.Layer) sprite[sprite.LayerMapGet(key)];
            foreach (var name in new[] { "StripperGreen", "StripperPink", "StripperBlack", "NunRobe",
                         "PerformerColor", "Performer", "Corset", "Harness", "BunnySuit", "StageOutfit", "ColorClubSuit" })
            {
                var slot = name == "Corset" ? "outerClothing" : "jumpsuit";
                var item = e.SpawnEntity("DLLustWish" + name, MapCoordinates.Nullspace);
                Assert.That(inventory.TryEquip(body, item, slot, force: true), Is.True, name);
                var count = sprite.AllLayers.Count();
                if (name == "PerformerColor")
                {
                    var palette = e.GetComponent<LustWishPaletteComponent>(item);
                    Assert.That(palette.Color, Is.EqualTo(Color.White));
                    palette.Color = Color.Cyan;
                    e.System<LustWishVisualSystem>().FrameUpdate(0);
                }
                foreach (var enabled in new[] { false, true, false, true })
                {
                    Toggle(body, item);
                    Assert.That(e.GetComponent<ClothingComponent>(item).AdaptationEnabled, Is.EqualTo(enabled));
                    Assert.That(Layer("dl-body/breasts/FRONT").Visible,
                        Is.EqualTo(name == "Harness" || enabled && name != "NunRobe"), name);
                    if (enabled) Assert.That(sprite.AllLayers.Count(), Is.EqualTo(count), name);
                    if (name == "Harness") continue;
                    var garment = Layer(slot + "-0");
                    Assert.That(fit.CoverageRevision(body, garment) > 0, Is.EqualTo(enabled), name);
                    if (name == "PerformerColor") Assert.That(garment.Color, Is.EqualTo(Color.Cyan));
                }
                Assert.That(inventory.TryUnequip(body, slot, force: true, reparent: false), Is.True);
                e.DeleteEntity(item);
            }
            e.DeleteEntity(body);

            foreach (var (species, slot, id, key) in new[]
                     {
                         ("Human", "head", "ClothingHeadHatGreyFlatcap", "HumanHairBusiness4-business4-body-fit-source"),
                         ("Tajaran", "mask", "ClothingMaskBreath", "mask-0-body-fit-source"),
                     })
            {
                var wearer = e.SpawnEntity($"Mob{species}Dummy", MapCoordinates.Nullspace);
                var appearance = HumanoidCharacterProfile.DefaultWithSpecies(species);
                if (species == "Human")
                    appearance = appearance.WithCharacterAppearance(appearance.Appearance.WithHairStyleName("HumanHairBusiness4"));
                appearance.Appearance.Markings.Clear();
                e.System<HumanoidAppearanceSystem>().LoadProfile(wearer, appearance);
                var layers = e.GetComponent<SpriteComponent>(wearer);
                var item = e.SpawnEntity(id, MapCoordinates.Nullspace);
                Assert.That(inventory.TryEquip(wearer, item, slot, force: true), Is.True);
                Assert.That(layers.LayerMapTryGet(key, out _), Is.True, id);
                Toggle(wearer, item);
                Assert.That(layers.LayerMapTryGet(key, out _), Is.False, id);
                Toggle(wearer, item);
                Assert.That(layers.LayerMapTryGet(key, out _), Is.True, id);
                e.DeleteEntity(wearer);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WornBellsShareOneCountdownAndStopOnRemoval()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var inventory = e.System<InventorySystem>();
            var body = e.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            foreach (var (id, slot) in new[] { ("ClothingNeckBellCollar", "neck"), ("DLLustWishBellCollar", "neck2"), ("DLLustWishCowCollar", "neck3") })
            {
                var item = e.SpawnEntity(id, MapCoordinates.Nullspace);
                Assert.That(inventory.TryEquip(body, item, slot, force: true), Is.True);
            }
            var wearer = e.GetComponent<BellWearerComponent>(body);
            Assert.That(wearer.Bells, Has.Count.EqualTo(3));
            for (var i = 0; i < 40; i++)
            {
                var steps = wearer.StepsRemaining;
                Assert.That(steps, Is.InRange(1, 5));
                var step = new FootstepTakenEvent();
                e.EventBus.RaiseLocalEvent(body, ref step);
                if (steps == 1) Assert.That(wearer.StepsRemaining, Is.InRange(3, 5));
                else Assert.That(wearer.StepsRemaining, Is.EqualTo(steps - 1));
            }
            foreach (var slot in new[] { "neck", "neck2", "neck3" })
            {
                Assert.That(inventory.TryGetSlotEntity(body, slot, out var item), Is.True);
                Assert.That(inventory.TryUnequip(body, slot, force: true, reparent: false), Is.True);
                e.DeleteEntity(item);
            }
            Assert.That(wearer.Bells, Is.Empty);
            e.DeleteEntity(body);
        });
        await pair.CleanReturnAsync();
    }
}
