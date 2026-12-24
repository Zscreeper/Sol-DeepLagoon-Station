using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.Mining;
using Content.Server._Mono.Drill;
using Content.Shared._DeepLagoon.Mining;
using Content.Shared.Damage;
using Content.Shared.Maps;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class DrillSiteProtectionTests
{
    [Test]
    public async Task ShipDrillsOnOneGridSpreadCutsAcrossTicks()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var xform = em.System<SharedTransformSystem>();
            var asteroid = maps.CreateGridEntity(map.MapId);
            xform.SetWorldPosition(asteroid, xform.GetWorldPosition(map.Grid.Owner));
            const int count = 8;
            for (var x = 0; x < count; x++)
            {
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
                maps.SetTile(asteroid, new Vector2i(x, 2), map.Tile.Tile);
                maps.SetTile(asteroid, new Vector2i(x, 1), map.Tile.Tile);
                var drill = em.SpawnEntity(null, new EntityCoordinates(map.Grid, new Vector2(x + .5f, .5f)));
                var comp = em.AddComponent<ShipDrillComponent>(drill);
                comp.TileWhitelist = null;
                comp.DrillSize = Vector2.One;
            }

            var sawPartialCut = false;
            var remaining = count;
            for (var tick = 0; tick < 25 && remaining > 0; tick++)
            {
                em.System<ShipDrillSystem>().Update(1f / 30f);
                remaining = 0;
                for (var x = 0; x < count; x++)
                {
                    if (!maps.GetTileRef(asteroid, asteroid.Comp, new Vector2i(x, 1)).Tile.IsEmpty)
                        remaining++;
                }
                sawPartialCut |= remaining is > 0 and < count;
            }
            Assert.That(sawPartialCut, Is.True);
            Assert.That(remaining, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OverdueDrillsRecheckTargetsAndFinishWithinTwoTicks()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var transforms = em.System<SharedTransformSystem>();
            var system = em.System<ShipDrillSystem>();
            // The test server may already be partway through a cycle. Finish it
            // before spawning any drills so all eight deadlines fall on one update.
            system.Update(.25f);
            system.Update(0f);
            system.WorkBudget = TimeSpan.Zero; // Deterministic exhaustion after one pass.
            var rock = maps.CreateGridEntity(map.MapId);
            transforms.SetWorldPosition(rock, transforms.GetWorldPosition(map.Grid.Owner));
            var drills = new EntityUid[8];
            // Keep the drill deck separate from the rock. Moving the head onto
            // an overlapping rock can reparent it, making that rock its own grid.
            for (var x = 0; x < drills.Length * 2; x++)
            {
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
                maps.SetTile(rock, new Vector2i(x, 2), map.Tile.Tile);
                maps.SetTile(rock, new Vector2i(x, 1), map.Tile.Tile);
            }
            for (var x = 0; x < drills.Length; x++)
            {
                drills[x] = em.SpawnAttachedTo(null, new EntityCoordinates(map.Grid, x + .5f, .5f));
                var comp = em.AddComponent<ShipDrillComponent>(drills[x]);
                comp.TileWhitelist = null;
                comp.DrillSize = Vector2.One;
            }

            bool Cut(int x) => maps.GetTileRef(rock, rock.Comp, new Vector2i(x, 1)).Tile.IsEmpty;
            system.Update(.25f);
            system.Update(.25f);
            var waiting = Enumerable.Range(0, drills.Length).Where(x => !Cut(x)).ToArray();
            Assert.That(waiting.Length, Is.EqualTo(7));
            em.DeleteEntity(drills[waiting[0]]);
            foreach (var x in waiting.Skip(1))
                transforms.SetCoordinates(drills[x], new EntityCoordinates(map.Grid, x + drills.Length + .5f, .5f));

            system.Update(0f);
            Assert.That(waiting.Count(x => Cut(x + drills.Length)), Is.EqualTo(1));
            system.Update(0f);
            Assert.That(waiting.Any(Cut), Is.False);
            Assert.That(Cut(waiting[0] + drills.Length), Is.False);
            Assert.That(waiting.Skip(1).All(x => Cut(x + drills.Length)), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DrillsSkipRetiredVeinsAndOnlyGatherLiveOreOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var system = em.System<ShipDrillSystem>();
            var a = em.SpawnAttachedTo(null, map.GridCoords);
            var b = em.SpawnAttachedTo(null, map.GridCoords);
            var retired = em.SpawnAttachedTo("AsteroidRockTin", map.GridCoords);
            var live = em.SpawnAttachedTo("AsteroidRockTin", map.GridCoords);
            int Ore() => em.EntityQuery<StackComponent, TransformComponent>()
                .Where(p => p.Item2.GridUid == map.Grid.Owner && p.Item1.StackTypeId.Id == "SteelOre")
                .Sum(p => p.Item1.Count);
            em.QueueDeleteEntity(retired);
            system.DrillGatherable(retired, a);
            Assert.That(Ore(), Is.Zero);
            system.DrillGatherable(live, a);
            var mined = Ore();
            Assert.That(mined, Is.Positive);
            system.DrillGatherable(live, b);
            Assert.That(Ore(), Is.EqualTo(mined));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShipDrillRemovesOnlyEligibleTilesAcrossOneCut()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var xform = em.System<SharedTransformSystem>();
            var system = em.System<ShipDrillSystem>();
            var asteroid = maps.CreateGridEntity(map.MapId);
            xform.SetWorldPosition(asteroid, xform.GetWorldPosition(map.Grid.Owner));
            maps.SetTile(map.Grid, Vector2i.Zero, map.Tile.Tile);
            var drill = em.SpawnEntity(null, new EntityCoordinates(map.Grid, new Vector2(.5f)));
            var comp = em.AddComponent<ShipDrillComponent>(drill);
            comp.DrillSize = new Vector2(4, 2);
            var left = new Vector2i(-1, 1);
            var middle = new Vector2i(0, 1);
            var right = new Vector2i(1, 1);
            maps.SetTiles(asteroid, [(left, map.Tile.Tile), (middle, map.Tile.Tile), (right, map.Tile.Tile)]);
            em.SpawnEntity("AirlockShuttle", new EntityCoordinates(asteroid, new Vector2(.5f, 1.5f)));

            void Cut()
            {
                system.Update(.25f);
                system.Update(0f);
            }

            comp.TileWhitelist = [];
            Cut();
            Assert.That(maps.GetTileRef(asteroid, asteroid.Comp, left).Tile, Is.EqualTo(map.Tile.Tile));
            comp.TileWhitelist = null;
            Cut();
            Assert.That(maps.GetTileRef(asteroid, asteroid.Comp, left).Tile.IsEmpty, Is.True);
            Assert.That(maps.GetTileRef(asteroid, asteroid.Comp, right).Tile.IsEmpty, Is.True);
            Assert.That(maps.GetTileRef(asteroid, asteroid.Comp, middle).Tile, Is.EqualTo(map.Tile.Tile));
            Assert.That(maps.GetTileRef(map.Grid, map.Grid.Comp, Vector2i.Zero).Tile, Is.EqualTo(map.Tile.Tile));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PermanentDrillsKeepTheirFloorAndGridButCanStillTakeDamage()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var map = await pair.CreateTestMap();
        EntityUid drill = default, ship = default;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            map.Grid.Comp.CanSplit = true;
            em.AddComponent<DrillSiteEquipmentProtectionComponent>(map.Grid);
            for (var x = -2; x <= 2; x++) for (var y = -2; y <= 2; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            drill = em.SpawnEntity("StationLaserDrill", new EntityCoordinates(map.Grid, new Vector2(.5f)));
            Assert.That(em.HasComponent<FixedDrillComponent>(drill), Is.True);
            Assert.That(map.Grid.Comp.CanSplit, Is.False);
            var tile = maps.GetTileRef(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero);
            Assert.That(em.System<TileSystem>().CanDeconstructTile(tile), Is.False);
            Assert.That(em.System<TileSystem>().DeconstructTile(tile), Is.False);
            var user = em.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new Vector2(1.5f, .5f)));
            var floorTiles = em.SpawnEntity("FloorTileItemSteel", new EntityCoordinates(map.Grid, new Vector2(1.5f, .5f)));
            var count = em.GetComponent<StackComponent>(floorTiles).Count;
            var placement = new AfterInteractEvent(user, floorTiles, drill, new EntityCoordinates(map.Grid, new Vector2(.5f)), true);
            em.EventBus.RaiseLocalEvent(floorTiles, placement);
            Assert.That(placement.Handled, Is.True);
            Assert.That(em.GetComponent<StackComponent>(floorTiles).Count, Is.EqualTo(count), "Rejected floor replacement must not consume materials");
            maps.SetTile(map.Grid, Vector2i.Zero, Tile.Empty);
            Assert.That(maps.GetTileRef(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero).Tile, Is.EqualTo(map.Tile.Tile));
            Assert.That(em.GetComponent<TransformComponent>(drill).Anchored, Is.True);
            var removal = new System.Collections.Generic.List<(Vector2i GridIndices, Tile Tile)>();
            for (var x = -2; x <= 2; x++) for (var y = -2; y <= 2; y++) removal.Add((new Vector2i(x, y), Tile.Empty));
            maps.SetTiles(map.Grid, removal);
            maps.SetTile(map.Grid, Vector2i.Zero, Tile.Empty);
            Assert.That(maps.GetTileRef(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero).Tile, Is.EqualTo(map.Tile.Tile),
                "Bulk floor destruction and removal of the last remaining tile must retain the drill's support");
            foreach (var offset in new[] { new Vector2i(1, 0), new(-1, 0), new(0, 1), new(0, -1) })
                maps.SetTile(map.Grid, offset, Tile.Empty);
            var other = maps.CreateGridEntity(map.MapId);
            maps.SetTile(other, Vector2i.Zero, map.Tile.Tile);
            ship = other.Owner;
            em.System<SharedTransformSystem>().Unanchor(drill);
            em.System<SharedTransformSystem>().SetCoordinates(drill, new EntityCoordinates(ship, new Vector2(.5f)));
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var transform = em.GetComponent<TransformComponent>(drill);
            Assert.That(transform.GridUid, Is.EqualTo(map.Grid.Owner), "Moving a legacy drill must not discard its original site binding");
            Assert.That(transform.Anchored, Is.True);
            Assert.That(em.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(ship).CanSplit, Is.True);
            Assert.That(em.HasComponent<FixedDrillFloorComponent>(ship), Is.False);
            var before = em.GetComponent<DamageableComponent>(drill).TotalDamage;
            var damage = new DamageSpecifier();
            damage.DamageDict.Add("Blunt", 1);
            em.System<DamageableSystem>().TryChangeDamage(drill, damage, ignoreResistances: true);
            Assert.That(em.GetComponent<DamageableComponent>(drill).TotalDamage, Is.GreaterThan(before));
            em.DeleteEntity(drill);
            Assert.That(map.Grid.Comp.CanSplit, Is.True);
            var tile = em.System<SharedMapSystem>().GetTileRef(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero);
            Assert.That(em.System<TileSystem>().CanDeconstructTile(tile), Is.True, "Destroying the drill releases its floor protection");
        });
        await pair.CleanReturnAsync();
    }
}
