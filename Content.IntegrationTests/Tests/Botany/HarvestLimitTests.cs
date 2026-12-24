using System.Linq;
using System.Numerics;
using Content.Server.Botany.Systems;
using Content.Shared.Botany.Components;
using Content.Shared.Botany.Events;
using Content.Shared.Botany.Items.Components;
using Content.Shared.Botany.Systems;
using Content.Shared.Burial.Components;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Botany;

[TestFixture]
public sealed class HarvestLimitTests
{
    private static EntityUid Plant(IEntityManager entities, EntityCoordinates coordinates, string prototype)
    {
        var tray = entities.SpawnEntity("hydroponicsTray", coordinates);
        var plant = entities.SpawnEntity(prototype, coordinates);
        entities.System<PlantTraySystem>().PlantingPlantInTray(tray, plant);
        var holder = entities.GetComponent<PlantHolderComponent>(plant);
        holder.Age = 20;
        holder.ReadyForHarvest = true;
        return plant;
    }

    [Test]
    public async Task SimultaneousHarvestsShareTheDefaultBudgetEvenAcrossAdjacentGrids()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var maps = e.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            var transform = e.System<SharedTransformSystem>();
            transform.SetWorldPosition(other, transform.GetWorldPosition(map.Grid.Owner) + Vector2.UnitX);
            maps.SetTile(other, Vector2i.Zero, map.Tile.Tile);
            var user = e.SpawnEntity(null, new EntityCoordinates(other, new Vector2(0.5f)));
            var first = Plant(e, map.GridCoords, "TomatoPlants");
            var second = Plant(e, map.GridCoords, "TomatoPlants");
            var harvest = e.System<PlantHarvestSystem>();
            var limits = e.System<HarvestLimitSystem>();
            Assert.That(e.GetComponent<TransformComponent>(first).GridUid, Is.EqualTo(map.Grid.Owner));
            Assert.That(e.GetComponent<TransformComponent>(user).GridUid, Is.EqualTo(other.Owner));
            e.System<PlantSystem>().AdjustYield(first, 197);
            harvest.DoHarvest(first, user);
            Assert.That(limits.LooseOnGrid(map.Grid), Is.EqualTo(199));
            harvest.DoHarvest(second, second);
            Assert.That(limits.LooseOnGrid(map.Grid), Is.EqualTo(200));
            Assert.That(limits.LooseOnGrid(other), Is.Zero);
            var batch = e.GetComponent<PendingHarvestComponent>(second);
            Assert.That(batch.Products, Has.Count.EqualTo(1));
            for (var i = 0; i < 100; i++)
                harvest.DoHarvest(second, second);
            Assert.That(e.GetComponent<PendingHarvestComponent>(second), Is.SameAs(batch));
            Assert.That(batch.Products, Has.Count.EqualTo(1));
            Assert.That(limits.LooseOnGrid(map.Grid), Is.EqualTo(200));
            Assert.That(e.EntityQuery<GrownHarvestProductComponent>().Count(), Is.EqualTo(200));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PartialHarvestKeepsOriginalGeneticsAndCountAcrossRetries()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var limit = e.System<HarvestLimitSystem>();
            var plant = Plant(e, map.GridCoords, "TomatoPlants");
            var holder = e.GetComponent<PlantHolderComponent>(plant);
            var user = e.SpawnEntity("MobHuman", map.GridCoords);
            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            Assert.That(limit.Limit, Is.EqualTo(200));
            config.SetCVar(HarvestCVars.GridLimit, 1);
            var before = limit.GetMetrics();
            var click = new InteractHandEvent(user, plant);
            e.EventBus.RaiseLocalEvent(plant, click);
            Assert.That(click.Handled, Is.True);
            Assert.That(holder.ReadyForHarvest, Is.True);
            var pending = e.GetComponent<PendingHarvestComponent>(plant);
            Assert.That(pending.Products, Has.Count.EqualTo(1));
            var original = e.GetComponent<PlantComponent>(plant).Potency;
            e.System<PlantSystem>().AdjustPotency(plant, 30);
            e.System<PlantSystem>().AdjustYield(plant, -100);
            holder.YieldMod = 2;
            e.GetComponent<PlantDataComponent>(plant).ProductPrototypes = ["CottonBol"];

