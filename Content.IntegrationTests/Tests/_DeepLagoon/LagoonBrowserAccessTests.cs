using System.IO;
using System.Numerics;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.PowerCell.Components;
using Moq;
using Robust.Server.Console;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonBrowserAccessTests : RobustIntegrationTest
{
    [TestCase("DLGalleryComputer")]
    [TestCase("DLLagoonLaptop")]
    public async Task BookmarksRequireAWorkingDeviceWithAnOpenSessionAndFollowTheDevice(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var recipientSession = await server.AddDummySession();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var devices = entities.System<DigitalCameraSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var coords = map.GridCoords;
            // The test map starts with one tile. Both computers must stand on
            // the residential grid, including the spare on the adjacent tile.
            entities.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var author = entities.SpawnAttachedTo("MobHuman", coords);
            var recipient = entities.SpawnAttachedTo("MobHuman", coords.Offset(new Vector2(0, 1)));
            var device = entities.SpawnAttachedTo(prototype, coords);
            var spare = entities.SpawnAttachedTo(prototype, coords.Offset(new Vector2(1, 0)));
            var camera = entities.SpawnAttachedTo("DLDigitalCamera", coords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, author);
            server.PlayerMan.SetAttachedEntity(recipientSession, recipient);

            void PowerComputer(EntityUid target)
            {
                if (!entities.TryGetComponent<ApcPowerReceiverComponent>(target, out var receiver))
                    return;

                receiver.NeedsPower = false;
                receiver.Powered = true;
            }

            void Open(EntityUid target, EntityUid actor)
            {
                entities.EventBus.RaiseLocalEvent(target, new ActivateInWorldEvent(actor, target, true));
                Assert.That(ui.IsUiOpen(target, DigitalCameraUiKey.Key, actor), Is.True);
            }

            void Command(EntityUid target, EntityUid actor, LagoonBrowserAction action, LagoonBrowserPage page)
            {
                ui.RaiseUiMessage(target, DigitalCameraUiKey.Key,
                    new LagoonBrowserCommandMessage(new LagoonBrowserCommand(action, page)) { Actor = actor });
            }

            PowerComputer(device);
            PowerComputer(spare);
            Command(device, author, LagoonBrowserAction.Add, LagoonBrowserPage.Laptop);
            Assert.That(devices.GetBrowserBookmarks(device), Is.Empty);

            Open(device, author);
            // Opening an offline desktop is allowed. A stale browser request
            // must not change its bookmarks, even before the next status update.
            Command(device, author, LagoonBrowserAction.Add, LagoonBrowserPage.Help);
            Assert.That(devices.GetBrowserBookmarks(device), Is.Empty);
            entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
            Command(device, recipient, LagoonBrowserAction.Add, LagoonBrowserPage.Camera);
            Command(device, author, LagoonBrowserAction.Add, (LagoonBrowserPage) byte.MaxValue);
            Assert.That(devices.GetBrowserBookmarks(device), Is.Empty);

            Command(device, author, LagoonBrowserAction.Open, LagoonBrowserPage.Search);
            Command(device, author, LagoonBrowserAction.Page, LagoonBrowserPage.Help);
            Command(device, author, LagoonBrowserAction.Add, LagoonBrowserPage.Laptop);
            Command(device, author, LagoonBrowserAction.Add, LagoonBrowserPage.Laptop);
            Command(device, author, LagoonBrowserAction.Add, LagoonBrowserPage.Search);
            Assert.That(devices.GetBrowserBookmarks(device), Is.EqualTo(new[] { LagoonBrowserPage.Search, LagoonBrowserPage.Laptop }));
            Assert.That(devices.GetBrowserBookmarks(spare), Is.Empty);

            entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
            Command(device, author, LagoonBrowserAction.Remove, LagoonBrowserPage.Laptop);
            Command(device, author, LagoonBrowserAction.Add, LagoonBrowserPage.Tripod);
            Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, author), Is.True);
            Assert.That(devices.GetBrowserBookmarks(device), Is.EqualTo(new[] { LagoonBrowserPage.Search, LagoonBrowserPage.Laptop }));
            entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
            Command(device, author, LagoonBrowserAction.Sync, LagoonBrowserPage.Search);

            var transform = entities.System<SharedTransformSystem>();
            transform.SetCoordinates(author, coords.Offset(new Vector2(8, 0)));
            // The common BUI handler expects its range update to have run already.
            // Exercise both device guards before that update can close the session.
            var staleCommand = new LagoonBrowserCommandMessage(
                new LagoonBrowserCommand(LagoonBrowserAction.Remove, LagoonBrowserPage.Laptop)) { Actor = author };
            var attempt = new BoundUserInterfaceMessageAttempt(author, device, DigitalCameraUiKey.Key, staleCommand);
            entities.EventBus.RaiseLocalEvent(device, ref attempt);
            Assert.That(attempt.Cancelled, Is.True);
            entities.EventBus.RaiseLocalEvent(device, (object) staleCommand, true);
            transform.SetCoordinates(author, coords);
            Assert.That(devices.GetBrowserBookmarks(device), Does.Contain(LagoonBrowserPage.Laptop));

            if (entities.TryGetComponent<PowerCellSlotComponent>(device, out var battery))
            {
                var slots = entities.System<ItemSlotsSystem>();
                Assert.That(slots.TryEject(device, battery.CellSlotId, user: null, out var cell), Is.True);
                Command(device, author, LagoonBrowserAction.Remove, LagoonBrowserPage.Laptop);
                Assert.That(slots.TryInsert(device, battery.CellSlotId, cell!.Value, user: null), Is.True);
            }
            else
            {
                var receiver = entities.GetComponent<ApcPowerReceiverComponent>(device);
                receiver.Powered = false;
                Command(device, author, LagoonBrowserAction.Remove, LagoonBrowserPage.Laptop);
                receiver.Powered = true;
            }
            Assert.That(devices.GetBrowserBookmarks(device), Does.Contain(LagoonBrowserPage.Laptop));

            ui.CloseUi(device, DigitalCameraUiKey.Key, author);
            Open(device, recipient);
            Command(device, author, LagoonBrowserAction.Remove, LagoonBrowserPage.Laptop);
            Assert.That(devices.GetBrowserBookmarks(device), Does.Contain(LagoonBrowserPage.Laptop));
            Command(device, recipient, LagoonBrowserAction.Remove, LagoonBrowserPage.Laptop);
            Assert.That(devices.GetBrowserBookmarks(device), Is.EqualTo(new[] { LagoonBrowserPage.Search }));

            Assert.That(entities.System<SharedHandsSystem>().TryPickup(author, camera, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, author), Is.True);
            Command(camera, author, LagoonBrowserAction.Add, LagoonBrowserPage.Camera);
            Assert.That(devices.GetBrowserBookmarks(camera), Is.Empty);

            Open(spare, author);
            Assert.That(entities.System<LagoonNetworkSystem>().HasCoverage(spare), Is.True);
            Command(spare, author, LagoonBrowserAction.Add, LagoonBrowserPage.Notes);
            Assert.That(devices.GetBrowserBookmarks(spare), Is.EqualTo(new[] { LagoonBrowserPage.Notes }));
            entities.DeleteEntity(spare);
            Assert.That(devices.GetBrowserBookmarks(spare), Is.Empty);
            Assert.That(devices.GetBrowserBookmarks(device), Does.Contain(LagoonBrowserPage.Search));

            entities.EventBus.RaiseEvent(EventSource.Local, new RoundEndedEvent(0, TimeSpan.FromSeconds(30)));
            Assert.That(devices.GetBrowserBookmarks(device), Is.Empty);
            Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, recipient), Is.False);
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            server.PlayerMan.SetAttachedEntity(recipientSession, null);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ActiveAdminWithoutHostOrAdminFlagCanOpenAndLosesTheViewerOnDeadmin()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var player = pair.Player!;
        var admins = server.ResolveDependency<IAdminManager>();
        var database = server.ResolveDependency<IServerDbManager>();
        var configuration = server.ResolveDependency<IConfigurationManager>();
        var console = server.ResolveDependency<IServerConsoleHost>();
        var devices = server.EntMan.System<DigitalCameraSystem>();

        void AssertCommandDenied()
        {
            // The integration console promotes any WriteError to a test failure.
            var shell = new Mock<IConsoleShell>();
            shell.SetupGet(current => current.Player).Returns(player);
            console.AvailableCommands[LagoonAdminBrowser.Command].Execute(shell.Object, LagoonAdminBrowser.Command, []);
            shell.Verify(current => current.WriteError(Loc.GetString("dl-admin-browser-command-denied")), Times.Once);
            Assert.That(devices.GetAdminBrowser(player), Is.Null);
        }

        await server.WaitPost(() =>
        {
            configuration.SetCVar(CCVars.ConsoleLoginLocal, false);
            admins.ReloadAdmin(player);
        });
        await PoolManager.WaitUntil(server, () => !admins.IsAdmin(player));
        await server.WaitAssertion(AssertCommandDenied);

        await database.AddAdminAsync(new Admin { UserId = player.UserId.UserId, Flags = new() { new AdminFlag { Flag = "DEBUG" } } });
        await server.WaitPost(() => admins.ReloadAdmin(player));
        await PoolManager.WaitUntil(server, () => admins.IsAdmin(player));
        await server.WaitAssertion(() =>
        {
            Assert.That(admins.HasAdminFlag(player, AdminFlags.Admin), Is.False);
            console.ExecuteCommand(player, LagoonAdminBrowser.Command);
            var viewer = devices.GetAdminBrowser(player)!;
            Assert.That(viewer, Is.Not.Null);
            Assert.That(viewer.IsShutDown, Is.False);
            console.ExecuteCommand(player, LagoonAdminBrowser.Command);
            Assert.That(devices.GetAdminBrowser(player), Is.SameAs(viewer));
            viewer.HandleMessage(new LagoonAdminBrowserMessage(new LagoonBrowserCommand(LagoonBrowserAction.Open)));
            viewer.HandleMessage(new LagoonAdminBrowserMessage(new LagoonBrowserCommand(LagoonBrowserAction.Page, LagoonBrowserPage.Help)));

            admins.DeAdmin(player);
            Assert.That(viewer.IsShutDown, Is.True);
            AssertCommandDenied();
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BrowserMessagesRoundTripThroughTheNetworkSerializer()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var serializer = pair.Server.ResolveDependency<IRobustSerializer>();
            using var stream = new MemoryStream();

            T RoundTrip<T>(T message)
            {
                stream.SetLength(0);
                serializer.SerializeDirect(stream, message);
                stream.Position = 0;
                serializer.DeserializeDirect<T>(stream, out var decoded);
                return decoded;
            }

            var deviceCommand = RoundTrip(new LagoonBrowserCommandMessage(
                new LagoonBrowserCommand(LagoonBrowserAction.Add, LagoonBrowserPage.Computer))).Command;
            Assert.That((deviceCommand.Action, deviceCommand.Page),
                Is.EqualTo((LagoonBrowserAction.Add, LagoonBrowserPage.Computer)));

            var adminCommand = RoundTrip(new LagoonAdminBrowserMessage(
                new LagoonBrowserCommand(LagoonBrowserAction.Page, LagoonBrowserPage.Search))).Command;
            Assert.That((adminCommand.Action, adminCommand.Page),
                Is.EqualTo((LagoonBrowserAction.Page, LagoonBrowserPage.Search)));

            LagoonBrowserPage[] pages = [LagoonBrowserPage.Search, LagoonBrowserPage.Browser];
            Assert.That(RoundTrip(new LagoonBrowserBookmarksMessage(pages)).Pages, Is.EqualTo(pages));
            var enabled = RoundTrip(new LagoonNetworkStatusMessage(true, true, confirmed: true));
            Assert.That((enabled.Connected, enabled.Enabled, enabled.Confirmed), Is.EqualTo((true, true, true)));
            var offline = RoundTrip(new LagoonNetworkStatusMessage(false, true));
            Assert.That((offline.Connected, offline.Enabled, offline.Confirmed), Is.EqualTo((false, true, false)));
            var state = new DigitalCameraState(true, false, 100, 0, 100, false, 0, [], [], 0, false, false,
                networkConnected: true);
            var initial = RoundTrip(new CameraStateMessage(state)).State;
            Assert.That(initial.NetworkConnected, Is.True);
            Assert.That(initial.Online, Is.False, "Coverage must be independent of the media transport.");
        });
        await pair.CleanReturnAsync();
    }
}
