using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.DigitalCamera;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonGuestSitesStoreTests
{
    [Test]
    public void EightFullSizePagesYieldToDelayedWorldTicksAndCompleteWithinTheDownloadDeadline()
    {
        const int block = CameraMediaProtocol.BlockBytes;
        const int limit = LagoonSiteProtocol.GuestDocumentBytes;
        var budget = new DeepTubeBudget();
        var bytes = new int[8];
        var next = new int[bytes.Length];
        for (var tick = 0; tick < 30 * 18; tick++)
        {
            var catchingUp = tick % 5 == 0;
            var start = budget.Begin(TimeSpan.FromSeconds(tick / 30d),
                CameraMediaSystem.GuestMbps, bytes.Length, catchingUp);
            for (var i = 0; i < bytes.Length; i++)
            {
                var index = (i + start) % bytes.Length;
                if (bytes[index] == limit || next[index] > tick || !budget.TrySpend(block, index))
                    continue;
                Assert.That(catchingUp, Is.False);
                bytes[index] += block;
                next[index] = tick + 4;
            }
        }
        Assert.That(bytes, Is.All.EqualTo(limit));
    }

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
    public async Task SavesStayPrivateAcrossProfilesAccountsSitesAndRevisions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lagoon-guest-{Guid.NewGuid():N}.sqlite");
        var first = Actor();
        var second = Actor();
        try
        {
            long firstSite = 0;
            using (var store = new LagoonSitesStore(path))
            {
                await store.Run(() =>
                {
                    var draft = Draft(store, "reef");
                    firstSite = draft.Id;
                    Error("not_found", () => store.GuestOpen("reef", 0, first, 101, false));
                    Manage(store, "publish", draft.Id, draft.Version);
                    var other = Draft(store, "trench", listed: false);
                    Manage(store, "publish", other.Id, other.Version);
                    Assert.That(Json(store.GuestSearch("МАЯК", 0)).GetProperty("rows").GetArrayLength(), Is.EqualTo(1));
                    Assert.That(store.GuestCurrent("trench"), Is.EqualTo(other.Version));
                    var opened = store.GuestOpen("reef", 0, first, 101, false);
                    Assert.That(opened.Save, Is.EqualTo("{}"));
                    Assert.That(opened.SaveVersion, Is.Zero);
                    store.GuestSave(draft.Id, draft.Version, first, 101, 0, """{"level":"private-progress"}""");
                    Error("conflict", () => store.GuestSave(draft.Id, draft.Version, first, 101, 0, "{}"));
                    Error("invalid_request", () => store.GuestSave(draft.Id, draft.Version, first, 101, 1, """{"level":42}"""));
                    Error("invalid_request", () => store.GuestSave(draft.Id, draft.Version, first, 101, 1, """{"a":"1","a":"2"}"""));
                    Error("invalid_request", () => store.GuestSave(draft.Id, draft.Version, first, 0, 0, "{}"));
                    Assert.That(store.GuestOpen("reef", 0, first, 102, false).SaveVersion, Is.Zero);
                    Assert.That(store.GuestOpen("reef", 0, second, 101, false).SaveVersion, Is.Zero);
                    Assert.That(store.GuestOpen("trench", 0, first, 101, false).SaveVersion, Is.Zero);
                    Assert.That(store.GuestOpen("reef", draft.Version, null, 0, true).SaveVersion, Is.Zero);
                    Error("invalid_request", () => store.GuestOpen("reef", draft.Version, first, 101, false));

                    var revision = Draft(store, "reef", draft.Id, draft.Version);
                    Error("conflict", () => Manage(store, "publish", revision.Id, revision.Version));
                    Manage(store, "publish", revision.Id, revision.Version, draft.Version);
                    Error("conflict", () => store.GuestSave(draft.Id, draft.Version, first, 101, 1, "{}"));
                    Manage(store, "unpublish", revision.Id, revision.Version, revision.Version);
                    Assert.That(store.GuestCurrent("reef"), Is.Zero);
                    Manage(store, "rollback", draft.Id, draft.Version);
                    Assert.That(Json(Manage(store, "journal")).GetRawText(), Does.Not.Contain("private-progress"));
                    return true;
                });
            }

            using var reopened = new LagoonSitesStore(path);
            await reopened.Run(() =>
            {
                var document = reopened.GuestOpen("reef", 0, first with { Character = "Renamed" }, 101, false);
                Assert.That(document.Id, Is.EqualTo(firstSite));
                Assert.That(document.Save, Is.EqualTo("""{"level":"private-progress"}"""));
                Assert.That(document.SaveVersion, Is.EqualTo(1));
                return true;
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task HideRevokesPublicAccessAndOpenReportsRetainEvidence()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var actor = Actor();
            var draft = Draft(store, "reef");
            Manage(store, "publish", draft.Id, draft.Version);
            var generation = store.GuestGeneration;
            store.GuestReport(draft.Id, draft.Version, actor, "Review this page");
            store.GuestReport(draft.Id, draft.Version, actor, "Retry");
            Manage(store, "hide", draft.Id, draft.Version, control: false);
            Assert.That(store.GuestGeneration, Is.EqualTo(generation + 1));
            Assert.That(store.GuestCurrent("reef"), Is.Zero);
            Error("not_found", () => store.GuestOpen("reef", 0, actor, 101, false));
            Error("conflict", () => store.GuestSave(draft.Id, draft.Version, actor, 101, 0, "{}"));
            Error("conflict", () => store.GuestReport(draft.Id, draft.Version, Actor(), "Unavailable"));
            Error("forbidden", () => Manage(store, "restore", draft.Id, draft.Version, draft.Version, control: false));
            Manage(store, "restore", draft.Id, draft.Version, draft.Version);
            Manage(store, "unpublish", draft.Id, draft.Version, draft.Version);

            var future = DateTimeOffset.UtcNow.AddDays(91).ToUnixTimeSeconds();
            store.PruneContent(future);
            Assert.That(store.GuestOpen("reef", draft.Version, null, 0, true).Bytes, Is.Not.Empty);
            var reports = Json(Manage(store, "reports")).GetProperty("rows");
            Assert.That(reports.GetArrayLength(), Is.EqualTo(1));
            Manage(store, "resolve", reports[0].GetProperty("id").GetInt64(), control: false);
            store.PruneContent(future);
            Error("not_found", () => store.GuestOpen("reef", draft.Version, null, 0, true));
            Assert.That(Json(Manage(store, "reports")).GetProperty("rows").GetArrayLength(), Is.Zero);
            return true;
        });
    }

    [Test]
    public void GuestRequestsRejectUnknownDuplicateAndForeignRouteFields()
    {
        Assert.That(SiteRequest.Parse("""{"site":19,"request":3,"action":"open","address":"reef","version":0}""").Address,
            Is.EqualTo("reef"));
        Assert.That(SiteRequest.Parse("""{"site":19,"request":3,"action":"check","address":"reef"}""").Action,
            Is.EqualTo("check"));
        Error("invalid_request", () => SiteRequest.Parse("""{"site":19,"request":3,"action":"search","id":0}"""));
        Error("invalid_request", () => SiteRequest.Parse("""{"site":19,"request":3,"action":"search","query":"","query":"reef"}"""));
        Error("invalid_request", () => SiteRequest.Parse("""{"site":19,"request":3,"action":"publish","id":2,"version":1,"text":"go"}"""));
        Error("invalid_request", () => SiteRequest.Parse("""{"site":19,"actor_name":"Operator","action":"save","id":2,"version":1,"text":"e30="}""", true));
        Error("invalid_request", () => SiteRequest.Parse(JsonSerializer.Serialize(new
        {
            site = 18, action = "draft", actor_name = "Operator", text = new string('a', 18_432),
        }), true));
    }

    [Test]
    public async Task ControlDraftAcceptsTwoMiBWhenJsonEscapesTheBase64AndMetadata()
    {
        using var store = new LagoonSitesStore(":memory:");
        var maximum = LagoonSitesStore.GuestDocumentLimit;
        const string prefix = "<!--";
        const string suffix = "--><p>Reef</p>";
        var html = Encoding.UTF8.GetBytes(prefix + new string('~', maximum - prefix.Length - suffix.Length) + suffix);
        var payload = JsonSerializer.Serialize(new
        {
            site = 19, action = "draft", address = "reef", title = new string('Ж', 80),
            bio = new string('Ж', 500), query = new string('Ж', 120), enabled = true, actor_name = "operator",
            text = Convert.ToBase64String(html),
        });
        Assert.That(payload, Does.Contain("\\u002B").And.Contain("\\u0416"));
        Assert.That(payload.Length, Is.GreaterThan(Convert.ToBase64String(html).Length + 8192));
        Error("invalid_request", () => SiteRequest.Parse(payload));
        Error("invalid_request", () => SiteRequest.Parse(payload.Replace("\"action\":\"draft\"", "\"action\":\"publish\""), true));

        var req = SiteRequest.Parse(payload, true);
        await store.Run(() =>
        {
            store.GuestManage(req, "operator", true);
            Assert.That(store.GuestOpen("reef", 1, null, 0, true).Bytes.AsSpan().SequenceEqual(html), Is.True);
            var over = Convert.ToBase64String(new byte[maximum + 1]);
            Error("invalid_request", () => store.GuestManage(req with { Id = 1, Text = over }, "operator", true));
            Error("invalid_request", () => store.GuestManage(req with { Id = 1, Text = "/w==" }, "operator", true));
            return true;
        });
    }

    [Test]
    public async Task QuotaIncludesEveryRevisionAndCleanupPreservesCurrentAndLatestDraft()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lagoon-guest-quota-{Guid.NewGuid():N}.sqlite");
        const long quota = 256L * 1024 * 1024;
        var page = new string(' ', LagoonSitesStore.GuestDocumentLimit);
        var request = new SiteRequest("draft", Site: 19, Address: "reef", Title: "Large",
            Text: Convert.ToBase64String(Encoding.UTF8.GetBytes(page)));
        var next = request;
        long id = 0;
        long last = 0;
        try
        {
            using (var store = new LagoonSitesStore(path))
            {
                await store.Run(() =>
                {
                    var first = Json(store.GuestManage(request, "operator", true));
                    id = first.GetProperty("id").GetInt64();
                    var active = first.GetProperty("version").GetInt64();
                    Manage(store, "publish", id, active);
                    next = request with { Id = id, Version = active };
                    for (var index = 1; index < quota / LagoonSitesStore.GuestDocumentLimit; index++)
                        last = Json(store.GuestManage(next, "operator", true)).GetProperty("version").GetInt64();

                    var filled = Json(Manage(store, "list"));
                    Assert.That(filled.GetProperty("usedBytes").GetInt64(), Is.EqualTo(quota));
                    Assert.That(filled.GetProperty("quotaBytes").GetInt64(), Is.EqualTo(quota));
                    Error("guest_quota", () => store.GuestManage(next with { Text = "eA==" }, "operator", true));
                    Manage(store, "hide", id, active, control: false);
                    return true;
                });
            }

            // Simulate opening a database from before the transactional byte counter.
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DROP TRIGGER guest_quota_insert; DROP TRIGGER guest_quota_delete; DROP TABLE guest_site_quota;";
                command.ExecuteNonQuery();
            }

            using var reopened = new LagoonSitesStore(path);
            await reopened.Run(() =>
            {
                Assert.That(Json(Manage(reopened, "list")).GetProperty("usedBytes").GetInt64(), Is.EqualTo(quota));
                Error("guest_quota", () => reopened.GuestManage(next with { Text = "eA==" }, "operator", true));
                reopened.PruneContent(DateTimeOffset.UtcNow.AddDays(91).ToUnixTimeSeconds());
                var revisions = Json(Manage(reopened, "versions", id));
                Assert.That(revisions.GetProperty("usedBytes").GetInt64(), Is.EqualTo(2 * LagoonSitesStore.GuestDocumentLimit));
                var rows = revisions.GetProperty("rows");
                Assert.That(rows.GetArrayLength(), Is.EqualTo(2));
                Assert.That(rows[0].GetProperty("version").GetInt64(), Is.EqualTo(last));
                Assert.That(rows[0].GetProperty("status").GetString(), Is.EqualTo("draft"));
                Assert.That(rows[1].GetProperty("status").GetString(), Is.EqualTo("hidden"));
                var fresh = Json(reopened.GuestManage(next with { Text = "eA==" }, "operator", true));
                Assert.That(fresh.GetProperty("version").GetInt64(), Is.EqualTo(last + 1));
                return true;
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static (long Id, long Version) Draft(LagoonSitesStore store, string slug,
        long id = 0, long current = 0, bool listed = true)
    {
        var row = Json(store.GuestManage(new SiteRequest("draft", Site: 19, Id: id, Version: current,
            Address: slug, Title: "Маяк", Bio: "Description", Query: "Tag", Enabled: listed,
            Text: Convert.ToBase64String(Encoding.UTF8.GetBytes("<html><p>Reef</p></html>"))), "operator", true));
        return (row.GetProperty("id").GetInt64(), row.GetProperty("version").GetInt64());
    }

    private static object Manage(LagoonSitesStore store, string action, long id = 0,
        long version = 0, long after = 0, bool control = true) =>
        store.GuestManage(new SiteRequest(action, Site: 19, Id: id, Version: version, After: after,
            Text: "Operator reason"), "operator", control);

    private static SiteActor Actor() => new(Guid.NewGuid().ToString(), "Player", "Character");
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static void Error(string message, TestDelegate action) =>
        Assert.That(Assert.Throws<ArgumentException>(action)?.Message, Is.EqualTo(message));
}
