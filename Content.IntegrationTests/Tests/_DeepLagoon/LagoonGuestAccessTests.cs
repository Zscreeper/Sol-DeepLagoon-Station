#nullable enable annotations

using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._NF.Bank;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.CCVar;
using Content.Shared.Eui;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonGuestAccessTests : RobustIntegrationTest
{
    [Test]
    public async Task PublicationAndCharacterProgressRequireTheMatchingServerAuthority()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var sites = entities.System<DigitalCameraSystem>();
        var ui = entities.System<SharedUserInterfaceSystem>();
        var player = pair.Player!;
        var admins = server.ResolveDependency<IAdminManager>();
        var database = server.ResolveDependency<IServerDbManager>();
        var clientNetwork = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var replies = new Dictionary<int, JsonElement>();
        var actor = EntityUid.Invalid;
        var device = EntityUid.Invalid;

        void Observe(object? sender, object message)
        {
            if (message.GetType().Name == "BoundUIWrapMessage" &&
                message.GetType().GetField("Message")?.GetValue(message) is LagoonSiteReply reply)
                replies[reply.Request] = JsonSerializer.Deserialize<JsonElement>(reply.Json);
        }

        void Send(object message) => ui.RaiseUiMessage(device, DigitalCameraUiKey.Key,
            new LagoonSiteMessage(Encode(message)) { Actor = actor });

        async Task<JsonElement> Request(int id, object message)
        {
            await server.WaitPost(() => Send(message));
            await PumpUntil(pair, () => replies.ContainsKey(id));
            return replies[id];
        }

        async Task<JsonElement> Control(object message)
        {
            Task<object> pending = null!;
            await server.WaitPost(() => pending = sites.ControlSites(JsonSerializer.SerializeToElement(message)));
            await PumpUntil(pair, () => pending.IsCompleted);
            return JsonSerializer.SerializeToElement(await pending);
        }

        await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage += Observe);
        try
        {
            await server.WaitAssertion(() =>
            {
                server.CfgMan.SetCVar(CCVars.ConsoleLoginLocal, false);
                admins.ReloadAdmin(player);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                device = entities.SpawnAttachedTo("DLGalleryComputer", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(player, actor);
                if (entities.TryGetComponent<ApcPowerReceiverComponent>(device, out var power))
                {
                    power.NeedsPower = false;
                    power.Powered = true;
                }
                entities.EventBus.RaiseLocalEvent(device, new ActivateInWorldEvent(actor, device, true));
                Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, actor), Is.True);
                Send(new { request = 1, site = 19, action = "search" });
            });
            await pair.RunTicksSync(5);
            Assert.That(replies.ContainsKey(1), Is.False);
            await PoolManager.WaitUntil(server, () => !admins.IsAdmin(player));
            await server.WaitAssertion(() =>
            {
                Assert.That(sites.OpenAdminBrowser(player), Is.False);
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
            });

            var draft = await Control(new
            {
                site = 19, action = "draft", address = "reef", title = "Reef", enabled = true,
                actor_name = "fixture operator", text = Convert.ToBase64String(Encoding.UTF8.GetBytes("<p>Reef</p>")),
            });
            Assert.That(draft.GetProperty("ok").GetBoolean(), Is.True, draft.GetRawText());
            var id = draft.GetProperty("id").GetInt64();
            var version = draft.GetProperty("version").GetInt64();

            await server.WaitPost(() => Send(new
            {
                request = 2, site = 19, action = "publish", id, version, after = 0,
                actor_name = "fixture operator", text = "Forged publication",
            }));
            var before = await Request(3, new { request = 3, site = 19, action = "check", address = "reef" });
            Assert.That(before.GetProperty("version").GetInt64(), Is.Zero);
            Assert.That(replies.ContainsKey(2), Is.False);

            var published = await Control(new
            {
                site = 19, action = "publish", id, version, after = 0, actor_name = "fixture operator", text = "Publish",
            });
            Assert.That(published.GetProperty("ok").GetBoolean(), Is.True, published.GetRawText());
            var search = await Request(4, new { request = 4, site = 19, action = "search", query = "reef" });
            Assert.That(search.GetProperty("rows")[0].GetProperty("version").GetInt64(), Is.EqualTo(version));
            var bookmark = await Request(5, new { request = 5, site = 19, action = "bookmark", address = "reef", enabled = true });
            Assert.That(bookmark.GetProperty("rows")[0].GetString(), Is.EqualTo("reef"));

            var text = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"answer":"42"}"""));
            await server.WaitPost(() =>
            {
                var identity = entities.EnsureComponent<BankCharacterComponent>(actor);
                identity.User = Guid.NewGuid();
                identity.Profile = 42;
            });
            var borrowed = await Request(6, new { request = 6, site = 19, action = "save", id, version, after = 0, text });
            Assert.That(borrowed.GetProperty("error").GetString(), Is.EqualTo("forbidden"));

            await server.WaitPost(() =>
            {
                entities.GetComponent<BankCharacterComponent>(actor).User = player.UserId.UserId;
                Send(new { request = 7, site = 19, action = "save", id, version, after = 0, text, profile = 777 });
            });
            var saved = await Request(8, new { request = 8, site = 19, action = "save", id, version, after = 0, text });
            Assert.That(saved.GetProperty("saveVersion").GetInt64(), Is.EqualTo(1));
            Assert.That(replies.ContainsKey(7), Is.False);
            var denied = await Request(9, new { request = 9, site = 19, action = "hide", id, version, text = "Player moderation" });
            Assert.That(denied.GetProperty("error").GetString(), Is.EqualTo("forbidden"));

            await database.AddAdminAsync(new Admin { UserId = player.UserId.UserId, Flags = new() { new AdminFlag { Flag = "DEBUG" } } });
            await server.WaitPost(() => admins.ReloadAdmin(player));
            await PoolManager.WaitUntil(server, () => admins.IsAdmin(player));
            LagoonAdminBrowserEui viewer = null!;
            await server.WaitAssertion(() =>
            {
                Assert.That(sites.OpenAdminBrowser(player), Is.True);
                viewer = sites.GetAdminBrowser(player)!;
            });
            replies.Remove(0);
            await pair.Client.WaitPost(() => pair.Client.ResolveDependency<IClientNetManager>().ClientSendMessage(new MsgEuiMessage
            {
                Id = viewer.Id,
                Message = new LagoonSiteAdminMessage(Encode(new
                    { request = 10, site = 19, action = "hide", id, version, text = "Admin review" })),
            }));
            await PumpUntil(pair, () => replies.ContainsKey(0));
            var hidden = await Request(11, new { request = 11, site = 19, action = "check", address = "reef" });
            Assert.That(hidden.GetProperty("version").GetInt64(), Is.Zero);
            var unpublished = await Control(new
            {
                site = 19, action = "unpublish", id, version, after = version, actor_name = "fixture operator", text = "Withdraw",
            });
            Assert.That(unpublished.GetProperty("ok").GetBoolean(), Is.True, unpublished.GetRawText());
            var missing = await Request(12, new { request = 12, site = 19, action = "bookmark", address = "reef", enabled = true });
            Assert.That(missing.GetProperty("error").GetString(), Is.EqualTo("not_found"));

            await server.WaitPost(() =>
            {
                admins.DeAdmin(player);
                Assert.That(viewer.IsShutDown, Is.True);
                entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                Send(new { request = 13, site = 19, action = "bookmarks" });
            });
            await pair.RunTicksSync(5);
            Assert.That(replies.ContainsKey(13), Is.False);
        }
        finally
        {
            await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage -= Observe);
            await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(player, null));
        }
        await pair.CleanReturnAsync();
    }

    private static string Encode(object request) => Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task PumpUntil(RobustIntegrationTest.TestPair pair, Func<bool> predicate)
    {
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (predicate())
                return;
            await pair.RunTicksSync(5);
        }
        Assert.Fail("LagoonNet did not complete the request within 600 ticks.");
    }
}
