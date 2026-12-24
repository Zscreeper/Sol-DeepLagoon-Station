using System;
using System.Linq;
using Content.Client.Construction;
using Content.Client.Construction.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._DeepLagoon.Construction;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Goobstation.DoAfter;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Input;
using Content.Shared.Stacks;
using Content.Shared.Toggleable;
using Robust.Client.Placement;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class SaunaOvenTests : InteractionTest
{
    private const string Oven = "DLSaunaOven";

    [Test]
    public async Task PlaceFromFurnitureMenuAndBuildByHand()
    {
        await PressKey(ContentKeyFunctions.OpenCraftingMenu);
        var menu = GetWindow<ConstructionMenu>();
        await Client.WaitAssertion(() =>
        {
            var category = Array.IndexOf(menu.Categories, "construction-category-furniture");
            Assert.That(category, Is.GreaterThanOrEqualTo(0));
            menu.OptionCategories.SelectId(category);
            menu.GridViewButtonPressed = false;
            var name = Loc.GetString("construction-recipe-DLSaunaOven-name");
            GetControlFromField<LineEdit>("SearchBar", menu).SetText(name, invokeEvent: true);
            var recipe = menu.Recipes.Single(item => item.Metadata is ConstructionPrototype { ID: Oven });
            Assert.That(recipe.Text, Is.EqualTo(name));
            recipe.Selected = true;
        });
        await RunTicks(5);
        Assert.That(menu.RecipeStepList.Any(step => step.Text.Contains("50")), Is.True);
        await ClickControl<ConstructionMenu>("BuildButton");
        await Client.WaitAssertion(() =>
        {
            var placement = CEntMan.System<PlacementSystem>();
            Assert.That(placement.Hijack, Is.TypeOf<ConstructionPlacementHijack>());
            var builder = (ConstructionPlacementHijack) placement.Hijack;
            Assert.That(builder.CurrentPrototype?.ID, Is.EqualTo(Oven));
            var coordinates = CEntMan.GetCoordinates(TargetCoords);
            Assert.That(placement.CurrentMode.IsValidPosition(coordinates), Is.True);
            builder.HijackPlacementRequest(coordinates);
            var ghost = CEntMan.AllEntities<ConstructionGhostComponent>().Single(g => g.Comp.Prototype?.ID == Oven);
            Target = CEntMan.GetNetEntity(ghost.Owner);
            ConstructionGhostId = ghost.Comp.GhostId;
            placement.Clear();
            menu.Close();
        });

        await InteractUsing("WoodPlank", 49);
        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(SEntMan.GetComponent<StackComponent>(Hands.ActiveHandEntity.Value).Count, Is.EqualTo(49));
        Assert.That(Target.Value.IsClientSide(), Is.True);
        await InteractUsing("WoodPlank", 50, awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            // Station applies the builder's hand speed to the recipe's base duration.
            var speed = new GetDoAfterDelayMultiplierEvent();
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, speed);
            Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(15) * speed.Multiplier));
        });
        await AwaitDoAfters();
        await CheckTargetChange();
        AssertPrototype(Oven);
        AssertAnchored();
        Assert.That(Hands.ActiveHandEntity, Is.Null);
        await InteractUsing("WoodPlank");
        await Interact();
        Assert.That(Comp<SaunaOvenComponent>().Lit, Is.True);
    }

    [Test]
    public async Task BuildAndDismantle()
    {
        await StartConstruction(Oven);
        await InteractUsing("WoodPlank", 50);
        AssertPrototype(Oven);
        AssertAnchored();
        Assert.That(Hands.ActiveHandEntity, Is.Null);
        await InteractUsing(Wrench);
        AssertDeleted();
        await AssertEntityLookup(("WoodPlank", 30));
    }

    [Test]
    public async Task WholeStacksPaperAndTray()
    {
        await SpawnTarget(Oven);
        var oven = SEntMan.GetComponent<SaunaOvenComponent>(STarget.Value);
        await Interact();
        Assert.That(oven.Lit, Is.False);
        await InteractUsing("BookBase");
        Assert.That(Hands.ActiveHandEntity, Is.Not.Null);
        Assert.That(oven.Fuel, Is.Zero);
        await InteractUsing("WoodPlank", 20);
        Assert.That(oven.Fuel, Is.EqualTo(3000));
        await InteractUsing("WoodPlank", 2);
        Assert.That(oven.Fuel, Is.EqualTo(3300));
        Assert.That(Hands.ActiveHandEntity, Is.Null);
        await InteractUsing("WoodPlank");
        Assert.That(Hands.ActiveHandEntity, Is.Not.Null);
        Assert.That(oven.Fuel, Is.EqualTo(3300));
        // "Paper" in InteractUsing resolves to the crafting stack SheetPaper1.
        await InteractUsing("PaperOffice");
        Assert.That(oven.Fuel, Is.EqualTo(3305));
        await InteractUsing("PaperBin5");
        Assert.That(Hands.ActiveHandEntity, Is.Null);
        Assert.That(oven.Fuel, Is.EqualTo(3330));
    }

    [Test]
    public async Task BucketAndHandControlSteam()
    {
        await SpawnTarget(Oven);
        var uid = STarget.Value;
        var oven = SEntMan.GetComponent<SaunaOvenComponent>(uid);
        var bucket = await PlaceInHands("Bucket");
        await Server.WaitAssertion(() =>
        {
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetDrainableSolution(ToServer(bucket), out var sol, out _));
            Assert.That(solutions.TryAddReagent(sol.Value, "Water", 7));
            Assert.That(solutions.TryAddReagent(sol.Value, "Sugar", 3));
        });
        await Interact();
        Assert.That(oven.Water, Is.EqualTo(25));
        await Server.WaitAssertion(() =>
        {
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetDrainableSolution(ToServer(bucket), out _, out var mix));
            Assert.That(mix.GetTotalPrototypeQuantity("Water").Float(), Is.EqualTo(2));
            Assert.That(mix.GetTotalPrototypeQuantity("Sugar").Float(), Is.EqualTo(3));
        });
        await Interact();
        await Interact();
        Assert.That(oven.Water, Is.EqualTo(50));
        await InteractUsing("PaperOffice");
        await RunSeconds(2.1f);
        Assert.That(oven.Water, Is.EqualTo(50));
        Assert.That(oven.Fuel, Is.EqualTo(5));

        GasMixture air = null;
        await Server.WaitPost(() =>
        {
            var atmos = SEntMan.System<AtmosphereSystem>();
            var grid = MapData.Grid.Owner;
            atmos.SetSafeGridAtmosphere(grid);
            atmos.SetInitialTileAtmosphere(grid, [Transform.GetGridTilePositionOrDefault(uid)],
                new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C });
            air = atmos.GetContainingMixture(uid);
        });
        await Interact();
        Assert.That(oven.Lit, Is.True);
        await RunSeconds(2.1f);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<SharedAppearanceSystem>()
                .TryGetData<bool>(CTarget.Value, ToggleableVisuals.Enabled, out var lit));
            Assert.That(lit, Is.True);
        });
        Assert.That(oven.Water, Is.EqualTo(49));
        Assert.That(oven.Fuel, Is.EqualTo(4));
        Assert.That(air.GetMoles(Gas.WaterVapor), Is.EqualTo(25));
        Assert.That(air.Temperature, Is.EqualTo(343.15f).Within(0.01f));
        var puff = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            puff = SEntMan.AllEntities<MetaDataComponent>().Single(m => m.Comp.EntityPrototype?.ID == "DLSaunaSteam").Owner;
            var xform = SEntMan.GetComponent<TransformComponent>(puff);
            Assert.That(xform.Coordinates, Is.EqualTo(SEntMan.GetComponent<TransformComponent>(uid).Coordinates));
            var turns = xform.LocalRotation.Degrees / 90;
            Assert.That(turns, Is.EqualTo(Math.Round(turns)).Within(0.001));
        });
        await RunSeconds(0.5f);
        Assert.That(SEntMan.EntityExists(puff), Is.False);
        await Interact();
        await RunSeconds(2.1f);
        Assert.That(oven.Lit, Is.False);
        Assert.That(oven.Fuel, Is.EqualTo(4));
        Assert.That(oven.Water, Is.EqualTo(49));

        await Server.WaitPost(() => air.SetMoles(Gas.Nitrogen, 250));
        await Interact();
        await RunSeconds(8.5f);
        Assert.That(air.GetMoles(Gas.WaterVapor), Is.EqualTo(25));
        Assert.That(oven.Fuel, Is.Zero);
        Assert.That(oven.Water, Is.EqualTo(45));
        Assert.That(oven.Lit, Is.False);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<SharedAppearanceSystem>()
                .TryGetData<bool>(CTarget.Value, ToggleableVisuals.Enabled, out var lit));
            Assert.That(lit, Is.False);
        });
    }
}
