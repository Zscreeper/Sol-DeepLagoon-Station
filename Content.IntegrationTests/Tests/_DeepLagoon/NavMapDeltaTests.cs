using System;
using System.Collections.Generic;
using System.Linq;
using Content.Shared.Pinpointer;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class NavMapDeltaTests
{
    [Test]
    public async Task ClientsWithDifferentBaselinesConvergeAfterEditsRemovalAndRecreation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        var timing = pair.Server.ResolveDependency<IGameTiming>();
        NavMapComponent nav = null;
        IComponentState older = null, newer = null, olderDelta = null, newerDelta = null, previousDelta = null;
        Dictionary<Vector2i, int[]> expected = null;
        GameTick firstEdit = default;
        IComponentState Read(GameTick from) => entities.GetComponentState(entities.EventBus, nav, null, from);
        void SetTile(int x, int y, Tile tile) =>
            entities.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, y), tile);

        await pair.Server.WaitAssertion(() =>
        {
            nav = entities.EnsureComponent<NavMapComponent>(map.Grid);
            for (var x = -1; x <= 24; x++)
                SetTile(x, 0, map.Tile.Tile);
            older = States.CopyFull(Read(nav.CreationTick));
            States.AssertDelta(Read(nav.CreationTick + 1), nav, nav.CreationTick + 1);
        });
        await pair.RunTicksSync(2);
        await pair.Server.WaitAssertion(() =>
        {
            firstEdit = timing.CurTick;
            SetTile(0, 1, map.Tile.Tile);
            SetTile(16, 1, map.Tile.Tile);
            SetTile(24, 0, Tile.Empty);
            previousDelta = Read(firstEdit);
            States.AssertDelta(previousDelta, nav, firstEdit);
            Assert.That(States.Keys(previousDelta), Does.Not.Contain(new Vector2i(3, 0)));
            newer = States.CopyFull(Read(GameTick.Zero));
        });
        await pair.RunTicksSync(2);
        await pair.Server.WaitAssertion(() =>
        {
            var secondEdit = timing.CurTick;
            SetTile(24, 0, map.Tile.Tile); // Recreate a coordinate absent from the newer client's baseline.
            SetTile(-1, 0, Tile.Empty);
            SetTile(8, 1, map.Tile.Tile);
            for (var y = 2; y <= 8; y++)
                SetTile(0, y, map.Tile.Tile);

            newerDelta = Read(secondEdit);
            olderDelta = Read(firstEdit); // Request the older baseline after the newer one.
            States.AssertDelta(olderDelta, nav, firstEdit);
            States.AssertDelta(newerDelta, nav, secondEdit);
            Assert.That(States.ModifiedKeys(olderDelta), Does.Contain(new Vector2i(2, 0)));
            Assert.That(States.ModifiedKeys(newerDelta), Does.Not.Contain(new Vector2i(2, 0)));
            States.AssertDelta(Read(secondEdit + 1), nav, secondEdit + 1);
            Assert.That(States.Keys(previousDelta), Does.Not.Contain(new Vector2i(3, 0)));
            expected = nav.Chunks.ToDictionary(x => x.Key, x => x.Value.TileData.ToArray());
            States.AssertReconstruction(older, olderDelta, expected);
            States.AssertReconstruction(newer, newerDelta, expected);
        });

        // Feed both client histories through the same component handler used for network updates.
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            foreach (var (baseline, delta) in new[] { (older, olderDelta), (newer, newerDelta) })
            {
                var uid = client.SpawnEntity(null, map.CGridCoords);
                var comp = client.AddComponent<NavMapComponent>(uid);
                foreach (var state in new[] { baseline, delta })
                {
                    var ev = new ComponentHandleState(state, null);
                    client.EventBus.RaiseComponentEvent(uid, comp, ref ev);
                }
                Assert.That(comp.Chunks.ToDictionary(x => x.Key, x => x.Value.TileData), Is.EqualTo(expected));
                client.DeleteEntity(uid);
            }
        });
        await pair.Server.WaitPost(() => entities.DeleteEntity(map.MapUid));
        await pair.CleanReturnAsync();
    }

    private abstract class States : SharedNavMapSystem
    {
        public static HashSet<Vector2i> Keys(IComponentState state) => ((NavMapDeltaState) state).AllChunks;
        public static IEnumerable<Vector2i> ModifiedKeys(IComponentState state) => ((NavMapDeltaState) state).ModifiedChunks.Keys;

        public static IComponentState CopyFull(IComponentState state)
        {
            var full = (NavMapState) state;
            return new NavMapState(full.Chunks.ToDictionary(x => x.Key, x => x.Value.ToArray()),
                new(full.Beacons), new(full.Regions));
        }

        public static void AssertDelta(IComponentState state, NavMapComponent nav, GameTick from)
        {
            var delta = (NavMapDeltaState) state;
            Assert.That(delta.AllChunks, Is.EquivalentTo(nav.Chunks.Keys));
            Assert.That(delta.ModifiedChunks, Is.EqualTo(nav.Chunks.Where(x => x.Value.LastUpdate >= from)
                .ToDictionary(x => x.Key, x => x.Value.TileData)));
        }

        public static void AssertReconstruction(IComponentState baseline, IComponentState state, Dictionary<Vector2i, int[]> expected)
        {
            var full = (NavMapState) baseline;
            var original = (NavMapState) CopyFull(full);
            var delta = (NavMapDeltaState) state;
            var result = delta.CreateNewFullState(full);
            Assert.That(result.Chunks, Is.EqualTo(expected));
            Assert.That(full.Chunks, Is.EqualTo(original.Chunks));
            foreach (var (key, data) in result.Chunks)
            {
                if (full.Chunks.TryGetValue(key, out var previous))
                    Assert.That(data, Is.Not.SameAs(previous));
                if (delta.ModifiedChunks.TryGetValue(key, out var changed))
                    Assert.That(data, Is.Not.SameAs(changed));
            }

            delta.ApplyToFullState(original);
            Assert.That(original.Chunks, Is.EqualTo(expected));
        }
    }
}