            var harvest = e.System<PlantHarvestSystem>();
            Assert.That(harvest.TryHandleHarvest(plant, user), Is.True);
            var metrics = limit.GetMetrics();
            Assert.That(metrics.Partial - before.Partial, Is.EqualTo(1));
            Assert.That(metrics.Blocked - before.Blocked, Is.EqualTo(1));
            var row = metrics.Grids.Single(g => g.Grid == map.Grid.Owner);
            Assert.That((row.Loose, row.LivePlants, row.Remaining), Is.EqualTo((1, 1, 1)));
            foreach (var target in new[] { plant, e.GetComponent<TransformComponent>(plant).ParentUid })
            {
                var examine = new ExaminedEvent(new FormattedMessage(), target, user, true, true);
                e.EventBus.RaiseLocalEvent(target, examine);
                Assert.That(examine.GetTotalMessage().ToString(), Does.Contain("1 из 1").Or.Contain("1 of 1"));
            }

            var first = e.EntityQuery<GrownHarvestProductComponent>().Single().Owner;
            var hands = e.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, first, animate: false), Is.True);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.Zero);
            holder.Age += 10;
            Assert.That(harvest.TryHandleHarvest(plant, user), Is.True);
            Assert.That(holder.ReadyForHarvest, Is.False);
            Assert.That(holder.LastHarvest, Is.EqualTo(holder.Age));
            Assert.That(e.HasComponent<PendingHarvestComponent>(plant), Is.False);
            var second = e.EntityQuery<GrownHarvestProductComponent>().Single(p => p.Owner != first).Owner;
            Assert.That(e.GetComponent<MetaDataComponent>(second).EntityPrototype!.ID, Is.EqualTo("FoodTomato"));
            var snapshot = e.GetComponent<ProduceComponent>(second).PlantData!.Value;
            Assert.That(e.GetComponent<PlantComponent>(snapshot).Potency, Is.EqualTo(original));

            Assert.That(hands.TryDrop(user, first), Is.True);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.EqualTo(2), "Dropping past the cap must not delete either item.");
            var bag = e.SpawnEntity("ClothingBackpack", map.GridCoords);
            var containers = e.System<SharedContainerSystem>();
            var pocket = containers.EnsureContainer<Container>(bag, "harvest-test");
            Assert.That(containers.Insert(first, pocket), Is.True);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.EqualTo(1));
            e.DeleteEntity(second);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.Zero);
            config.SetCVar(HarvestCVars.GridLimit, HarvestCVars.GridLimit.DefaultValue);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("TowercapPlants", "Log", 5)]
    [TestCase("CottonPlants", "CottonBol", 3)]
    public async Task OnlyGrownGoodsCountAndOneShotPlantsSurviveUntilFinished(string prototype, string product, int amount)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(HarvestCVars.GridLimit, amount - 1);
            var limit = e.System<HarvestLimitSystem>();
            var plant = Plant(e, map.GridCoords, prototype);
            var user = e.SpawnEntity(null, map.GridCoords);
            var hatchet = e.SpawnEntity("HydroponicsToolHatchet", map.GridCoords);
            e.SpawnEntity(product, map.GridCoords);
            e.SpawnEntity("TomatoSeeds", map.GridCoords);
            e.SpawnEntity("FoodTomato", map.GridCoords);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.Zero);
            var harvest = e.System<PlantHarvestSystem>();
            Assert.That(harvest.TryHandleHarvest(plant, user, hatchet), Is.True);
            Assert.That(e.IsQueuedForDeletion(plant), Is.False);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.EqualTo(amount - 1));
            var moved = e.EntityQuery<GrownHarvestProductComponent>().First().Owner;
            var maps = e.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            var transform = e.System<SharedTransformSystem>();
            transform.SetWorldPosition(other, new Vector2(30, 0));
            maps.SetTile(other, Vector2i.Zero, map.Tile.Tile);
            transform.SetCoordinates(moved, new EntityCoordinates(other, new Vector2(0.5f)));
            Assert.That(limit.LooseOnGrid(other), Is.EqualTo(1));
            Assert.That(limit.LooseOnGrid(map.Grid), Is.EqualTo(amount - 2));
            Assert.That(harvest.TryHandleHarvest(plant, user, hatchet), Is.True);
            Assert.That(e.IsQueuedForDeletion(plant), Is.True);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.EqualTo(amount - 1));
            Assert.That(e.EntityQuery<GrownHarvestProductComponent>().Count(), Is.EqualTo(amount));
            config.SetCVar(HarvestCVars.GridLimit, HarvestCVars.GridLimit.DefaultValue);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AutomaticRetriesDoNotAccumulateAndDeathDiscardsTheRemainder()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(HarvestCVars.GridLimit, 0);
            var limit = e.System<HarvestLimitSystem>();
            var harvest = e.System<PlantHarvestSystem>();
            var plant = Plant(e, map.GridCoords, "TomatoPlants");
            var holder = e.GetComponent<PlantHolderComponent>(plant);
            harvest.ChangeHarvestRepeat(plant);
            var tray = e.GetComponent<TransformComponent>(plant).ParentUid;
            var grow = new PlantGrowEvent(tray);
            var before = limit.GetMetrics();
            holder.SkipAging = 3;
            for (var i = 0; i < 3; i++)
            {
                holder.Age += 3;
                e.EventBus.RaiseLocalEvent(plant, ref grow);
                Assert.That(e.GetComponent<PendingHarvestComponent>(plant).Products, Has.Count.EqualTo(2));
            }
            Assert.That(limit.GetMetrics().Blocked - before.Blocked, Is.EqualTo(3));
            Assert.That(limit.LooseOnGrid(map.Grid), Is.Zero);
            Assert.That(holder.SkipAging, Is.Zero, "A waiting harvest must not suspend normal plant care.");
            config.SetCVar(HarvestCVars.GridLimit, 1);
            e.EventBus.RaiseLocalEvent(plant, ref grow);
            var pending = e.GetComponent<PendingHarvestComponent>(plant);
            Assert.That(pending.Products, Has.Count.EqualTo(1));
            Assert.That(limit.LooseOnGrid(map.Grid), Is.EqualTo(1));
            var item = e.EntityQuery<GrownHarvestProductComponent>().Single().Owner;
            Assert.That(e.GetComponent<TransformComponent>(item).ParentUid, Is.EqualTo(map.Grid.Owner));
            e.DeleteEntity(item);
            e.EventBus.RaiseLocalEvent(plant, ref grow);
            Assert.That(holder.ReadyForHarvest, Is.False);
            Assert.That(limit.LooseOnGrid(map.Grid), Is.EqualTo(1));
            holder.ReadyForHarvest = true;
            e.EventBus.RaiseLocalEvent(plant, ref grow);
            var snapshot = e.GetComponent<PendingHarvestComponent>(plant).Genetics;
            e.System<PlantHolderSystem>().KillPlant(plant);
            Assert.That(e.HasComponent<PendingHarvestComponent>(plant), Is.False);
            Assert.That(e.IsQueuedForDeletion(snapshot), Is.True);
            Assert.That(holder.ReadyForHarvest, Is.False);
            Assert.That(harvest.TryHandleHarvest(plant, plant), Is.False);
            config.SetCVar(HarvestCVars.GridLimit, HarvestCVars.GridLimit.DefaultValue);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task UprootingDeletesTheOwnedBatchAndNeverSpawnsItAgain()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        EntityUid plant = default;
        EntityUid tray = default;
        EntityUid genetics = default;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(HarvestCVars.GridLimit, 1);
            plant = Plant(e, map.GridCoords, "TomatoPlants");
            tray = e.GetComponent<TransformComponent>(plant).ParentUid;
            var user = e.SpawnEntity("MobHuman", map.GridCoords);
            var harvest = e.System<PlantHarvestSystem>();
            harvest.TryHandleHarvest(plant, user);
            genetics = e.GetComponent<PendingHarvestComponent>(plant).Genetics;
            Assert.That(e.GetComponent<TransformComponent>(genetics).ParentUid, Is.EqualTo(plant));
            var shovel = e.SpawnEntity("NFShovel", map.GridCoords);
            var attempt = new TrayShovelAttemptEvent((shovel, e.GetComponent<ShovelComponent>(shovel)), user);
            e.EventBus.RaiseLocalEvent(tray, ref attempt);
            Assert.That(e.IsQueuedForDeletion(plant), Is.True);
            config.SetCVar(HarvestCVars.GridLimit, HarvestCVars.GridLimit.DefaultValue);
            harvest.DoHarvest(plant, user);
            Assert.That(e.System<HarvestLimitSystem>().LooseOnGrid(map.Grid), Is.EqualTo(1));
        });
        await pair.RunTicksSync(2);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            Assert.That(e.EntityExists(plant), Is.False);
            Assert.That(e.EntityExists(genetics), Is.False);
            Assert.That(e.System<PlantTraySystem>().HasPlant(tray), Is.False);
            Assert.That(e.EntityQuery<GrownHarvestProductComponent>().Count(), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SpeciesChangePreservesFrozenCropAndReparentsItsGenetics()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(HarvestCVars.GridLimit, 0);
            var plant = Plant(e, map.GridCoords, "TomatoPlants");
            var user = e.SpawnEntity(null, map.GridCoords);
            var tray = e.GetComponent<TransformComponent>(plant).ParentUid;
            var harvest = e.System<PlantHarvestSystem>();
            harvest.TryHandleHarvest(plant, user);
            var snapshot = e.GetComponent<PendingHarvestComponent>(plant).Genetics;
            e.System<PlantMutationSystem>().SpeciesChange(plant, "BlueTomatoPlants");
            Assert.That(e.System<PlantTraySystem>().TryGetPlant(tray, out var replacement), Is.True);
            Assert.That(replacement, Is.Not.EqualTo(plant));
            Assert.That(e.GetComponent<TransformComponent>(snapshot).ParentUid, Is.EqualTo(replacement));
            Assert.That(e.HasComponent<PendingHarvestComponent>(plant), Is.False);
            config.SetCVar(HarvestCVars.GridLimit, HarvestCVars.GridLimit.DefaultValue);
            harvest.TryHandleHarvest(replacement!.Value, user);
            Assert.That(e.EntityQuery<ProduceComponent>().Count(p => p.PlantProtoId?.Id == "TomatoPlants"), Is.EqualTo(2));
            Assert.That(e.IsQueuedForDeletion(snapshot), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LivingProductsDoNotConsumeFloorSlots()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(HarvestCVars.GridLimit, 0);
            var plant = Plant(e, map.GridCoords, "KillerTomatoPlants");
            var user = e.SpawnEntity(null, map.GridCoords);
            Assert.That(e.System<PlantHarvestSystem>().TryHandleHarvest(plant, user), Is.True);
            Assert.That(e.GetComponent<PlantHolderComponent>(plant).ReadyForHarvest, Is.False);
            Assert.That(e.EntityQuery<ProduceComponent>().Count(p => p.PlantProtoId?.Id == "KillerTomatoPlants"), Is.EqualTo(2));
            Assert.That(e.System<HarvestLimitSystem>().LooseOnGrid(map.Grid), Is.Zero);
            config.SetCVar(HarvestCVars.GridLimit, HarvestCVars.GridLimit.DefaultValue);
        });
        await pair.CleanReturnAsync();
    }
}
