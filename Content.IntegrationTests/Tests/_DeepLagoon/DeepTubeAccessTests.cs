using System.Collections;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Power;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting;
using IGameTiming = Robust.Shared.Timing.IGameTiming;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class DeepTubeAccessTests : RobustIntegrationTest
{
    [Test, NonParallelizable]
    public async Task EightIndependentSourcesKeepRemoteWorldsOffViewerSessions()
    {
        var options = new ServerIntegrationOptions
        {
            ContentStart = true,
            LoadTestAssembly = false,
            ContentAssemblies = PoolManager.Instance.ServerAssemblies,
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (key, value) in PoolManager.Instance.DefaultCvars)
            options.CVarOverrides[key] = value;
        options.CVarOverrides[CVars.TransferHttp.Name] = "true";
        options.CVarOverrides[CVars.TransferHttpEndpoint.Name] = "https://127.0.0.1:1212/";
        options.CVarOverrides[CVars.StatusEnabled.Name] = "false";
        var server = StartServer(options);
        await server.WaitIdleAsync();
        const int count = 8;
        var players = await server.AddDummySessions(count + 64);
        var computers = new EntityUid[count];
        var operators = new EntityUid[count];
        var tripods = new EntityUid[count];
        var cameras = new EntityUid[count];
        EntityUid gridId = default;
        var entities = server.EntMan;
        var system = entities.System<DigitalCameraSystem>();
        var ui = entities.System<SharedUserInterfaceSystem>();
        await server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            gridId = grid;
            entities.EnsureComponent<ApartmentHubComponent>(grid);
            var tile = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var i = 0; i < count; i++)
            {
                var x = i * 36;
                for (var d = 0; d < 3; d++)
                    maps.SetTile(grid, new Vector2i(x + d, 0), tile);
                var coords = new EntityCoordinates(grid, new Vector2(x + 0.5f, 0.5f));
                var adjacent = new EntityCoordinates(grid, new Vector2(x + 1.5f, 0.5f));
                var actor = operators[i] = entities.SpawnAttachedTo("MobHuman", coords);
                server.PlayerMan.SetAttachedEntity(players[i], actor);
                var computer = computers[i] = entities.SpawnAttachedTo("DLGalleryComputer", coords);
                var tripod = tripods[i] = entities.SpawnAttachedTo("DLDigitalCameraTripod", adjacent);
                var camera = cameras[i] = entities.SpawnAttachedTo("DLDigitalCamera", coords);
                var power = entities.GetComponent<ApcPowerReceiverComponent>(computer);
                power.NeedsPower = false;
                power.Powered = true;
                var deploy = new ActivateInWorldEvent(actor, tripod, true);
                entities.EventBus.RaiseLocalEvent(tripod, deploy);
                Assert.That(deploy.Handled, Is.True);
                Assert.That(entities.System<SharedHandsSystem>().TryPickup(actor, camera,
                    checkActionBlocker: false, animate: false), Is.True);
                var link = new InteractUsingEvent(actor, camera, computer, coords);
                entities.EventBus.RaiseLocalEvent(computer, link);
                Assert.That(link.Handled, Is.True);
                var mount = new InteractUsingEvent(actor, camera, tripod, adjacent);
                entities.EventBus.RaiseLocalEvent(tripod, mount);
                Assert.That(mount.Handled, Is.True);
                Assert.That(system.CanStartTube(computer, actor), Is.False);
                Assert.That(system.TubeStartIssue(computer, actor), Is.EqualTo("frame"));
                Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, actor), Is.True);
                ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod,
                    new TripodCommandMessage(TripodAction.SetTubeFrame, zoom: 5) { Actor = actor });
                Assert.That(system.CanStartTube(computer, actor), Is.False);
                ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod,
                    new TripodCommandMessage(TripodAction.SetTubeFrame, offset: Vector2.UnitX, zoom: 2) { Actor = actor });
                ui.CloseUi(tripod, DigitalCameraUiKey.Tripod, actor);
                Assert.That(system.CanStartTube(computer, actor), Is.True);
                Assert.That(system.TubeStartIssue(computer, actor), Is.Empty);
                Assert.That(system.StartTube(computer, actor, 10 + i), Is.True);
                Assert.That(system.TubeStartIssue(computer, actor), Is.EqualTo("active"));
                Assert.That(system.StartTube(computer, actor, 100 + i), Is.False);
                ui.CloseUi(computer, DigitalCameraUiKey.Key, actor);
                entities.System<SharedTransformSystem>().SetCoordinates(actor,
                    new EntityCoordinates(grid, new Vector2(0.5f, 0.5f)));
            }
        });
        var tickRate = server.ResolveDependency<IGameTiming>().TickRate;
        await server.WaitRunTicks(tickRate / 2);
        await server.WaitAssertion(() =>
        {
            for (var i = 0; i < count; i++)
            {
                Assert.That(system.TubeSignal(10 + i), Is.True);
                Assert.That(players[i].ViewSubscriptions, Does.Contain(tripods[i]));
                Assert.That(system.GetUsed(cameras[i]), Is.Zero);
            }
            Assert.That(players.Skip(count).Any(p => p.ViewSubscriptions.Any(tripods.Contains)), Is.False);
            var other = entities.SpawnAttachedTo("MobHuman", new EntityCoordinates(gridId, new Vector2(2.5f, 0.5f)));
            server.PlayerMan.SetAttachedEntity(players[count], other);
            var media = entities.System<CameraMediaSystem>();
            var segment = new byte[170_000];
            for (var i = 0; i < 64; i++)
            {
                var source = 10 + i % count;
                var viewer = players[count + i];
                Assert.That(media.OfferTube(viewer, 1000 + i, segment, true, () => system.TubeSignal(source), null), Is.True);
                Assert.That(media.CanOfferTube(viewer), Is.False);
                Assert.That(viewer.ViewSubscriptions.Any(tripods.Contains), Is.False);
            }
            Assert.That(media.CanOfferTube(players[0]), Is.False);
            Assert.That(media.CanOfferSitePhoto(players[0]), Is.True);
            Assert.That(ui.TryOpenUi(tripods[0], DigitalCameraUiKey.Tripod, other), Is.True);
            ui.RaiseUiMessage(tripods[0], DigitalCameraUiKey.Tripod,
                new TripodCommandMessage(TripodAction.Stop) { Actor = other });
            Assert.That(system.TubeSignal(10), Is.False);
            entities.GetComponent<ApcPowerReceiverComponent>(computers[1]).Powered = false;
            var outage = new PowerChangedEvent(false, 0);
            entities.EventBus.RaiseLocalEvent(computers[1], ref outage);
            Assert.That(system.TubeSignal(11), Is.False);
            entities.System<SharedTransformSystem>().SetCoordinates(other,
                new EntityCoordinates(gridId, new Vector2(4 * 36 + 2.5f, 0.5f)));
            Assert.That(ui.TryOpenUi(tripods[4], DigitalCameraUiKey.Tripod, other), Is.True);
            ui.RaiseUiMessage(tripods[4], DigitalCameraUiKey.Tripod,
                new TripodCommandMessage(TripodAction.Eject) { Actor = other });
            Assert.That(system.TubeSignal(14), Is.False);
            entities.RemoveComponent<ApartmentHubComponent>(gridId);
        });
        await server.WaitRunTicks(tickRate / 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(system.TubeSignal(12), Is.False);
            Assert.That(entities.System<CameraMediaSystem>().CanOfferTube(players[count]), Is.True);
            Assert.That(players[2].ViewSubscriptions, Does.Not.Contain(tripods[2]));
            // Age just one outage. The source timeout uses wall time, so advancing
            // simulation ticks alone would not exercise the 30-second deadline.
            var sources = (IDictionary) typeof(DigitalCameraSystem)
                .GetField("_tubeSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(system)!;
            var offline = sources[13L]!;
            var now = server.ResolveDependency<IGameTiming>().RealTime;
            offline.GetType().GetField("NoSignalSince")!.SetValue(offline, now - TimeSpan.FromSeconds(30));
            entities.GetComponent<ApcPowerReceiverComponent>(computers[1]).Powered = true;
            entities.EnsureComponent<ApartmentHubComponent>(gridId);
        });
        await server.RemoveDummySession(players[5]);
        await server.WaitRunTicks(tickRate / 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(system.TubeSignal(11), Is.False);
            Assert.That(system.TubeSignal(12), Is.True);
            Assert.That(system.TubeSignal(13), Is.False);
            Assert.That(system.TubeSignal(14), Is.False);
            Assert.That(system.TubeSignal(15), Is.False);
            Assert.That(players[2].ViewSubscriptions, Does.Contain(tripods[2]));
            entities.EventBus.RaiseEvent(EventSource.Local, new RoundEndedEvent(0, TimeSpan.FromSeconds(30)));
            for (var i = 0; i < count; i++)
            {
                Assert.That(system.TubeSignal(10 + i), Is.False);
                Assert.That(players[i].ViewSubscriptions, Does.Not.Contain(tripods[i]));
                Assert.That(system.LatestTubeSegment(10 + i, 0).Data, Is.Null);
            }
        });
    }
}
