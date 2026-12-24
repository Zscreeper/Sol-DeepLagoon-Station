using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonArcadeStoreTests
{
    [OneTimeSetUp]
    public void InitializeSqlite()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    [Test]
    public async Task PublicAccentExpiresWithoutChangingScoreOrDisclosingAccount()
    {
        using var store = new LagoonSitesStore(":memory:");
        var actor = Player("Pilot");
        await store.Run(() =>
        {
            var setting = new SiteRequest("site_design",Kind:"rank",Slot:3);
            var until = DateTimeOffset.UtcNow.ToUnixTimeSeconds()+3600;
            store.ArcadeSubmit(actor,"try",123,"Tide");
            Assert.Throws<ArgumentException>(() => store.Workshop(actor,1,setting));
            store.UpdateAccess(actor.Uid,1,until,0);
            store.Workshop(actor,1,setting);
            var row = Json(store.ArcadeBoard(null)).GetProperty("rows")[0];
            Assert.That(row.GetProperty("accent").GetInt32(),Is.EqualTo(3));
            Assert.That(row.GetRawText(),Does.Not.Contain(actor.Uid).And.Not.Contain(actor.Name));
            store.UpdateAccess(actor.Uid,0,0,0);
            row = Json(store.ArcadeBoard(null)).GetProperty("rows")[0];
            Assert.That(row.TryGetProperty("accent",out _), Is.False);
            Assert.That(row.GetProperty("rank").GetInt32(),Is.EqualTo(1));
            Assert.That(row.GetProperty("score").GetInt32(),Is.EqualTo(123));
            return true;
        });
    }

    [Test]
    public async Task PersistsBestAndPreservesEarlierRankOnRename()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lagoon-arcade-{Guid.NewGuid():N}.sqlite");
        var first = Player("First");
        var second = Player("Second");
        try
        {
            using (var store = new LagoonSitesStore(path))
            {
                await store.Run(() =>
                {
                    var original = Json(store.ArcadeSubmit(first, "one", 200, "First"));
                    var id = original.GetProperty("mine").GetProperty("id").GetInt64();
                    store.ArcadeSubmit(second, "one", 200, "Second");
                    var retry = Json(store.ArcadeSubmit(first, "one", 900, "Whatever"));
                    Assert.That(retry.GetProperty("mine").GetProperty("score").GetInt32(), Is.EqualTo(200));
                    var inferior = Json(store.ArcadeSubmit(first, "two", 199, "Other"));
                    Assert.That(inferior.GetProperty("submitted").GetBoolean(), Is.False);
                    var skip = Json(store.ArcadeSubmit(first, "three", 400, " "));
                    Assert.That(skip.GetProperty("submitted").GetBoolean(), Is.False);
                    Assert.That(Json(store.ArcadeSubmit(first, "three", 400, "Other"))
                        .GetProperty("submitted").GetBoolean(), Is.False);
                    Error("forbidden", () => store.ArcadeRename(first, id, "Cannot rename visible"));
                    Moderate(store, "hide", id);
                    store.ArcadeRename(first with { Character = "Different body" }, id, "Renamed");
                    return true;
                });
            }

            using var reopened = new LagoonSitesStore(path);
            await reopened.Run(() =>
            {
                var publicBoard = Json(reopened.ArcadeBoard(null));
                Assert.That(publicBoard.GetProperty("mine").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(publicBoard.GetProperty("rows").GetArrayLength(), Is.EqualTo(2));
                var board = Json(reopened.ArcadeBoard(first));
                var rows = board.GetProperty("rows");
                Assert.That(rows.GetArrayLength(), Is.EqualTo(2));
                Assert.That(rows[0].GetProperty("alias").GetString(), Is.EqualTo("Renamed"));
                Assert.That(rows[0].GetProperty("character").GetString(), Is.EqualTo(first.Character));
                Assert.That(rows[1].GetProperty("alias").GetString(), Is.EqualTo("Second"));
                Assert.That(board.GetProperty("mine").GetProperty("rank").GetInt64(), Is.EqualTo(1));
                Assert.That(board.GetRawText(), Does.Not.Contain(first.Uid).And.Not.Contain(first.Name));
                Assert.That(rows[0].GetRawText(), Does.Not.Contain("hidden"));
                return true;
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task ConcurrentAliasesAndRetriesGiveOneWinner()
    {
        using var store = new LagoonSitesStore(":memory:");
        var players = Enumerable.Range(0, 32).Select(i => Player($"Player {i}")).ToArray();
        var outcomes = await Task.WhenAll(players.Select((actor, index) => store.Run(() =>
        {
            try
            {
                store.ArcadeSubmit(actor, "one", index, index % 2 == 0 ? " Éclat " : "e\u0301CLAT");
                return true;
            }
            catch (ArgumentException ex) when (ex.Message == "alias_taken")
            {
                return false;
            }
        })));
        Assert.That(outcomes.Count(x => x), Is.EqualTo(1));

        var winner = players[Array.IndexOf(outcomes, true)];
        var ids = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => store.Run(() =>
            Json(store.ArcadeSubmit(winner, "same", 100 + i, "Winner")).GetProperty("mine").GetProperty("id").GetInt64())));
        Assert.That(ids.Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task TopAndPersonalRankUnderConcurrentLoad()
    {
        using var store = new LagoonSitesStore(":memory:");
        var players = Enumerable.Range(0, 512).Select(i => Player($"Player {i}")).ToArray();
        await Task.WhenAll(players.Select((actor, index) =>
            store.Run(() => store.ArcadeSubmit(actor, "unique", index, $"Alias {index}"))));
        var board = await store.Run(() => Json(store.ArcadeBoard(players[0])));
        var rows = board.GetProperty("rows");
        Assert.That(rows.GetArrayLength(), Is.EqualTo(100));
        Assert.That(rows[0].GetProperty("rank").GetInt64(), Is.EqualTo(1));
        Assert.That(rows[99].GetProperty("rank").GetInt64(), Is.EqualTo(100));
        Assert.That(board.GetProperty("mine").GetProperty("rank").GetInt64(), Is.EqualTo(512));

        var adminPage = await store.Run(() => Json(Moderate(store, "scores", query: "Player")));
        var cursor = adminPage.GetProperty("next").GetInt64();
        var next = await store.Run(() => Json(Moderate(store, "scores", before: cursor, query: "Player")));
        Assert.That(next.GetProperty("rows")[0].GetProperty("id").GetInt64(), Is.LessThan(cursor));
    }

    [Test]
    public async Task ModerationSeparatesVersionsAndNeverStealsAliases()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Player("Owner");
        var reporter = Player("Reporter");
        var rival = Player("Rival");
        await store.Run(() =>
        {
            var original = MineId(store.ArcadeSubmit(owner, "a", 100, "Old alias"));
            store.ArcadeReport(reporter, original, "Review this alias");
            Error("already_done", () => store.ArcadeReport(reporter, original, "Duplicate"));
            Moderate(store, "hide", original);
            var hidden = Json(store.ArcadeBoard(owner)).GetProperty("mine");
            Assert.That(hidden.GetProperty("hidden").GetBoolean(), Is.True);
            Assert.That(hidden.GetProperty("rank").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Error("forbidden", () => store.ArcadeRename(owner, original, "OLD ALIAS"));
            store.ArcadeSubmit(rival, "a", 200, "OLD ALIAS");
            Error("alias_taken", () => Moderate(store, "restore", original));
            Assert.That(Json(store.ArcadeBoard(rival)).GetProperty("mine").GetProperty("alias").GetString(),
                Is.EqualTo("OLD ALIAS"));
            Error("alias_taken", () => store.ArcadeSubmit(reporter, "different attempt", 300, " oLd Alias "));

            var replacement = MineId(store.ArcadeRename(owner, original, "Clean alias"));
            Assert.That(replacement, Is.Not.EqualTo(original));
            Error("forbidden", () => store.ArcadeRename(owner, replacement, "Old alias"));
            Error("forbidden", () => store.ArcadeSubmit(owner, "different attempt", 300, "Old alias"));
            Error("forbidden", () => Moderate(store, "restore", original));
            store.ArcadeReport(reporter, replacement, "Another version");
            var reports = Json(Moderate(store, "reports")).GetProperty("rows");
            Assert.That(reports[1].GetProperty("score_id").GetInt64(), Is.EqualTo(original));
            Assert.That(reports[0].GetProperty("score_id").GetInt64(), Is.EqualTo(replacement));
            Assert.That(reports[0].GetProperty("owner_uid").GetString(), Is.EqualTo(owner.Uid));
            Assert.That(reports[0].GetProperty("actor_uid").GetString(), Is.EqualTo(reporter.Uid));
            Moderate(store, "resolve", reports[1].GetProperty("id").GetInt64());

            var ban = Json(Moderate(store, "ban", original)).GetProperty("id").GetInt64();
            Assert.That(Json(store.ArcadeBoard(owner)).GetProperty("banned").GetBoolean(), Is.True);
            Error("blocked", () => store.ArcadeSubmit(owner, "b", 300, "Different"));
            Error("blocked", () => store.ArcadeRename(owner, replacement, "Different"));
            Moderate(store, "unban", ban);
            Assert.That(Json(store.ArcadeSubmit(owner, "b", 300, "Different")).GetProperty("submitted").GetBoolean(), Is.True);
            Assert.That(Json(Moderate(store, "journal", query: "A test reason"))
                .GetProperty("rows").GetArrayLength(), Is.GreaterThanOrEqualTo(4));
            return true;
        });
    }

    [Test]
    public async Task AliasValidationAndReportRetentionKeepPublicDataSeparate()
    {
        using var store = new LagoonSitesStore(":memory:");
        var actor = Player("Actor");
        var reporter = Player("Reporter");
        await store.Run(() =>
        {
            Error("invalid_alias", () => store.ArcadeSubmit(actor, "test", 100, new string('я', 33)));
            Error("invalid_alias", () => store.ArcadeSubmit(actor, "test", 100, "Name\nOther"));
            Error("invalid_alias", () => store.ArcadeSubmit(actor, "test", 100, "Name\u202e"));
            var result = store.ArcadeSubmit(actor, "test", 100, new string('я', 32));
            var id = MineId(result);
            store.ArcadeReport(reporter, id, "Private complaint");
            var publicBoard = Json(store.ArcadeBoard(reporter)).GetRawText();
            Assert.That(publicBoard, Does.Not.Contain(actor.Uid).And.Not.Contain(reporter.Uid)
                .And.Not.Contain("Private complaint").And.Not.Contain(actor.Name));

            var later = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 91 * 86400L;
            store.PruneContent(later);
            var reports = Json(Moderate(store, "reports")).GetProperty("rows");
            Assert.That(reports.GetArrayLength(), Is.EqualTo(1));
            Moderate(store, "resolve", reports[0].GetProperty("id").GetInt64());
            store.PruneContent(later);
            Assert.That(Json(Moderate(store, "reports")).GetProperty("rows").GetArrayLength(), Is.Zero);
            Assert.That(Json(Moderate(store, "journal")).GetProperty("rows").GetArrayLength(), Is.Zero);
            Assert.That(Json(store.ArcadeBoard(actor)).GetProperty("mine").GetProperty("id").GetInt64(), Is.EqualTo(id));
            Error("already_done", () => store.ArcadeReport(reporter, id, "Repeat after retention"));
            return true;
        });
    }

    private static SiteActor Player(string label) => new(Guid.NewGuid().ToString(), $"OOC {label}", $"IC {label}");

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static long MineId(object value) => Json(value).GetProperty("mine").GetProperty("id").GetInt64();

    private static object Moderate(LagoonSitesStore store, string action, long id = 0, long before = 0, string query = "") =>
        store.ModerateArcade(new SiteRequest(action, Site: 18, Id: id, Before: before, Text: "A test reason", Query: query), "admin:test");

    private static void Error(string code, Func<object> act) =>
        Assert.That(Assert.Throws<ArgumentException>(() => act())!.Message, Is.EqualTo(code));
}
