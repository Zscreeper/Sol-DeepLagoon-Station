using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Power.EntitySystems;
using Content.Server.PowerCell;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.PowerCell.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonLaptopTests : RobustIntegrationTest
{
    [Test]
    public async Task BatteryDrawFollowsLidAndPowerLossResetsSessionButKeepsFiles()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var tickRate = server.ResolveDependency<IGameTiming>().TickRate;
        EntityUid actor = default, laptop = default;
        const float fullCharge = 720f;
        var chargeAfterClosing = 0f;

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            actor = entities.SpawnEntity("MobHuman", map.GridCoords);
            laptop = entities.SpawnEntity("DLLagoonLaptop", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            var gallery = entities.GetComponent<DigitalCameraGalleryComponent>(laptop);
            Assert.That(gallery.CapacityBytes, Is.EqualTo(128 * 1024 * 1024));
            Assert.That(entities.GetComponent<LagoonLaptopComponent>(laptop).Open, Is.False);
            Assert.That(entities.System<PowerCellSystem>().TryGetBatteryFromSlot(laptop, out var battery), Is.True);
            Assert.That(battery!.MaxCharge, Is.EqualTo(fullCharge));
            Assert.That(battery.CurrentCharge, Is.EqualTo(fullCharge));
            Assert.That(entities.System<SharedHandsSystem>().TryPickup(actor, laptop, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(entities.System<DigitalCameraSystem>().AddCapture((laptop, gallery), new byte[8], false, 0), Is.Positive);
        });

        await server.WaitRunTicks(2 * tickRate);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var ui = entities.System<SharedUserInterfaceSystem>();
            Assert.That(entities.System<PowerCellSystem>().TryGetBatteryFromSlot(laptop, out var battery), Is.True);
            Assert.That(battery!.CurrentCharge, Is.EqualTo(fullCharge));
            entities.EventBus.RaiseLocalEvent(laptop, new UseInHandEvent(actor));
            Assert.That(entities.GetComponent<LagoonLaptopComponent>(laptop).Open, Is.True);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.True);
            ui.CloseUi(laptop, DigitalCameraUiKey.Key, actor);
            Assert.That(entities.GetComponent<LagoonLaptopComponent>(laptop).Open, Is.True);
        });

        await server.WaitRunTicks(5 * tickRate);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var devices = entities.System<DigitalCameraSystem>();
            Assert.That(entities.System<PowerCellSystem>().TryGetBatteryFromSlot(laptop, out var battery), Is.True);
            Assert.That(battery!.CurrentCharge, Is.EqualTo(fullCharge - 2f).Within(0.45f));
            Assert.That(devices.TrySetLaptopLid(laptop, actor, false), Is.True);
            chargeAfterClosing = battery.CurrentCharge;
        });

        await server.WaitRunTicks(2 * tickRate);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var devices = entities.System<DigitalCameraSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var cells = entities.System<PowerCellSystem>();
            var slots = entities.System<ItemSlotsSystem>();
            Assert.That(cells.TryGetBatteryFromSlot(laptop, out var battery), Is.True);
            Assert.That(battery!.CurrentCharge, Is.EqualTo(chargeAfterClosing));
            entities.EventBus.RaiseLocalEvent(laptop, new UseInHandEvent(actor));
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.True);
            var slot = entities.GetComponent<PowerCellSlotComponent>(laptop).CellSlotId;
            Assert.That(slots.TryEject(laptop, slot, user: null, out _), Is.True);
            Assert.That(entities.GetComponent<LagoonLaptopComponent>(laptop).Open, Is.True);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(ui.TryOpenUi(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(devices.GetUsed(laptop), Is.EqualTo(8));

            var replacement = entities.SpawnEntity("PowerCellMedium", map.GridCoords);
            Assert.That(slots.TryInsert(laptop, slot, replacement, user: null), Is.True);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(ui.TryOpenUi(laptop, DigitalCameraUiKey.Key, actor), Is.True);
            // Let the final fractional charge run out through the laptop itself.
            entities.System<BatterySystem>().SetCharge(replacement, 0.1f);
        });

        await server.WaitRunTicks(2 * tickRate);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            Assert.That(entities.GetComponent<LagoonLaptopComponent>(laptop).Open, Is.True);
            Assert.That(entities.System<SharedUserInterfaceSystem>().IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(entities.System<DigitalCameraSystem>().GetUsed(laptop), Is.EqualTo(8));
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OffHandCopyAndSingleUserAccessFollowLidAndStorage()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var otherSession = await server.AddDummySession();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var devices = entities.System<DigitalCameraSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var storage = entities.System<SharedStorageSystem>();
            var containers = entities.System<SharedContainerSystem>();
            var actor = entities.SpawnEntity("MobHuman", map.GridCoords);
            var other = entities.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0, 1)));
            var laptop = entities.SpawnEntity("DLLagoonLaptop", map.GridCoords);
            var camera = entities.SpawnEntity("DLDigitalCamera", map.GridCoords);
            var bag = entities.SpawnEntity("ClothingBackpack", map.GridCoords);
            var bagContents = entities.GetComponent<StorageComponent>(bag).Container;
            var lid = entities.GetComponent<LagoonLaptopComponent>(laptop);
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            server.PlayerMan.SetAttachedEntity(otherSession, other);

            Assert.That(storage.Insert(bag, laptop, out _, playSound: false), Is.True);
            entities.EventBus.RaiseLocalEvent(laptop, new ActivateInWorldEvent(actor, laptop, true));
            Assert.That(lid.Open, Is.False);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(containers.Remove(laptop, bagContents), Is.True);

            Assert.That(hands.TryPickup(actor, laptop, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(hands.TryPickupAnyHand(actor, camera, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(hands.IsHolding(actor, camera, out var cameraHand), Is.True);
            Assert.That(hands.TrySetActiveHand(actor, cameraHand!.Name), Is.True);
            var sourceId = devices.AddCapture((camera, entities.GetComponent<DigitalCameraGalleryComponent>(camera)), new byte[8], false, 0);
            Assert.That(sourceId, Is.Positive);
            void PairCamera() => entities.EventBus.RaiseLocalEvent(laptop, new InteractUsingEvent(actor, camera, laptop, map.GridCoords));
            void CopyAs(EntityUid user) => ui.RaiseUiMessage(laptop, DigitalCameraUiKey.Key,
                new CameraCommandMessage(CameraAction.Copy, sourceId) { Actor = user });

            PairCamera();
            Assert.That(lid.Open, Is.False);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(devices.GetStreamAvailability(laptop).Title, Is.Null);
            Assert.That(devices.TrySetLaptopLid(laptop, actor, true), Is.True);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(storage.Insert(bag, laptop, out _, playSound: false), Is.False);
            entities.EventBus.RaiseLocalEvent(laptop, new ActivateInWorldEvent(other, laptop, true));
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, other), Is.False);
            PairCamera();
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.True);
            CopyAs(other);
            Assert.That(devices.GetUsed(laptop), Is.Zero);
            CopyAs(actor);
            Assert.That(devices.GetUsed(laptop), Is.EqualTo(8));

            Assert.That(hands.TryDrop(actor, laptop, checkActionBlocker: false), Is.True);
            entities.EventBus.RaiseLocalEvent(laptop, new ActivateInWorldEvent(other, laptop, true));
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, other), Is.False);
            Assert.That(devices.TrySetLaptopLid(laptop, actor, false), Is.True);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(devices.GetStreamAvailability(laptop).Title, Is.EqualTo(string.Empty));
            entities.EventBus.RaiseLocalEvent(laptop, new ActivateInWorldEvent(other, laptop, true));
            Assert.That(lid.Open, Is.True);
            Assert.That(ui.IsUiOpen(laptop, DigitalCameraUiKey.Key, other), Is.True);
            CopyAs(other);
            Assert.That(devices.GetUsed(laptop), Is.EqualTo(8));

            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            server.PlayerMan.SetAttachedEntity(otherSession, null);
        });

        await pair.CleanReturnAsync();
    }

    [Test, NonParallelizable]
    public async Task DistantTripodStaysLinkedWhileLaptopLidAndBatteryChange()
    {
        var options = new ServerIntegrationOptions
        {
            ContentStart = true,
            LoadTestAssembly = false,
            ContentAssemblies = PoolManager.Instance.ServerAssemblies,
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (name, value) in PoolManager.Instance.DefaultCvars)
            options.CVarOverrides[name] = value;
        options.CVarOverrides[CVars.TransferHttp.Name] = "true";
        options.CVarOverrides[CVars.StatusEnabled.Name] = "false";
        var server = StartServer(options);
        await server.WaitIdleAsync();
        var session = await server.AddDummySession();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            var devices = entities.System<DigitalCameraSystem>();
            var transform = entities.System<SharedTransformSystem>();
            var hands = entities.System<SharedHandsSystem>();
            maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            var tile = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 10; x++)
                maps.SetTile(grid, new Vector2i(x, 0), tile);

            var near = new EntityCoordinates(grid, new Vector2(0.5f, 0.5f));
            var tripodCoords = near.Offset(Vector2.UnitX);
            var far = new EntityCoordinates(grid, new Vector2(9.5f, 0.5f));
            var actor = entities.SpawnEntity("MobHuman", near);
            var laptop = entities.SpawnEntity("DLLagoonLaptop", near);
            var camera = entities.SpawnEntity("DLDigitalCamera", near);
            var tripod = entities.SpawnEntity("DLDigitalCameraTripod", tripodCoords);
            server.PlayerMan.SetAttachedEntity(session, actor);

            entities.EventBus.RaiseLocalEvent(laptop, new ActivateInWorldEvent(actor, laptop, true));
            Assert.That(hands.TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
            entities.EventBus.RaiseLocalEvent(laptop, new InteractUsingEvent(actor, camera, laptop, near));
            Assert.That(devices.GetStreamAvailability(laptop), Is.EqualTo((false, false, string.Empty)));

            entities.EventBus.RaiseLocalEvent(tripod, new ActivateInWorldEvent(actor, tripod, true));
            entities.EventBus.RaiseLocalEvent(tripod, new InteractUsingEvent(actor, camera, tripod, tripodCoords));
            Assert.That(entities.GetComponent<TransformComponent>(camera).ParentUid, Is.EqualTo(tripod));
            entities.System<SharedUserInterfaceSystem>().CloseUi(laptop, DigitalCameraUiKey.Key, actor);
            transform.SetCoordinates(laptop, far);
            transform.SetCoordinates(actor, far);
            Assert.That(devices.GetStreamAvailability(laptop), Is.EqualTo((true, true, string.Empty)));

            Assert.That(devices.TrySetLaptopLid(laptop, actor, false), Is.True);
            Assert.That(devices.GetStreamAvailability(laptop), Is.EqualTo((true, false, string.Empty)));
            Assert.That(devices.TrySetLaptopLid(laptop, actor, true), Is.True);
            Assert.That(devices.GetStreamAvailability(laptop), Is.EqualTo((true, true, string.Empty)));

            var slots = entities.System<ItemSlotsSystem>();
            var slot = entities.GetComponent<PowerCellSlotComponent>(laptop).CellSlotId;
            Assert.That(slots.TryEject(laptop, slot, user: null, out var battery), Is.True);
            Assert.That(devices.GetStreamAvailability(laptop), Is.EqualTo((true, false, string.Empty)));
            Assert.That(slots.TryInsert(laptop, slot, battery!.Value, user: null), Is.True);
            Assert.That(devices.GetStreamAvailability(laptop), Is.EqualTo((true, true, string.Empty)));
        });
    }
}
