using System;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.Currency;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._NF.Bank;
using Content.Server.Database;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Power.Components;
using Content.Server.PowerCell;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Cargo.Components;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class DigitalCameraModelTests : RobustIntegrationTest
{
    private ServerIntegrationInstance StartIsolatedServer()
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
        options.CVarOverrides[CVars.TransferHttpEndpoint.Name] = "https://127.0.0.1:1212/";
        options.CVarOverrides[CVars.StatusEnabled.Name] = "false";
        return StartServer(options);
    }

    [Test, NonParallelizable]
    public async Task OfflineComputerChecksTheCurrentCharacterAndPassOnEverySave()
    {
        var server = StartIsolatedServer();
        await server.WaitIdleAsync();
        var player = (await server.AddDummySessions(1))[0];
        var owner = new AppearanceOwner(player.UserId.UserId, 17);
        EntityUid actor = default, computer = default;
        LagoonSitesStore store = null!;
        void Send(LagoonAppearanceCommand command)
        {
            command.Actor = actor;
            server.EntMan.System<SharedUserInterfaceSystem>().RaiseUiMessage(computer, DigitalCameraUiKey.Key, command);
        }
        void Pass(int tier)
        {
            server.EntMan.System<LagoonEconomySystem>().Remember(player, new LagoonEconomySnapshot(0,
                new LagoonEconomyState { Revision = long.MaxValue, PassTier = tier, PassTicks = TimeSpan.FromHours(1).Ticks }));
        }
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            maps.CreateMap(out var map);
            var coords = new EntityCoordinates(maps.CreateGridEntity(map), new Vector2(.5f, .5f));
            actor = entities.SpawnAttachedTo("MobHuman", coords);
            server.PlayerMan.SetAttachedEntity(player, actor);
            var identity = entities.EnsureComponent<BankCharacterComponent>(actor);
            identity.User = owner.User;
            identity.Profile = owner.Profile;
            Pass(4);
            computer = entities.SpawnAttachedTo("DLGalleryComputer", coords);
            var power = entities.GetComponent<ApcPowerReceiverComponent>(computer);
            power.NeedsPower = false;
            power.Powered = true;
            var devices = entities.System<DigitalCameraSystem>();
            store = (LagoonSitesStore) typeof(DigitalCameraSystem)
                .GetProperty("Sites", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(devices)!;
            Assert.That(entities.System<SharedUserInterfaceSystem>().TryOpenUi(computer, DigitalCameraUiKey.Key, actor), Is.True);
            Send(new(1, LagoonAppearanceAction.Open));
        });
        // Wait for each SQLite barrier, then pump the BUI continuation on the server thread.
        await store.Run(() => true);
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() => Send(new(2, LagoonAppearanceAction.Save, 3, 2, 1, 2, 1, true, true)));
        var actual = await store.Run(() => store.GetAppearance(owner, 4));
        Assert.That(actual.Presets, Is.EqualTo(new[] { new DesktopPreset(3, 2, 1, 2, 1, true) }));
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            var binding = server.EntMan.GetComponent<BankCharacterComponent>(actor);
            binding.Profile = 18;
            Send(new(3, LagoonAppearanceAction.Save, background: 1));
            binding.Profile = 17;
            Pass(1);
            Send(new(4, LagoonAppearanceAction.Open));
        });
        await store.Run(() => true);
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            Send(new(5, LagoonAppearanceAction.Save, 3, motion: true, version: 1));
            var ui = server.EntMan.System<SharedUserInterfaceSystem>();
            ui.CloseUi(computer, DigitalCameraUiKey.Key, actor);
            Send(new(6, LagoonAppearanceAction.Save, background: 1, version: 1));
        });
        Assert.That(await store.Run(() => store.GetAppearance(owner with { Profile = 18 }, 4).Version), Is.Zero);
        Assert.That(await store.Run(() => store.GetAppearance(owner, 4).Version), Is.EqualTo(1));
    }

    [Test, NonParallelizable]
    public async Task PhotoAndVideoModelsKeepTheirCaptureAndBroadcastLimits()
    {
        var server = StartIsolatedServer();
        await server.WaitIdleAsync();
        var players = await server.AddDummySessions(2);

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            var tile = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            var ui = entities.System<SharedUserInterfaceSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var devices = entities.System<DigitalCameraSystem>();

            for (var index = 0; index < players.Length; index++)
            {
                var video = index == 1;
                var x = index * 6;
                maps.SetTile(grid, new Vector2i(x, 0), tile);
                maps.SetTile(grid, new Vector2i(x + 1, 0), tile);
                var coords = new EntityCoordinates(grid, new Vector2(x + 0.5f, 0.5f));
                var adjacent = new EntityCoordinates(grid, new Vector2(x + 1.5f, 0.5f));
                var actor = entities.SpawnAttachedTo("MobHuman", coords);
                server.PlayerMan.SetAttachedEntity(players[index], actor);
                var computer = entities.SpawnAttachedTo("DLGalleryComputer", coords);
                var tripod = entities.SpawnAttachedTo("DLDigitalCameraTripod", adjacent);
                var camera = entities.SpawnAttachedTo(video ? "DLVideoCamera" : "DLPhotoCamera", coords);
                var power = entities.GetComponent<ApcPowerReceiverComponent>(computer);
                power.NeedsPower = false;
                power.Powered = true;

                var settings = entities.GetComponent<DigitalCameraComponent>(camera);
                Assert.That(settings.CanRecord, Is.EqualTo(video));
                Assert.That(settings.CanBroadcast, Is.False);
                Assert.That(entities.System<PowerCellSystem>().TryGetBatteryFromSlot(camera, out var battery), Is.True);
                Assert.That(battery!.CurrentCharge, Is.EqualTo(360));
                Assert.That(entities.GetComponent<StaticPriceComponent>(tripod).VendPrice, Is.EqualTo(1000));
                Assert.That(entities.GetComponent<StaticPriceComponent>(tripod).Price, Is.Zero);
                if (!video)
                    Assert.That(entities.GetComponent<StaticPriceComponent>(camera).VendPrice, Is.EqualTo(5000));

                Assert.That(hands.TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
                Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, actor), Is.True);
                ui.RaiseUiMessage(camera, DigitalCameraUiKey.Key, new CameraCommandMessage(CameraAction.Record) { Actor = actor });
                Assert.That(devices.TryGetRecording(actor, out _), Is.EqualTo(video));
                ui.CloseUi(camera, DigitalCameraUiKey.Key, actor);

                var cameraGallery = entities.GetComponent<DigitalCameraGalleryComponent>(camera);
                var file = devices.AddCapture((camera, cameraGallery), [1], false, 0);
                var link = new InteractUsingEvent(actor, camera, computer, coords);
                entities.EventBus.RaiseLocalEvent(computer, link);
                Assert.That(link.Handled, Is.True);
                ui.RaiseUiMessage(computer, DigitalCameraUiKey.Key, new CameraCommandMessage(CameraAction.Copy, file) { Actor = actor });
                Assert.That(devices.GetUsed(computer), Is.EqualTo(1));
                Assert.That(devices.TubeStartIssue(computer, actor), Is.EqualTo("camera"));

                var deploy = new ActivateInWorldEvent(actor, tripod, true);
                entities.EventBus.RaiseLocalEvent(tripod, deploy);
                Assert.That(deploy.Handled, Is.True);
                var mount = new InteractUsingEvent(actor, camera, tripod, adjacent);
                entities.EventBus.RaiseLocalEvent(tripod, mount);
                Assert.That(mount.Handled, Is.True);
                Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, actor), Is.True);
                ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod,
                    new TripodCommandMessage(TripodAction.SetTubeFrame, zoom: 2f) { Actor = actor });
                Assert.That(devices.GetStreamAvailability(computer).Ready, Is.False);
                Assert.That(devices.StartTube(computer, actor, 10 + index), Is.False);

                ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod,
                    new TripodCommandMessage(TripodAction.Record, delay: 2) { Actor = actor });
                Assert.That(players[index].ViewSubscriptions.Contains(tripod), Is.EqualTo(video));
                if (!video)
                {
                    ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod,
                        new TripodCommandMessage(TripodAction.Photo, delay: 2) { Actor = actor });
                    Assert.That(players[index].ViewSubscriptions, Does.Contain(tripod));
                }
            }
        });
    }
}
