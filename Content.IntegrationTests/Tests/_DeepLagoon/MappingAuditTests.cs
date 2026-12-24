using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Content.Server._DeepLagoon.DiscordLink;
using Content.Server._DeepLagoon.Mapping;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server.Administration.Managers;
using Content.Shared._DeepLagoon.Mapping;
using Content.Shared.CCVar;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Primitives;
using Moq;
using Robust.Server.Console;
using Robust.Server.ServerStatus;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Placement;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class MappingAuditTests
{
    [Test]
    public async Task MenuAndTabClosePersistOnlyAppliedUserChangesUntilAcknowledged()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { Destructive = true, Connected = true, DummyTicker = false });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var directory = Directory.CreateTempSubdirectory();
        var path = Path.Combine(directory.FullName, "mapping-audit.sqlite3");
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var discord = entities.System<DiscordLinkSystem>();
        var enabled = typeof(DiscordLinkSystem).GetField("_enabled", flags)!;
        Guid user = default;
        try
        {
            await server.WaitAssertion(() =>
            {
                var player = server.PlayerMan.Sessions.Single();
                user = player.UserId.UserId;
                server.ResolveDependency<IAdminManager>().PromoteHost(player);
                var floor = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
                for (var x = 0; x < 6; x++)
                    entities.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), floor);
                var coords = new EntityCoordinates(map.Grid, new Vector2(.5f, .5f));
                var observer = entities.SpawnAttachedTo("AdminObserver", coords);
                server.PlayerMan.SetAttachedEntity(player, observer);
                entities.System<ParkingSystem>().RegisterPurchasedShip(map.Grid, user, 1000, "", "Test Captain");
                var a = entities.SpawnAttachedTo("ChairWood", coords);
                var b = entities.SpawnAttachedTo("ChairWood", coords);
                var aId = "e:" + entities.GetNetEntity(a);
                var bId = "e:" + entities.GetNetEntity(b);
                var editor = entities.System<GridEditorSystem>();
                // Test just the producer and disk queue without enabling live Discord admission.
                typeof(DiscordLinkSystem).GetMethod("StartMappingAudit", flags)!.Invoke(discord, [directory.FullName]);
                enabled.SetValue(discord, true);
                try
                {
                    server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(player, "spawn ChairWood");
                    entities.EventBus.RaiseEvent(EventSource.Local, new PlacementEntityEvent(
                        [new(a, coords), new(b, coords)], PlacementEventAction.Create, player.UserId));
                    entities.EventBus.RaiseEvent(EventSource.Local, new PlacementEntityEvent(
                        [new(a, coords)], PlacementEventAction.Erase, player.UserId));
                    entities.EventBus.RaiseEvent(EventSource.Local, new PlacementTileEvent(
                        floor, [new(map.Grid, false, [new(0, 0), new(1, 0)])], player.UserId));
                    entities.EventBus.RaiseEvent(EventSource.Local, new PlacementTileEvent(
                        Tile.Empty, [new(map.Grid, false, [new(2, 0)])], player.UserId));

                    var drafts = (IDictionary) typeof(GridEditorSystem).GetField("_drafts", flags)!.GetValue(editor)!;
                    Guid Open()
                    {
                        Assert.That(editor.Open(player, map.Grid), Does.Contain("открыт"));
                        var draft = drafts.Values.Cast<object>().Single();
                        return (Guid) draft.GetType().GetField("Token")!.GetValue(draft)!;
                    }
                    void Close(Guid token) => typeof(GridEditorSystem).GetMethod("CloseEditor", flags)!
                        .Invoke(editor, [player, token]);
                    void Apply(Guid token, List<GridEditorItem> items) => typeof(GridEditorSystem).GetMethod("Apply", flags)!
                        .Invoke(editor, [new GridEditorApplyEvent(token, items, patch: true), new EntitySessionEventArgs(player)]);
                    Close(Open());
                    var undo = Open();
                    Apply(undo, [new() { Id = aId, Kind = "entity", Prototype = "ChairWood", X = 1.5f, Y = .5f }]);
                    Apply(undo, [new() { Id = aId, Kind = "entity", Prototype = "ChairWood", X = .5f, Y = .5f }]);
                    Close(undo);
                    var reverted = Open();
                    Apply(reverted, [new() { Id = "new_temporary", Kind = "entity", Prototype = "Crowbar", X = 3.5f, Y = .5f }]);
                    var temporary = entities.GetComponent<TransformComponent>(map.Grid).ChildEnumerator;
                    string temporaryId = null;
                    while (temporary.MoveNext(out var uid))
                        if (entities.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "Crowbar")
                            temporaryId = "e:" + entities.GetNetEntity(uid);
                    Assert.That(temporaryId, Is.Not.Null);
                    Apply(reverted, [new() { Id = temporaryId, Kind = "remove" }]);
                    Close(reverted);
                    var token = Open();
                    Apply(token, [
                        new() { Id = bId, Kind = "remove" },
                        new() { Id = "new_wall", Kind = "entity", Prototype = "WallSolid", X = 2.5f, Y = .5f, Anchored = true },
                        new() { Id = "t:4:0", Kind = "tile", Prototype = "FloorSteel", X = 4, Y = 0 },
                        new() { Id = "new_decal", Kind = "decal", Prototype = "ConcreteTrimLineN", X = 4.25f, Y = .75f },
                        new() { Id = "new_invalid", Kind = "entity", Prototype = "NoSuchPrototype", X = 4.5f, Y = .5f }
                    ]);
                    // Natural changes between two applies must not be attributed to the mapper.
                    entities.SpawnAttachedTo("Crowbar", coords);
                    Apply(token, [new() { Id = aId, Kind = "entity", Prototype = "ChairWood", X = 1.5f, Y = .5f }]);
                    // The same server-side close path handles disconnects and revoked rights.
                    server.ResolveDependency<IAdminManager>().DeAdmin(player);
                    editor.Update(0f);
                    Assert.That(drafts.Count, Is.Zero);
                    Close(token);
                }
                finally
                {
                    enabled.SetValue(discord, false);
                    typeof(DiscordLinkSystem).GetMethod("StopMappingAudit", flags)!.Invoke(discord, []);
                }
            });
            var queue = new MappingAuditOutbox(path);
            var events = queue.Pending();
            Assert.That(events.Select(e => e.GetProperty("action").GetString()),
                Is.EqualTo(new[] { "create", "erase", "tiles", "clearTiles", "editor" }));
            Assert.That(events.All(e => e.GetProperty("actorId").GetGuid() == user), Is.True);
            Assert.That(events[0].GetProperty("items")[0].GetProperty("count").GetInt32(), Is.EqualTo(2));
            Assert.That(events[2].GetProperty("items")[0].GetProperty("prototype").GetString(), Is.EqualTo("Plating"));
            var report = events.Last();
            Assert.That(report.GetProperty("owner").GetString(), Does.Contain("Test Captain").And.Contain(user.ToString()));
            Assert.That(report.GetProperty("added").GetInt32(), Is.EqualTo(2));
            Assert.That(report.GetProperty("removed").GetInt32(), Is.EqualTo(1));
            Assert.That(report.GetProperty("changed").GetInt32(), Is.EqualTo(2));
            Assert.That(report.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("prototype").GetString()),
                Is.EquivalentTo(new[] { "WallSolid", "ConcreteTrimLineN" }));
            var ids = events.Select(e => e.GetProperty("id").GetGuid()).ToArray();
            var apiKey = Guid.NewGuid().ToString("N");
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(CCVars.DiscordModerationToken, apiKey);
                enabled.SetValue(discord, true);
            });
            try
            {
                async Task<Mock<IStatusHandlerContext>> Request(string key, Guid[] body)
                {
                    var context = new Mock<IStatusHandlerContext>();
                    context.SetupGet(c => c.Url).Returns(new Uri("http://localhost/deeplagoon/discord/mapping_audit"));
                    context.SetupGet(c => c.RequestMethod).Returns(HttpMethod.Post);
                    context.SetupGet(c => c.RemoteEndPoint).Returns(new IPEndPoint(IPAddress.Loopback, 1234));
                    context.SetupGet(c => c.RequestHeaders).Returns(new Dictionary<string, StringValues>
                        { ["Authorization"] = "Bearer " + key });
                    context.SetupGet(c => c.ResponseHeaders).Returns(new Dictionary<string, string>());
                    context.SetupGet(c => c.RequestBody).Returns(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(body)));
                    var handled = (Task<bool>) typeof(DiscordLinkSystem).GetMethod("HandleApi", flags)!
                        .Invoke(discord, [context.Object])!;
                    Assert.That(await handled, Is.True);
                    return context;
                }
                (await Request("wrong", ids)).Verify(c => c.RespondErrorAsync(HttpStatusCode.Unauthorized));
                (await Request(apiKey, [])).Verify(c => c.RespondJsonAsync(
                    It.Is<List<JsonElement>>(rows => rows.Count == 5), HttpStatusCode.OK));
                (await Request(apiKey, ids[..4])).Verify(c => c.RespondNoContentAsync());
            }
            finally
            {
                await server.WaitPost(() => enabled.SetValue(discord, false));
            }
            queue.Acknowledge(ids[..4]);
            Assert.That(new MappingAuditOutbox(path).Pending().Single().GetProperty("id").GetGuid(), Is.EqualTo(ids[4]));
            queue.Acknowledge(ids);
            Assert.That(queue.Pending(), Is.Empty);
        }
        finally
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 1 }.ToString());
            SqliteConnection.ClearPool(db);
            directory.Delete(true);
        }
        await pair.CleanReturnAsync();
    }
}
