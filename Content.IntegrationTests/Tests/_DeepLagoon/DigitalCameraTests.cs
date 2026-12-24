using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.PowerCell;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Atmos;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.PowerCell.Components;
using Content.Shared.UserInterface;
using Prometheus;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using IGameTiming = Robust.Shared.Timing.IGameTiming;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class DigitalCameraTests : RobustIntegrationTest
{
    [Test]
    public async Task CargoOrderUnpacksIntoOneLagoonDesktop()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var order = server.ResolveDependency<IPrototypeManager>().Index<CargoProductPrototype>("DLGalleryComputerPurchase");
            Assert.That(order.Group, Is.EqualTo("market"));
            Assert.That(order.Category, Is.EqualTo("cargoproduct-category-name-service"));
            Assert.That(order.Cost, Is.EqualTo(50000));
            Assert.That(order.Product.Id, Is.EqualTo("DLGalleryComputerFlatpack"));
            Assert.That(order.Name, Does.Contain("Lagoon OS"));

            var pack = entities.SpawnAttachedTo(order.Product, map.GridCoords);
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(Vector2.UnitX));
            var tool = entities.SpawnAttachedTo("Multitool", map.GridCoords);
            var unpack = new InteractUsingEvent(user, tool, pack, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(pack, unpack);
            Assert.That(unpack.Handled, Is.True);
            var computer = entities.AllEntities<DigitalCameraGalleryComponent>().Single();
            Assert.That(entities.GetComponent<MetaDataComponent>(computer.Owner).EntityPrototype!.ID, Is.EqualTo("DLGalleryComputer"));
            Assert.That(entities.GetComponent<TransformComponent>(computer.Owner).Anchored, Is.True);
            Assert.That(entities.HasComponent<ApcPowerReceiverComponent>(computer.Owner), Is.True);
            Assert.That(computer.Comp.CapacityBytes, Is.EqualTo(256 * 1024 * 1024));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GalleryRefusesOverflowAndKeepsCopiesAfterSourceDeletion()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var system = entities.System<DigitalCameraSystem>();
            var camera = entities.SpawnEntity("DLDigitalCamera", map.GridCoords);
            var computer = entities.SpawnEntity("DLGalleryComputer", map.GridCoords);
            var cameraGallery = entities.GetComponent<DigitalCameraGalleryComponent>(camera);
            var computerGallery = entities.GetComponent<DigitalCameraGalleryComponent>(computer);

            Assert.That(cameraGallery.CapacityBytes, Is.EqualTo(64 * 1024 * 1024));
            Assert.That(computerGallery.CapacityBytes, Is.EqualTo(256 * 1024 * 1024));
            Assert.That(entities.System<PowerCellSystem>().TryGetBatteryFromSlot(camera, out var battery), Is.True);
            Assert.That(battery!.CurrentCharge, Is.EqualTo(360));

            cameraGallery.CapacityBytes = 32;
            var original = system.AddCapture((camera, cameraGallery), new byte[32], false, 0);
            Assert.That(original, Is.Positive);
            Assert.That(system.AddCapture((camera, cameraGallery), new byte[1], false, 0), Is.Zero);
            Assert.That(system.GetUsed(camera), Is.EqualTo(32));

            var copy = system.CopyFile(camera, original, (computer, computerGallery));
            Assert.That(copy, Is.Positive);
            Assert.That(copy, Is.Not.EqualTo(original));
            Assert.That(system.DeleteFile(camera, original), Is.True);
            Assert.That(system.GetUsed(camera), Is.Zero);
            entities.DeleteEntity(camera);

            Assert.That(system.GetUsed(computer), Is.EqualTo(32));
            Assert.That(system.DeleteFile(computer, copy!.Value), Is.True);
            Assert.That(system.GetUsed(computer), Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CopyRequiresPairingAndAnActiveHandAndRejectsOtherActors()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var intruderSession = await server.AddDummySession();
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var system = entities.System<DigitalCameraSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var actor = entities.SpawnEntity("MobHuman", map.GridCoords);
            var intruder = entities.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0, 1)));
            var camera = entities.SpawnEntity("DLDigitalCamera", map.GridCoords);
            var computer = entities.SpawnEntity("DLGalleryComputer", map.GridCoords.Offset(new Vector2(1, 0)));

            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            server.PlayerMan.SetAttachedEntity(intruderSession, intruder);
            var receiver = entities.GetComponent<ApcPowerReceiverComponent>(computer);
            receiver.NeedsPower = false;
            receiver.Powered = true;

            var gallery = entities.GetComponent<DigitalCameraGalleryComponent>(camera);
            var sourceId = system.AddCapture((camera, gallery), new byte[8], false, 0);
            Assert.That(sourceId, Is.Positive);
            Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(hands.TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, actor), Is.True);
            Assert.That(ui.TryOpenUi(computer, DigitalCameraUiKey.Key, actor), Is.True);

            void CopyAs(EntityUid user)
            {
                ui.RaiseUiMessage(computer, DigitalCameraUiKey.Key,
                    new CameraCommandMessage(CameraAction.Copy, sourceId) { Actor = user });
            }

            CopyAs(actor);
            Assert.That(system.GetUsed(computer), Is.Zero);

            var interact = new InteractUsingEvent(actor, camera, computer, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(computer, interact);
            Assert.That(interact.Handled, Is.True);
            Assert.That(ui.IsUiOpen(camera, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(ui.TryOpenUi(computer, DigitalCameraUiKey.Key, intruder), Is.False);
            CopyAs(intruder);
            Assert.That(system.GetUsed(computer), Is.Zero);

            CopyAs(actor);
            Assert.That(system.GetUsed(computer), Is.EqualTo(8));
            Assert.That(hands.TrySetActiveHand(actor, null), Is.True);
            CopyAs(actor);
            Assert.That(system.GetUsed(computer), Is.EqualTo(8));

            Assert.That(hands.IsHolding(actor, camera, out var cameraHand), Is.True);
            Assert.That(hands.TrySetActiveHand(actor, cameraHand!.Name), Is.True);
            Assert.That(ui.IsUiOpen(computer, DigitalCameraUiKey.Key, actor), Is.True);
            var reapply = new InteractUsingEvent(actor, camera, computer, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(computer, reapply);
            Assert.That(reapply.Handled, Is.True);
            CopyAs(actor);
            Assert.That(system.GetUsed(computer), Is.EqualTo(16));

            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            server.PlayerMan.SetAttachedEntity(intruderSession, null);
        });
        await pair.Client.WaitAssertion(() =>
        {
            var entities = pair.Client.EntMan;
            var computer = entities.Spawn("DLGalleryComputer");
            var sprite = entities.GetComponent<SpriteComponent>(computer);
            var spriteSystem = entities.System<SpriteSystem>();
            Assert.That(spriteSystem.LayerMapTryGet((computer, sprite), "computerLayerBody", out var body, logMissing: false), Is.True);
            var layer = sprite.AllLayers.ElementAt(body);
            Assert.That(layer.Visible, Is.True);
            Assert.That(layer.ActualRsi?.TryGetState(layer.RsiState, out _), Is.True);
            entities.DeleteEntity(computer);
        });
        await pair.CleanReturnAsync();
    }

    [Test, NonParallelizable]
    public async Task RecordingStopsOnAccessLossAndRoundCleanup()
    {
        const int loadTicks = 120;
        var options = new ServerIntegrationOptions
        {
            ContentStart = true,
            LoadTestAssembly = false,
            ContentAssemblies = PoolManager.Instance.ServerAssemblies,
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (name, value) in PoolManager.Instance.DefaultCvars)
            options.CVarOverrides[name] = value;

        // Simulate connected players and use the actual recording gate. No client connects to the
        // engine's transfer endpoint, and the test stops every recording before uploading media.
        options.CVarOverrides[CVars.TransferHttp.Name] = "true";
        options.CVarOverrides[CVars.StatusEnabled.Name] = "false";
        var server = StartServer(options);
        await server.WaitIdleAsync();
        var players = await server.AddDummySessions(9);
        var actors = new EntityUid[players.Length];
        var cameras = new EntityUid[8];
        EntityUid computer = default;
        EntityUid battery = default;
        EntityCoordinates computerCoords = default;
        var sourceId = 0;

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            entities.EntitySysManager.MetricsEnabled = true;
            var maps = entities.System<SharedMapSystem>();
            var map = maps.CreateMap(out var mapId);
            var air = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            air.SetMoles(Gas.Oxygen, 22f);
            air.SetMoles(Gas.Nitrogen, 82f);
            entities.System<AtmosphereSystem>().SetMapAtmosphere(map, false, air);
            var grid = maps.CreateGridEntity(mapId);
            var tile = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            var ui = entities.System<SharedUserInterfaceSystem>();
            var hands = entities.System<SharedHandsSystem>();

            for (var index = 0; index < players.Length; index++)
            {
                var cell = new Vector2i(index * 3, 0);
                maps.SetTile(grid, cell, tile);
                var coords = new EntityCoordinates(grid, new Vector2(cell.X + 0.5f, 0.5f));
                var actor = actors[index] = entities.SpawnEntity("MobHuman", coords);
                server.PlayerMan.SetAttachedEntity(players[index], actor);
                if (index >= cameras.Length)
                    continue;

                var camera = cameras[index] = entities.SpawnEntity("DLDigitalCamera", coords);
                Assert.That(hands.TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
                Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, actor), Is.True);
            }

            maps.SetTile(grid, new Vector2i(1, 0), tile);
            computerCoords = new EntityCoordinates(grid, new Vector2(1.5f, 0.5f));
            computer = entities.SpawnEntity("DLGalleryComputer", computerCoords);
            var receiver = entities.GetComponent<ApcPowerReceiverComponent>(computer);
            receiver.NeedsPower = false;
            receiver.Powered = true;

            var gallery = entities.GetComponent<DigitalCameraGalleryComponent>(cameras[0]);
            sourceId = entities.System<DigitalCameraSystem>().AddCapture((cameras[0], gallery), new byte[8], false, 0);
            Assert.That(sourceId, Is.Positive);
        });

        await server.WaitRunTicks(20);
        var started = 0;
        foreach (var count in new[] { 0, 1, 4, 8 })
        {
            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                var ui = entities.System<SharedUserInterfaceSystem>();
                for (; started < count; started++)
                    Record(ui, cameras[started], actors[started]);

                Assert.That(entities.System<DigitalCameraSystem>().GetRecordings().Count(), Is.EqualTo(count));
            });

            await server.WaitRunTicks(20);
            var before = await GetCameraEcsSeconds();
            var timer = Stopwatch.StartNew();
            await server.WaitRunTicks(loadTicks);
            timer.Stop();
            var cameraMicrosecondsPerTick = ((await GetCameraEcsSeconds()) - before) * 1_000_000 / loadTicks;
            TestContext.WriteLine(
                $"{count} recording cameras: {cameraMicrosecondsPerTick:F1} µs/tick for camera ECS, " +
                $"{loadTicks} whole server ticks in {timer.Elapsed.TotalMilliseconds:F1} ms");
        }

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var system = entities.System<DigitalCameraSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            entities.EntitySysManager.MetricsEnabled = false;
            var slots = entities.System<ItemSlotsSystem>();
            var camera = cameras[0];
            var slot = entities.GetComponent<PowerCellSlotComponent>(camera).CellSlotId;
            var powerCells = entities.System<PowerCellSystem>();
            Assert.That(powerCells.TryGetBatteryFromSlot(camera, out var charge), Is.True);
            Assert.That(charge!.CurrentCharge, Is.LessThan(360f));
            Assert.That(slots.TryEject(camera, slot, user: null, out var ejected), Is.True);
            battery = ejected!.Value;

            AssertStopped(entities, camera, actors[0]);
            Assert.That(system.GetUsed(camera), Is.EqualTo(8));
            Assert.That(slots.TryInsert(camera, slot, battery, user: null), Is.True);
            Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, actors[0]), Is.True);
            Record(ui, camera, actors[0]);
            Assert.That(system.TryGetRecording(actors[0], out _), Is.True);
            entities.System<BatterySystem>().SetCharge(battery, 0f);
        });

        await server.WaitRunTicks(20);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var system = entities.System<DigitalCameraSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var camera = cameras[0];
            var owner = actors[0];
            var recipient = actors[^1];
            AssertStopped(entities, camera, owner);
            entities.System<BatterySystem>().SetCharge(battery, 360f);

            Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, owner), Is.True);
            Record(ui, camera, owner);
            Assert.That(system.TryGetRecording(owner, out _), Is.True);
            Assert.That(hands.TryDrop(owner, camera, checkActionBlocker: false), Is.True);
            AssertStopped(entities, camera, owner);
            entities.System<SharedTransformSystem>().SetCoordinates(recipient, computerCoords);
            Assert.That(hands.TryPickup(recipient, camera, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, recipient), Is.True);
            Assert.That(system.TryGetRecording(recipient, out _), Is.False);
            // Interaction code checks access before calling TryOpenUi. The previous
            // holder cannot open the item inside the recipient's hand container.
            var oldOwnerAttempt = new ActivatableUIOpenAttemptEvent(owner);
            entities.EventBus.RaiseLocalEvent(camera, oldOwnerAttempt);
            Assert.That(oldOwnerAttempt.Cancelled, Is.True);
            Assert.That(ui.IsUiOpen(camera, DigitalCameraUiKey.Key, owner), Is.False);

            var interact = new InteractUsingEvent(recipient, camera, computer, computerCoords);
            entities.EventBus.RaiseLocalEvent(computer, interact);
            Assert.That(interact.Handled, Is.True);
            Assert.That(ui.IsUiOpen(computer, DigitalCameraUiKey.Key, recipient), Is.True);
            ui.RaiseUiMessage(computer, DigitalCameraUiKey.Key, new CameraCommandMessage(CameraAction.Copy, sourceId) { Actor = recipient });
            Assert.That(system.GetUsed(computer), Is.EqualTo(8));
            entities.GetComponent<ApcPowerReceiverComponent>(computer).PowerDisabled = true;
        });

        await server.WaitRunTicks(20);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var system = entities.System<DigitalCameraSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var recipient = actors[^1];
            Assert.That(entities.GetComponent<ApcPowerReceiverComponent>(computer).Powered, Is.False);
            Assert.That(ui.IsUiOpen(computer, DigitalCameraUiKey.Key, recipient), Is.False);
            ui.RaiseUiMessage(computer, DigitalCameraUiKey.Key, new CameraCommandMessage(CameraAction.Copy, sourceId) { Actor = recipient });
            Assert.That(system.GetUsed(computer), Is.EqualTo(8));
            Assert.That(system.GetRecordings().Count(), Is.EqualTo(7));
        });

        // The server must also terminate recording without any stop message from the client.
        await server.WaitRunTicks(60 * server.ResolveDependency<IGameTiming>().TickRate + 10);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var system = entities.System<DigitalCameraSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var recipient = actors[^1];
            Assert.That(system.GetRecordings().Any(), Is.False);
            for (var index = 1; index < cameras.Length; index++)
            {
                Assert.That(ui.IsUiOpen(cameras[index], DigitalCameraUiKey.Key, actors[index]), Is.True);
                Assert.That(entities.System<SharedAppearanceSystem>().TryGetData<bool>(cameras[index],
                    DigitalCameraVisuals.Recording, out var light), Is.True);
                Assert.That(light, Is.False);
            }

            entities.EventBus.RaiseEvent(EventSource.Local, new RoundEndedEvent(0, TimeSpan.FromSeconds(30)));
            Assert.That(system.GetRecordings().Any(), Is.False);
            Assert.That(system.GetUsed(cameras[0]), Is.Zero);
            Assert.That(system.GetUsed(computer), Is.Zero);
            for (var index = 1; index < cameras.Length; index++)
                AssertStopped(entities, cameras[index], actors[index]);

            Assert.That(ui.TryOpenUi(cameras[0], DigitalCameraUiKey.Key, recipient), Is.False);
            entities.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(ui.TryOpenUi(cameras[0], DigitalCameraUiKey.Key, recipient), Is.False);
        });
    }

    private static async Task<double> GetCameraEcsSeconds()
    {
        using var buffer = new MemoryStream();
        await Metrics.DefaultRegistry.CollectAndExportAsTextAsync(buffer);
        buffer.Position = 0;
        using var reader = new StreamReader(buffer);

        const string prefix = "robust_entity_systems_update_usage_sum{system=\"";
        var devices = prefix + nameof(DigitalCameraSystem) + "\"} ";
        var capture = prefix + nameof(CameraCaptureSystem) + "\"} ";
        var sum = 0d;
        var samples = 0;

        while (await reader.ReadLineAsync() is { } line)
        {
            if (!line.StartsWith(devices, StringComparison.Ordinal) && !line.StartsWith(capture, StringComparison.Ordinal))
                continue;

            sum += double.Parse(line[(line.LastIndexOf(' ') + 1)..], CultureInfo.InvariantCulture);
            samples++;
        }

        Assert.That(samples, Is.EqualTo(2), "Both camera systems must contribute to the engine timing histogram.");
        return sum;
    }

    private static void Record(SharedUserInterfaceSystem ui, EntityUid camera, EntityUid actor)
        => ui.RaiseUiMessage(camera, DigitalCameraUiKey.Key, new CameraCommandMessage(CameraAction.Record) { Actor = actor });

    private static void AssertStopped(IEntityManager entities, EntityUid camera, EntityUid actor)
    {
        Assert.That(entities.System<DigitalCameraSystem>().TryGetRecording(actor, out _), Is.False);
        Assert.That(entities.System<SharedUserInterfaceSystem>().IsUiOpen(camera, DigitalCameraUiKey.Key, actor), Is.False);
        Assert.That(entities.System<SharedAppearanceSystem>().TryGetData<bool>(camera, DigitalCameraVisuals.Recording, out var recording), Is.True);
        Assert.That(recording, Is.False);
    }
}
