using System.Collections;
using System.Collections.Generic;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Arcade.BlockGame;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Arcade;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonArcadePublicationTests : RobustIntegrationTest
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public async Task GameBuiPublishesOnlyServerResultsAndExpiresDisconnectedRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        SharedUserInterfaceSystem ui = default!;
        var clientNetwork = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
        var replies = new Dictionary<int, LagoonSiteReply>();
        var device = EntityUid.Invalid;
        var actor = EntityUid.Invalid;
        const string characterAtFinish = "Arcade Fixture Character";
        const string alias = "Puzzle Fixture";

        void Record(object _, object message)
        {
            if (message.GetType().Name == "BoundUIWrapMessage" &&
                message.GetType().GetField("Message")?.GetValue(message) is LagoonSiteReply reply)
                replies[reply.Request] = reply;
        }

        void Send(object request)
        {
            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            ui.RaiseUiMessage(device, DigitalCameraUiKey.Key, new LagoonSiteMessage(payload) { Actor = actor });
        }

        void Input(int round, string command) =>
            ui.RaiseUiMessage(device, DigitalCameraUiKey.Key, new LagoonArcadeInput(round, command) { Actor = actor });

        async Task<JsonElement> WaitForReply(int id)
        {
            for (var i = 0; i < 120 && !replies.ContainsKey(id); i++)
                await pair.RunTicksSync(5);
            Assert.That(replies.ContainsKey(id), Is.True, $"LagoonNet reply {id}");
            using var document = JsonDocument.Parse(replies[id].Json);
            return document.RootElement.Clone();
        }

        async Task<JsonElement> Control(object command)
        {
            Task<object> response = null!;
            await server.WaitPost(() => response = entities.System<DigitalCameraSystem>()
                .ControlSites(JsonSerializer.SerializeToElement(command)));
            for (var i = 0; i < 120 && !response.IsCompleted; i++)
                await pair.RunTicksSync(5);
            Assert.That(response.IsCompleted, Is.True);
            return JsonSerializer.SerializeToElement(await response);
        }

        await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage += Record);
        try
        {
            await server.WaitAssertion(() =>
            {
                ui = entities.System<SharedUserInterfaceSystem>();
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                device = entities.SpawnAttachedTo("DLGalleryComputer", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
                entities.System<MetaDataSystem>().SetEntityName(actor, characterAtFinish);
                if (entities.TryGetComponent<ApcPowerReceiverComponent>(device, out var power))
                {
                    power.NeedsPower = false;
                    power.Powered = true;
                }

                entities.EventBus.RaiseLocalEvent(device, new ActivateInWorldEvent(actor, device, true));
                Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, actor), Is.True);
                Send(new { request = 1, site = 18, action = "start" });
            });
            var start = (await WaitForReply(1)).GetProperty("frame");
            var round = start.GetProperty("round").GetInt32();
            var foreignId = round == 1 ? 2 : 1;

            await server.WaitAssertion(() =>
            {
                Input(foreignId, "close");
                Input(foreignId, "drop");
                Send(new { request = 2, site = 18, action = "state" });
                for (var i = 0; i < 32; i++)
                    Input(round, "drop");
                Send(new { request = 3, site = 18, action = "state" });
                entities.System<MetaDataSystem>().SetEntityName(actor, "Name changed after game");
            });
            var unchanged = (await WaitForReply(2)).GetProperty("frame");
            Assert.That(unchanged.GetProperty("round").GetInt32(), Is.EqualTo(round));
            Assert.That(unchanged.GetProperty("points").GetInt32(), Is.Zero);
            var finished = (await WaitForReply(3)).GetProperty("frame");
            Assert.That(finished.GetProperty("status").GetString(), Is.EqualTo("finished"));
            var score = finished.GetProperty("points").GetInt32();
            Assert.That(score, Is.Positive);

            await server.WaitPost(() =>
            {
                Send(new { request = 4, site = 18, action = "submit", id = foreignId, text = alias });
                Send(new { request = 5, site = 18, action = "submit", id = round, text = alias });
            });
            Assert.That((await WaitForReply(4)).GetProperty("error").GetString(), Is.EqualTo("not_found"));
            Assert.That((await WaitForReply(5)).GetProperty("submitted").GetBoolean(), Is.True);
            await server.WaitPost(() => Send(new { request = 6, site = 18, action = "submit", id = round, text = "Different Alias" }));
            Assert.That((await WaitForReply(6)).GetProperty("mine").GetProperty("alias").GetString(), Is.EqualTo(alias));
            await server.WaitPost(() =>
            {
                Send(new { request = 7, site = 18, action = "board" });
                Send(new { request = 8, site = 18, action = "scores" });
                Send(new { request = 11, site = 18, action = "state" });
            });
            Assert.That((await WaitForReply(11)).GetProperty("frame").GetProperty("published").GetBoolean(), Is.True);
            var board = await WaitForReply(7);
            var rows = board.GetProperty("rows");
            Assert.That(rows.GetArrayLength(), Is.EqualTo(1));
            var row = rows[0];
            Assert.That(row.EnumerateObject().Select(field => field.Name),
                Is.EquivalentTo(new[] { "id", "rank", "alias", "character", "score", "created" }));
            Assert.That(board.GetRawText(), Does.Not.Contain(pair.Player!.UserId.UserId.ToString()));
            Assert.That(row.GetProperty("character").GetString(), Is.EqualTo(characterAtFinish));
            Assert.That(row.GetProperty("alias").GetString(), Is.EqualTo(alias));
            Assert.That(row.GetProperty("score").GetInt32(), Is.EqualTo(score));
            Assert.That((await WaitForReply(8)).GetProperty("error").GetString(), Is.EqualTo("forbidden"));

            var id = row.GetProperty("id").GetInt64();
            const string actor_name = "Control arcade test";
            var staff = await Control(new { site = 18, action = "scores", actor_name });
            Assert.That(staff.GetProperty("rows")[0].GetProperty("owner_uid").GetString(),
                Is.EqualTo(pair.Player.UserId.UserId.ToString()));
            var hidden = await Control(new { site = 18, action = "hide", actor_name, id, text = "Moderation test" });
            Assert.That(hidden.GetProperty("ok").GetBoolean(), Is.True);
            await server.WaitPost(() => Send(new { request = 12, site = 18, action = "board" }));
            var afterHide = await WaitForReply(12);
            Assert.That(afterHide.GetProperty("rows").GetArrayLength(), Is.Zero);
            Assert.That(afterHide.GetProperty("mine").GetProperty("hidden").GetBoolean(), Is.True);
            var restored = await Control(new { site = 18, action = "restore", actor_name, id, text = "Restore test" });
            Assert.That(restored.GetProperty("ok").GetBoolean(), Is.True);
            await server.WaitPost(() => Send(new { request = 13, site = 18, action = "board" }));
            Assert.That((await WaitForReply(13)).GetProperty("rows")[0].GetProperty("id").GetInt64(), Is.EqualTo(id));

            await server.WaitAssertion(() =>
            {
                var timing = server.ResolveDependency<IGameTiming>();
                var cameras = entities.System<DigitalCameraSystem>();
                var session = ((IDictionary) typeof(DigitalCameraSystem).GetField("_sessions", PrivateInstance)!
                    .GetValue(cameras)!)[device]!;
                var arcade = session.GetType().GetField("Arcade")!;
                var active = arcade.GetValue(session)!;
                entities.RemoveComponent<ApartmentHubComponent>(map.Grid.Owner);
                var beforeLoss = timing.RealTime;
                Send(new { request = 9, site = 18, action = "state" });
                var expiry = (TimeSpan) active.GetType().GetField("ReconnectUntil")!.GetValue(active)!;
                Assert.That(expiry - beforeLoss, Is.EqualTo(TimeSpan.FromMinutes(2)).Within(TimeSpan.FromSeconds(1)));
                var expire = typeof(DigitalCameraSystem).GetMethod("ExpireArcade", PrivateInstance)!;
                expire.Invoke(cameras, [session, expiry - TimeSpan.FromTicks(1)]);
                Assert.That(arcade.GetValue(session), Is.SameAs(active));
                expire.Invoke(cameras, [session, expiry]);
                Assert.That(arcade.GetValue(session), Is.Null);
                entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                Send(new { request = 10, site = 18, action = "state" });
            });
            Assert.That((await WaitForReply(10)).GetProperty("frame").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(replies.ContainsKey(9), Is.False);
        }
        finally
        {
            await pair.Client.WaitPost(() => clientNetwork.ReceivedSystemMessage -= Record);
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SamplesCpuAndJsonVolumeForConcurrentArcadeRounds()
    {
        const int roundCount = 64;
        const int tickCount = 600;
        const float frameTime = 1f / 60;
        var tickTimes = new double[tickCount];
        long encodedBytes = 0;
        var sentFrames = 0;
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        await pair.Server.WaitAssertion(() =>
        {
            var cameras = typeof(DigitalCameraSystem);
            var roundType = cameras.GetNestedType("LagoonArcadeRound", BindingFlags.NonPublic)!;
            var frame = roundType.GetMethod("Frame")!;
            var jsonOptions = (JsonSerializerOptions) cameras
                .GetField("SiteJson", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var games = new BlockGame[roundCount];
            var serialize = new Func<object>[roundCount];
            var revision = new uint[roundCount];
            var actor = new SiteActor(Guid.Empty.ToString(), "Load fixture", "Load Character");
            for (var i = 0; i < roundCount; i++)
            {
                var round = Activator.CreateInstance(roundType, i + 1, new Func<SiteActor>(() => actor))!;
                serialize[i] = frame.CreateDelegate<Func<object>>(round);
                games[i] = (BlockGame) roundType.GetField("Game")!.GetValue(round)!;
                games[i].StartGame();
                JsonSerializer.Serialize(serialize[i](), jsonOptions);
            }

            for (var tick = 0; tick < tickCount; tick++)
            {
                var started = Stopwatch.GetTimestamp();
                for (var i = 0; i < roundCount; i++)
                {
                    var game = games[i];
                    if (tick % 120 == 0)
                        game.ProcessInput(BlockGamePlayerAction.StartLeft);
                    if (tick % 120 == 20)
                        game.ProcessInput(BlockGamePlayerAction.EndLeft);
                    if (tick % 120 == 60)
                        game.ProcessInput(BlockGamePlayerAction.StartRight);
                    if (tick % 120 == 80)
                        game.ProcessInput(BlockGamePlayerAction.EndRight);
                    game.GameTick(frameTime);
                    if (tick % 5 != 0 || revision[i] == game.Revision)
                        continue;
                    revision[i] = game.Revision;
                    var payload = new LagoonArcadeFrame(JsonSerializer.Serialize(serialize[i](), jsonOptions));
                    encodedBytes += Encoding.UTF8.GetByteCount(payload.Json);
                    sentFrames++;
                }
                tickTimes[tick] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }
        });

        Array.Sort(tickTimes);
        TestContext.WriteLine($"{roundCount} rounds over {tickCount} ticks, mean {tickTimes.Average():F3} ms/tick, " +
            $"p99 {tickTimes[(int) (tickCount * 0.99) - 1]:F3} ms/tick, {sentFrames} snapshots, {encodedBytes:N0} UTF-8 bytes before transport");
        Assert.That(sentFrames, Is.Positive.And.LessThan(roundCount * tickCount));
        Assert.That(encodedBytes, Is.Positive);
        await pair.CleanReturnAsync();
    }
}
