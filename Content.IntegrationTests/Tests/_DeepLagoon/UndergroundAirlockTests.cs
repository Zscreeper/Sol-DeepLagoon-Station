using System.IO;
using System.Linq;
using Content.Server.Access.Systems;
using Content.Server.Doors.Systems;
using Content.Server.Power.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Power;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class UndergroundAirlockTests
{
    [Test]
    public async Task MappingOnSavedGridFillsNewAirlocksAndPreservesExistingBoards()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var source = await pair.CreateTestMap(initialized: false);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            var loader = entities.System<MapLoaderSystem>();
            var containers = entities.System<SharedContainerSystem>();
            var doors = entities.System<DoorSystem>();
            var access = entities.System<AccessSystem>();
            string[] variants =
            [
                "AirlockUnderground",
                "AirlockUndergroundGlass",
                "AirlockHeavyUndergroundLocked",
                "AirlockShuttleUnderground",
            ];

            for (var x = 1; x <= variants.Length + 1; x++)
                maps.SetTile(source.Grid, new Vector2i(x, 0), source.Tile.Tile);
            entities.SpawnEntity("AirlockUnderground", source.GridCoords);
            maps.InitializeMap(source.MapId, unpause: false);
            using var saved = new StringWriter();
            Assert.That(loader.TrySaveGrid(source.Grid.Owner, saved), Is.True);
            entities.DeleteEntity(source.MapUid);

            // Same lifecycle as mapping a post-init grid, placing new doors, then running mapinit.
            var map = maps.CreateMap(out var id, runMapInit: false);
            using var reader = new StringReader(saved.ToString());
            Assert.That(loader.TryLoadGrid(id, reader, "saved-grid", out var loaded,
                new DeserializationOptions { StoreYamlUids = true }), Is.True);
            var grid = loaded.Value.Owner;
            Assert.That(entities.GetComponent<MetaDataComponent>(grid).EntityLifeStage,
                Is.EqualTo(EntityLifeStage.MapInitialized));
            var existing = maps.GetAnchoredEntities(loaded.Value, Vector2i.Zero).Single();
            var originalBoard = containers.GetContainer(existing, "board").ContainedEntities.Single();
            EntityCoordinates At(int x) => new(grid, x + 0.5f, 0.5f);
            var placed = variants.Select((proto, index) => entities.SpawnEntity(proto, At(index + 1))).ToArray();
            foreach (var door in placed)
                Assert.That(containers.GetContainer(door, "board").ContainedEntities, Is.Empty);

            maps.InitializeMap(id);
            Assert.That(containers.GetContainer(existing, "board").ContainedEntities, Is.EqualTo(new[] { originalBoard }));
            var user = entities.SpawnEntity("MobHuman", At(0));
            var card = entities.SpawnEntity("ContractorIDCard", At(0));
            Assert.That(entities.System<SharedHandsSystem>().TryPickup(user, card), Is.True);
            var live = entities.SpawnEntity("AirlockUnderground", At(variants.Length + 1));
            foreach (var door in placed.Append(live))
            {
                var name = entities.GetComponent<MetaDataComponent>(door).EntityPrototype.ID;
                var boards = containers.GetContainer(door, "board").ContainedEntities;
                Assert.That(boards, Has.Count.EqualTo(1), name);
                Assert.That(entities.GetComponent<MetaDataComponent>(boards[0]).EntityPrototype.ID,
                    Is.EqualTo("DoorElectronicsUnderground"), name);
                var power = new PowerChangedEvent(true, entities.GetComponent<ApcPowerReceiverComponent>(door).Load);
                entities.EventBus.RaiseLocalEvent(door, ref power);
                Assert.That(access.TrySetTags(card, []), Is.True);
                Assert.That(doors.TryOpen(door, user: user, quiet: true), Is.False, name);
                Assert.That(access.TrySetTags(card, ["Underground"]), Is.True);
                Assert.That(doors.TryOpen(door, user: user), Is.True, name);
                Assert.That(entities.GetComponent<DoorComponent>(door).State, Is.EqualTo(DoorState.Opening), name);
            }
            entities.DeleteEntity(map);
        });
        await pair.CleanReturnAsync();
    }
}
