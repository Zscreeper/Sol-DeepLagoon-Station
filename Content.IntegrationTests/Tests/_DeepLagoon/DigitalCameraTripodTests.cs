using System.Collections;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Atmos;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting;
using Serilog.Events;
using IGameTiming = Robust.Shared.Timing.IGameTiming;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class DigitalCameraTripodTests : RobustIntegrationTest
{
    private sealed class SaveLog : ILogHandler
    {
        public readonly ConcurrentQueue<string> Lines = new();

        public void Log(string sawmillName, LogEvent message)
        {
            var line = message.RenderMessage();
            if (line.Contains("Camera video save failed:"))
                Lines.Enqueue(line);
        }
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [NonParallelizable]
    public async Task TripodCaptureSurvivesOperatorLeavingAndCameraEjection(bool video, bool stopRemotely)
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
        var players = await server.AddDummySessions(2);
        EntityUid tripod = default, camera = default, operatorEntity = default, bystander = default, computer = default;
        EntityCoordinates far = default;

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            var map = maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            var air = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            air.SetMoles(Gas.Oxygen, 22f);
            air.SetMoles(Gas.Nitrogen, 82f);
            entities.System<AtmosphereSystem>().SetMapAtmosphere(map, false, air);
            var tile = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x <= 8; x++)
                maps.SetTile(grid, new Vector2i(x, 0), tile);

            var tripodCoords = new EntityCoordinates(grid, new Vector2(1.5f, 0.5f));
            var operatorCoords = new EntityCoordinates(grid, new Vector2(0.5f, 0.5f));
            var bystanderCoords = new EntityCoordinates(grid, new Vector2(2.5f, 0.5f));
            tripod = entities.SpawnEntity("DLDigitalCameraTripod", tripodCoords);
            camera = entities.SpawnEntity("DLDigitalCamera", operatorCoords);
            operatorEntity = entities.SpawnEntity("MobHuman", operatorCoords);
            bystander = entities.SpawnEntity("MobHuman", bystanderCoords);
            server.PlayerMan.SetAttachedEntity(players[0], operatorEntity);
            server.PlayerMan.SetAttachedEntity(players[1], bystander);

            var ui = entities.System<SharedUserInterfaceSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var transform = entities.System<SharedTransformSystem>();
            var active = new ActivateInWorldEvent(operatorEntity, tripod, true);
            entities.EventBus.RaiseLocalEvent(tripod, active);
            Assert.That(active.Handled, Is.True);
            Assert.That(entities.GetComponent<TransformComponent>(tripod).Anchored, Is.True);

            Assert.That(hands.TryPickup(operatorEntity, camera, checkActionBlocker: false, animate: false), Is.True);
            var devices = entities.System<DigitalCameraSystem>();
            computer = entities.SpawnEntity("DLGalleryComputer", operatorCoords);
            var power = entities.GetComponent<ApcPowerReceiverComponent>(computer);
            power.NeedsPower = false;
            power.Powered = true;
            var link = new InteractUsingEvent(operatorEntity, camera, computer, operatorCoords);
            entities.EventBus.RaiseLocalEvent(computer, link);
            Assert.That(link.Handled, Is.True);
            Assert.That(devices.GetStreamAvailability(computer), Is.EqualTo((false, false, "")));
            ui.RaiseUiMessage(computer, DigitalCameraUiKey.Key,
                new CameraCommandMessage(CameraAction.Title, title: "  Эфир №1  ") { Actor = operatorEntity });
            ui.RaiseUiMessage(computer, DigitalCameraUiKey.Key,
                new CameraCommandMessage(CameraAction.Title, title: "Чужая правка") { Actor = bystander });
            Assert.That(devices.GetStreamAvailability(computer), Is.EqualTo((false, false, "Эфир №1")));
            ui.CloseUi(computer, DigitalCameraUiKey.Key, operatorEntity);
            var mount = new InteractUsingEvent(operatorEntity, camera, tripod, tripodCoords);
            entities.EventBus.RaiseLocalEvent(tripod, mount);
            Assert.That(mount.Handled, Is.True);
            Assert.That(entities.GetComponent<TransformComponent>(camera).ParentUid, Is.EqualTo(tripod));
            Assert.That(devices.GetStreamAvailability(computer), Is.EqualTo((true, true, "Эфир №1")));
            power.Powered = false;
            Assert.That(devices.GetStreamAvailability(computer).Ready, Is.False);
            power.Powered = true;
            Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, operatorEntity), Is.True);

            Command(ui, tripod, operatorEntity, TripodAction.Record, delay: 61);
            Assert.That(players[0].ViewSubscriptions, Does.Not.Contain(tripod));
            Command(ui, tripod, operatorEntity, video ? TripodAction.Record : TripodAction.Photo, delay: 1);
            Assert.That(players[0].ViewSubscriptions, Does.Contain(tripod));
            Assert.That(entities.System<DigitalCameraSystem>().TryGetRecording(operatorEntity, out _), Is.False);

            far = new EntityCoordinates(grid, new Vector2(8.5f, 0.5f));
            transform.SetCoordinates(operatorEntity, far);
            Assert.That(devices.GetStreamAvailability(computer).Ready, Is.True);
            Command(ui, tripod, operatorEntity, TripodAction.Eject);
            Assert.That(entities.GetComponent<TransformComponent>(camera).ParentUid, Is.EqualTo(tripod));
        });

        await server.WaitRunTicks(2 * server.ResolveDependency<IGameTiming>().TickRate);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var ui = entities.System<SharedUserInterfaceSystem>();
            var system = entities.System<DigitalCameraSystem>();
            Assert.That(system.TryGetRecording(operatorEntity, out var recordingCamera), Is.EqualTo(video));
            if (video)
                Assert.That(recordingCamera, Is.EqualTo(camera));
            Assert.That(players[0].ViewSubscriptions, Does.Contain(tripod));
            Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, bystander), Is.True);

            var transform = entities.System<SharedTransformSystem>();
            if (stopRemotely)
            {
                var nearby = entities.GetComponent<TransformComponent>(bystander).Coordinates;
                transform.SetCoordinates(bystander, far);
                Command(ui, tripod, bystander, TripodAction.Stop, id: 1);
                Command(ui, tripod, operatorEntity, TripodAction.Stop, id: 0);
                Assert.That(system.TryGetRecording(operatorEntity, out _), Is.True);
                Command(ui, tripod, operatorEntity, TripodAction.Stop, id: 1);
                Assert.That(system.TryGetRecording(operatorEntity, out _), Is.False);
                // Broadcasting the transition to Uploading closes remote observers.
                Assert.That(ui.IsUiOpen(tripod, DigitalCameraUiKey.Tripod, bystander), Is.False);
                transform.SetCoordinates(bystander, nearby);
                Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, bystander), Is.True);
            }

            Command(ui, tripod, bystander, TripodAction.Eject);
            Assert.That(entities.System<SharedHandsSystem>().IsHolding(bystander, camera), Is.True);
            Assert.That(system.TryGetRecording(operatorEntity, out _), Is.False);
            Assert.That(players[0].ViewSubscriptions.Contains(tripod), Is.EqualTo(!video));
            Assert.That(entities.System<SharedAppearanceSystem>().TryGetData<TripodVisualState>(tripod,
                DigitalCameraTripodVisuals.State, out var state), Is.True);
            Assert.That(state, Is.EqualTo(TripodVisualState.Empty));
            Assert.That(system.GetStreamAvailability(computer), Is.EqualTo((false, false, "Эфир №1")));
            transform.SetCoordinates(bystander, far);
        });

        await server.WaitRunTicks(server.ResolveDependency<IGameTiming>().TickRate);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var ui = entities.System<SharedUserInterfaceSystem>();
            Assert.That(ui.IsUiOpen(tripod, DigitalCameraUiKey.Tripod, bystander), Is.False);
            Assert.That(ui.IsUiOpen(tripod, DigitalCameraUiKey.Tripod, operatorEntity), Is.True);
            Assert.That(players[0].ViewSubscriptions.Contains(tripod), Is.EqualTo(!video));

            if (video)
            {
                var hands = entities.System<SharedHandsSystem>();
                var devices = entities.System<DigitalCameraSystem>();
                var transform = entities.System<SharedTransformSystem>();
                var coords = entities.GetComponent<TransformComponent>(tripod).Coordinates;
                transform.SetCoordinates(operatorEntity, coords.Offset(new Vector2(-1, 0)));
                transform.SetCoordinates(bystander, coords.Offset(new Vector2(1, 0)));

                // The ejected camera is still saving, even in someone else's hands.
                Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, bystander), Is.True);
                ui.RaiseUiMessage(camera, DigitalCameraUiKey.Key,
                    new CameraCommandMessage(CameraAction.Record) { Actor = bystander });
                Assert.That(devices.TryGetRecording(bystander, out _), Is.False);
                ui.CloseUi(camera, DigitalCameraUiKey.Key, bystander);

                var other = entities.SpawnEntity("DLDigitalCamera", coords);
                Assert.That(hands.TryPickup(operatorEntity, other, checkActionBlocker: false, animate: false), Is.True);
                entities.EventBus.RaiseLocalEvent(tripod, new InteractUsingEvent(operatorEntity, other, tripod, coords));
                Assert.That(hands.IsHolding(operatorEntity, other), Is.True);

                var remount = new InteractUsingEvent(bystander, camera, tripod, coords);
                entities.EventBus.RaiseLocalEvent(tripod, remount);
                Assert.That(remount.Handled, Is.True);
                Assert.That(entities.GetComponent<TransformComponent>(camera).ParentUid, Is.EqualTo(tripod));
                Command(ui, tripod, operatorEntity, TripodAction.Record);
                Assert.That(devices.TryGetRecording(operatorEntity, out _), Is.False);

                // Dummy sessions have no video encoder. Deliver the validated payload at the
                // transport boundary, exercising the real upload callback and gallery.
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var media = entities.System<CameraMediaSystem>();
                var uploads = (IDictionary) typeof(CameraMediaSystem).GetField("_uploads", flags)!.GetValue(media)!;
                var upload = uploads[players[0].Channel];
                Assert.That(upload, Is.Not.Null);
                typeof(CameraMediaSystem).GetMethod("EndUpload", flags)!.Invoke(media, [upload, new byte[32], true]);
                Assert.That(devices.GetFiles(camera).Single().Video, Is.True);
                Assert.That(devices.GetFiles(other), Is.Empty);
                Assert.That(ui.IsUiOpen(tripod, DigitalCameraUiKey.Tripod, operatorEntity), Is.False);
                Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, operatorEntity), Is.True);
                Command(ui, tripod, operatorEntity, TripodAction.Record);
                Assert.That(devices.TryGetRecording(operatorEntity, out var next), Is.True);
                Assert.That(next, Is.EqualTo(camera));

                var log = new SaveLog();
                devices.Log.AddHandler(log);
                try
                {
                    Command(ui, tripod, operatorEntity, TripodAction.Stop, id: 2);
                    var end = typeof(CameraMediaSystem).GetMethod("OnEnd", flags)!;
                    var report = new CameraMediaEnd(2, true, false, CameraClientFailure.WriteFailed);
                    var sender = new EntitySessionEventArgs(players[0]);
                    end.Invoke(media, [report, new EntitySessionEventArgs(players[1])]);
                    end.Invoke(media, [new CameraMediaEnd(1, true, false, CameraClientFailure.WriteFailed), sender]);
                    Assert.That(log.Lines, Is.Empty);
                    Assert.That(uploads.Contains(players[0].Channel), Is.True);
                    end.Invoke(media, [report, sender]);
                    end.Invoke(media, [report, sender]);
                    Assert.That(log.Lines.Single(), Does.Contain($"camera={camera} tripod={tripod} operation=2"));
                    Assert.That(log.Lines.Single(), Does.Contain("source=client reason=WriteFailed"));
                    Assert.That(devices.GetFiles(camera), Has.Length.EqualTo(1));

                    Assert.That(ui.TryOpenUi(other, DigitalCameraUiKey.Key, operatorEntity), Is.True);
                    ui.RaiseUiMessage(other, DigitalCameraUiKey.Key,
                        new CameraCommandMessage(CameraAction.Record) { Actor = operatorEntity });
                    ui.RaiseUiMessage(other, DigitalCameraUiKey.Key,
                        new CameraCommandMessage(CameraAction.Stop, 3) { Actor = operatorEntity });
                    typeof(CameraMediaSystem).GetMethod("OnUploadBegin", flags)!.Invoke(media,
                        [new CameraMediaUploadBegin(3, true, DigitalCameraLimits.MaxVideoBytes + 1), sender]);
                    Assert.That(log.Lines, Has.Count.EqualTo(2));
                    Assert.That(log.Lines.Last(), Does.Contain($"camera={other} tripod=none operation=3"));
                    Assert.That(log.Lines.Last(), Does.Contain("source=server reason=invalid_size"));
                    Assert.That(uploads.Contains(players[0].Channel), Is.False);
                }
                finally
                {
                    devices.Log.RemoveHandler(log);
                }
            }

            entities.EventBus.RaiseEvent(EventSource.Local, new RoundEndedEvent(0, TimeSpan.FromSeconds(30)));
            Assert.That(entities.System<DigitalCameraSystem>().GetStreamAvailability(computer).Title, Is.Null);
            Assert.That(ui.IsUiOpen(tripod, DigitalCameraUiKey.Tripod, operatorEntity), Is.False);
            Assert.That(ui.IsUiOpen(tripod, DigitalCameraUiKey.Tripod, bystander), Is.False);
            Assert.That(players[0].ViewSubscriptions, Does.Not.Contain(tripod));
        });
    }

    private static void Command(SharedUserInterfaceSystem ui, EntityUid tripod, EntityUid actor, TripodAction action,
        int delay = 0, int id = 0) =>
        ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod, new TripodCommandMessage(action, delay, id) { Actor = actor });
}
