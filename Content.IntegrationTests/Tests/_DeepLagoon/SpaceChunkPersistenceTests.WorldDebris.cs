using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Performance;
using Content.Server.Gatherable;
using Content.Server.Worldgen.Systems.Debris;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Storage;
using Robust.Server.Physics;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class SpaceChunkPersistenceTests
{
    [Test]
    public async Task WorldDebrisCountsOnlyGeneratedRockAndAcceleratesAtTenPercent()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var cleanup = em.System<WorldDebrisCleanupSystem>();
            em.AddComponent<WorldgenAsteroidComponent>(map.Grid);
            cleanup.Register(map.Grid);
            var cargo = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            var rocks = new EntityUid[10];
            for (var i = 0; i < rocks.Length; i++)
            {
                maps.SetTile(map.Grid, new Vector2i(i, 0), map.Tile.Tile);
                rocks[i] = em.SpawnAttachedTo("WallRock", new EntityCoordinates(map.Grid, i + .5f, .5f));
            }
            cleanup.RegisterGenerated(map.Grid, [cargo]);
            var state = em.GetComponent<WorldDebrisCleanupComponent>(map.Grid);
            Assert.That(state.OriginalRocks, Is.EqualTo(10));
            Assert.That(em.HasComponent<WorldDebrisStockComponent>(cargo), Is.False);
            Assert.That(cleanup.WasMined(map.Grid), Is.False);
            for (var i = 0; i < 9; i++)
            {
                em.System<GatherableSystem>().Gather(rocks[i]);
                Assert.That(cleanup.WasMined(map.Grid), Is.True);
                Assert.That(cleanup.Due(map.Grid, state) - state.LastActivity,
                    Is.EqualTo(TimeSpan.FromMinutes(i == 8 ? 5 : 15)));
            }
        });
    }

    [TestCase(10)]
    [TestCase(11)]
    public async Task WorldDebrisSplitKeepsOriginAndProtectsCargoOnSmallPieces(int tiles)
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var cleanup = em.System<WorldDebrisCleanupSystem>();
            em.AddComponent<WorldgenWreckComponent>(map.Grid);
            cleanup.Register(map.Grid);
            var part = maps.CreateGridEntity(map.MapId);
            for (var i = 0; i < tiles; i++) maps.SetTile(part, new Vector2i(i, 0), map.Tile.Tile);
            var split = new PostGridSplitEvent(map.Grid.Owner, part.Owner);
            em.EventBus.RaiseLocalEvent(map.Grid.Owner, ref split);
            var piece = em.GetComponent<WorldDebrisCleanupComponent>(part);
            Assert.That(piece.Origin, Is.EqualTo(em.GetComponent<WorldDebrisCleanupComponent>(map.Grid).Origin));
            Assert.That(em.HasComponent<WorldgenWreckComponent>(part), Is.False);
            Assert.That(cleanup.Due(part, piece) - piece.LastActivity, Is.EqualTo(TimeSpan.FromMinutes(tiles <= 10 ? 5 : 15)));
            var bag = em.SpawnAttachedTo("ClothingBackpack", new EntityCoordinates(part, .5f, .5f));
            Assert.That(cleanup.SafeBranch(part, bag, []), Is.EqualTo(tiles > 10));
        });
    }

    [Test]
    public async Task WorldDebrisWreckSeparatesUnknownCargoBeforeRetirement()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        EntityUid item = default;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var cleanup = em.System<WorldDebrisCleanupSystem>();
            em.AddComponent<WorldgenWreckComponent>(map.Grid);
            var original = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            cleanup.Register(map.Grid);
            item = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            var state = em.GetComponent<WorldDebrisCleanupComponent>(map.Grid);
            Assert.That(cleanup.SafeBranch(map.Grid, original), Is.True);
            Assert.That(cleanup.SafeBranch(map.Grid, item), Is.False);
            Assert.That(cleanup.CanContinue(map.Grid), Is.False);
            state.LastActivity -= TimeSpan.FromMinutes(16);
            Assert.That(cleanup.CanContinue(map.Grid), Is.True);
            Assert.That(em.System<StagedMapDeletionSystem>().QueueGridCleanup(map.Grid), Is.True);
        });
        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            Assert.That(em.EntityExists(map.Grid), Is.False);
            Assert.That(em.EntityExists(item), Is.True);
            Assert.That(em.GetComponent<TransformComponent>(item).ParentUid, Is.EqualTo(map.MapUid));
        });
    }

    [Test]
    public async Task WorldDebrisClaimingGeneratedBagProtectsReturnedContentsAndRenewsWreck()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var cleanup = em.System<WorldDebrisCleanupSystem>();
            var containers = em.System<SharedContainerSystem>();
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var loot = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            var storage = em.GetComponent<StorageComponent>(bag).Container;
            Assert.That(containers.Insert(loot, storage), Is.True);
            em.AddComponent<WorldgenWreckComponent>(map.Grid);
            cleanup.Register(map.Grid);
            var state = em.GetComponent<WorldDebrisCleanupComponent>(map.Grid);
            state.LastActivity -= TimeSpan.FromMinutes(16);
            Assert.That(cleanup.SafeBranch(map.Grid, bag), Is.True);
            var human = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryPickup(human, bag), Is.True);
            Assert.That(containers.Remove(loot, storage, destination: map.GridCoords), Is.True);
            Assert.That(cleanup.SafeBranch(map.Grid, loot), Is.False);
            Assert.That(cleanup.SafeBranch(map.Grid, loot, []), Is.True);
            Assert.That(state.LastActivity, Is.EqualTo(pair.Server.ResolveDependency<IGameTiming>().CurTime));
        });
    }

    [Test]
    public async Task WorldDebrisAutomaticPassRejectsAnchoredDepositsAndResumesAfterRemoval()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        EntityUid deposit = default;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            em.AddComponent<WorldgenWreckComponent>(map.Grid);
            em.System<WorldDebrisCleanupSystem>().Register(map.Grid);
            var state = em.GetComponent<WorldDebrisCleanupComponent>(map.Grid);
            state.LastActivity -= TimeSpan.FromMinutes(16);
            deposit = em.SpawnAttachedTo("WallSolid", map.GridCoords);
            Assert.That(em.GetComponent<TransformComponent>(deposit).Anchored, Is.True);
        });
        await pair.RunTicksSync(52);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            Assert.That(em.EntityExists(deposit), Is.True);
            Assert.That(em.GetComponent<WorldDebrisCleanupComponent>(map.Grid).Blocked, Is.EqualTo("protected_cargo"));
            em.DeleteEntity(deposit);
        });
        await pair.RunTicksSync(60);
        await pair.Server.WaitAssertion(() => Assert.That(pair.Server.EntMan.EntityExists(map.Grid), Is.False));
    }

    [Test]
    public async Task WorldDebrisFlybyBlocksWithoutRenewingAndReturnCancelsQueuedRemoval()
    {
        await using var pair = await StartHarness();
        var map = await pair.CreateTestMap();
        EntityUid ship = default;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var cleanup = em.System<WorldDebrisCleanupSystem>();
            em.AddComponent<WorldgenAsteroidComponent>(map.Grid);
            cleanup.Register(map.Grid);
            var state = em.GetComponent<WorldDebrisCleanupComponent>(map.Grid);
            state.LastActivity -= TimeSpan.FromMinutes(16);
            var last = state.LastActivity;
            var maps = em.System<SharedMapSystem>();
            var hull = maps.CreateGridEntity(map.MapId);
            ship = hull.Owner;
            maps.SetTile(hull, Vector2i.Zero, map.Tile.Tile);
            em.EnsureComponent<ShipOwnershipComponent>(ship);
            var transform = em.System<SharedTransformSystem>();
            transform.SetCoordinates(ship, new EntityCoordinates(map.MapUid, new Vector2(129, 0)));
            Assert.That(cleanup.CanContinue(map.Grid), Is.False);
            Assert.That(state.ClearAfter, Is.GreaterThanOrEqualTo(pair.Server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromSeconds(30)));
            Assert.That(state.LastActivity, Is.EqualTo(last));
            transform.SetCoordinates(ship, new EntityCoordinates(map.MapUid, new Vector2(400, 0)));
        });
        await pair.RunTicksSync(2);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var state = em.GetComponent<WorldDebrisCleanupComponent>(map.Grid);
            var cleanup = em.System<WorldDebrisCleanupSystem>();
            Assert.That(cleanup.CanContinue(map.Grid), Is.False);
            state.ClearAfter = TimeSpan.Zero;
            Assert.That(cleanup.CanContinue(map.Grid), Is.True);
            Assert.That(em.System<StagedMapDeletionSystem>().QueueGridCleanup(map.Grid), Is.True);
            em.System<SharedTransformSystem>().SetCoordinates(ship, new EntityCoordinates(map.MapUid, new Vector2(50, 0)));
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(pair.Server.EntMan.EntityExists(map.Grid), Is.True);
            Assert.That(pair.Server.EntMan.System<StagedMapDeletionSystem>().IsPending(map.Grid), Is.False);
        });
    }
}
