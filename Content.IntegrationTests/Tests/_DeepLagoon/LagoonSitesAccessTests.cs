#nullable enable annotations

using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.Exchange;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Eui;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Server.Console;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.UnitTesting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonSitesAccessTests : RobustIntegrationTest
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string FixturePassword = "Test fixture only password";

    [TestCase("DLGalleryComputer")]
    [TestCase("DLLagoonLaptop")]
    public async Task PlayerSiteRequestsRequireDeviceAndCoverageAndBuiCannotCarryCredentials(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var replies = new Dictionary<int, LagoonSiteReply>();
        var prompts = new List<LagoonSitePrompt>();
        var clientNetwork = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var actor = EntityUid.Invalid;
        var device = EntityUid.Invalid;

        void Record(object? sender, object message)
        {
            // Robust's network envelope is internal. Observe the actual reply sent to the connected client.
            if (message.GetType().Name != "BoundUIWrapMessage")
                return;
            switch (message.GetType().GetField("Message")?.GetValue(message))
            {
                case LagoonSiteReply reply:
                    replies[reply.Request] = reply;
                    break;
                case LagoonSitePrompt prompt:
                    prompts.Add(prompt);
                    break;
            }
        }

        void Send(object request) => server.EntMan.System<SharedUserInterfaceSystem>().RaiseUiMessage(device,
            DigitalCameraUiKey.Key, new LagoonSiteMessage(Encode(request)) { Actor = actor });

        void Page(int request) => Send(new { request, site = 12, action = "page" });

        await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage += Record);
        try
        {
            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                var config = server.ResolveDependency<IConfigurationManager>();
                config.SetCVar(CVars.TransferHttpEndpoint, string.Empty);
                Assert.That(DigitalCameraSystem.IsSecureSiteEndpoint(config.GetCVar(CVars.TransferHttpEndpoint)), Is.False);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                device = entities.SpawnAttachedTo(prototype, map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
                OpenComputer(entities, device, actor);
                Assert.That(entities.System<LagoonNetworkSystem>().HasCoverage(device), Is.False);
                Page(1);
            });
            await pair.RunTicksSync(5);
            Assert.That(replies.ContainsKey(1), Is.False);

            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                Page(2);
            });
            await PumpUntil(pair, () => replies.ContainsKey(2));
            using (var online = JsonDocument.Parse(replies[2].Json))
                Assert.That(online.RootElement.GetProperty("ok").GetBoolean(), Is.True);

            await server.WaitAssertion(() =>
            {
                Send(new { request = 3, site = 12, action = "register", login = "fixture-user", password = FixturePassword, code = "fixture-code" });
                Send(new { request = 4, site = 12, action = "login" });
            });
            await PumpUntil(pair, () => replies.ContainsKey(4));
            using (var missingTransport = JsonDocument.Parse(replies[4].Json))
                Assert.That(missingTransport.RootElement.GetProperty("error").GetString(), Is.EqualTo("secure_required"));
            Assert.That(replies.ContainsKey(3), Is.False);
            Assert.That(prompts, Is.Empty);

            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                var ui = entities.System<SharedUserInterfaceSystem>();
                entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                Page(5);
                Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, actor), Is.True);

                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                var transforms = entities.System<SharedTransformSystem>();
                transforms.SetCoordinates(actor, map.GridCoords.Offset(new Vector2(8, 0)));
                var stale = new LagoonSiteMessage(Encode(new { request = 6, site = 12, action = "page" })) { Actor = actor };
                var attempt = new BoundUserInterfaceMessageAttempt(actor, device, DigitalCameraUiKey.Key, stale);
                entities.EventBus.RaiseLocalEvent(device, ref attempt);
                Assert.That(attempt.Cancelled, Is.True);
                entities.EventBus.RaiseLocalEvent(device, (object) stale, true);

                ui.CloseUi(device, DigitalCameraUiKey.Key, actor);
                transforms.SetCoordinates(actor, map.GridCoords);
                Page(7);
                OpenComputer(entities, device, actor);
                Page(8);
            });
            await PumpUntil(pair, () => replies.ContainsKey(8));
            Assert.That(replies.Keys, Is.EquivalentTo(new[] { 2, 4, 8 }));

            async Task<JsonElement> News(int request, object payload)
            {
                await server.WaitPost(() => Send(payload));
                await PumpUntil(pair, () => replies.ContainsKey(request));
                using var result = JsonDocument.Parse(replies[request].Json);
                return result.RootElement.Clone();
            }

            var store = await GetSiteStore(server, server.EntMan.System<DigitalCameraSystem>());
            var uid = pair.Player!.UserId.UserId.ToString();
            Task<object> Role(string action) => store.Run(() => store.Moderate(
                new SiteRequest(action, Site: 16, Uid: uid, Text: "Fixture"), "control", true));

            var guest = await News(9, new { request = 9, site = 16, action = "feed" });
            Assert.That(guest.GetProperty("editor").GetBoolean(), Is.False);
            var forbidden = await News(10, new { request = 10, site = 16, action = "category", title = "News" });
            Assert.That(forbidden.GetProperty("error").GetString(), Is.EqualTo("forbidden"));
            await Role("grant_editor");
            var rubric = await News(11, new { request = 11, site = 16, action = "category", title = "News" });
            var draft = await News(12, new
            {
                request = 12, site = 16, action = "save", category = rubric.GetProperty("id").GetInt64(),
                title = "Port", bio = "Announcement", text = new string('x', 10000), photos = Array.Empty<int>(),
                videos = Array.Empty<long>(),
            });
            var id = draft.GetProperty("id").GetInt64();
            var version = draft.GetProperty("version").GetInt64();
            var publish = await News(13, new { request = 13, site = 16, action = "publish", id, version });
            Assert.That(publish.GetProperty("ok").GetBoolean(), Is.True);
            await Role("remove_editor");
            var saved = await News(14, new { request = 14, site = 16, action = "article", id });
            Assert.That(saved.GetProperty("article").GetProperty("text").GetString(), Has.Length.EqualTo(10000));
            Assert.That(saved.GetProperty("article").GetProperty("post_id").GetInt64(), Is.Positive);
            var denied = await News(15, new { request = 15, site = 16, action = "withdraw", id, version });
            Assert.That(denied.GetProperty("error").GetString(), Is.EqualTo("forbidden"));
            await server.WaitPost(() =>
            {
                server.EntMan.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                Send(new { request = 16, site = 16, action = "article", id });
            });
            await pair.RunTicksSync(5);
            Assert.That(replies.ContainsKey(16), Is.False);
        }
        finally
        {
            await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage -= Record);
        }

        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ActiveAdminWithoutAdminFlagCanModerateButCannotResetAccountsAndDeadminClosesEui()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var player = pair.Player!;
        var admins = server.ResolveDependency<IAdminManager>();
        var database = server.ResolveDependency<IServerDbManager>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var console = server.ResolveDependency<IServerConsoleHost>();
        var devices = server.EntMan.System<DigitalCameraSystem>();

        await server.WaitPost(() =>
        {
            config.SetCVar(CCVars.ConsoleLoginLocal, false);
            admins.ReloadAdmin(player);
        });
        await PoolManager.WaitUntil(server, () => !admins.IsAdmin(player));
        await server.WaitAssertion(() => Assert.That(devices.OpenAdminBrowser(player), Is.False));

        var store = await GetSiteStore(server, devices);
        var actor = new SiteActor(player.UserId.UserId.ToString(), player.Name, "Fixture character");
        var account = await store.Authenticate(12, "register", "moderation-fixture", FixturePassword, "", actor);
        var post = await store.Run(() => store.Publish(new SiteRequest("post", Site: 12, Text: "Fixture post"), account, actor));
        var discussion = await store.Run(() => JsonSerializer.SerializeToElement(store.Breddit(
            new SiteRequest("create", Site: 14, Board: "b", Title: "Moderation", Text: "Breddit fixture"), null, actor, []))
            .GetProperty("id").GetInt64());
        Task<bool> IsVisible() => store.Run(() => JsonSerializer.SerializeToElement(store.Breddit(
            new SiteRequest("board", Site: 14, Board: "b"), null, actor, []))
            .GetProperty("rows").EnumerateArray().Any(x => x.GetProperty("id").GetInt64() == discussion));
        Assert.That(await IsVisible(), Is.True);
        Assert.That(await store.Run(() => store.Feed(null, "", 0)), Has.Count.EqualTo(1));

        await database.AddAdminAsync(new Admin { UserId = player.UserId.UserId, Flags = new() { new AdminFlag { Flag = "DEBUG" } } });
        await server.WaitPost(() => admins.ReloadAdmin(player));
        await PoolManager.WaitUntil(server, () => admins.IsAdmin(player));
        LagoonAdminBrowserEui viewer = null!;
        await server.WaitAssertion(() =>
        {
            Assert.That(admins.HasAdminFlag(player, AdminFlags.Admin), Is.False);
            Assert.That(player.AttachedEntity, Is.Null);
            console.ExecuteCommand(player, LagoonAdminBrowser.Command);
            viewer = devices.GetAdminBrowser(player)!;
            Assert.That(viewer, Is.Not.Null);
        });

        void AdminRequest(object request) => pair.Client.ResolveDependency<IClientNetManager>().ClientSendMessage(new MsgEuiMessage
        {
            Id = viewer.Id,
            Message = new LagoonSiteAdminMessage(Encode(request)),
        });

        await pair.Client.WaitPost(() =>
        {
            AdminRequest(new { request = 1, site = 12, action = "reset", id = account.Id });
            AdminRequest(new { request = 2, site = 12, action = "hide", id = post, text = "Fixture moderation reason" });
        });
        await PumpUntil(pair, async () => (await store.Run(() => store.Feed(null, "", 0))).Count == 0);
        Assert.That(await store.Run(() => store.IsCurrent(account)), Is.True);
        Assert.That(await IsVisible(), Is.True);
        await pair.Client.WaitPost(() => AdminRequest(new
            { request = 4, site = 14, action = "br_hide", id = discussion, text = "Hidden by a current admin" }));
        await PumpUntil(pair, async () => !await IsVisible());

        await server.WaitAssertion(() =>
        {
            admins.DeAdmin(player);
            Assert.That(viewer.IsShutDown, Is.True);
            Assert.That(devices.GetAdminBrowser(player), Is.Null);
            viewer.HandleMessage(new LagoonSiteAdminMessage(Encode(new
                { request = 3, site = 12, action = "restore", id = post, text = "Stale viewer" })));
            viewer.HandleMessage(new LagoonSiteAdminMessage(Encode(new
                { request = 5, site = 14, action = "br_restore", id = discussion, text = "Stale viewer" })));
        });
        await pair.RunTicksSync(8);
        Assert.That(await IsVisible(), Is.False);
        Assert.That(await store.Run(() => store.Feed(null, "", 0)), Is.Empty);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RememberedComputerRestoresAccountForNewUserAndControlResetRevokesIt()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var other = await server.AddDummySession();
        var map = await pair.CreateTestMap();
        var devices = server.EntMan.System<DigitalCameraSystem>();
        var store = await GetSiteStore(server, devices);
        var creator = new SiteActor(pair.Player!.UserId.UserId.ToString(), pair.Player!.Name, "Fixture character");
        var account = await store.Authenticate(12, "register", "remember-fixture", FixturePassword, "", creator);
        var otherUid = other.UserId.UserId.ToString();
        IDictionary sessions = null!;
        var device = EntityUid.Invalid;
        var ownerDevice = EntityUid.Invalid;
        var firstBody = EntityUid.Invalid;
        var otherBody = EntityUid.Invalid;

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var ui = entities.System<SharedUserInterfaceSystem>();
            entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
            firstBody = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            otherBody = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            device = entities.SpawnAttachedTo("DLGalleryComputer", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, firstBody);
            server.PlayerMan.SetAttachedEntity(other, otherBody);
            OpenComputer(entities, device, firstBody);

            // Seed only the result of a successful native credential transfer so this test can
            // exercise the device lifecycle without provisioning a real HTTPS endpoint.
            sessions = (IDictionary) typeof(DigitalCameraSystem).GetField("_siteSessions", PrivateInstance)!.GetValue(devices)!;
            var loginType = typeof(DigitalCameraSystem).GetNestedType("SiteLogin", BindingFlags.NonPublic)!;
            sessions.Add((device, 12), Activator.CreateInstance(loginType, 1L, account, true, "Fixture device")!);
            ui.CloseUi(device, DigitalCameraUiKey.Key, firstBody);
            Assert.That(sessions.Contains((device, 12)), Is.True);
            OpenComputer(entities, device, otherBody);
            ui.RaiseUiMessage(device, DigitalCameraUiKey.Key,
                new LagoonSiteMessage(Encode(new { request = 1, site = 12, action = "page" })) { Actor = otherBody });
        });

        await PumpUntil(pair, async () =>
        {
            var result = JsonSerializer.SerializeToElement(await store.Run(() => store.Journal(12, otherUid, 0)));
            foreach (var row in result.GetProperty("rows").EnumerateArray())
                if (row.GetProperty("action").GetString() == "remembered" && row.GetProperty("account_id").GetInt64() == account.Id)
                    return true;
            return false;
        });

        // Two requests land during the same simulation turn. Once the revoke
        // reaches the writer the other device cannot publish behind it.
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var ui = entities.System<SharedUserInterfaceSystem>();
            ownerDevice = entities.SpawnAttachedTo("DLGalleryComputer", map.GridCoords);
            OpenComputer(entities, ownerDevice, firstBody);
            var loginType = sessions[(device, 12)]!.GetType();
            sessions.Add((ownerDevice, 12), Activator.CreateInstance(loginType, 2L, account, true, "Owner device")!);
            ui.RaiseUiMessage(ownerDevice, DigitalCameraUiKey.Key,
                new LagoonSiteMessage(Encode(new { request = 2, site = 12, action = "revoke", id = 1 })) { Actor = firstBody });
            ui.RaiseUiMessage(device, DigitalCameraUiKey.Key,
                new LagoonSiteMessage(Encode(new { request = 3, site = 12, action = "post", text = "too late" })) { Actor = otherBody });
        });
        await PumpUntil(pair, async () =>
        {
            var closed = false;
            await server.WaitPost(() => closed = !sessions.Contains((device, 12)));
            return closed;
        });
        Assert.That(await store.Run(() => store.Feed(null, otherUid, 0)), Is.Empty);
        Task<object> resetting = null!;
        await server.WaitPost(() => resetting = devices.ControlSites(JsonSerializer.SerializeToElement(new
            { site = 12, action = "reset", id = account.Id, actor_name = "fixture operator" })));
        await PoolManager.WaitUntil(server, () => resetting.IsCompleted);
        Assert.That(JsonSerializer.SerializeToElement(await resetting).GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(await store.Run(() => store.IsCurrent(account)), Is.False);
        await server.WaitAssertion(() =>
        {
            Assert.That(sessions.Contains((device, 12)), Is.False);
            Assert.That(sessions.Contains((ownerDevice, 12)), Is.False);
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            server.PlayerMan.SetAttachedEntity(other, null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TwinkerAcceptsPairedStillsOnlyAndKeepsThemWhenDevicesAreDestroyed()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var sites = entities.System<DigitalCameraSystem>();
        var store = await GetSiteStore(server, sites);
        var user = new SiteActor(pair.Player!.UserId.UserId.ToString(), pair.Player!.Name, "Creator");
        var identity = await store.Authenticate(12, "register", "photographer", FixturePassword, "", user);
        var follower = new SiteActor(Guid.NewGuid().ToString(), "visitor", "Reader");
        var reader = await store.Authenticate(12, "register", "visitor", FixturePassword, "", follower);
        await store.Run(() => store.Social(new SiteRequest("follow", 1, 12, identity.Id),
            reader, follower, TwinkerImages.Empty, new HashSet<long>()));

        using var image = new Image<Rgba32>(640, 360, new Rgba32(42, 127, 184));
        using var output = new MemoryStream();
        image.SaveAsJpeg(output);
        var jpeg = output.ToArray();
        var replies = new Dictionary<int, LagoonSiteReply>();
        var badge = -1;
        var clientNetwork = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var actor = EntityUid.Invalid;
        var camera = EntityUid.Invalid;
        var computer = EntityUid.Invalid;
        var cameraPhoto = 0;
        var localPhoto = 0;
        void Record(object? sender, object message)
        {
            if (message.GetType().Name != "BoundUIWrapMessage")
                return;
            switch (message.GetType().GetField("Message")?.GetValue(message))
            {
                case LagoonSiteReply reply: replies[reply.Request] = reply; break;
                case TwinkerBadgeMessage update: badge = update.Unread; break;
            }
        }
        void Send(object body) => entities.System<SharedUserInterfaceSystem>().RaiseUiMessage(computer, DigitalCameraUiKey.Key,
            new LagoonSiteMessage(Encode(body)) { Actor = actor });
        int[] Gallery(int request)
        {
            using var doc = JsonDocument.Parse(replies[request].Json);
            return doc.RootElement.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToArray();
        }
        await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage += Record);
        try
        {
            await server.WaitAssertion(() =>
            {
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                camera = entities.SpawnAttachedTo("DLDigitalCamera", map.GridCoords);
                computer = entities.SpawnAttachedTo("DLGalleryComputer", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player, actor);
                var sessions = (IDictionary) typeof(DigitalCameraSystem).GetField("_siteSessions", PrivateInstance)!.GetValue(sites)!;
                var type = typeof(DigitalCameraSystem).GetNestedType("SiteLogin", BindingFlags.NonPublic)!;
                sessions.Add((computer, 12), Activator.CreateInstance(type, 1L, identity, true, "Photo lab")!);
                OpenComputer(entities, computer, actor);
                var pcFiles = entities.GetComponent<DigitalCameraGalleryComponent>(computer);
                var cameraFiles = entities.GetComponent<DigitalCameraGalleryComponent>(camera);
                localPhoto = sites.AddCapture((computer, pcFiles), jpeg, false, 0);
                cameraPhoto = sites.AddCapture((camera, cameraFiles), jpeg, false, 0);
                sites.AddCapture((computer, pcFiles), [2,3], true, 1000);
                Send(new { request = 1, site = 12, action = "gallery" });
            });
            await PumpUntil(pair, () => replies.ContainsKey(1) && badge == 1);
            Assert.That(Gallery(1), Is.EqualTo(new[] { localPhoto }));
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.System<SharedHandsSystem>().TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
                var connect = new InteractUsingEvent(actor, camera, computer, map.GridCoords);
                entities.EventBus.RaiseLocalEvent(computer, connect);
                Assert.That(connect.Handled, Is.True);
                Send(new { request = 2, site = 12, action = "gallery" });
            });
            await PumpUntil(pair, () => replies.ContainsKey(2));
            Assert.That(Gallery(2), Is.EquivalentTo(new[] { localPhoto, cameraPhoto }));
            await server.WaitPost(() => Send(new { request = 3, site = 12, action = "post", photos = new[] { cameraPhoto } }));
            await PumpUntil(pair, () => replies.ContainsKey(3));
            Assert.That(replies[3].Json, Does.Contain("\"ok\":true"));
            await server.WaitAssertion(() =>
            {
                Assert.That(sites.GetUsed(computer), Is.EqualTo(jpeg.Length + 2));
                Assert.That(entities.System<SharedHandsSystem>().TrySetActiveHand(actor, null), Is.True);
                Send(new { request = 4, site = 12, action = "gallery" });
            });
            await PumpUntil(pair, () => replies.ContainsKey(4));
            Assert.That(Gallery(4), Is.EqualTo(new[] { localPhoto }));
            await server.WaitPost(() =>
            {
                entities.DeleteEntity(camera);
                entities.DeleteEntity(computer);
                server.PlayerMan.SetAttachedEntity(pair.Player, null);
            });
            var stored = await store.Run(() => store.ReadPhoto(new SiteRequest("image", 5, 12, 1, Target: "post"), reader));
            Assert.That(stored, Is.EqualTo(jpeg));
        }
        finally
        {
            await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage -= Record);
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BredditGuestUsesRealGalleryAndOnlySeesPublicPostsWhileOnline()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var sites = entities.System<DigitalCameraSystem>();
        var store = await GetSiteStore(server, sites);
        var actor = EntityUid.Invalid;
        var device = EntityUid.Invalid;
        var camera = EntityUid.Invalid;
        using var bitmap = new Image<Rgba32>(640, 360, new Rgba32(12, 144, 54));
        using var stream = new MemoryStream();
        bitmap.SaveAsJpeg(stream);
        var jpeg = stream.ToArray();
        int photo = 0, paired = 0;
        var network = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var replies = new Dictionary<int, LagoonSiteReply>();

        void Observe(object? sender, object message)
        {
            if (message.GetType().Name == "BoundUIWrapMessage" &&
                message.GetType().GetField("Message")?.GetValue(message) is LagoonSiteReply reply)
                replies[reply.Request] = reply;
        }

        void Send(object request) => entities.System<SharedUserInterfaceSystem>().RaiseUiMessage(device,
            DigitalCameraUiKey.Key, new LagoonSiteMessage(Encode(request)) { Actor = actor });

        async Task<JsonElement> Request(int id, object message)
        {
            await server.WaitPost(() => Send(message));
            await PumpUntil(pair, () => replies.ContainsKey(id));
            return JsonSerializer.Deserialize<JsonElement>(replies[id].Json);
        }

        await pair.Client.WaitPost(() => network.ReceivedSystemMessage += Observe);
        try
        {
            await server.WaitAssertion(() =>
            {
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                device = entities.SpawnAttachedTo("DLLagoonLaptop", map.GridCoords);
                camera = entities.SpawnAttachedTo("DLDigitalCamera", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
                OpenComputer(entities, device, actor);
                var files = entities.GetComponent<DigitalCameraGalleryComponent>(device);
                photo = sites.AddCapture((device, files), jpeg, false, 0);
                sites.AddCapture((device, files), [1, 2], true, 1000);
                paired = sites.AddCapture((camera, entities.GetComponent<DigitalCameraGalleryComponent>(camera)), jpeg, false, 0);
                Assert.That(entities.System<SharedHandsSystem>().TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
                var connect = new InteractUsingEvent(actor, camera, device, map.GridCoords);
                entities.EventBus.RaiseLocalEvent(device, connect);
                Assert.That(connect.Handled, Is.True);
            });
            var gallery = await Request(1, new { request = 1, site = 14, action = "gallery" });
            Assert.That(gallery.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()),
                Is.EquivalentTo(new[] { photo, paired }));
            var create = await Request(2, new
            {
                request = 2, site = 14, action = "create", board = "b", title = "Lab",
                photos = new[] { photo, paired }, spoiler = true,
            });
            Assert.That(create.GetProperty("ok").GetBoolean(), Is.True, create.GetRawText());
            var id = create.GetProperty("id").GetInt64();
            await server.WaitPost(() => entities.DeleteEntity(camera));
            var thread = await Request(3, new { request = 3, site = 14, action = "thread", id });
            Assert.That(thread.GetProperty("login").GetString(), Is.Empty);
            Assert.That(thread.GetProperty("root").GetProperty("anon_id").GetString(), Is.Not.Empty);
            Assert.That(thread.GetProperty("root").GetProperty("photos").GetInt32(), Is.EqualTo(2));
            Assert.That(thread.GetRawText(), Does.Not.Contain(pair.Player!.UserId.UserId.ToString()));
            var image = new SiteRequest("image", Site: 14, Id: id, Target: "post", Slot: 1);
            Assert.That(await store.Run(() => store.BredditImage(image)), Is.EqualTo(jpeg));
            // The account owner and the player at the keyboard may differ.
            // A remembered login may sign a reply but cannot disclose the
            // anonymous signature mapping in the thread delta.
            var owner = new SiteActor(Guid.NewGuid().ToString(), "Private owner", "Owner character");
            var login = await store.Authenticate(14, "register", "lab-guest", FixturePassword, "", owner);
            await server.WaitPost(() =>
            {
                var sessions = (IDictionary) typeof(DigitalCameraSystem).GetField("_siteSessions", PrivateInstance)!.GetValue(sites)!;
                var type = typeof(DigitalCameraSystem).GetNestedType("SiteLogin", BindingFlags.NonPublic)!;
                sessions.Add((device, 14), Activator.CreateInstance(type, 1L, login, true, "Laptop")!);
            });
            var accountPage = await Request(7, new { request = 7, site = 14, action = "page" });
            Assert.That(accountPage.GetProperty("login").GetString(), Is.EqualTo("lab-guest"));
            Assert.That(accountPage.GetProperty("can_revoke").GetBoolean(), Is.False);
            await pair.RunTicksSync(16);
            var reply = await Request(8, new { request = 8, site = 14, action = "reply", id, signed = true, text = $">>{id} Received" });
            Assert.That(reply.GetProperty("ok").GetBoolean(), Is.True, reply.GetRawText());
            var delta = await Request(9, new { request = 9, site = 14, action = "thread", id, after = id });
            var signed = delta.GetProperty("rows")[0];
            Assert.That(signed.GetProperty("login").GetString(), Is.EqualTo("lab-guest"));
            Assert.That(signed.GetProperty("anon_id").GetString(), Is.Empty);
            Assert.That(delta.TryGetProperty("sessions", out _), Is.False);
            Assert.That(delta.TryGetProperty("root", out _), Is.False);
            Assert.That(delta.GetRawText(), Does.Not.Contain(owner.Uid).And.Not.Contain(pair.Player.UserId.UserId.ToString()));
            Assert.That(delta.GetProperty("backlink_updates")[0].GetProperty("id").GetInt64(), Is.EqualTo(id));

            var denied = await Request(4, new { request = 4, site = 14, action = "br_hide", id, text = "Not an admin" });
            Assert.That(denied.GetProperty("ok").GetBoolean(), Is.False);

            Task<object> hiding = null!;
            await server.WaitPost(() => hiding = sites.ControlSites(JsonSerializer.SerializeToElement(new
                { site = 14, action = "br_hide", id, text = "Control fixture", actor_name = "operator" })));
            await PoolManager.WaitUntil(server, () => hiding.IsCompleted);
            Assert.That(JsonSerializer.SerializeToElement(await hiding).GetProperty("ok").GetBoolean(), Is.True);
            await PumpUntil(pair, () => replies.ContainsKey(0));
            Assert.That(replies[0].Json, Does.Contain("\"site\":14"));
            var hidden = await Request(5, new { request = 5, site = 14, action = "thread", id });
            Assert.That(hidden.GetProperty("error").GetString(), Is.EqualTo("not_found"));
            await store.Run(() =>
            {
                Assert.Throws<ArgumentException>(() => store.BredditImage(image));
                Assert.That(store.BredditImage(image, moderate: true), Is.EqualTo(jpeg));
                return true;
            });
            await server.WaitPost(() =>
            {
                entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                Send(new { request = 6, site = 14, action = "board", board = "b" });
            });
            await pair.RunTicksSync(6);
            Assert.That(replies.ContainsKey(6), Is.False);
        }
        finally
        {
            await pair.Client.WaitPost(() => network.ReceivedSystemMessage -= Observe);
            await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DLChatRequiresLoginDeliversOnlyToActiveAccountAndDropsAccessOnLogout()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var sites = entities.System<DigitalCameraSystem>();
        var store = await GetSiteStore(server, sites);
        var owner = new SiteActor(Guid.NewGuid().ToString(), "Creator", "Other body");
        var peer = new SiteActor(Guid.NewGuid().ToString(), "Contact", "Other person");
        var login = await store.Authenticate(15, "register", "messenger", FixturePassword, "", owner);
        var sender = await store.Authenticate(15, "register", "recipient", FixturePassword, "", peer);
        var actor = EntityUid.Invalid;
        var device = EntityUid.Invalid;
        using var bitmap = new Image<Rgba32>(640, 360, new Rgba32(12, 144, 54));
        using var stream = new MemoryStream();
        bitmap.SaveAsJpeg(stream);
        var jpeg = stream.ToArray();
        int photo = 0;
        var network = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var replies = new Dictionary<int, LagoonSiteReply>();
        var notices = new List<DLChatBadgeMessage>();
        void Observe(object? source, object message)
        {
            if (message.GetType().Name != "BoundUIWrapMessage")
                return;
            var nested = message.GetType().GetField("Message")?.GetValue(message);
            if (nested is LagoonSiteReply reply)
                replies[reply.Request] = reply;
            if (nested is DLChatBadgeMessage badge)
                notices.Add(badge);
        }

        async Task<JsonElement> Request(int id, object message)
        {
            await server.WaitPost(() => entities.System<SharedUserInterfaceSystem>().RaiseUiMessage(device,
                DigitalCameraUiKey.Key, new LagoonSiteMessage(Encode(message)) { Actor = actor }));
            await PumpUntil(pair, () => replies.ContainsKey(id));
            return JsonSerializer.Deserialize<JsonElement>(replies[id].Json);
        }

        await pair.Client.WaitPost(() => network.ReceivedSystemMessage += Observe);
        try
        {
            await server.WaitAssertion(() =>
            {
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                device = entities.SpawnAttachedTo("DLLagoonLaptop", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
                OpenComputer(entities, device, actor);
                photo = sites.AddCapture((device, entities.GetComponent<DigitalCameraGalleryComponent>(device)), jpeg, false, 0);
            });
            var denied = await Request(1, new { request = 1, site = 15, action = "inbox" });
            Assert.That(denied.GetProperty("error").GetString(), Is.EqualTo("forbidden"));
            await server.WaitPost(() =>
            {
                var sessions = (IDictionary) typeof(DigitalCameraSystem).GetField("_siteSessions", PrivateInstance)!.GetValue(sites)!;
                var type = typeof(DigitalCameraSystem).GetNestedType("SiteLogin", BindingFlags.NonPublic)!;
                sessions.Add((device, 15), Activator.CreateInstance(type, 1L, login, true, "Laptop")!);
            });
            var page = await Request(2, new { request = 2, site = 15, action = "page" });
            Assert.That(page.GetProperty("can_revoke").GetBoolean(), Is.False);
            var gallery = await Request(3, new { request = 3, site = 15, action = "gallery" });
            Assert.That(gallery.GetProperty("external").GetBoolean(), Is.False);
            Assert.That(gallery.GetProperty("rows")[0].GetProperty("id").GetInt32(), Is.EqualTo(photo));
            var external = await Request(4, new { request = 4, site = 15, action = "external" });
            Assert.That(external.GetProperty("error").GetString(), Is.EqualTo("forbidden"));
            var opened = await Request(5, new { request = 5, site = 15, action = "direct", id = sender.Id });
            Assert.That(opened.GetProperty("ok").GetBoolean(), Is.True, opened.GetRawText());
            var chat = opened.GetProperty("id").GetInt64();
            var sent = await Request(6, new { request = 6, site = 15, action = "send", id = chat, photos = new[] { photo } });
            Assert.That(sent.GetProperty("ok").GetBoolean(), Is.True, sent.GetRawText());
            var image = new SiteRequest("image", Site: 15, Id: sent.GetProperty("id").GetInt64(), Target: "message");
            Assert.That(await store.Run(() => store.DLChatImage(image, sender)), Is.EqualTo(jpeg));

            var changes = new DLChatChanges();
            await store.Run(() => store.DLChat(new SiteRequest("send", Site: 15, Id: chat, Text: "Private hello"),
                sender, peer, [], changes));
            await server.WaitPost(() => typeof(DigitalCameraSystem).GetMethod("RefreshDLChatReaders", PrivateInstance)!
                .Invoke(sites, [changes, null]));
            await PumpUntil(pair, () => notices.Any(x => x.Chat == chat));
            var notification = notices.Last(x => x.Chat == chat);
            Assert.That(notification.Unread, Is.EqualTo(1));
            Assert.That(notification.Preview, Does.Contain("Private hello").And.Not.Contain(peer.Uid));
            var logout = await Request(7, new { request = 7, site = 15, action = "logout" });
            Assert.That(logout.GetProperty("ok").GetBoolean(), Is.True);
            await PumpUntil(pair, () => notices.Last().Unread == 0);
            var privateChat = await Request(8, new { request = 8, site = 15, action = "chat", id = chat });
            Assert.That(privateChat.GetProperty("error").GetString(), Is.EqualTo("forbidden"));
            var count = notices.Count;
            await server.WaitPost(() => typeof(DigitalCameraSystem).GetMethod("RefreshDLChatReaders", PrivateInstance)!
                .Invoke(sites, [changes, null]));
            await pair.RunTicksSync(30);
            Assert.That(notices.Count, Is.EqualTo(count));
        }
        finally
        {
            await pair.Client.WaitPost(() => network.ReceivedSystemMessage -= Observe);
            await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeepTradeBrowserProtectsPrivateStateAndClosesEvenWhenOffline()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var devices = entities.System<DigitalCameraSystem>();
        var exchange = entities.System<ExchangeSystem>();
        var ui = entities.System<SharedUserInterfaceSystem>();
        var clientNetwork = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var replies = new Dictionary<int, JsonElement>();
        var actor = EntityUid.Invalid;
        var device = EntityUid.Invalid;
        void Record(object? sender, object message)
        {
            if (message.GetType().Name == "BoundUIWrapMessage" &&
                message.GetType().GetField("Message")?.GetValue(message) is LagoonSiteReply reply)
                replies[reply.Request] = JsonSerializer.Deserialize<JsonElement>(reply.Json);
        }
        void Send(object request) => ui.RaiseUiMessage(device, DigitalCameraUiKey.Key,
            new LagoonSiteMessage(Encode(request)) { Actor = actor });
        void Market(int request) => Send(new { request, site = 17, action = "market", asset = "ideas", units = 100, period = 6 });
        var sessions = (IDictionary) typeof(DigitalCameraSystem).GetField("_sessions", PrivateInstance)!.GetValue(devices)!;
        DeepTradeSession? Current()
        {
            var session = sessions[device]!;
            return (DeepTradeSession?) session.GetType().GetField("Trade")!.GetValue(session);
        }

        await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage += Record);
        try
        {
            await server.WaitAssertion(() =>
            {
                server.CfgMan.SetCVar(ExchangeCVars.Enabled, true);
                server.CfgMan.SetCVar(CVars.TransferHttpEndpoint, string.Empty);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                device = entities.SpawnAttachedTo("DLLagoonLaptop", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
                OpenComputer(entities, device, actor);
                Market(100);
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                Market(101);
            });
            await PumpUntil(pair, () => replies.ContainsKey(101));
            Assert.That(replies.ContainsKey(100), Is.False);
            Assert.That(replies[101].GetProperty("wallet").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(replies[101].GetProperty("assets").GetArrayLength(), Is.EqualTo(3));
            await server.WaitAssertion(() => Send(new { request = 102, site = 17, action = "wallet" }));
            await PumpUntil(pair, () => replies.ContainsKey(102));
            var address = replies[102].GetProperty("wallets")[0].GetProperty("address").GetString()!;
            await server.WaitAssertion(() => Send(new { request = 103, site = 17, action = "first", address }));
            await PumpUntil(pair, () => replies.ContainsKey(103));
            Assert.That(replies[103].GetProperty("error").GetString(), Is.EqualTo("secure_required"));

            // The test transport has no HTTPS. Authenticate in the exchange layer,
            // then use the real browser route and observe its actual network replies.
            Task<DeepTradeResult> login = null!;
            DeepTradeSession active = null!;
            await server.WaitAssertion(() =>
            {
                active = Current()!;
                login = exchange.RunDeepTrade(pair.Player!, device, active,
                    new("login", "", 0, address, "", FixturePassword), () => true);
            });
            await PoolManager.WaitUntil(server, () => login.IsCompleted);
            await login;
            var expiry = active.Until;
            await server.WaitAssertion(() =>
            {
                var clock = server.ResolveDependency<Robust.Shared.Timing.IGameTiming>();
                Assert.That((active.Until - clock.RealTime).TotalSeconds, Is.InRange(895.0, 900.0));
                Market(104);
            });
            await PumpUntil(pair, () => replies.ContainsKey(104));
            Assert.That(replies[104].GetProperty("wallet").GetProperty("address").GetString(), Is.EqualTo(address));
            Assert.That(replies[104].GetRawText(), Does.Not.Contain(FixturePassword).And.Not.Contain(active.Version.ToString()));
            Assert.That(active.Until, Is.EqualTo(expiry), "Polling must not keep an abandoned wallet alive");
            await server.WaitAssertion(() => Send(new { request = 105, site = 17, action = "history" }));
            await PumpUntil(pair, () => replies.ContainsKey(105));
            Assert.That(replies[105].GetProperty("rows").ValueKind, Is.EqualTo(JsonValueKind.Array));
            await server.WaitAssertion(() =>
            {
                entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                Market(106);
                var state = sessions[device]!;
                var deadline = (TimeSpan) state.GetType().GetField("TradeOfflineUntil")!.GetValue(state)!;
                var clock = server.ResolveDependency<Robust.Shared.Timing.IGameTiming>();
                Assert.That((deadline - clock.RealTime).TotalSeconds, Is.InRange(29.5, 30.0));
                Assert.That(active.Address, Is.EqualTo(address));
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                Market(107);
            });
            await PumpUntil(pair, () => replies.ContainsKey(107));
            Assert.That(replies.ContainsKey(106), Is.False);
            Assert.That(replies[107].GetProperty("wallet").GetProperty("address").GetString(), Is.EqualTo(address));
            await server.WaitAssertion(() =>
            {
                entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                Market(108);
                ui.RaiseUiMessage(device, DigitalCameraUiKey.Key, new LagoonBrowserCommandMessage(
                    new LagoonBrowserCommand(LagoonBrowserAction.Close)) { Actor = actor });
                Assert.That(Current(), Is.Null);
                Assert.That(active.Address, Is.Empty);
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                Market(109);
            });
            await PumpUntil(pair, () => replies.ContainsKey(109));
            Assert.That(replies[109].GetProperty("wallet").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }
        finally
        {
            await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage -= Record);
            await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        }
        await pair.CleanReturnAsync();
    }

    private static void OpenComputer(IEntityManager entities, EntityUid device, EntityUid actor)
    {
        if (entities.TryGetComponent<ApcPowerReceiverComponent>(device, out var power))
        {
            power.NeedsPower = false;
            power.Powered = true;
        }

        entities.EventBus.RaiseLocalEvent(device, new ActivateInWorldEvent(actor, device, true));
        Assert.That(entities.System<SharedUserInterfaceSystem>().IsUiOpen(device, DigitalCameraUiKey.Key, actor), Is.True);
    }

    private static async Task<LagoonSitesStore> GetSiteStore(RobustIntegrationTest.ServerIntegrationInstance server,
        DigitalCameraSystem devices)
    {
        LagoonSitesStore store = null!;
        await server.WaitPost(() => store = (LagoonSitesStore) typeof(DigitalCameraSystem)
            .GetProperty("Sites", PrivateInstance)!.GetValue(devices)!);
        return store;
    }

    private static string Encode(object request) => Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static Task PumpUntil(RobustIntegrationTest.TestPair pair, Func<bool> predicate) =>
        PumpUntil(pair, () => Task.FromResult(predicate()));

    private static async Task PumpUntil(RobustIntegrationTest.TestPair pair, Func<Task<bool>> predicate)
    {
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (await predicate())
                return;
            await pair.RunTicksSync(5);
        }
        Assert.Fail("LagoonNet did not complete the request within 600 ticks.");
    }
}
