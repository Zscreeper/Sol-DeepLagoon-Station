using System.IO;
using System.Linq;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Server.Stack;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Lathe;
using Content.Shared.Research.Prototypes;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ItemHistoryTests
{
    [Test]
    public void MergedRecipeBatchPreservesBuyerRangesAndUnknownPrefix()
    {
        var orders = new ItemCraftOrders();
        var machine = new LatheComponent();
        var batch = new LatheRecipeBatch(new LatheRecipePrototype(), 0, 5, null);
        var first = new ItemCraftOrder(new EntityUid(21), Guid.NewGuid(), 100);
        var second = new ItemCraftOrder(new EntityUid(22), Guid.NewGuid(), 101);
        orders.Add(batch, 3, first);
        batch.ItemsRequested += 2;
        orders.Add(batch, 2, second);
        foreach (var expected in new ItemCraftOrder[] { default, default, first, first, first, second, second })
        {
            Assert.That(orders.Start(machine, batch), Is.EqualTo(expected));
            batch.ItemsPrinted++;
            Assert.That(orders.Finish(machine), Is.EqualTo(expected));
            Assert.That(orders.Finish(machine), Is.EqualTo(default(ItemCraftOrder)));
        }
    }

    [Test]
    public async Task HandsStorageAndStackEventsReachArchiveWithoutStagingCopies()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var directory = Directory.CreateTempSubdirectory("DL-item-history-");
        EntityUid body = default, bag = default, original = default, restored = default, preview = default;
        EntityUid donor = default, split = default, recipient = default;
        TraceArchive archive = null;
        try
        {
            await server.WaitAssertion(() =>
            {
                var em = server.EntMan;
                var trace = em.System<ReconstructionSystem>();
                Assert.That(trace.Journal, Is.Null);
                trace.StartRecording(directory.FullName, 37, () => true);
                archive = trace.Journal;
                var hands = em.System<SharedHandsSystem>();
                var items = em.System<ItemHistorySystem>();
                var containers = em.System<SharedContainerSystem>();
                var pos = map.GridCoords;
                body = em.SpawnAttachedTo("MobHuman", pos);
                bag = em.SpawnAttachedTo("ClothingBackpack", pos);
                original = em.SpawnAttachedTo("Pen", pos);
                Assert.That(em.System<InventorySystem>().TryEquip(body, bag, "back", force: true), Is.True);
                Assert.That(hands.TryPickup(body, original), Is.True);
                Assert.That(hands.TryDrop(body, original), Is.True);
                var storage = em.GetComponent<StorageComponent>(bag).Container;
                Assert.That(containers.Insert(original, storage), Is.True);
                var key = Guid.NewGuid();
                var manifest = items.BeginManifest();
                items.Remember(manifest, 7, original);
                items.Stored(key, manifest, "тест", original, body);
                em.DeleteEntity(original);

                var staging = em.System<SharedMapSystem>().CreateMap(out _, runMapInit: false);
                em.EnsureComponent<ItemStagingComponent>(staging);
                preview = em.SpawnAttachedTo("Pen", new EntityCoordinates(staging, 1, 1));
                restored = em.SpawnAttachedTo("Pen", new EntityCoordinates(staging, 2, 1));
                em.EnsureComponent<YamlUidComponent>(restored).Uid = 7;
                em.System<SharedTransformSystem>().SetCoordinates(restored, pos);
                items.Published(key, "тест", restored, new[] { restored }, body);
                Assert.That(containers.Insert(restored, storage), Is.True);
                em.DeleteEntity(staging);

                var stacks = em.System<StackSystem>();
                donor = em.SpawnAttachedTo("SpaceCash", pos);
                recipient = em.SpawnAttachedTo("SpaceCash", pos);
                stacks.SetCount(donor, 100);
                stacks.SetCount(recipient, 10);
                var part = stacks.Split(donor, 25, pos);
                Assert.That(part, Is.Not.Null);
                split = part.Value;
                Assert.That(stacks.TryAdd(split, recipient), Is.True);
            });
            await server.WaitPost(() => server.EntMan.System<ReconstructionSystem>().StopRecording());
            await archive.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.That(archive.Fault, Is.Empty);
            var reader = new TraceReader(directory.FullName);
            TraceFrame Select(EntityUid uid) => reader.Read(new TraceRequest(TraceAction.History) { Round = 37, Selected = (int)uid });
            var item = Select(restored);
            Assert.That(item.Events.Any(e => e.Kind == TraceKind.Pickup && e.Subject == (int)original && e.Actor == (int)body), Is.True);
            Assert.That(item.Events.Any(e => e.Kind == TraceKind.Drop && e.Subject == (int)original), Is.True);
            Assert.That(item.Events.Any(e => e.Kind == TraceKind.Alias && e.Target == (int)original), Is.True);
            Assert.That(item.Events.Any(e => e.Kind == TraceKind.Insert && e.Target == (int)bag), Is.True);
            Assert.That(Select(preview).Events, Is.Empty);
            Assert.That(Select(body).InventoryIds, Does.Contain((int)restored));
            Assert.That(Select(body).InventoryIds, Does.Not.Contain((int)original));
            var branch = Select(split);
            Assert.That(branch.Events.Any(e => e.Kind == TraceKind.Split && e.Source == (int)donor), Is.True);
            Assert.That(branch.Events.Any(e => e.Kind == TraceKind.Merge && e.Subject == (int)recipient), Is.True);
            Assert.That(Select(recipient).Inventory.Single(), Does.Contain("×35"));
        }
        finally
        {
            if (archive != null)
            {
                await server.WaitPost(() =>
                {
                    var trace = server.EntMan.System<ReconstructionSystem>();
                    if (trace.Journal == archive) trace.StopRecording();
                });
                await archive.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            }
            directory.Delete(recursive: true);
        }
        await pair.CleanReturnAsync();
    }
}
