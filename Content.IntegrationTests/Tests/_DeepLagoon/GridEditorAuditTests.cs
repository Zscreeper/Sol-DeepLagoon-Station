using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Content.Server._DeepLagoon.Administration;
using Content.Server._DeepLagoon.Mapping;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server.Administration.Commands;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.Examine;
using Content.Shared._DeepLagoon.Mapping;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Moq;
using Robust.Server.Console;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.ViewVariables;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class GridEditorAuditTests
{
    [Test]
    public async Task ApplyAuditsActualChangesAndKeepsProtectedOriginThroughParking()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { AdminLogsEnabled = true, DummyTicker = false, Connected = true, Destructive = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        Guid editId = default;
        string placedId = "";
        string movedId = "";
        string removedId = "";
        await server.WaitAssertion(() =>
        {
            var player = server.PlayerMan.Sessions.Single();
            var admins = server.ResolveDependency<IAdminManager>();
            admins.PromoteHost(player);
            var mapSystem = entities.System<SharedMapSystem>();
            var floor = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 5; x++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, 0), floor);
            var parking = entities.System<ParkingSystem>();
            parking.RegisterPurchasedShip(map.Grid, player.UserId.UserId, 1000, "", player.Name);

            var observer = entities.SpawnAttachedTo("AdminObserver", new EntityCoordinates(map.Grid, new Vector2(.5f, .5f)));
            server.PlayerMan.SetAttachedEntity(player, observer);
            var chair = entities.SpawnAttachedTo("ChairWood", new EntityCoordinates(map.Grid, new Vector2(.5f, .5f)));
            var otherChair = entities.SpawnAttachedTo("ChairWood", new EntityCoordinates(map.Grid, new Vector2(3.5f, .5f)));
            movedId = "e:" + entities.GetNetEntity(chair);
            removedId = "e:" + entities.GetNetEntity(otherChair);

            var editor = entities.System<GridEditorSystem>();
            Assert.That(editor.Open(player, map.Grid), Does.Contain("открыт"));
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var drafts = (IDictionary) typeof(GridEditorSystem).GetField("_drafts", privateInstance)!.GetValue(editor)!;
            var draft = drafts.Values.Cast<object>().Single();
            var token = (Guid) draft.GetType().GetField("Token")!.GetValue(draft)!;
            void Apply(List<GridEditorItem> items) => typeof(GridEditorSystem).GetMethod("Apply", privateInstance)!
                .Invoke(editor, [new GridEditorApplyEvent(token, items, patch: true), new EntitySessionEventArgs(player)]);

            Apply([
                new() { Id = movedId, Kind = "entity", Prototype = "ChairWood", X = 1.5f, Y = .5f },
                new() { Id = removedId, Kind = "remove" },
                new() { Id = "new_wall", Kind = "entity", Prototype = "WallSolid", X = 2.5f, Y = .5f, Anchored = true },
                new() { Id = "t:4:0", Kind = "tile", Prototype = "FloorSteel", X = 4, Y = 0 },
                new() { Id = "new_decal", Kind = "decal", Prototype = "ConcreteTrimLineN", X = 4.25f, Y = .75f },
                new() { Id = "new_invalid", Kind = "entity", Prototype = "InvalidGridEditorPrototype", X = 4.5f, Y = .5f },
            ]);

            Assert.That(entities.Deleted(otherChair), Is.True);
            Assert.That(entities.HasComponent<GridEditorOriginComponent>(chair), Is.False);
            var wall = DirectChildren(map.Grid).Single(uid => entities.HasComponent<GridEditorOriginComponent>(uid));
            var origin = entities.GetComponent<GridEditorOriginComponent>(wall);
            var wallNet = entities.GetNetEntity(wall);
            placedId = "e:" + wallNet;
            editId = origin.EditId;
            var installedTime = origin.InstalledAt;
            Assert.That(editId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(origin.Editor, Is.EqualTo(player.UserId));
            Assert.That(origin.EditorName, Is.EqualTo(player.Name));

            var examine = entities.System<ExamineSystem>();
            Assert.That(examine.GetExamineText(wall, observer).ToString(), Does.Contain(editId.ToString("N")));
            server.PlayerMan.SetAttachedEntity(player, chair);
            Assert.That(examine.GetExamineText(wall, chair).ToString(), Does.Not.Contain(editId.ToString("N")));
            server.PlayerMan.SetAttachedEntity(player, observer);

            var vv = server.ResolveDependency<IViewVariablesManager>();
            var path = $"/entity/{wall}/GridEditorOrigin/EditorName";
            Assert.That(vv.ReadPath(path), Is.EqualTo(player.Name));
            vv.WritePath(path, "changed");
            Assert.That(origin.EditorName, Is.EqualTo(player.Name));

            var console = server.ResolveDependency<IServerConsoleHost>();
            console.ExecuteCommand(player, $"rmcomp {wallNet} GridEditorOrigin");
            Assert.That(entities.GetComponent<GridEditorOriginComponent>(wall).EditId, Is.EqualTo(editId));
            var shell = new Mock<IConsoleShell>();
            new DeleteComponent().Execute(shell.Object, "deletecomponent GridEditorOrigin", ["GridEditorOrigin"]);
            shell.Verify(output => output.WriteError("Grid Editor origin is protected."), Times.Once);
            Assert.That(entities.GetComponent<GridEditorOriginComponent>(wall).EditId, Is.EqualTo(editId));
            Apply([new() { Id = placedId, Kind = "entity", Prototype = "WallSolid", X = 3.5f, Y = .5f, Anchored = true }]);
            Assert.That(entities.GetComponent<GridEditorOriginComponent>(wall).EditId, Is.EqualTo(editId));

            var liveDraft = (List<GridEditorItem>) draft.GetType().GetField("Items")!.GetValue(draft)!;
            var copy = ((List<GridEditorItem>) typeof(GridEditorSystem).GetMethod("FreezeSelection", privateInstance)!
                .Invoke(editor, [draft, liveDraft.Where(item => item.Id == placedId).ToList(), new List<string>()])!).Single();
            Assert.That(copy.EntityData, Does.Not.Contain("GridEditorOrigin"));
            copy.Id = "new_wall_copy";
            copy.X = 2.5f;
            Apply([copy]);
            var copied = DirectChildren(map.Grid)
                .Where(uid => uid != wall && entities.HasComponent<GridEditorOriginComponent>(uid)).Single();
            var copiedOrigin = entities.GetComponent<GridEditorOriginComponent>(copied);
            Assert.That(copiedOrigin.Editor, Is.EqualTo(player.UserId));
            Assert.That(copiedOrigin.EditId, Is.Not.EqualTo(editId));
            server.PlayerMan.SetAttachedEntity(player, null);
            entities.DeleteEntity(observer);

            var restoredGrid = parking.LoadSnapshot(parking.FilteredSnapshot(map.Grid, preserveUpgrades: true));
            var restored = DirectChildren(restoredGrid).Where(uid => entities.HasComponent<GridEditorOriginComponent>(uid)).ToArray();
            Assert.That(restored, Has.Length.EqualTo(2));
            var restoredOriginal = restored.Single(uid => entities.GetComponent<GridEditorOriginComponent>(uid).EditId == editId);
            var restoredOrigin = entities.GetComponent<GridEditorOriginComponent>(restoredOriginal);
            Assert.That(restoredOrigin.EditId, Is.EqualTo(editId));
            Assert.That(restoredOrigin.Editor, Is.EqualTo(player.UserId));
            Assert.That(restoredOrigin.EditorName, Is.EqualTo(player.Name));
            Assert.That(restoredOrigin.InstalledAt, Is.EqualTo(installedTime));
            entities.DeleteEntity(restoredOriginal);
            Assert.That(entities.Deleted(restoredOriginal), Is.True);
        });

        var adminLogs = server.ResolveDependency<IAdminLogManager>();
        var filter = new LogFilter { Search = editId.ToString("N") };
        await PoolManager.WaitUntil(server, async () => (await adminLogs.CurrentRoundLogs(filter)).Count >= 2);
        var messages = await adminLogs.CurrentRoundLogs(filter);
        Assert.That(messages.Any(row => row.Message.Contains("status=partial") && row.Message.Contains("failed=1")), Is.True,
            string.Join(Environment.NewLine, messages.Select(row => row.Message)));
        Assert.That(messages.Any(row => row.Message.Contains("n" + placedId[2..])), Is.True);
        // Text search can already hit the in-memory cache while JSON still waits for the database batch.
        var stored = new List<JsonElement>();
        var configuration = server.ResolveDependency<IConfigurationManager>();
        var queueLimit = configuration.GetCVar(CCVars.AdminLogsQueueMax);
        await server.WaitPost(() => configuration.SetCVar(CCVars.AdminLogsQueueMax, 1));
        try
        {
            await PoolManager.WaitUntil(server, async () =>
            {
                stored.Clear();
                await foreach (var json in adminLogs.CurrentRoundJson(filter))
                {
                    using (json)
                        stored.Add(json.RootElement.Clone());
                }
                return stored.Count == messages.Count;
            }, tickStep: 15);
        }
        finally
        {
            await server.WaitPost(() => configuration.SetCVar(CCVars.AdminLogsQueueMax, queueLimit));
        }

        var entries = new List<JsonElement>();
        foreach (var json in stored)
        {
            Assert.That(json.GetProperty("operation").GetString(), Is.EqualTo(editId.ToString("N")));
            if (json.TryGetProperty("entries", out var details))
                entries.AddRange(details.EnumerateArray());
            else
                Assert.That(json.GetProperty("failed").GetInt32(), Is.EqualTo(1));
        }

        JsonElement Entry(string action, string state, string id)
        {
            var matches = entries.Where(entry => entry.GetProperty("action").GetString() == action &&
                entry.GetProperty(state).GetProperty("id").GetString() == id).ToArray();
            Assert.That(matches, Has.Length.EqualTo(1), $"{action} {state} {id}: {string.Join(", ", entries)}");
            return matches[0];
        }
        var moved = Entry("changed", "after", movedId);
        Assert.That(moved.GetProperty("before").GetProperty("x").GetSingle(), Is.EqualTo(.5f));
        Assert.That(moved.GetProperty("after").GetProperty("x").GetSingle(), Is.EqualTo(1.5f));
        Assert.That(Entry("added", "after", placedId).GetProperty("after").GetProperty("prototype").GetString(), Is.EqualTo("WallSolid"));
        Assert.That(Entry("removed", "before", removedId).GetProperty("after").ValueKind, Is.EqualTo(JsonValueKind.Null));
        var replacedFloor = Entry("changed", "after", "t:4:0");
        Assert.That(replacedFloor.GetProperty("before").GetProperty("prototype").GetString(), Is.EqualTo("Plating"));
        Assert.That(replacedFloor.GetProperty("after").GetProperty("prototype").GetString(), Is.EqualTo("FloorSteel"));
        Assert.That(entries.Any(entry => entry.GetProperty("action").GetString() == "added" &&
            entry.GetProperty("after").GetProperty("kind").GetString() == "decal"), Is.True);
        Assert.That(Entry("failed", "requested", "new_invalid").GetProperty("error").GetString(), Is.Not.Empty);
        await pair.CleanReturnAsync();

        List<EntityUid> DirectChildren(EntityUid grid)
        {
            var children = entities.GetComponent<TransformComponent>(grid).ChildEnumerator;
            var result = new List<EntityUid>();
            while (children.MoveNext(out var child))
                result.Add(child);
            return result;
        }
    }
}
