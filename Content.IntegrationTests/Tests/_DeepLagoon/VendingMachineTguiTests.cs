#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Content.Client._DeepLagoon.VendingMachines;
using Content.Client.VendingMachines;
using Content.Client.VendingMachines.UI;
using Content.Client._DeepLagoon.WebUI;
using Content.Client.UserInterface.Controls;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared._DeepLagoon.WebUI;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Clothing.Components;
using Content.Shared.Labels.Components;
using Content.Shared.VendingMachines;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class VendingMachineTguiTests
{
    [Test]
    public async Task LustWishCategoriesMatchInBothCatalogues()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, PreloadClientResources = true });
        await pair.Client.WaitAssertion(() =>
        {
            var entities = pair.Client.EntMan;
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            var vendor = prototypes.Index<EntityPrototype>("VendingMachineLustWish");
            Assert.That(vendor.TryGetComponent<VendingMachineComponent>(out var machine), Is.True);
            var pack = prototypes.Index(machine!.PackPrototypeId);
            var regular = pack.StartingInventory.Select(entry =>
                new VendingMachineInventoryEntry(InventoryType.Regular, entry.Key, entry.Value)).ToList();
            Assert.That(pack.Categories.SelectMany(category => category.Items), Is.EquivalentTo(pack.StartingInventory.Keys));
            Assert.That(pack.Categories.Select(category => category.Name.Id), Is.EqualTo(new[] { "clothing", "lingerie", "chemistry", "furniture", "toys", "special", "contraband" }
                .Select(category => $"dl-lustwish-vending-{category}")));

            using var menu = new VendingMachineMenu();
            var contents = menu.FindControl<ListContainer>("VendingContents");
            var tabs = menu.FindControl<GridContainer>("CategoryTabs");
            var search = menu.FindControl<LineEdit>("SearchBar");
            var catalogue = new VendingMachineTguiData(entities);
            void Verify(List<VendingMachineInventoryEntry> inventory, int categoryCount, int selectedCategory)
            {
                menu.Populate(inventory, 1, 0, null, false, pack);
                using var snapshot = JsonDocument.Parse(catalogue.BuildStatic(inventory, 1, false, pack));
                var names = pack.Categories.Take(categoryCount).Select(category => Loc.GetString(category.Name)).ToArray();
                var buttons = tabs.Children.OfType<Button>().ToArray();
                Assert.That(buttons.Select(button => button.Text), Is.EqualTo(names));
                Assert.That(buttons.Single(button => button.Pressed).Text, Is.EqualTo(names[selectedCategory]));
                Assert.That(snapshot.RootElement.GetProperty("categories").EnumerateArray()
                    .Select(category => category.GetProperty("name").GetString()), Is.EqualTo(names));
                var webItems = snapshot.RootElement.GetProperty("items").EnumerateArray().ToArray();
                Assert.That(webItems.Length, Is.EqualTo(inventory.Count));
                foreach (var item in webItems)
                {
                    var id = item.GetProperty("id").GetString();
                    Assert.That(item.TryGetProperty("layers", out var layers), Is.True, id);
                    Assert.That(layers.GetArrayLength(), Is.Positive, id);
                    foreach (var layer in layers.EnumerateArray())
                        Assert.That(layer.GetProperty("url").GetString(), Does.StartWith("data:image/png;base64,iVBOR"), id);
                }
                for (var category = 0; category < categoryCount; category++)
                {
                    menu.SelectCategory(category);
                    var nativeItems = contents.Data.OfType<VendorItemsListData>().ToArray();
                    Assert.That(nativeItems, Is.Not.Empty);
                    Assert.That(nativeItems.Select(item => item.Category), Is.All.EqualTo(category));
                    Assert.That(webItems.Where(item => item.GetProperty("category").GetInt32() == category)
                        .Select(item => item.GetProperty("key").GetString()),
                        Is.EqualTo(nativeItems.Select(item => VendingMachineTguiData.Key(inventory[item.ItemIndex]))));
                }
            }

            Verify(regular, 6, 0);
            catalogue.Reset();
            Verify(regular, 6, 5);
            var wire = pack.ContrabandInventory!.Select(entry =>
                new VendingMachineInventoryEntry(InventoryType.Contraband, entry.Key, entry.Value));
            var emag = pack.EmaggedInventory!.Select(entry =>
                new VendingMachineInventoryEntry(InventoryType.Emagged, entry.Key, entry.Value));
            Verify(regular.Concat(wire).ToList(), 7, 5);
            Verify(regular.Concat(emag).ToList(), 7, 6);
            Verify(regular.Concat(wire).Concat(emag).ToList(), 7, 6);
            Verify(regular, 6, 0);

            var query = prototypes.Index<EntityPrototype>("DLLustWishCamphorPill").Name;
            search.SetText(query, invokeEvent: true);
            Assert.That(tabs.Children.OfType<Button>().Count(), Is.EqualTo(6));
            menu.SelectCategory(2);
            var matches = contents.Data.OfType<VendorItemsListData>().ToArray();
            Assert.That(matches.Any(item => item.ItemProtoID == "DLLustWishCamphorPill"), Is.True);
            Assert.That(matches.Select(item => item.Category), Is.All.EqualTo(2));
            Assert.That(search.Text, Is.EqualTo(query));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false, "DLLustWishLatexJacket")]
    [TestCase(true, "DLLustWishLatexJacket")]
    [TestCase(true, "DLLustWishPortalBriefs")]
    public async Task LustWishPurchasePickerPreviewsEveryConfigurationAndVendsSelectedItem(bool tgui, string product)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Destructive = true, PreloadClientResources = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        EntityUid vendor = default;
        NetEntity netVendor = default;
        uint stock = 0;
        await pair.Client.WaitPost(() => pair.Client.ResolveDependency<IConfigurationManager>()
            .SetCVar(WebUiCVars.WindowStyles, tgui ? "VendingMachine=1" : "VendingMachine=2"));
        await pair.Server.WaitAssertion(() =>
        {
            var actor = server.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), actor);
            vendor = server.SpawnEntity("VendingMachineLustWish", map.GridCoords);
            netVendor = server.GetNetEntity(vendor);
            var power = server.GetComponent<ApcPowerReceiverComponent>(vendor);
            power.NeedsPower = false;
            power.Powered = true;
            var machine = server.GetComponent<VendingMachineComponent>(vendor);
            machine.RequiresCash = false;
            stock = machine.Inventory[product].Amount;
            server.System<Robust.Server.GameObjects.UserInterfaceSystem>().OpenUi(vendor, VendingMachineUiKey.Key, actor);
        });

        await pair.RunTicksSync(30);
        await pair.Client.WaitAssertion(() =>
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            var cache = pair.Client.ResolveDependency<IResourceCache>();
            var client = pair.Client.EntMan;
            var owner = client.GetEntity(netVendor);
            Assert.That(client.System<Robust.Client.GameObjects.UserInterfaceSystem>()
                .TryGetOpenUi<VendingMachineBoundUserInterface>(owner, VendingMachineUiKey.Key, out var ui), Is.True);
            var type = typeof(VendingMachineBoundUserInterface);
            Assert.That(type.GetField("_tguiWindow", flags)!.GetValue(ui) != null, Is.EqualTo(tgui));
            var configure = type.GetMethod("ConfigureOrVend", flags)!;
            var picker = type.GetField("_studioPicker", flags)!;
            void Click(Button button)
            {
                var press = (Action<BaseButton.ButtonEventArgs>) typeof(BaseButton).GetField("OnPressed", flags)!.GetValue(button)!;
                press(new BaseButton.ButtonEventArgs(button, null!));
            }

            foreach (var entry in client.System<VendingMachineSystem>().GetAllInventory(owner))
            {
                var prototype = prototypes.Index<EntityPrototype>(entry.ID);
                var hasPalette = prototype.TryGetComponent<LustWishPaletteComponent>(out _);
                if (!prototype.TryGetComponent<LustWishStudioComponent>(out var studio) || !studio.IsCollar && studio.Labels.Length == 0 && !hasPalette)
                    continue;

                // Both catalogue styles enter this picker before sending the purchase to the server.
                configure.Invoke(ui, [entry]);
                var window = (DefaultWindow) picker.GetValue(ui)!;
                Assert.That(window.IsOpen, Is.True, entry.ID);
                var body = window.Contents.Children.OfType<BoxContainer>().Single();
                var preview = body.Children.OfType<TextureRect>().Single();
                var path = entry.ID == "DLLustWishPortalBriefs"
                    ? "_DeepLagoon/LustWish/LatexBriefs.rsi"
                    : $"_DeepLagoon/LustWish/Studio/{studio.Kind}.rsi";
                if (studio.IsCollar)
                {
                    Assert.That(prototype.TryGetComponent<ClothingComponent>(out var clothing), Is.True);
                    path = clothing!.RsiPath!;
                    Assert.That(body.Children.OfType<LineEdit>().Count(), Is.EqualTo(1));
                }
                var rsi = cache.GetResource<RSIResource>($"/Textures/{path}").RSI;
                var states = studio.Kind == StudioKind.Privacy ? studio.Labels : studio.Variants;
                var initial = states.Length == 0 ? "icon" : states[studio.Variant];
                Assert.That(preview.Texture, Is.SameAs(rsi[initial].Frame0), entry.ID);
                if (entry.ID == "DLLustWishPortalBriefs")
                    Assert.That(preview.Modulate, Is.EqualTo(Color.FromHex("#AC70D4")));
                if (studio.Labels.Length > 0)
                {
                    var choice = body.Children.OfType<OptionButton>().Single();
                    var select = (Action<OptionButton.ItemSelectedEventArgs>) typeof(OptionButton)
                        .GetField("OnItemSelected", flags)!.GetValue(choice)!;
                    Assert.That(choice.ItemCount, Is.EqualTo(states.Length), entry.ID);
                    for (var i = 0; i < choice.ItemCount; i++)
                    {
                        select(new OptionButton.ItemSelectedEventArgs(i, choice));
                        Assert.That(preview.Texture, Is.SameAs(rsi[states[i]].Frame0), $"{entry.ID} / {states[i]}");
                    }
                }

                if (hasPalette)
                {
                    var colors = body.Children.OfType<BoxContainer>().Single().Children.OfType<Button>().ToArray();
                    Assert.That(colors.Length, Is.EqualTo(LustWishEquipment.Colors.Length), entry.ID);
                    foreach (var color in colors)
                    {
                        Click(color);
                        Assert.That(preview.Modulate, Is.EqualTo(color.Modulate), entry.ID);
                    }
                }

                if (entry.ID == product)
                    Click(body.Children.OfType<Button>().Single());
                else
                    window.Close();
            }
        });

        await pair.RunTicksSync(120);
        NetEntity purchase = default;
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(server.GetComponent<VendingMachineComponent>(vendor).Inventory[product].Amount, Is.EqualTo(stock - 1));
            var delivered = server.EntityQuery<MetaDataComponent, LustWishPaletteComponent>()
                .Single(item => item.Item1.EntityPrototype?.ID == product);
            Assert.That(delivered.Item2.Color, Is.EqualTo(Color.FromHex(LustWishEquipment.Colors[^1])));
            purchase = server.GetNetEntity(delivered.Item1.Owner);
        });
        if (product == "DLLustWishPortalBriefs")
        {
            await pair.Client.WaitAssertion(() =>
            {
                var client = pair.Client.EntMan;
                var sprite = client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(client.GetEntity(purchase));
                var rsi = pair.Client.ResolveDependency<IResourceCache>()
                    .GetResource<RSIResource>("/Textures/_DeepLagoon/LustWish/LatexBriefs.rsi").RSI;
                Assert.That(sprite.Icon?.Default, Is.SameAs(rsi["icon"].Frame0));
            });
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PurchaseRequiresCurrentPresentationQuoteStockAndUniqueSequence()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var catalogue = new VendingMachineTguiData(pair.Client.EntMan);
            var entry = new VendingMachineInventoryEntry(InventoryType.Regular, "FoodSnackChips", 1) { Price = 21 };
            bool Accept(int sequence, int presentation = 3, int price = 21, string currency = "spesso", bool paid = true)
            {
                var json = JsonSerializer.Serialize(new { _sequence = sequence, presentation, price, currency, id = entry.ID, type = 0 });
                Assert.That(TguiActionData.TryParse(json, out var data), Is.True);
                return catalogue.AcceptPurchase(data!, 3, entry, paid);
            }

            Assert.That(Accept(1, presentation: 2), Is.False);
            Assert.That(Accept(2, price: 20), Is.False);
            Assert.That(Accept(3, currency: "LC"), Is.False);
            Assert.That(Accept(4), Is.True);
            Assert.That(Accept(4), Is.False);
            entry.Amount = 0;
            Assert.That(Accept(5), Is.False);
            entry.Amount = 1;
            entry.Price = null;
            Assert.That(Accept(6), Is.False);
            bool Pending(bool paid)
            {
                using var snapshot = JsonDocument.Parse(catalogue.BuildStatic(new[] { entry }, 1f, paid));
                var item = snapshot.RootElement.GetProperty("items")[0];
                return item.TryGetProperty("pricePending", out var pending) && pending.GetBoolean();
            }

            Assert.That(Pending(true), Is.True);
            Assert.That(Pending(false), Is.False);
            Assert.That(Accept(7, price: 0, paid: false), Is.True);
            entry.Price = 0;
            Assert.That(Pending(true), Is.False);
            Assert.That(Accept(8, price: 0), Is.True);
            entry.Currency = "LC";
            entry.Price = null;
            Assert.That(Pending(false), Is.True);
            entry.Price = 21;
            Assert.That(Pending(false), Is.False);
            Assert.That(Accept(9, currency: "LC", paid: false), Is.True);
            entry.Type = InventoryType.Emagged;
            Assert.That(Accept(10, currency: "LC"), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChemVendShowsReagentLabelsAndColoredFullJugs()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, PreloadClientResources = true });
        await pair.Client.WaitAssertion(() =>
        {
            var entities = pair.Client.EntMan;
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            var pack = prototypes.Index<VendingMachineInventoryPrototype>("ChemVendInventory");
            var inventory = pack.StartingInventory.Select(entry =>
                new VendingMachineInventoryEntry(InventoryType.Regular, entry.Key, entry.Value)).ToList();
            var count = entities.EntityCount;
            var catalogue = new VendingMachineTguiData(entities);
            using var metadata = JsonDocument.Parse(catalogue.BuildStatic(inventory, 1f, false));
            using var icons = JsonDocument.Parse(catalogue.BuildIcons(inventory.Select(entry => entry.ID)));
            var images = icons.RootElement.GetProperty("data").GetProperty("iconBatch").GetProperty("icons").EnumerateArray()
                .ToDictionary(icon => icon.GetProperty("id").GetString()!);
            foreach (var item in metadata.RootElement.GetProperty("items").EnumerateArray())
            {
                var id = item.GetProperty("id").GetString()!;
                var prototype = prototypes.Index<EntityPrototype>(id);
                var layers = images[id].GetProperty("layers").EnumerateArray().ToArray();
                if (id == "Jug")
                {
                    Assert.That(item.GetProperty("name").GetString(), Is.EqualTo(prototype.Name));
                    Assert.That(layers, Has.Length.EqualTo(1), "The empty jug must stay empty.");
                    continue;
                }
                Assert.That(prototype.TryGetComponent<LabelComponent>(out var label), Is.True, id);
                Assert.That(item.GetProperty("name").GetString(), Is.EqualTo(
                    Loc.GetString("comp-label-format", ("baseName", prototype.Name), ("label", Loc.GetString(label!.CurrentLabel!)))), id);
                Assert.That(layers, Has.Length.EqualTo(2), id);
                var reagent = prototypes.Index<ReagentPrototype>(id.Substring(3));
                Assert.That(layers[1].GetProperty("color").GetString(), Is.EqualTo(reagent.SubstanceColor.ToHexNoAlpha()), id);
                Assert.That(layers[1].GetProperty("url").GetString(), Does.StartWith("data:image/png;base64,"), id);
            }
            Assert.That(entities.EntityCount, Is.EqualTo(count));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VendingCataloguesAndIconsDoNotSpawnGameplayEntities()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Destructive = true, PreloadClientResources = true });
        await pair.Client.WaitAssertion(() =>
        {
            var entities = pair.Client.ResolveDependency<IEntityManager>();
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            var count = entities.EntityCount;
            var catalogue = new VendingMachineTguiData(entities);
            var itemIds = prototypes.EnumeratePrototypes<VendingMachineInventoryPrototype>()
                .SelectMany(pack => pack.StartingInventory.Keys.Concat(pack.ContrabandInventory?.Keys.AsEnumerable() ?? Enumerable.Empty<EntProtoId>())
                    .Concat(pack.EmaggedInventory?.Keys.AsEnumerable() ?? Enumerable.Empty<EntProtoId>()))
                .Distinct().Where(id => prototypes.HasIndex<EntityPrototype>(id)).ToArray();
            Assert.That(itemIds, Is.Not.Empty);
            var inventory = itemIds.Select(id => new VendingMachineInventoryEntry(InventoryType.Regular, id, 1)).ToList();
            using var metadata = JsonDocument.Parse(catalogue.BuildStatic(inventory, 1.25f, true));
            Assert.That(metadata.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(itemIds.Length));
            var items = metadata.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.That(items.Take(9).All(item => item.TryGetProperty("layers", out _)), Is.True);
            Assert.That(items.Skip(9).Any(item => item.TryGetProperty("layers", out _)), Is.False);
            // Read the complete vending catalogue, including multilayer clothing and packed RSI resources.
            using var icons = JsonDocument.Parse(catalogue.BuildIcons(itemIds.Select(id => id.Id)));
            var images = icons.RootElement.GetProperty("data").GetProperty("iconBatch").GetProperty("icons");
            Assert.That(images.GetArrayLength(), Is.EqualTo(itemIds.Length));
            Assert.That(images.EnumerateArray().Any(icon => icon.GetProperty("layers").EnumerateArray().Any(layer =>
                layer.GetProperty("url").GetString()!.StartsWith("data:image/png;base64,"))), Is.True);
            Assert.That(entities.EntityCount, Is.EqualTo(count));

            using var free = JsonDocument.Parse(catalogue.BuildStatic(inventory.Take(3), 4f, false));
            Assert.That(free.RootElement.GetProperty("items").EnumerateArray().All(item => item.GetProperty("price").GetInt32() == 0), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SamePrototypeInDifferentInventoriesKeepsItsIdentityAndUnlimitedStock()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var entities = pair.Client.ResolveDependency<IEntityManager>();
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            const string id = "FoodSnackChips";
            var inventory = new List<VendingMachineInventoryEntry>
            {
                new(InventoryType.Regular, id, 0),
                new(InventoryType.Contraband, id, uint.MaxValue),
                new(InventoryType.Emagged, id, 2),
            };
            var catalogue = new VendingMachineTguiData(entities);
            using var metadata = JsonDocument.Parse(catalogue.BuildStatic(inventory, 1.5f, true));
            var items = metadata.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.That(items.Select(item => item.GetProperty("key").GetString()).Distinct().Count(), Is.EqualTo(3));
            Assert.That(items.Select(item => item.GetProperty("type").GetInt32()), Is.EquivalentTo(new[] { 0, 1, 2 }));
            Assert.That(items.Select(item => item.GetProperty("price").GetInt32()), Is.All.EqualTo(
                VendingMachinePricing.GetPrice(prototypes.Index<EntityPrototype>(id), 1.5f, prototypes, entities)));
            using var stock = JsonDocument.Parse(new Content.Client._DeepLagoon.WebUI.TguiData().Array("stock", VendingMachineTguiData.Stock(inventory)).ToString());
            var entries = stock.RootElement.GetProperty("stock").EnumerateArray().ToArray();
            Assert.That(entries[0].GetProperty("available").GetBoolean(), Is.False);
            Assert.That(entries[1].GetProperty("unlimited").GetBoolean(), Is.True);
            Assert.That(entries[1].GetProperty("amount").GetString(), Is.EqualTo("4294967295"));
            Assert.That(entries[2].GetProperty("amount").GetString(), Is.EqualTo("2"));
        });
        await pair.CleanReturnAsync();
    }
}
