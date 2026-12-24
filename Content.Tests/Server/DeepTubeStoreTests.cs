#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class DeepTubeStoreTests
{
    private static readonly SiteActor Publisher = new(Guid.NewGuid().ToString(), "publisher", "Publisher");
    private static readonly SiteActor Viewer = new(Guid.NewGuid().ToString(), "viewer", "Viewer");
    private static readonly byte[] Video = [1, 2, 3];
    private static readonly byte[] Thumbnail = [4, 5];

    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static SiteRequest Cmd(string action, long id = 0) => new(action, 1, 13, id);

    private static Task<SiteIdentity> Register(LagoonSitesStore store, SiteActor actor) =>
        store.Authenticate(13, "register", actor.Name, Guid.NewGuid().ToString(), "", actor);

    private static JsonElement Act(LagoonSitesStore store, SiteIdentity? identity, SiteActor actor, SiteRequest req,
        TubeAssets? assets = null, HashSet<long>? notify = null) =>
        JsonSerializer.SerializeToElement(store.Tube(req, identity, actor, assets ?? new TubeAssets(), notify ?? []));

    private static long Publish(LagoonSitesStore store, SiteIdentity identity, string name, bool thumbnail = false) =>
        Act(store, identity, Publisher, Cmd("publish") with { Title = name, File = 1, Cover = thumbnail ? 1 : 0 },
            new TubeAssets(Video, 1000, Cover: thumbnail ? Thumbnail : null)).GetProperty("id").GetInt64();

    [Test]
    public async Task PublishedNewsKeepsTheArticleButNeverCopiesARotatedMovie()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-news-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(
                Path.Combine(root.FullName, "archive"), Path.Combine(root.FullName, "cache"),
                PublicLimit: 1, TopLimit: 1));
            var owner = await Register(store, Publisher);
            await store.Run(() =>
            {
                JsonElement News(SiteRequest req) => JsonSerializer.SerializeToElement(store.News(req, Publisher));
                store.Moderate(new SiteRequest("grant_editor", Site: 16, Uid: Publisher.Uid, Text: "Fixture"),
                    "control", true);
                var category = News(new SiteRequest("category", Site: 16, Title: "Research")).GetProperty("id").GetInt64();
                var top = Publish(store, owner, "Keep");
                store.TubeView(top, Viewer.Uid);
                var movie = Publish(store, owner, "Expedition");
                var reference = new SiteRequest("video", Site: 16, Id: movie);
                Assert.That(News(reference).GetProperty("title").GetString(), Is.EqualTo("Expedition"));
                var save = new SiteRequest("save", Site: 16, Title: "Field report", Bio: "Survey",
                    Category: category, Text: $"[video:{movie}]", Videos: [movie]);
                var draft = News(save);
                var id = draft.GetProperty("id").GetInt64();
                News(new SiteRequest("publish", Site: 16, Id: id, Version: draft.GetProperty("version").GetInt64()));
                JsonElement ArticleVideo() => News(new SiteRequest("article", Site: 16, Id: id))
                    .GetProperty("article").GetProperty("videos")[0];
                Assert.That(ArticleVideo().GetProperty("available").GetBoolean(), Is.True);
                Publish(store, owner, "Replacement");
                Assert.That(store.TubeCanWatch(movie, false, false), Is.False);
                Assert.That(ArticleVideo().GetProperty("available").GetBoolean(), Is.False);
                Assert.That(News(reference).GetProperty("title").GetString(), Is.Empty);
                Assert.That(Assert.Throws<ArgumentException>(() => News(save))!.Message, Is.EqualTo("invalid_video"));
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task StudioCountsOnlyConfirmedFirstViewsAndChecksChannelAccess()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-audience-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(
                Path.Combine(root.FullName, "archive"), Path.Combine(root.FullName, "cache")));
            var owner = await Register(store, Publisher);
            var viewer = await Register(store, Viewer);
            await store.Run(() =>
            {
                var until = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600;
                store.UpdateAccess(Publisher.Uid, 3, until, 0);
                var first = Publish(store, owner, "First");
                var other = Publish(store, owner, "Other");
                var req = SiteRequest.Parse("""{"action":"tube_audience","site":20,"request":3,"period":7}""");
                JsonElement Stats() => JsonSerializer.SerializeToElement(store.Workshop(Publisher, 1, req, owner));
                store.TubeView(first, Publisher.Uid);
                store.TubeView(first, Viewer.Uid);
                store.TubeView(first, Viewer.Uid);
                store.TubeView(other, Viewer.Uid);
                var stats = Stats();
                var total = 0L;
                foreach (var day in stats.GetProperty("days").EnumerateArray())
                    total += day.GetProperty("views").GetInt64();
                Assert.That(total, Is.EqualTo(2));
                Assert.That(stats.GetProperty("leaders").GetArrayLength(), Is.EqualTo(2));
                Assert.That(stats.ToString(), Does.Not.Contain(Viewer.Uid));
                Assert.Throws<ArgumentException>(() => store.Workshop(Viewer, 1, req with { Category = owner.Id }, viewer));
                Assert.Throws<ArgumentException>(() => store.Workshop(Publisher, 1, req with { Period = 365 }, owner));
                store.UpdateAccess(Publisher.Uid, 2, until, 0);
                Assert.Throws<ArgumentException>(() => Stats());
                return true;
            });
        }
        finally { root.Delete(true); }
    }

    [Test]
    public async Task StudioChannelDesignAndOverlayPositionsUseTheOwnersEntitlements()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-design-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(
                Path.Combine(root.FullName, "archive"), Path.Combine(root.FullName, "cache")));
            var owner = await Register(store, Publisher);
            var viewer = await Register(store, Viewer);
            await store.Run(() =>
            {
                var until = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600;
                Act(store, owner, Publisher, Cmd("channel_save") with { Display = "Flight desk", Avatar = 1 },
                    new TubeAssets(Avatar: Thumbnail));
                var video = Publish(store, owner, "Flight bulletin");
                var style = new SiteRequest("tube_style", 1, 20, Slot: 7);
                var scene = SiteRequest.Parse("""
                    {"action":"tube_scene","request":1,"site":20,"title":"Bulletin","kind":"live","target":"cut",
                     "display":"Desk","text":"Presenter","bio":"Arrivals","address":"bulletin","enabled":true}
                    """);
                var custom = scene with { Address = "custom", Query = "100,134,345,680,600,942" };
                JsonElement Studio(SiteRequest req) => JsonSerializer.SerializeToElement(store.Workshop(Publisher, 1, req, owner));
                JsonElement Channel() => Act(store, viewer, Viewer, Cmd("channel", owner.Id)).GetProperty("channel");
                JsonElement Overlay() => JsonSerializer.SerializeToElement(store.Workshop(Viewer, 1,
                    new SiteRequest("tube_view", 2, 20, video))).GetProperty("scene");

                Assert.That(Studio(new SiteRequest("tube_studio", 1, 20)).GetProperty("sceneLimit").GetInt32(), Is.EqualTo(1));
                Assert.Throws<ArgumentException>(() => Studio(style));
                store.UpdateAccess(Publisher.Uid, 1, until, 0);
                Studio(style);
                Assert.That(Channel().GetProperty("style").GetInt32(), Is.EqualTo(7));
                Assert.Throws<ArgumentException>(() => Studio(style with { Target = "design", Kind = "frame" }));
                Assert.Throws<ArgumentException>(() => Studio(scene));

                store.UpdateAccess(Publisher.Uid, 2, until, 0);
                Studio(style with { Target = "design", Kind = "frame" });
                Assert.That(Channel().GetProperty("theme").GetString(), Is.EqualTo("frame"));
                Assert.That(Channel().GetProperty("secondary").ValueKind, Is.EqualTo(JsonValueKind.Null));
                var saved = Studio(scene).GetProperty("scenes")[0];
                Assert.That(saved.GetProperty("layout").GetString(), Is.EqualTo("bulletin"));
                Assert.That(saved.GetProperty("avatar_logo").GetBoolean(), Is.True);
                Assert.That(Assert.Throws<ArgumentException>(() => Studio(custom))!.Message, Is.EqualTo("forbidden"));
                Studio(new SiteRequest("tube_air", 1, 20));
                var viewerScene = Overlay();
                Assert.That(viewerScene.GetProperty("logo_channel").GetInt64(), Is.EqualTo(owner.Id));
                Assert.That(viewerScene.GetProperty("logo").GetString(), Is.EqualTo("Desk"));
                Assert.That(viewerScene.GetProperty("caption").GetString(), Is.Empty);

                store.UpdateAccess(Publisher.Uid, 3, until, 0);
                Studio(style with { Target = "design", Kind = "marquee", Offset = 4, Enabled = true });
                Assert.That(Channel().GetProperty("motion").GetBoolean(), Is.True);
                Studio(style with { Target = "design", Kind = "marquee", Offset = 4 });
                Assert.That(Channel().GetProperty("motion").GetBoolean(), Is.False);
                Assert.That(Channel().GetProperty("secondary").GetInt32(), Is.EqualTo(4));
                Studio(custom);
                Assert.That(Overlay().GetProperty("placement").GetString(), Is.EqualTo(custom.Query));
                Assert.That(Assert.Throws<ArgumentException>(() => Studio(custom with { Query = "10,20,30,40,50,1001" }))!.Message,
                    Is.EqualTo("invalid_request"));
                Assert.That(Overlay().GetProperty("layout").GetString(), Is.EqualTo("custom"));

                store.UpdateAccess(Publisher.Uid, 2, until, 0);
                Assert.That(Channel().GetProperty("theme").GetString(), Is.Empty);
                Assert.That(Overlay().GetProperty("placement").GetString(), Is.Empty);
                Assert.That(Overlay().GetProperty("logo_channel").GetInt64(), Is.EqualTo(owner.Id));
                store.UpdateAccess(Publisher.Uid, 3, until, 0);
                Assert.That(Overlay().GetProperty("placement").GetString(), Is.EqualTo(custom.Query));
                Assert.That(Channel().GetProperty("motion").GetBoolean(), Is.False);
                return true;
            });
        }
        finally { root.Delete(true); }
    }

    [Test]
    public async Task DailyPublishingLimitUsesChannelOwnerAndDoesNotDeleteEarlierVideos()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-allowance-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(
                Path.Combine(root.FullName,"archive"),Path.Combine(root.FullName,"cache")));
            var owner = await Register(store, Publisher);
            await store.Run(() =>
            {
                var first = Publish(store, owner, "First");
                Publish(store, owner, "Second");
                Publish(store, owner, "Third");
                Assert.That(Assert.Throws<ArgumentException>(()=>Publish(store,owner,"Fourth"))!.Message, Is.EqualTo("upload_limit"));
                store.UpdateAccess(Publisher.Uid,1,DateTimeOffset.UtcNow.ToUnixTimeSeconds()+3600,0);
                Publish(store,owner,"Fourth");
                Assert.That(store.TubeMedia("video",first,false),Is.EqualTo(Video));
                Assert.That(Assert.Throws<ArgumentException>(()=>Publish(store,owner,"Fifth"))!.Message, Is.EqualTo("upload_limit"));
                return true;
            });
        }
        finally { root.Delete(true); }
    }

    [Test]
    public async Task RotationProtectsTopAndReportedVideosAndDeletesBothCopies()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-store-");
        try
        {
            var archive = Path.Combine(root.FullName, "archive");
            var cache = Path.Combine(root.FullName, "cache");
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(archive, cache,
                PublicLimit: 2, TopLimit: 1));
            var owner = await Register(store, Publisher);
            var viewer = await Register(store, Viewer);
            await store.Run(() =>
            {
                // This fixture fills a whole catalogue from one channel in one day.
                store.UpdateAccess(Publisher.Uid, 4, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600, 0);
                var top = Publish(store, owner, "Top");
                store.TubeView(top, Publisher.Uid);
                store.TubeView(top, Viewer.Uid);
                store.TubeView(top, Viewer.Uid);
                var page = Act(store, null, Viewer, Cmd("page") with { Target = "top" });
                Assert.That(page.GetProperty("rows")[0].GetProperty("views").GetInt64(), Is.EqualTo(1));
                var reported = Publish(store, owner, "Reported");
                Act(store, viewer, Viewer, Cmd("report", reported) with { Target = "video", Text = "Evidence" });
                var victim = Publish(store, owner, "Rotated", thumbnail: true);
                Assert.That(store.TubeMedia("video", victim, false), Is.EqualTo(Video));
                Assert.That(Directory.EnumerateFiles(cache).Count(), Is.EqualTo(1));
                var stamp = store.TubeGeneration;
                var next = Publish(store, owner, "New");
                Assert.Multiple(() =>
                {
                    Assert.That(store.TubeCanWatch(top, false, false), Is.True);
                    Assert.That(store.TubeCanWatch(reported, false, false), Is.True);
                    Assert.That(store.TubeCanWatch(next, false, false), Is.True);
                    Assert.That(store.TubeCanWatch(victim, false, true), Is.False);
                    Assert.That(Directory.EnumerateFiles(archive).Count(), Is.EqualTo(3));
                    Assert.That(Directory.EnumerateFiles(cache), Is.Empty);
                    Assert.That(store.TubeGeneration, Is.GreaterThan(stamp));
                });
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task QuotaRejectionPreservesEvidenceAndAuthorDeletionExpires()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-store-");
        try
        {
            var archive = Path.Combine(root.FullName, "archive");
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(archive,
                Path.Combine(root.FullName, "cache"), ArchiveBytes: Video.Length, TopLimit: 0));
            var owner = await Register(store, Publisher);
            var viewer = await Register(store, Viewer);
            await store.Run(() =>
            {
                var id = Publish(store, owner, "Protected");
                Act(store, viewer, Viewer, Cmd("report", id) with { Target = "video", Text = "Evidence" });
                Assert.That(Assert.Throws<ArgumentException>(() => Publish(store, owner, "Rejected"))!.Message,
                    Is.EqualTo("tube_quota"));
                store.ModerateTube(Cmd("hide", id) with { Kind = "video", Text = "Pending" }, "moderator");
                Act(store, owner, Publisher, Cmd("delete", id));
                Assert.That(store.TubeCanWatch(id, false, false), Is.False);
                Assert.That(store.TubeCanWatch(id, false, true), Is.True);
                store.ModerateTube(Cmd("resolve_case", 1) with { Text = "Reviewed" }, "moderator");
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                store.PruneContent(now + 89 * 86400);
                Assert.That(store.TubeMedia("video", id, true), Is.EqualTo(Video));
                store.PruneContent(now + 91 * 86400);
                Assert.That(store.TubeMedia("video", id, true), Is.EqualTo(Video));
                store.ModerateTube(Cmd("restore", id) with { Kind = "video", Text = "Lift hold" }, "moderator");
                Assert.That(store.TubeCanWatch(id, false, false), Is.False);
                store.PruneContent(now + 92 * 86400);
                Assert.That(Directory.EnumerateFiles(archive), Is.Empty);
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task LiveChatNotificationsAndPlaybackEndWithoutArchiving()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-live-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(
                Path.Combine(root.FullName, "archive"), Path.Combine(root.FullName, "cache")));
            var owner = await Register(store, Publisher);
            var viewer = await Register(store, Viewer);
            await store.Run(() =>
            {
                Act(store, viewer, Viewer, Cmd("follow", owner.Id));
                var start = Act(store, owner, Publisher, Cmd("start") with { Title = "Live" });
                var id = start.GetProperty("id").GetInt64();
                var results = Act(store, null, Viewer, Cmd("page") with
                    { Target = "search", Query = "@" + owner.Login.ToUpperInvariant() });
                Assert.That(results.GetProperty("channels")[0].GetProperty("id").GetInt64(), Is.EqualTo(owner.Id));
                Assert.That(results.GetProperty("rows")[0].GetProperty("id").GetInt64(), Is.EqualTo(id));
                Assert.That(store.TubeUnread(viewer.Id), Is.EqualTo(1));
                Assert.That(Act(store, viewer, Viewer, Cmd("page") with { Target = "following" })
                    .GetProperty("rows")[0].GetProperty("live").GetBoolean(), Is.True);
                Act(store, viewer, Viewer, Cmd("mark_read"));
                Assert.That(store.TubeUnread(viewer.Id), Is.Zero);
                Assert.Throws<ArgumentException>(() => Act(store, null, Viewer,
                    Cmd("comment", id) with { Text = "Guest" }));
                var message = Act(store, viewer, Viewer, Cmd("comment", id) with { Text = "Hello" })
                    .GetProperty("id").GetInt64();
                Act(store, owner, Publisher, Cmd("comment", id) with { Text = "Welcome", ReplyId = message });
                Act(store, owner, Publisher, Cmd("react", message) with { Target = "comment", Reaction = "like" });
                foreach (var vote in new[] { "like", "dislike" })
                    Act(store, viewer, Viewer, Cmd("react", id) with { Target = "video", Reaction = vote });
                var watch = Act(store, null, Viewer, Cmd("watch", id));
                Assert.That(watch.GetProperty("video").GetProperty("likes").GetInt32(), Is.Zero);
                Assert.That(watch.GetProperty("video").GetProperty("dislikes").GetInt32(), Is.EqualTo(1));
                Assert.That(watch.GetProperty("rows")[0].GetProperty("reply_id").GetInt64(), Is.EqualTo(message));
                Assert.That(watch.GetProperty("rows")[1].GetProperty("likes").GetInt32(), Is.EqualTo(1));
                Assert.Throws<ArgumentException>(() => Act(store, owner, Publisher, Cmd("delete_comment", message)));
                Act(store, viewer, Viewer, Cmd("delete_comment", message));
                Assert.That(Act(store, null, Viewer, Cmd("watch", id)).GetProperty("rows")[1]
                    .GetProperty("text").GetString(), Is.Empty);
                Act(store, viewer, Viewer, Cmd("report", id) with { Target = "video", Text = "Live report" });
                JsonElement Cases() => JsonSerializer.SerializeToElement(store.ModerateTube(Cmd("cases"), "moderator"))
                    .GetProperty("rows");
                Assert.That(Cases()[0].GetProperty("available").GetBoolean(), Is.True);
                store.EndTube(id, "camera_power");
                Assert.That(Cases()[0].GetProperty("available").GetBoolean(), Is.False);
                Assert.Throws<ArgumentException>(() => Act(store, null, Viewer, Cmd("watch", id)));
                Assert.Throws<ArgumentException>(() => store.TubeMedia("video", id, true));
                Assert.That(Directory.EnumerateFiles(root.FullName, "*", SearchOption.AllDirectories), Is.Empty);
                int ChatCount() => JsonSerializer.SerializeToElement(store.ModerateTube(Cmd("comments"), "moderator"))
                    .GetProperty("rows").GetArrayLength();
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                store.ModerateTube(Cmd("resolve_case", 1) with { Text = "Reviewed" }, "moderator");
                store.PruneContent(now + 89 * 86400);
                Assert.That(ChatCount(), Is.EqualTo(2));
                store.PruneContent(now + 91 * 86400);
                Assert.That(ChatCount(), Is.Zero);
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task HiddenChannelKeepsPublicVideosAndVersionedModerationImages()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-store-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(Path.Combine(root.FullName, "archive"),
                Path.Combine(root.FullName, "cache")));
            var owner = await Register(store, Publisher);
            var viewer = await Register(store, Viewer);
            await store.Run(() =>
            {
                var original = Act(store, null, Viewer, Cmd("channel", owner.Id));
                Assert.That(original.GetProperty("channel").GetProperty("display").GetString(), Is.EqualTo(owner.Login));
                var notify = new HashSet<long>();
                Act(store, viewer, Viewer, Cmd("follow", owner.Id), notify: notify);
                Assert.That(notify, Does.Contain(owner.Id));
                Act(store, owner, Publisher, Cmd("channel_save") with { Display = "Custom", Avatar = 1 },
                    new TubeAssets(Avatar: Thumbnail));
                var id = Publish(store, owner, "Still public");
                var channel = Act(store, null, Viewer, Cmd("channel", owner.Id)).GetProperty("channel");
                var version = channel.GetProperty("version").GetInt64();
                Act(store, viewer, Viewer, Cmd("report", owner.Id) with
                {
                    Target = "channel", ReplyId = version, Text = "Profile evidence"
                });
                store.ModerateTube(Cmd("hide", owner.Id) with { Kind = "channel", Text = "Hide layout" }, "moderator");
                var hidden = Act(store, null, Viewer, Cmd("channel", owner.Id));
                Assert.Multiple(() =>
                {
                    Assert.That(hidden.GetProperty("channel").GetProperty("display").GetString(), Is.EqualTo(owner.Login));
                    Assert.That(hidden.GetProperty("rows")[0].GetProperty("id").GetInt64(), Is.EqualTo(id));
                    Assert.That(store.TubeMedia("vavatar", version, true), Is.EqualTo(Thumbnail));
                    Assert.Throws<ArgumentException>(() => store.TubeMedia("avatar", owner.Id, false));
                });
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task ModerationBansAreIsolatedBetweenDeepTubeAndTwinker()
    {
        using var store = new LagoonSitesStore(":memory:");
        var tube = await Register(store, Publisher);
        var twinker = await store.Authenticate(12, "register", Publisher.Name, Guid.NewGuid().ToString(), "", Publisher);
        await store.Run(() =>
        {
            var post = store.Publish(new SiteRequest("post", 1, 12, Text: "Twinker post"), twinker, Publisher);
            store.ModerateTube(Cmd("ban", tube.Id) with { Kind = "channel", Target = "player", Text = "Tube ban" }, "moderator");
            Assert.That(store.TubeBlocked(tube, Publisher.Uid), Is.True);
            Assert.That(store.PublicationBlocked(twinker, Publisher.Uid), Is.False);
            var bans = JsonSerializer.SerializeToElement(store.ModerateTube(Cmd("bans"), "moderator"));
            store.ModerateTube(Cmd("unban", bans.GetProperty("rows")[0].GetProperty("id").GetInt64()) with { Text = "Lift" }, "moderator");

            store.Moderate(new SiteRequest("ban", 1, 12, post, Text: "Twinker ban", Target: "player"), "moderator", false);
            Assert.That(store.PublicationBlocked(twinker, Publisher.Uid), Is.True);
            Assert.That(store.TubeBlocked(tube, Publisher.Uid), Is.False);
            return true;
        });
    }

    [Test]
    public async Task TwentyThousandPlusTopHundredRotateAtTheBoundaryAndWhenARecordIsRestored()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-store-");
        try
        {
            var database = Path.Combine(root.FullName, "sites.db");
            var archive = Path.Combine(root.FullName, "archive");
            using var store = new LagoonSitesStore(database, tubeOptions: new TubeOptions(archive,
                Path.Combine(root.FullName, "cache")));
            var owner = await Register(store, Publisher);
            var (old, recent, hidden) = await store.Run(() =>
            {
                var ids = (Publish(store, owner, "Earlier cold"), Publish(store, owner, "Later cold"),
                    Publish(store, owner, "Restored ranking"));
                store.ModerateTube(Cmd("hide", ids.Item3) with { Kind = "video", Text = "Review" }, "moderator");
                return ids;
            });
            using var fixture = new SqliteConnection($"Data Source={database};Pooling=False");
            fixture.Open();
            using var command = fixture.CreateCommand();
            command.CommandText = """
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<20098)
                INSERT INTO tube_videos(channel_id,actor_uid,actor_name,character,title,description,created,live,views)
                SELECT c.id,'fixture','fixture','fixture','fixture','',$now-86400,0,CASE WHEN n.i<=100 THEN 2 ELSE 0 END
                FROM tube_channels c CROSS JOIN n;
                UPDATE tube_videos SET created=$now-50*86400,last_view=$now-35*86400 WHERE id=$old;
                UPDATE tube_videos SET created=$now-45*86400 WHERE id=$recent;
                UPDATE tube_videos SET views=1000 WHERE id=$hidden;
                """;
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            command.Parameters.AddWithValue("$old", old);
            command.Parameters.AddWithValue("$recent", recent);
            command.Parameters.AddWithValue("$hidden", hidden);
            command.ExecuteNonQuery();

            var next = await store.Run(() =>
            {
                var added = Publish(store, owner, "New video");
                Assert.That(store.TubeCanWatch(old, false, false), Is.False);
                Assert.That(store.TubeCanWatch(recent, false, false), Is.True);
                store.ModerateTube(Cmd("restore", hidden) with { Kind = "video", Text = "Reviewed" }, "moderator");
                Assert.That(store.TubeCanWatch(recent, false, false), Is.False);
                var ranked = Act(store, null, Viewer, Cmd("page") with { Target = "top" }).GetProperty("rows");
                Assert.That(ranked[0].GetProperty("id").GetInt64(), Is.EqualTo(hidden));
                return added;
            });
            command.Parameters.Clear();
            command.CommandText = """
                SELECT count(*) FROM tube_videos WHERE live=0 AND hidden=0 AND deleted=0 AND rotated=0;
                """;
            Assert.That(command.ExecuteScalar(), Is.EqualTo(20_100L));
            command.CommandText = "SELECT count(*) FROM tube_rotations WHERE completed>0";
            Assert.That(command.ExecuteScalar(), Is.EqualTo(2L));
            command.CommandText = """
                SELECT count(*) FROM tube_videos WHERE id=$next AND rotated=0;
                """;
            command.Parameters.AddWithValue("$next", next);
            Assert.That(command.ExecuteScalar(), Is.EqualTo(1L));
            Assert.That(Directory.EnumerateFiles(archive).Count(), Is.EqualTo(2));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task FailedPublicationDoesNotRotateExistingVideo()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-store-");
        try
        {
            var database = Path.Combine(root.FullName, "sites.db");
            var archive = Path.Combine(root.FullName, "archive");
            using var store = new LagoonSitesStore(database, tubeOptions: new TubeOptions(archive,
                Path.Combine(root.FullName, "cache"), PublicLimit: 1, TopLimit: 0));
            var owner = await Register(store, Publisher);
            var existing = await store.Run(() => Publish(store, owner, "Existing"));
            using var fixture = new SqliteConnection($"Data Source={database};Pooling=False");
            fixture.Open();
            using var command = fixture.CreateCommand();
            command.CommandText = """
                CREATE TRIGGER tube_test_fail BEFORE INSERT ON tube_videos
                WHEN new.title='Rejected' BEGIN SELECT raise(ABORT,'injected error'); END;
                """;
            command.ExecuteNonQuery();
            await store.Run(() =>
            {
                Assert.Throws<SqliteException>(() => Publish(store, owner, "Rejected"));
                Assert.That(store.TubeMedia("video", existing, false), Is.EqualTo(Video));
                Assert.That(Directory.EnumerateFiles(archive).Count(), Is.EqualTo(1));
                Assert.That(store.TubeGeneration, Is.Zero);
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task VideoAuditBanAndOwnViewUseTheActualPlayerOnASharedSiteAccount()
    {
        var root = Directory.CreateTempSubdirectory("deeptube-store-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(Path.Combine(root.FullName, "archive"),
                Path.Combine(root.FullName, "cache")));
            var password = Guid.NewGuid().ToString();
            var identity = await store.Authenticate(13, "register", Publisher.Name, password, "", Publisher);
            var borrowed = await store.Authenticate(13, "login", Publisher.Name, password, "", Viewer);
            await store.Run(() =>
            {
                var id = Act(store, borrowed, Viewer, Cmd("publish") with { Title = "Borrowed account", File = 1 },
                    new TubeAssets(Video, 1000)).GetProperty("id").GetInt64();
                store.TubeView(id, Viewer.Uid);
                store.TubeView(id, Publisher.Uid);
                var video = Act(store, null, Publisher, Cmd("watch", id)).GetProperty("video");
                Assert.That(video.GetProperty("views").GetInt64(), Is.EqualTo(1));
                var journal = JsonSerializer.SerializeToElement(store.Journal(13, Viewer.Name, 0)).GetProperty("rows");
                var audit = journal.EnumerateArray().Single(row => row.GetProperty("action").GetString() == "publish");
                Assert.That(audit.GetProperty("actor").GetString(), Is.EqualTo(Viewer.Uid));
                Assert.That(audit.GetProperty("account_id").GetInt64(), Is.EqualTo(identity.Id));
                store.ModerateTube(Cmd("ban", id) with { Kind = "video", Target = "player", Text = "Actual actor" }, "moderator");
                Assert.That(store.TubeBlocked(identity, Publisher.Uid), Is.False);
                Assert.That(store.TubeBlocked(borrowed, Viewer.Uid), Is.True);
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
