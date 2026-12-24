#nullable enable annotations

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class DLChatModerationTests
{
    private static SiteActor Actor(string name) => new(Guid.NewGuid().ToString(), name, name);

    [OneTimeSetUp]
    public void InitializeSqlite()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static SiteRequest Cmd(string action, long id = 0, int site = 15) =>
        new(action, 1, site, id, Text: "Reason");

    private static Task<SiteIdentity> Register(LagoonSitesStore store, SiteActor actor, int site = 15) =>
        store.Authenticate(site, "register", actor.Name, Guid.NewGuid().ToString(), "", actor);

    private static JsonElement User(LagoonSitesStore store, SiteRequest req, SiteIdentity identity,
        SiteActor actor, TwinkerPhoto[]? photos = null) =>
        JsonSerializer.SerializeToElement(store.DLChat(req, identity, actor, photos ?? [], new DLChatChanges()));

    private static long Id(JsonElement element, string property = "id") => element.GetProperty(property).GetInt64();

    private static JsonElement Mod(LagoonSitesStore store, SiteRequest req, bool control = false) =>
        JsonSerializer.SerializeToElement(store.Moderate(req, control ? "control:operator" : "admin:test", control));

    private static JsonElement[] Rows(LagoonSitesStore store, string action, long id = 0, bool control = false) =>
        Mod(store, Cmd(action, id), control).GetProperty("rows").EnumerateArray().ToArray();

    private static TwinkerPhoto Photo(byte color, string kind = "post")
    {
        using var image = new Image<Rgba32>(640, 360, new Rgba32(color, 10, 70));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return TwinkerPhoto.Prepare(stream.ToArray(), kind);
    }

    [Test]
    public async Task PrivateEvidenceFreezesOnlyWhatTheReporterCouldSeeAndRequiresACase()
    {
        using var store = new LagoonSitesStore(":memory:") { ChatLimits = new DLChatLimits(Messages: 100) };
        var writer = Actor("Writer");
        var reporter = Actor("Reader");
        var stranger = Actor("Visitor");
        var writerAccount = await Register(store, writer);
        var reporterAccount = await Register(store, reporter);
        var strangerAccount = await Register(store, stranger);
        await store.Run(() =>
        {
            var chat = Id(User(store, Cmd("group") with { Title = "Private group" }, writerAccount, writer));
            var prejoin = Id(User(store, Cmd("send", chat) with { Text = "Before joining" }, writerAccount, writer));
            var invitation = Id(User(store, Cmd("invite", chat) with { ReplyId = reporterAccount.Id }, writerAccount, writer));
            User(store, Cmd("accept", invitation), reporterAccount, reporter);

            var preceding = Enumerable.Range(0, 7).Select(i =>
                Id(User(store, Cmd("send", chat) with { Text = "Previous " + i }, writerAccount, writer))).ToArray();
            User(store, Cmd("delete", preceding[3]), reporterAccount, reporter);
            var photo = Photo(50);
            var target = Id(User(store, Cmd("send", chat) with { Text = "Original private body" },
                writerAccount, writer, [photo]));
            var following = Enumerable.Range(0, 7).Select(i =>
                Id(User(store, Cmd("send", chat) with { Text = "Following " + i }, writerAccount, writer))).ToArray();

            var request = Cmd("report", target) with { Target = "message", Text = "Report reason" };
            Assert.Throws<ArgumentException>(() => User(store, request with { Id = prejoin }, reporterAccount, reporter));
            Assert.Throws<ArgumentException>(() => User(store, request with { Id = preceding[3] }, reporterAccount, reporter));
            Assert.Throws<ArgumentException>(() => User(store, request, strangerAccount, stranger));
            User(store, request, reporterAccount, reporter);
            User(store, request, writerAccount, writer);
            User(store, Cmd("edit", target) with { Text = "Later edit" }, writerAccount, writer);

            var cases = Rows(store, "dc_reports", control: true);
            var report = cases.Single(row => row.GetProperty("reporter_uid").GetString() == reporter.Uid);
            Assert.That(report.TryGetProperty("post_text", out _), Is.False);
            Assert.That(report.TryGetProperty("chat_id", out _), Is.False);
            Assert.That(report.GetProperty("text").GetString(), Is.EqualTo("Report reason"));
            var reportId = Id(report);
            var otherCase = Id(cases.Single(row => Id(row) != reportId));
            Assert.That(Rows(store, "dc_posts", chat, control: true), Is.Empty);
            Assert.That(Rows(store, "dc_public"), Is.Empty);
            Assert.Throws<ArgumentException>(() => Mod(store, Cmd("dc_hide", target), control: true));
            Assert.Throws<ArgumentException>(() => Mod(store, Cmd("dc_close", chat)));
            Assert.Throws<ArgumentException>(() => Mod(store, Cmd("dc_ban", target) with { Kind = "post", Target = "player" }));
            Assert.Throws<ArgumentException>(() => store.DLChatModeratorImage(Cmd("image", target) with { Target = "post" }, "admin:test"));

            var evidence = new List<JsonElement>();
            var read = Cmd("dc_evidence", reportId);
            do
            {
                var page = Mod(store, read, control: true);
                evidence.Add(page.GetProperty("rows").EnumerateArray().Single());
                read = read with { Before = Id(page, "next") };
            } while (read.Before > 0);
            Assert.That(evidence, Has.Count.EqualTo(11));
            Assert.That(Id(evidence[0], "item_id"), Is.EqualTo(target));
            Assert.That(evidence[0].GetProperty("text").GetString(), Is.EqualTo("Original private body"));
            Assert.That(evidence.Skip(1).Select(row => Id(row, "item_id")), Is.EqualTo(
                preceding.Where((_, i) => i != 3).Reverse().Take(5).Concat(following.Take(5))));

            var photoRequest = Cmd("image", reportId) with { Target = "evidence", ReplyId = Id(evidence[0]) };
            Assert.That(store.DLChatModeratorImage(photoRequest, "admin:test"), Is.EqualTo(photo.Original));
            Assert.Throws<ArgumentException>(() => store.DLChatModeratorImage(photoRequest with { Id = otherCase }, "admin:test"));
            Assert.Throws<ArgumentException>(() => store.DLChatModeratorImage(photoRequest with { ReplyId = target }, "admin:test"));
            Assert.That(Mod(store, photoRequest with { Action = "media_preview" }, true)
                .GetProperty("data").GetBytesFromBase64(), Is.EqualTo(photo.Original));

            Mod(store, Cmd("dc_hide_case", reportId));
            Assert.Throws<ArgumentException>(() => store.DLChatImage(Cmd("image", target) with { Target = "message" }, reporterAccount));
            Mod(store, Cmd("dc_restore_case", reportId));
            Assert.That(store.DLChatImage(Cmd("image", target) with { Target = "message" }, reporterAccount), Is.EqualTo(photo.Original));
            var audit = Rows(store, "journal", control: true);
            Assert.That(audit.Any(row => row.GetProperty("action").GetString() == "dc_evidence_photo"), Is.True);
            Assert.That(audit.All(row => !row.GetProperty("details").GetString()!.Contains("Original private body")), Is.True);
            return true;
        });
    }

    [Test]
    public async Task PublicModerationSupportsProfilesAndCommunitiesAndSanctionsTheActualEditor()
    {
        using var store = new LagoonSitesStore(":memory:");
        var writer = Actor("Writer");
        var editor = Actor("Editor");
        var neighbor = Actor("Neighbor");
        var writerAccount = await Register(store, writer);
        var otherAccount = await Register(store, neighbor);
        var twinker = await Register(store, writer, 12);
        await store.Run(() =>
        {
            var avatar = Photo(10, "avatar");
            User(store, Cmd("profile_save") with { Display = "Public profile", Bio = "Profile description" },
                writerAccount, writer, [avatar]);
            Assert.That(store.DLChatModeratorImage(Cmd("image", writerAccount.Id) with { Target = "profile" }, "admin:test"),
                Is.EqualTo(avatar.Original));
            var profileReport = Cmd("report", writerAccount.Id) with { Target = "profile" };
            User(store, profileReport, otherAccount, neighbor);
            Mod(store, Cmd("dc_hide_style", writerAccount.Id) with { Target = "profile" });
            Assert.Throws<ArgumentException>(() => store.DLChatImage(
                Cmd("image", writerAccount.Id) with { Target = "avatar" }, otherAccount));
            Mod(store, Cmd("dc_restore_style", writerAccount.Id) with { Target = "profile" });

            var chat = Id(User(store, Cmd("group") with { Title = "Public group", Enabled = true }, writerAccount, writer, [avatar]));
            User(store, Cmd("join", chat), otherAccount, neighbor);
            var message = Id(User(store, Cmd("send", chat) with { Text = "First public text" }, writerAccount, writer));
            User(store, Cmd("edit", message) with { Text = "Edited public text" }, writerAccount, editor);
            var row = Rows(store, "dc_posts", chat).Single();
            Assert.That(row.GetProperty("actor_uid").GetString(), Is.EqualTo(editor.Uid));
            Mod(store, Cmd("dc_ban", message) with { Kind = "post", Target = "player" });
            Assert.That(Assert.Throws<ArgumentException>(() =>
                User(store, Cmd("send", chat), otherAccount, editor))!.Message, Is.EqualTo("blocked"));
            Assert.That(Assert.Throws<ArgumentException>(() =>
                User(store, Cmd("profile_save") with { Display = "Alternative" }, otherAccount, editor))!.Message,
                Is.EqualTo("blocked"));
            Assert.That(Assert.Throws<ArgumentException>(() =>
                User(store, Cmd("react", message) with { Reaction = "🔥" }, otherAccount, editor))!.Message, Is.EqualTo("blocked"));
            Assert.DoesNotThrow(() => User(store, Cmd("report", message) with { Target = "message" }, otherAccount, editor));
            Mod(store, Cmd("dc_ban", message) with { Kind = "post", Target = "account", Minutes = 10 });
            Assert.That(Assert.Throws<ArgumentException>(() =>
                User(store, Cmd("send", chat), writerAccount, writer))!.Message, Is.EqualTo("blocked"));

            var twinkerPost = store.Publish(Cmd("post", site: 12), twinker, writer);
            Assert.That(twinkerPost, Is.EqualTo(message));
            Assert.Throws<ArgumentException>(() => Mod(store, Cmd("hide", message), control: true));
            Assert.Throws<ArgumentException>(() => Mod(store, Cmd("dc_hide", message, site: 12), control: true));
            Assert.That(Assert.Throws<ArgumentException>(() => Mod(store, Cmd("reset", twinker.Id), true))!.Message,
                Is.EqualTo("account_not_found"));
            Mod(store, Cmd("dc_hide", message), control: true);
            Assert.That(Rows(store, "dc_posts")[0].GetProperty("hidden").GetBoolean(), Is.True);
            Assert.That(Mod(store, Cmd("posts", site: 12), true).GetProperty("rows")[0].GetProperty("hidden").GetBoolean(),
                Is.False);
            Mod(store, Cmd("dc_restore", message), control: true);

            var communityReport = Cmd("report", chat) with { Target = "community" };
            User(store, communityReport, otherAccount, neighbor);
            var communityCase = Id(Rows(store, "dc_reports").Single(report => report.GetProperty("kind").GetString() == "community"));
            Mod(store, Cmd("dc_close_case", communityCase));
            Assert.That(Rows(store, "dc_public").Single().GetProperty("closed").GetBoolean(), Is.True);
            Mod(store, Cmd("dc_reopen_case", communityCase));
            foreach (var ban in Rows(store, "dc_bans"))
                Mod(store, Cmd("dc_unban", Id(ban)), true);
            Assert.DoesNotThrow(() => User(store, Cmd("send", chat), writerAccount, writer));
            return true;
        });
    }

    [Test]
    public async Task DeletedMessageEvidenceAndPhotoSurviveUntilNinetyDaysAfterResolution()
    {
        using var store = new LagoonSitesStore(":memory:");
        var writer = Actor("Writer");
        var reporter = Actor("Reader");
        var writerAccount = await Register(store, writer);
        var reporterAccount = await Register(store, reporter);
        await store.Run(() =>
        {
            var chat = Id(User(store, Cmd("direct", reporterAccount.Id), writerAccount, writer));
            var photo = Photo(40);
            var message = Id(User(store, Cmd("send", chat), writerAccount, writer, [photo]));
            User(store, Cmd("report", message) with { Target = "message" }, reporterAccount, reporter);
            var report = Id(Rows(store, "dc_reports").Single());
            var evidence = Id(Rows(store, "dc_evidence", report).Single());
            var preview = Cmd("image", report) with { Target = "evidence", ReplyId = evidence };
            User(store, Cmd("delete", message) with { Enabled = true }, writerAccount, writer);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            store.PruneContent(now + 180 * 86400);
            Assert.That(store.DLChatModeratorImage(preview, "admin:test"), Is.EqualTo(photo.Original));
            Assert.That(Rows(store, "dc_reports").Single().GetProperty("available").GetBoolean(), Is.False);
            Mod(store, Cmd("dc_resolve", report), true);
            store.PruneContent(now + 89 * 86400);
            Assert.That(Rows(store, "dc_reports").Single().GetProperty("resolved").GetBoolean(), Is.True);
            store.PruneContent(now + 91 * 86400);
            Assert.That(Rows(store, "dc_reports"), Is.Empty);
            Assert.Throws<ArgumentException>(() => store.DLChatModeratorImage(preview, "admin:test"));
            Assert.That(store.UsedDLChatPhotoBytes(), Is.Zero);
            return true;
        });
    }
}
