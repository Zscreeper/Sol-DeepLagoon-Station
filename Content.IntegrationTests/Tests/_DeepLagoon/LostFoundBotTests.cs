using System;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.LostFound;
using Content.Server.Gravity;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Content.Shared.Stacks;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LostFoundBotTests
{
    [Test]
    public async Task CentralOutpostHasAWorkingKioskAndMarkedPassengerRoutes()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var config = pair.Server.ResolveDependency<IPrototypeManager>().Index<GameMapPrototype>("Frontier");
            var loader = em.System<MapLoaderSystem>();
            Assert.That(loader.TryLoadMap(config.MapPath, out _, out var grids,
                DeserializationOptions.Default with { InitializeMaps = true }), Is.True);
            var grid = grids!.Single();
            em.AddComponent(grid.Owner, config.Stations["Frontier"].gridComponents["LostFoundZone"], true);
            var zone = em.GetComponent<LostFoundZoneComponent>(grid);
            Assert.That(zone.Tiles.Count, Is.EqualTo(1205));
            Assert.That(zone.Terminal, Is.EqualTo(new Vector2i(8, 17)));
            Assert.That(zone.Tiles.Values.Distinct().Count(name => name.StartsWith("dock-")), Is.EqualTo(6));
            Assert.That(zone.Tiles.ContainsKey(new Vector2i(-62, 23)), Is.False, "Freight");
            Assert.That(zone.Tiles.ContainsKey(new Vector2i(-16, -4)), Is.False, "Bridge");
            Assert.That(zone.Tiles.ContainsKey(new Vector2i(11, 11)), Is.False, "Cryopod");
            var maps = em.System<SharedMapSystem>();
            foreach (var tile in zone.Tiles.Keys)
                Assert.That(maps.GetTileRef(grid.Owner, grid.Comp, tile).Tile.IsEmpty, Is.False, tile.ToString());
            foreach (var dock in zone.Tiles.Where(entry => entry.Value.StartsWith("dock-")).GroupBy(entry => entry.Value))
            {
                var end = dock.MaxBy(entry => (entry.Key - zone.Home).LengthSquared).Key;
                Assert.That(LostFoundBotSystem.PlanRoute(zone, zone.Home, end), Is.True, dock.Key);
                Assert.That(zone.Route, Does.Not.Contain(zone.Terminal));
            }
            var bot = em.System<LostFoundBotSystem>();
            bot.Step(grid.Owner, zone, grid.Comp, pair.Server.ResolveDependency<IGameTiming>().RealTime);
            Assert.That(em.System<LostFoundTerminalSystem>().IsOperational(zone.TerminalUid), Is.True);
            Assert.That(em.EntityExists(zone.Bot), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyMatureItemsOnBotsOwnTileAreCollectedAndKioskLossPausesCollection()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var grid = map.Grid.Owner;
        var clock = pair.Server.ResolveDependency<IGameTiming>();
        var bot = em.System<LostFoundBotSystem>();
        LostFoundZoneComponent zone = null!;
        var office = em.System<LostFoundStorageSystem>();
        var here = new EntityCoordinates(grid, 1.5f, .5f);
        EntityUid initial = default, item = default, other = default, outside = default;
        var before = 0;
        void Step() => bot.Step(grid, zone, map.Grid.Comp, clock.RealTime);
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = 1; x <= 4; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            zone = em.EnsureComponent<LostFoundZoneComponent>(grid);
            zone.Terminal = new Vector2i(3, 0);
            zone.Home = new Vector2i(1, 0);
            zone.Areas["lobby"] = [new Box2i(1, 0, 4, 1)];
            zone.IndexAreas();
            before = office.Collected;
            Step();
            initial = zone.Bot;
            Assert.That(em.EntityExists(initial), Is.True);
            var nearby = new EntityCoordinates(grid, 2.5f, .5f);
            item = em.SpawnEntity("Screwdriver", here);
            other = em.SpawnEntity("Crowbar", nearby);
            outside = em.SpawnEntity("Crowbar", new EntityCoordinates(grid, 4.5f, .5f));
            var now = clock.RealTime;
            bot.PromoteDue(now + TimeSpan.FromSeconds(299));
            Assert.That(zone.Ready, Is.Empty);
            em.System<SharedTransformSystem>().SetCoordinates(item, here.Offset(new Vector2(.1f, 0)));
            bot.PromoteDue(now + TimeSpan.FromSeconds(300));
            Assert.That(zone.Ready.Count, Is.EqualTo(2));
            em.DeleteEntity(zone.TerminalUid);
            Step();
            Assert.That(em.EntityExists(item), Is.True);
            bot.Step(grid, zone, map.Grid.Comp, clock.RealTime + TimeSpan.FromMinutes(2));
            Assert.That(office.IsCollecting, Is.True);
            Assert.That(em.EntityExists(item), Is.True);
        });
        for (var tick = 0; tick < 120 && office.IsCollecting; tick++)
            await pair.RunTicksSync(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(office.Collected, Is.EqualTo(before + 1));
            Assert.That(em.EntityExists(other), Is.True);
            Assert.That(em.EntityExists(outside), Is.True);
            Assert.That(zone.Bot, Is.EqualTo(initial));
            var stack = em.SpawnEntity("SheetSteel1", here);
            bot.PromoteDue(clock.RealTime + TimeSpan.FromMinutes(5));
            Assert.That(zone.Ready[zone.Home], Does.Contain(stack));
            em.EventBus.RaiseLocalEvent(stack, new StackCountChangedEvent(1, 2));
            Assert.That(zone.Ready.ContainsKey(zone.Home), Is.False);
            em.DeleteEntity(initial);
            Step();
            Assert.That(em.EntityExists(zone.Bot), Is.False);
            bot.Step(grid, zone, map.Grid.Comp, clock.RealTime + TimeSpan.FromMinutes(2));
            Assert.That(zone.Bot, Is.Not.EqualTo(initial));
            Assert.That(em.EntityExists(zone.Bot), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BotWalksToAPileBeforePickingItUp()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var bot = em.System<LostFoundBotSystem>();
        var store = em.System<LostFoundStorageSystem>();
        var clock = pair.Server.ResolveDependency<IGameTiming>();
        EntityUid item = default;
        LostFoundZoneComponent zone = null!;
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = 0; x < 8; x++)
            for (var y = 0; y < 3; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            em.EnsureComponent<GravityComponent>(map.Grid);
            em.System<GravitySystem>().EnableGravity(map.Grid);
            zone = em.EnsureComponent<LostFoundZoneComponent>(map.Grid);
            zone.Terminal = new Vector2i(0, 1);
            zone.Home = new Vector2i(1, 1);
            zone.Areas["lobby"] = [new Box2i(0, 0, 8, 3)];
            zone.IndexAreas();
            bot.Step(map.Grid, zone, map.Grid.Comp, clock.RealTime);
            item = em.SpawnEntity("Crowbar", new EntityCoordinates(map.Grid.Owner, 6.5f, 1.5f));
            bot.PromoteDue(clock.RealTime + TimeSpan.FromMinutes(5));
            bot.Step(map.Grid, zone, map.Grid.Comp, clock.RealTime);
            Assert.That(zone.Target, Is.EqualTo(new Vector2i(6, 1)));
            Assert.That(em.EntityExists(item), Is.True);
        });
        await pair.RunTicksSync(pair.SecondsToTicks(5));
        await pair.Server.WaitAssertion(() =>
        {
            bot.Step(map.Grid, zone, map.Grid.Comp, clock.RealTime);
        });
        for (var tick = 0; tick < 120 && store.IsCollecting; tick++)
            await pair.RunTicksSync(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(item), Is.False,
                $"{bot.Status}, bot at {em.GetComponent<TransformComponent>(zone.Bot).LocalPosition}");
            Assert.That(store.Collected, Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public void ClustersOutrankSingleItemsAndBlockedDestinationsAreSkipped()
    {
        var zone = new LostFoundZoneComponent();
        var near = new Vector2i(1, 0);
        var far = new Vector2i(4, 0);
        var next = new Vector2i(5, 0);
        zone.Ready[near] = [default];
        zone.Ready[far] = [default];
        zone.Ready[next] = [default];
        Assert.That(LostFoundBotSystem.Destination(zone, Vector2i.Zero, TimeSpan.Zero), Is.EqualTo(far));
        zone.Retry[far] = zone.Retry[next] = TimeSpan.FromMinutes(1);
        Assert.That(LostFoundBotSystem.Destination(zone, Vector2i.Zero, TimeSpan.Zero), Is.EqualTo(near));
    }
}
