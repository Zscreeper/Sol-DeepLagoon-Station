using System.Collections;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Atmos;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Tests._DeepLagoon.DigitalCamera;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network.Transfer;
using Robust.UnitTesting;
using IGameTiming = Robust.Shared.Timing.IGameTiming;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class DigitalCameraMinuteTests : RobustIntegrationTest
{
    [Test, NonParallelizable]
    public async Task AutoStopValidatesAndStoresBothRecordings()
    {
        // For real VP8/Opus files run Tools/lagoon-os/camera-recording-browser.test.cjs
        // with the same fixture directory. CI uses the validator's boundary sample.
        var directory = Environment.GetEnvironmentVariable("DEEPLAGOON_CAMERA_MINUTE_DIR");
        var files = new[] { "hand", "tripod" }.Select(name => string.IsNullOrEmpty(directory)
            ? CameraMediaTests.Webm(timestamp: 59_980)
            : File.ReadAllBytes(Path.Combine(directory, name + ".webm"))).ToArray();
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
        var cameras = new EntityUid[2];
        var ids = new int[2];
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
            var ui = entities.System<SharedUserInterfaceSystem>();
            var system = entities.System<DigitalCameraSystem>();
            for (var i = 0; i < 2; i++)
            {
                maps.SetTile(grid, new Vector2i(i, 0), tile);
                var coords = new EntityCoordinates(grid, new Vector2(i + 0.5f, 0.5f));
                var actor = entities.SpawnEntity("MobHuman", coords);
                server.PlayerMan.SetAttachedEntity(players[i], actor);
                var camera = cameras[i] = entities.SpawnEntity("DLVideoCamera", coords);
                Assert.That(entities.System<SharedHandsSystem>().TryPickup(actor, camera,
                    checkActionBlocker: false, animate: false), Is.True);
                if (i == 0)
                {
                    Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, actor), Is.True);
                    ui.RaiseUiMessage(camera, DigitalCameraUiKey.Key,
                        new CameraCommandMessage(CameraAction.Record) { Actor = actor });
                }
                else
                {
                    var tripod = entities.SpawnEntity("DLDigitalCameraTripod", coords);
                    entities.EventBus.RaiseLocalEvent(tripod, new ActivateInWorldEvent(actor, tripod, true));
                    entities.EventBus.RaiseLocalEvent(tripod, new InteractUsingEvent(actor, camera, tripod, coords));
                    Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, actor), Is.True);
                    ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod,
                        new TripodCommandMessage(TripodAction.Record) { Actor = actor });
                }
                ids[i] = system.GetRecordings().Single(r => r.Camera == camera).CaptureId;
            }
        });

        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        // The device system polls for auto-stop every 200 ms.
        await server.WaitRunTicks(60 * rate + rate / 2);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var begin = typeof(CameraMediaSystem).GetMethod("OnUploadBegin", flags)!;
        var receive = typeof(CameraMediaSystem).GetMethod("OnUploadStream", flags)!;
        var streamEvent = typeof(TransferReceivedEvent).GetConstructors(flags).Single();
        await server.WaitAssertion(() =>
        {
            var media = server.EntMan.System<CameraMediaSystem>();
            Assert.That(server.EntMan.System<DigitalCameraSystem>().GetRecordings(), Is.Empty);
            var uploads = (IDictionary) typeof(CameraMediaSystem).GetField("_uploads", flags)!.GetValue(media)!;
            for (var i = 0; i < 2; i++)
            {
                Assert.That(uploads.Contains(players[i].Channel), Is.True);
                begin.Invoke(media, [new CameraMediaUploadBegin(ids[i], true, files[i].Length),
                    new EntitySessionEventArgs(players[i])]);
            }
        });

        // Dummy channels have no HTTP endpoint. Feed the actual framed streams to
        // the receiver and let the normal asynchronous validator complete the uploads.
        for (var offset = 0; offset < files.Max(file => file.Length); offset += CameraMediaProtocol.BlockBytes)
        {
            for (var i = 0; i < 2; i++)
            {
                var length = CameraMediaProtocol.BlockLength(files[i].Length, offset);
                if (length == 0)
                    continue;
                var stream = new MemoryStream();
                await CameraMediaProtocol.WriteBlock(stream, ids[i], offset, files[i].AsMemory(offset, length), default);
                stream.Position = 0;
                await server.WaitAssertion(() =>
                {
                    var ev = streamEvent.Invoke([CameraMediaProtocol.UploadKey, players[i].Channel, stream]);
                    receive.Invoke(server.EntMan.System<CameraMediaSystem>(), [ev]);
                });
            }
            await server.WaitRunTicks(2);
            if (offset + CameraMediaProtocol.BlockBytes < files.Max(file => file.Length))
            {
                // Upload credits use real time even when the test advances simulation ticks.
                await Task.Delay(150);
                await server.WaitRunTicks(2);
            }
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            var ready = false;
            await server.WaitAssertion(() =>
            {
                var system = server.EntMan.System<DigitalCameraSystem>();
                ready = cameras.All(camera => system.GetFiles(camera).Length == 1);
            });
            if (ready)
                break;
            await server.WaitRunTicks(2);
        }
        await server.WaitAssertion(() =>
        {
            var system = server.EntMan.System<DigitalCameraSystem>();
            for (var i = 0; i < 2; i++)
            {
                var gallery = system.GetFiles(cameras[i]);
                Assert.That(gallery, Has.Length.EqualTo(1), $"Camera {i} must have one saved recording");
                var file = gallery.Single();
                Assert.That(file.Video, Is.True);
                Assert.That(file.DurationMs, Is.EqualTo(60_000));
                Assert.That(file.Size, Is.EqualTo(files[i].Length));
                Assert.That(system.GetUsed(cameras[i]), Is.EqualTo(file.Size));
            }
        });
    }
}
