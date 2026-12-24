using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Content.Server._DeepLagoon.Apartments;
using Content.Server.Arcade;
using Content.Server.Arcade.BlockGame;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Arcade;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonArcadeSessionTests : RobustIntegrationTest
{
    [Test]
    public async Task HostedGameClearsHeldInputsAndFinishesOutsideCabinetScores()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var scores = entities.System<ArcadeSystem>();
            var cabinet = entities.SpawnAttachedTo("BlockGameArcade", map.GridCoords);
            var cabinetGame = entities.GetComponent<BlockGameArcadeComponent>(cabinet);
            cabinetGame.Player = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var before = scores.GetGlobalHighscores().Count;
            var results = new List<int>();
            var hosted = new BlockGame(results.Add);
            hosted.StartGame();

            var initial = hosted.Snapshot().Field;
            hosted.ProcessInput(BlockGamePlayerAction.StartLeft);
            hosted.ProcessInput(BlockGamePlayerAction.SoftdropStart);
            hosted.PauseAndReleaseInputs();
            hosted.GameTick(1);
            hosted.ProcessInput(BlockGamePlayerAction.Unpause);
            hosted.GameTick(0.16f);
            Assert.That(hosted.Snapshot().Field, Is.EqualTo(initial));

            for (var i = 0; i < 32; i++)
                hosted.ProcessInput(BlockGamePlayerAction.Harddrop);
            hosted.GameTick(1);
            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results.Single(), Is.EqualTo(hosted.Snapshot().Points));
            Assert.That(scores.GetGlobalHighscores(), Has.Count.EqualTo(before));

            cabinetGame.Game!.StartGame();
            for (var i = 0; i < 32; i++)
                cabinetGame.Game.ProcessInput(BlockGamePlayerAction.Harddrop);
            Assert.That(scores.GetGlobalHighscores(), Has.Count.EqualTo(before + 1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CoveragePausesInputFloodIsBoundedAndClosingInvalidatesRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var clientNetwork = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var actor = EntityUid.Invalid;
        var device = EntityUid.Invalid;
        var replies = new Dictionary<int, LagoonSiteReply>();

        void Record(object sender, object message)
        {
            if (message.GetType().Name == "BoundUIWrapMessage" &&
                message.GetType().GetField("Message")?.GetValue(message) is LagoonSiteReply reply)
                replies[reply.Request] = reply;
        }

        void Send(object request)
        {
            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            entities.System<SharedUserInterfaceSystem>().RaiseUiMessage(device, DigitalCameraUiKey.Key,
                new LagoonSiteMessage(payload) { Actor = actor });
        }

        void Input(int round, string action) =>
            entities.System<SharedUserInterfaceSystem>().RaiseUiMessage(device, DigitalCameraUiKey.Key,
                new LagoonArcadeInput(round, action) { Actor = actor });

        async Task<JsonElement> Reply(int id)
        {
            for (var i = 0; i < 120 && !replies.ContainsKey(id); i++)
                await pair.RunTicksSync(5);
            Assert.That(replies.ContainsKey(id), Is.True, $"LagoonNet reply {id}");
            using var document = JsonDocument.Parse(replies[id].Json);
            return document.RootElement.Clone();
        }

        await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage += Record);
        try
        {
            await server.WaitAssertion(() =>
            {
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                device = entities.SpawnAttachedTo("DLLagoonLaptop", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
                if (entities.TryGetComponent<ApcPowerReceiverComponent>(device, out var power))
                {
                    power.NeedsPower = false;
                    power.Powered = true;
                }

                entities.EventBus.RaiseLocalEvent(device, new ActivateInWorldEvent(actor, device, true));
                Assert.That(entities.System<SharedUserInterfaceSystem>().IsUiOpen(device, DigitalCameraUiKey.Key, actor), Is.True);
                Send(new { request = 1, site = 18, action = "start" });
            });
            var started = (await Reply(1)).GetProperty("frame");
            var round = started.GetProperty("round").GetInt32();
            Assert.That(round, Is.Positive);
            Assert.That(started.GetProperty("status").GetString(), Is.EqualTo("running"));

            await server.WaitAssertion(() =>
            {
                Input(round, "left");
                entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                Send(new { request = 2, site = 18, action = "state" });
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                Send(new { request = 3, site = 18, action = "state" });
            });
            var paused = (await Reply(3)).GetProperty("frame");
            Assert.That(replies.ContainsKey(2), Is.False);
            Assert.That(paused.GetProperty("round").GetInt32(), Is.EqualTo(round));
            Assert.That(paused.GetProperty("status").GetString(), Is.EqualTo("paused"));
            Assert.That(paused.GetProperty("reason").GetString(), Is.EqualTo("offline"));

            await server.WaitAssertion(() =>
            {
                // Fill the limiter while paused. Resume and drops in the same window stay blocked.
                for (var i = 0; i < 64; i++)
                    Input(round, "rotate");
                Input(round, "resume");
                for (var i = 0; i < 100; i++)
                    Input(round, "drop");
                Input(round, "pause");
                Send(new { request = 4, site = 18, action = "state" });
            });
            var flood = (await Reply(4)).GetProperty("frame");
            Assert.That(flood.GetProperty("status").GetString(), Is.EqualTo("paused"));
            Assert.That(flood.GetProperty("points").GetInt32(), Is.Zero);

            await server.WaitAssertion(() =>
            {
                Input(0, "close");
                Send(new { request = 5, site = 18, action = "state" });
                Send(new { request = 6, site = 18, action = "submit", id = round, text = "Arcade fixture" });
            });
            Assert.That((await Reply(5)).GetProperty("frame").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That((await Reply(6)).GetProperty("error").GetString(), Is.EqualTo("not_found"));
        }
        finally
        {
            await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage -= Record);
        }

        await pair.CleanReturnAsync();
    }
}
