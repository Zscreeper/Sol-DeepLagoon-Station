using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Server.Database;
using Content.Server.PowerCell;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._WF.SafetyDepositBox;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.PowerCell.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Storage;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._WF.SafetyDepositBox.Components;
using Moq;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class SafetyDepositBoxTests
{
    [TestPrototypes]
    private const string ItemPrototypes = """
        - type: entity
          parent: BaseItem
          id: DepositTestUnsavableItem
          save: false
        """;

    [Test]
    public async Task DeviceContentsFollowTheirOwnItemUntilTheBoxIsWithdrawn()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
            var terminal = entities.SpawnEntity("SafetyDepositConsole", map.GridCoords);
            var console = entities.GetComponent<SafetyDepositConsoleComponent>(terminal);
            var deposits = entities.System<SafetyDepositBoxSystem>();
            var storageSystem = entities.System<SharedStorageSystem>();
            var slots = entities.System<ItemSlotsSystem>();
            var cameras = entities.System<DigitalCameraSystem>();
            var cells = entities.System<PowerCellSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var tasks = server.ResolveDependency<ITaskManager>();
            var database = server.ResolveDependency<IServerDbManager>();
            var cfg = server.ResolveDependency<IConfigurationManager>();
            var owner = pair.Player!.UserId.UserId;
            var record = Complete(tasks, database.PurchaseSafetyDepositBox(owner, 0, "Test owner", "SafetyDepositBoxLarge"));
            Assert.That(Complete(tasks, database.ClearSafetyDepositBoxItems(record.BoxId, 1)), Is.True);
            var box = entities.SpawnEntity("SafetyDepositBoxLarge", map.GridCoords);
            var storage = entities.GetComponent<StorageComponent>(box);
            var guestBookmarks = (Dictionary<EntityUid, SortedSet<string>>) typeof(DigitalCameraSystem)
                .GetField("_guestBookmarks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cameras)!;
            var dirtyCamera = entities.SpawnAttachedTo("DLPhotoCamera", map.GridCoords);
            var solutions = entities.System<SharedSolutionContainerSystem>();
            Assert.That(cells.TryGetBatteryFromSlot(dirtyCamera, out var cell, out _), Is.True);
            Assert.That(solutions.TryGetSolution(cell!.Value, "battery", out var reservoir), Is.True);
            Assert.That(solutions.TryAddReagent(reservoir!.Value, "Water", 1), Is.True);
            Assert.That(storageSystem.Insert(box, dirtyCamera, out _, storageComp: storage, playSound: false), Is.False);
            entities.DeleteEntity(dirtyCamera);

            var laptop = entities.SpawnAttachedTo("DLLagoonLaptop", map.GridCoords);
            entities.EventBus.RaiseLocalEvent(laptop, new ActivateInWorldEvent(actor, laptop, true));
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.True);
            ui.RaiseUiMessage(laptop, DigitalCameraUiKey.Key,
                new LagoonNoteCommandMessage(LagoonNoteAction.Create, 1, 0, "Эскиз", "Строка 1\n画 🎨") { Actor = actor });
            ui.RaiseUiMessage(laptop, DigitalCameraUiKey.Key,
                new LagoonBrowserCommandMessage(new LagoonBrowserCommand(LagoonBrowserAction.Add, LagoonBrowserPage.News))
                    { Actor = actor });
            guestBookmarks[laptop] = new SortedSet<string>(StringComparer.Ordinal) { "golf" };
            Assert.That(cameras.GetNotes(laptop), Has.Length.EqualTo(1));
            Assert.That(cameras.GetBrowserBookmarks(laptop), Is.EqualTo(new[] { LagoonBrowserPage.News }));
            Assert.That(storageSystem.Insert(box, laptop, out _, storageComp: storage, playSound: false), Is.False);
            Assert.That(cameras.TrySetLaptopLid(laptop, actor, false), Is.True);

            var expected = new Dictionary<string, (byte[] Bytes, float? Charge)>();
            var source = new ArtworkCredit(Guid.NewGuid(), new string('A', 64), "Рассвет", "Алиса");
            var art = ArtworkCredits.Attach([0xff, 0xd8, 0xff, 0xd9], [source]);
            var visibility = (ArtworkVisibility) typeof(DigitalCameraSystem)
                .GetField("_artVisibility", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cameras)!;
            visibility.Ready = true;
            void Add(string prototype, byte[] payload, bool video = false, bool emptySlot = false)
            {
                var item = prototype == "DLLagoonLaptop" ? laptop : entities.SpawnEntity(prototype, map.GridCoords);
                var gallery = entities.GetComponent<DigitalCameraGalleryComponent>(item);
                Assert.That(cameras.AddCapture((item, gallery), payload, video, video ? 1234 : 0,
                    payload == art, payload == art), Is.Positive);
                Assert.That(cells.TryUseCharge(item, 42.5f), Is.True);
                Assert.That(cells.TryGetBatteryFromSlot(item, out var battery), Is.True);
                if (emptySlot)
                {
                    var slot = entities.GetComponent<PowerCellSlotComponent>(item).CellSlotId;
                    Assert.That(slots.TryEject(item, slot, user: null, out _), Is.True);
                }
                expected.Add(prototype, (payload, emptySlot ? null : battery!.CurrentCharge));
                Assert.That(storageSystem.Insert(box, item, out _, storageComp: storage, playSound: false), Is.True, prototype);
            }

            Add("DLLagoonLaptop", art);
            Add("DLPhotoCamera", [1, 2, 3]);
            Add("DLVideoCamera", [5, 6, 8, 9], video: true, emptySlot: true);
            Add("DLDigitalCamera", [7, 6, 4, 9, 8], video: true);
            Assert.That(slots.TryInsert(terminal, console.BoxSlot, box, user: null), Is.True);
            var limit = cfg.GetCVar(SafetyDepositCVars.DeviceStorageGiB);
            try
            {
                cfg.SetCVar(SafetyDepositCVars.DeviceStorageGiB, 0);
                Complete(tasks, deposits.DepositBoxAsync(terminal, console, actor, box, record.BoxId, storage));
                Assert.That(console.BoxSlot.Item, Is.EqualTo(box));
                Assert.That(cameras.GetUsed(laptop), Is.EqualTo(art.Length));
                Assert.That(entities.HasComponent<DepositDeviceComponent>(laptop), Is.False);
                Assert.That(Complete(tasks, database.GetSafetyDepositBox(record.BoxId))!.Items, Is.Empty);
            }
            finally
            {
                cfg.SetCVar(SafetyDepositCVars.DeviceStorageGiB, limit);
            }

            Complete(tasks, deposits.DepositBoxAsync(terminal, console, actor, box, record.BoxId, storage));
            Assert.That(entities.EntityExists(box), Is.False);
            Assert.That(cameras.GetUsed(laptop), Is.Zero);
            Assert.That(cameras.GetNotes(laptop), Is.Empty);
            Assert.That(guestBookmarks.ContainsKey(laptop), Is.False);
            var stored = Complete(tasks, database.GetSafetyDepositBox(record.BoxId))!;
            Assert.That(stored.Items, Has.Count.EqualTo(expected.Count));
            foreach (var item in stored.Items)
            {
                Assert.That(item.Parts, Is.Empty);
                Assert.That(item.EntityData, Does.Not.Contain("Строка 1"));
                Assert.That(Complete(tasks, database.GetSafetyDepositParts(item.Id)), Has.Count.EqualTo(2));
            }

            typeof(DigitalCameraSystem).GetMethod("ResetRound", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cameras, null);
            cameras.HideArchivedArtwork(source.Work, source.Hash);
            void Withdraw(Guid user) => Complete(tasks, deposits.WithdrawBoxAsync(terminal, console, actor, user, 0, record.BoxId));
            Withdraw(Guid.NewGuid());
            Assert.That(Complete(tasks, database.GetSafetyDepositBox(record.BoxId))!.LastWithdrawn, Is.Null);
            // Simulate losing a file in transit after one item has already been staged.
            var damaged = new Mock<IServerDbManager>();
            damaged.Setup(d => d.GetSafetyDepositBox(record.BoxId, It.IsAny<CancellationToken>())).ReturnsAsync(stored);
            var reads = 0;
            damaged.Setup(d => d.GetSafetyDepositParts(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .Returns((int item, CancellationToken token) =>
                {
                    var parts = Complete(tasks, database.GetSafetyDepositParts(item, token));
                    if (++reads == 2)
                        parts.RemoveAt(1);
                    return Task.FromResult(parts);
                });
            var dependency = typeof(SafetyDepositBoxSystem).GetField("_dbManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
            try
            {
                dependency.SetValue(deposits, damaged.Object);
                Withdraw(owner);
            }
            finally
            {
                dependency.SetValue(deposits, database);
            }
            Assert.That(reads, Is.EqualTo(2));
            damaged.Verify(d => d.ClearSafetyDepositBoxItems(record.BoxId, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.That(entities.EntityQuery<SafetyDepositBoxComponent>(includePaused: true).Any(c => c.BoxId == record.BoxId), Is.False);
            Assert.That(entities.EntityQuery<SafetyDepositStoredComponent>(includePaused: true), Is.Empty);
            Withdraw(owner);
            Withdraw(owner);
            var issued = entities.EntityQuery<SafetyDepositBoxComponent>(includePaused: true)
                .Single(c => c.BoxId == record.BoxId);
            var restored = entities.GetComponent<StorageComponent>(issued.Owner).Container.ContainedEntities;
            Assert.That(restored, Has.Count.EqualTo(expected.Count));
            foreach (var item in restored)
            {
                var prototype = entities.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID;
                var entry = expected[prototype];
                Assert.That(entities.HasComponent<DepositDeviceComponent>(item), Is.False);
                Assert.That(cameras.GetUsed(item), Is.EqualTo(entry.Bytes.Length), prototype);
                Assert.That(cells.TryGetBatteryFromSlot(item, out var battery), Is.EqualTo(entry.Charge.HasValue), prototype);
                if (entry.Charge.HasValue)
                    Assert.That(battery!.CurrentCharge, Is.EqualTo(entry.Charge.Value).Within(0.01f), prototype);
                var parts = new List<SafetyDepositPart>();
                var marked = new List<EntityUid>();
                Assert.That(cameras.SnapshotDeposit(item, parts, marked), Is.True);
                entities.RemoveComponent<DepositDeviceComponent>(item);
                Assert.That(parts[1].Data, Is.EqualTo(entry.Bytes), prototype);
                if (prototype != "DLLagoonLaptop")
                {
                    var video = prototype != "DLPhotoCamera";
                    var file = cameras.GetFiles(item).Single();
                    Assert.That((file.Video, file.DurationMs), Is.EqualTo((video, video ? 1234 : 0)));
                    continue;
                }
                Assert.That(entities.GetComponent<LagoonLaptopComponent>(item).Open, Is.False);
                Assert.That(cameras.GetBrowserBookmarks(item), Is.EqualTo(new[] { LagoonBrowserPage.News }));
                Assert.That(guestBookmarks[item], Is.EqualTo(new[] { "golf" }));
                Assert.That(cameras.TryGetNote(item, cameras.GetNotes(item).Single().Id, out var title, out var body), Is.True);
                Assert.That((title, body), Is.EqualTo(("Эскиз", "Строка 1\n画 🎨")));
                Assert.That(ArtworkCredits.Read(parts[1].Data).Single(), Is.EqualTo(source));
                Assert.That(cameras.GetFiles(item), Is.Empty, "Artwork removed during storage must stay hidden.");
            }

            foreach (var item in stored.Items)
                Assert.That(Complete(tasks, database.GetSafetyDepositParts(item.Id)), Is.Empty);
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SerializationFailureLeavesTheOriginalBoxIntact()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var actor = entities.SpawnEntity("MobHumanDummy", map.GridCoords);
            var terminal = entities.SpawnEntity("SafetyDepositConsole", map.GridCoords);
            var console = entities.GetComponent<SafetyDepositConsoleComponent>(terminal);
            var box = entities.SpawnEntity("SafetyDepositBoxLarge", map.GridCoords);
            var storage = entities.GetComponent<StorageComponent>(box);
            var validItem = entities.SpawnEntity("Screwdriver", map.GridCoords);
            var unsavableItem = entities.SpawnEntity("DepositTestUnsavableItem", map.GridCoords);
            var storageSystem = entities.System<SharedStorageSystem>();
            var slotSystem = entities.System<ItemSlotsSystem>();
            var tasks = server.ResolveDependency<ITaskManager>();
            var database = server.ResolveDependency<IServerDbManager>();
            var owner = Guid.NewGuid();
            var record = Complete(tasks, database.PurchaseSafetyDepositBox(owner, 0, "Test owner", "SafetyDepositBoxLarge"));
            Assert.That(Complete(tasks, database.ClearSafetyDepositBoxItems(record.BoxId, 1)), Is.True);
            Assert.That(Complete(tasks, database.ClearSafetyDepositBoxItems(record.BoxId, 2)), Is.False);
            Assert.That(slotSystem.TryInsert(terminal, console.BoxSlot, box, user: null), Is.True);
            Assert.That(storageSystem.Insert(box, validItem, out _, storageComp: storage, playSound: false), Is.True);
            Assert.That(storageSystem.Insert(box, unsavableItem, out _, storageComp: storage, playSound: false), Is.True);

            var failureLevel = pair.ServerLogHandler.FailureLevel;
            try
            {
                pair.ServerLogHandler.FailureLevel = LogLevel.Fatal; // The serializer logs the intentional refusal.
                Complete(tasks, entities.System<SafetyDepositBoxSystem>()
                    .DepositBoxAsync(terminal, console, actor, box, record.BoxId, storage));
            }
            finally
            {
                pair.ServerLogHandler.FailureLevel = failureLevel;
            }

            var persisted = Complete(tasks, database.GetSafetyDepositBox(record.BoxId));
            Assert.Multiple(() =>
            {
                Assert.That(console.BoxSlot.Item, Is.EqualTo(box));
                Assert.That(storage.Container.ContainedEntities, Is.EquivalentTo(new[] { validItem, unsavableItem }));
                Assert.That(persisted!.LastWithdrawn, Is.Not.Null);
                Assert.That(persisted.LastWithdrawnRoundId, Is.EqualTo(1));
                Assert.That(persisted.Items, Is.Empty);
            });
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DepositPreservesExactRowIdentityForDuplicateItemsAndReorderedWithdrawal()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var folder = Directory.CreateTempSubdirectory("dl-box-history-");
        TraceArchive archive = null;
        EntityUid first = default, second = default, third = default;
        EntityUid[] tools = [];
        EntityUid pen = default;
        try
        {
            await server.WaitAssertion(() =>
            {
                var em = server.EntMan;
                var tasks = server.ResolveDependency<ITaskManager>();
                var database = server.ResolveDependency<IServerDbManager>();
                var owner = Guid.NewGuid();
                var record = Complete(tasks, database.PurchaseSafetyDepositBox(owner, 0, "Test owner", "SafetyDepositBoxLarge"));
                var id = record.BoxId;
                // Identical bytes must yield two independent row keys, regardless of provider order.
                Assert.That(Complete(tasks, database.ClearSafetyDepositBoxItems(id, 0)), Is.True);
                var keys = Complete(tasks, database.DepositSafetyDepositBoxItems(id,
                    [(73, new() { EntityData = "same" }), (19, new() { EntityData = "same" }),
                        (52, new() { EntityData = "different" })]));
                Assert.That(keys, Is.Not.Null);
                var persisted = Complete(tasks, database.GetSafetyDepositBox(id))!;
                Assert.That(keys.Keys, Is.EquivalentTo(persisted.Items.Select(row => row.Id)));
                Assert.That(persisted.Items.Where(row => row.EntityData == "same").Select(row => keys[row.Id]),
                    Is.EquivalentTo(new[] { 73, 19 }));
                Assert.That(keys[persisted.Items.Single(row => row.EntityData == "different").Id], Is.EqualTo(52));
                Assert.That(Complete(tasks, database.ClearSafetyDepositBoxItems(id, 1)), Is.True);

                var trace = em.System<ReconstructionSystem>();
                Assert.That(trace.Journal, Is.Null);
                trace.StartRecording(folder.FullName, 37, () => true);
                archive = trace.Journal;
                var actor = em.SpawnAttachedTo("MobHumanDummy", map.GridCoords);
                var terminal = em.SpawnAttachedTo("SafetyDepositConsole", map.GridCoords);
                var console = em.GetComponent<SafetyDepositConsoleComponent>(terminal);
                var box = em.SpawnAttachedTo("SafetyDepositBoxLarge", map.GridCoords);
                var storage = em.GetComponent<StorageComponent>(box);
                Assert.That(em.System<ItemSlotsSystem>().TryInsert(terminal, console.BoxSlot, box, user: null), Is.True);
                first = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
                second = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
                third = em.SpawnAttachedTo("Pen", map.GridCoords);
                foreach (var item in new[] { first, second, third })
                    Assert.That(em.System<SharedStorageSystem>().Insert(box, item, out _, storageComp: storage, playSound: false), Is.True);
                var system = em.System<SafetyDepositBoxSystem>();
                Complete(tasks, system.DepositBoxAsync(terminal, console, actor, box, id, storage));
                var stored = Complete(tasks, database.GetSafetyDepositBox(id))!;
                Assert.That(stored.Items, Has.Count.EqualTo(3));
                stored.Items.Reverse();
                var reversed = new Mock<IServerDbManager>();
                reversed.Setup(d => d.GetSafetyDepositBox(id, It.IsAny<CancellationToken>())).ReturnsAsync(stored);
                reversed.Setup(d => d.ClearSafetyDepositBoxItems(id, It.IsAny<int>(), It.IsAny<CancellationToken>()))
                    .Returns((Guid key, int round, CancellationToken cancel) => database.ClearSafetyDepositBoxItems(key, round, cancel));
                var field = typeof(SafetyDepositBoxSystem).GetField("_dbManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
                try
                {
                    field.SetValue(system, reversed.Object);
                    Complete(tasks, system.WithdrawBoxAsync(terminal, console, actor, owner, 0, id));
                }
                finally
                {
                    field.SetValue(system, database);
                }
                var restored = em.EntityQuery<SafetyDepositStoredComponent>(includePaused: true).Select(c => c.Owner).ToArray();
                string Prototype(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
                tools = restored.Where(uid => Prototype(uid) == "Screwdriver").ToArray();
                pen = restored.Single(uid => Prototype(uid) == "Pen");
                Assert.That(tools, Has.Length.EqualTo(2));
            });
            await server.WaitPost(() => server.EntMan.System<ReconstructionSystem>().StopRecording());
            await archive.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            var reader = new TraceReader(folder.FullName);
            int Original(EntityUid uid) => reader.Read(new TraceRequest(TraceAction.History) { Round = 37, Selected = (int)uid })
                .Events.Single(row => row.Kind == TraceKind.Alias && row.Subject == (int)uid).Target;
            Assert.That(tools.Select(Original), Is.EquivalentTo(new[] { (int)first, (int)second }));
            Assert.That(Original(pen), Is.EqualTo((int)third));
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
            folder.Delete(recursive: true);
        }
        await pair.CleanReturnAsync();
    }

    [TestCase("legacy empty", true)]
    [TestCase("unreadable", false)]
    [TestCase("database declined", false)]
    public async Task WithdrawalPublishesOnlyWhenContentsAndDatabaseAreReady(string condition, bool issued)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var actor = entities.SpawnEntity("MobHumanDummy", map.GridCoords);
            var terminal = entities.SpawnEntity("SafetyDepositConsole", map.GridCoords);
            var console = entities.GetComponent<SafetyDepositConsoleComponent>(terminal);
            var tool = entities.SpawnEntity("Screwdriver", map.GridCoords);
            using var writer = new StringWriter();
            Assert.That(entities.System<MapLoaderSystem>().TrySaveEntity(tool, writer), Is.True);
            entities.DeleteEntity(tool);

            var box = new WayfarerSafetyDepositBox
            {
                BoxId = Guid.NewGuid(),
                OwnerUserId = Guid.NewGuid(),
                OwnerName = "Test owner",
                ProtoId = "SafetyDepositBoxLarge",
                Items = [new WayfarerSafetyDepositBoxItem { EntityData = writer.ToString() }],
            };
            if (condition == "legacy empty")
                box.Items.Add(new WayfarerSafetyDepositBoxItem { EntityData = "" });
            if (condition == "unreadable")
                box.Items.Add(new WayfarerSafetyDepositBoxItem { EntityData = "invalid: [" });

            var db = new Mock<IServerDbManager>();
            db.Setup(d => d.GetSafetyDepositBox(box.BoxId, It.IsAny<CancellationToken>())).ReturnsAsync(box);
            db.Setup(d => d.ClearSafetyDepositBoxItems(box.BoxId, It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    var staged = entities.EntityQuery<SafetyDepositBoxComponent>(includePaused: true)
                        .Single(component => component.BoxId == box.BoxId);
                    Assert.That(entities.GetComponent<TransformComponent>(staged.Owner).MapID, Is.EqualTo(Robust.Shared.Map.MapId.Nullspace));
                    if (!issued)
                        return Task.FromResult(false);
                    box.Items.Clear();
                    box.LastWithdrawn = DateTime.UtcNow;
                    return Task.FromResult(true);
                });

            var system = entities.System<SafetyDepositBoxSystem>();
            var dependency = typeof(SafetyDepositBoxSystem).GetField("_dbManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var original = dependency.GetValue(system);
            var failureLevel = pair.ServerLogHandler.FailureLevel;
            try
            {
                dependency.SetValue(system, db.Object);
                if (condition == "unreadable")
                    pair.ServerLogHandler.FailureLevel = LogLevel.Fatal; // Expected snapshot parse failure.
                var tasks = server.ResolveDependency<ITaskManager>();
                Complete(tasks, system.WithdrawBoxAsync(terminal, console, actor, box.OwnerUserId, 0, box.BoxId));
                Complete(tasks, system.WithdrawBoxAsync(terminal, console, actor, box.OwnerUserId, 0, box.BoxId));
            }
            finally
            {
                dependency.SetValue(system, original);
                pair.ServerLogHandler.FailureLevel = failureLevel;
            }

            var boxes = entities.EntityQuery<SafetyDepositBoxComponent>(includePaused: true)
                .Where(component => component.BoxId == box.BoxId).ToArray();
            Assert.That(boxes, Has.Length.EqualTo(issued ? 1 : 0));
            var restored = entities.EntityQuery<SafetyDepositStoredComponent>(includePaused: true).ToArray();
            Assert.That(restored, Has.Length.EqualTo(issued ? 1 : 0));
            if (issued)
            {
                var storage = entities.GetComponent<StorageComponent>(boxes.Single().Owner);
                Assert.That(storage.Container.ContainedEntities, Is.EqualTo(new[] { restored.Single().Owner }));
            }

            Assert.That(box.LastWithdrawn.HasValue, Is.EqualTo(issued));
            Assert.That(box.Items, Has.Count.EqualTo(issued ? 0 : condition == "unreadable" ? 2 : 1));
            db.Verify(d => d.ClearSafetyDepositBoxItems(box.BoxId, It.IsAny<int>(), It.IsAny<CancellationToken>()),
                condition == "unreadable" ? Times.Never() : issued ? Times.Once() : Times.Exactly(2));
        });
        await pair.CleanReturnAsync();
    }

    private static void Complete(ITaskManager tasks, Task task)
    {
        tasks.BlockWaitOnTask(task);
        task.GetAwaiter().GetResult();
    }

    private static T Complete<T>(ITaskManager tasks, Task<T> task)
    {
        Complete(tasks, (Task) task);
        return task.GetAwaiter().GetResult();
    }
}
