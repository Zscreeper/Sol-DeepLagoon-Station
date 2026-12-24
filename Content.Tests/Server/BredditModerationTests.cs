#nullable enable annotations

using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class BredditModerationTests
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

    private static SiteRequest Cmd(string action, long id = 0, int site = 14) =>
        new(action, 1, site, id, Text: "Reason");

    private static JsonElement Moderate(LagoonSitesStore store, SiteRequest req, bool control = false) =>
        JsonSerializer.SerializeToElement(store.Moderate(req, control ? "control:operator" : "admin:test", control));

    private static JsonElement[] Rows(LagoonSitesStore store, string action, int site = 14) =>
        Moderate(store, Cmd(action, site: site), control: true).GetProperty("rows").EnumerateArray().ToArray();

    private static JsonElement Read(LagoonSitesStore store, SiteRequest cmd, SiteActor actor, SiteIdentity? account = null) =>
        JsonSerializer.SerializeToElement(store.Breddit(cmd, account, actor, []));

    private static long Write(LagoonSitesStore store, SiteRequest cmd, SiteActor actor, SiteIdentity? account = null,
        TwinkerPhoto[]? photos = null) =>
        JsonSerializer.SerializeToElement(store.Breddit(cmd, account, actor, photos ?? [])).GetProperty("id").GetInt64();

    private static TwinkerPhoto Photo()
    {
        using var image = new Image<Rgba32>(640, 360);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return TwinkerPhoto.Prepare(stream.ToArray());
    }

    [Test]
    public async Task BoardAndThreadDecisionsCannotTouchTwinkerAtTheSameId()
    {
        using var store = new LagoonSitesStore(":memory:");
        var writer = Actor("Writer");
        var replyAuthor = Actor("Guest");
        var twinker = await store.Authenticate(12, "register", "writer", Guid.NewGuid().ToString(), "", writer);
        await store.Run(() =>
        {
            foreach (var reserved in new[] { "search", "settings", "moderate" })
                Assert.Throws<ArgumentException>(() =>
                    Moderate(store, Cmd("br_board_add") with { Board = reserved, Title = reserved }, control: true));
            var board = Cmd("br_board_add") with { Board = "event_14", Title = "Event board" };
            Moderate(store, board, control: true);
            Moderate(store, board with { Action = "br_board_rename", Title = "Renamed board" });
            Assert.That(Rows(store, "br_boards")[0].GetProperty("title").GetString(), Is.EqualTo("Renamed board"));

            var twinkerId = store.Publish(Cmd("post", site: 12), twinker, writer);
            var thread = Write(store, Cmd("create") with { Board = board.Board, Title = "Thread" }, writer);
            var reply = Write(store, Cmd("reply", thread), replyAuthor);
            Assert.That(thread, Is.EqualTo(twinkerId));
            Assert.Throws<ArgumentException>(() => Moderate(store, Cmd("hide", thread), control: true));
            Assert.Throws<ArgumentException>(() => Moderate(store, Cmd("br_hide", thread, site: 12), control: true));
            Assert.That(Assert.Throws<ArgumentException>(() =>
                Moderate(store, Cmd("reset", twinker.Id), control: true))!.Message, Is.EqualTo("account_not_found"));
            Moderate(store, Cmd("br_close", thread));
            Assert.That(Assert.Throws<ArgumentException>(() =>
                store.CheckBredditWrite(Cmd("reply", thread), null, Actor("Another")))!.Message, Is.EqualTo("closed"));
            Moderate(store, Cmd("br_reopen", thread));
            Moderate(store, Cmd("br_pin", thread));
            Assert.That(Rows(store, "br_threads")[0].GetProperty("pinned").GetBoolean(), Is.True);
            Assert.That(Assert.Throws<ArgumentException>(() =>
                Moderate(store, Cmd("br_unpin", thread) with { Text = " " }))!.Message, Is.EqualTo("invalid_reason"));
            Moderate(store, Cmd("br_unpin", thread), control: true);

            Moderate(store, Cmd("br_hide", reply));
            var replies = Read(store, Cmd("thread", thread), writer).GetProperty("rows");
            Assert.That(replies.EnumerateArray().Any(row => row.GetProperty("id").GetInt64() == reply), Is.False);
            Moderate(store, Cmd("br_restore", reply));
            Moderate(store, Cmd("br_hide", thread), control: true);
            Assert.Throws<ArgumentException>(() => Read(store, Cmd("thread", thread), writer));
            Assert.That(Rows(store, "posts", 12)[0].GetProperty("hidden").GetBoolean(), Is.False);
            Moderate(store, Cmd("br_restore", thread), control: true);
            Moderate(store, board with { Action = "br_board_disable" });
            Assert.Throws<ArgumentException>(() => Read(store, Cmd("thread", thread), writer));
            Moderate(store, board with { Action = "br_board_enable" });
            Assert.That(Read(store, Cmd("thread", thread), writer).GetProperty("ok").GetBoolean(), Is.True);
            Read(store, Cmd("delete", thread), writer);
            Moderate(store, Cmd("br_hide", thread));
            Assert.Throws<ArgumentException>(() => Read(store, Cmd("thread", thread), writer));
            Moderate(store, Cmd("br_restore", thread));
            var tombstone = Read(store, Cmd("thread", thread), writer).GetProperty("root");
            Assert.That(tombstone.GetProperty("deleted").GetBoolean(), Is.True);
            Assert.That(tombstone.GetProperty("text").GetString(), Is.Empty);
            var journal = Rows(store, "journal");
            Assert.That(journal.Any(row => row.GetProperty("action").GetString() == "br_hide" &&
                row.GetProperty("details").GetString() == "Reason"), Is.True);
            return true;
        });
    }

    [Test]
    public async Task AdminCursorUsesTheLastFullPostWhenEscapesFillThePacket()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var text = string.Concat(Enumerable.Repeat("😀", 2000));
            var ids = Enumerable.Range(0, 4)
                .Select(index => Write(store, Cmd("create") with
                {
                    Board = "b", Title = "Thread " + index, Text = text,
                }, Actor("Guest " + index)))
                .Reverse().ToArray();
            var first = Moderate(store, Cmd("br_threads"));
            var firstRows = first.GetProperty("rows").EnumerateArray().ToArray();
            Assert.That(firstRows.Select(row => row.GetProperty("id").GetInt64()), Is.EqualTo(ids[..2]));
            Assert.That(firstRows[0].GetProperty("text").GetString(), Is.EqualTo(text));
            var cursor = first.GetProperty("next").GetInt64();
            Assert.That(cursor, Is.EqualTo(ids[1]));
            var second = Moderate(store, Cmd("br_threads") with { Before = cursor });
            Assert.That(second.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("id").GetInt64()),
                Is.EqualTo(ids[2..]));
            Assert.That(second.GetProperty("next").GetInt64(), Is.Zero);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(first,
                new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            Assert.That(bytes.Length, Is.LessThan(55 * 1024));
            return true;
        });
    }

    [Test]
    public async Task BansUseOnlyTheActualAuthorAndUseDifferentLoginAndPlayerScopes()
    {
        using var store = new LagoonSitesStore(":memory:");
        var writer = Actor("Writer");
        var alt = Actor("Other player with login");
        var guest = Actor("Guest");
        var account = await store.Authenticate(14, "register", "writer", Guid.NewGuid().ToString(), "", writer);
        await store.Run(() =>
        {
            var thread = Write(store, Cmd("create") with { Board = "b", Title = "Thread" }, writer, account);
            var reply = Write(store, Cmd("reply", thread), guest);
            Assert.That(Rows(store, "br_threads")[0].GetProperty("login").GetString(), Is.EqualTo("writer"));
            Assert.Throws<ArgumentException>(() => Moderate(store, Cmd("br_ban", reply) with { Target = "account" }));
            Moderate(store, Cmd("br_ban", thread) with { Target = "account", Minutes = 10, Uid = guest.Uid }, control: true);
            Assert.That(Assert.Throws<ArgumentException>(() =>
                store.CheckBredditWrite(Cmd("reply", thread), account, alt))!.Message, Is.EqualTo("blocked"));
            Assert.DoesNotThrow(() => store.CheckBredditWrite(Cmd("reply", thread), null, alt));
            var firstBan = Rows(store, "br_bans")[0].GetProperty("id").GetInt64();
            Moderate(store, Cmd("br_unban", firstBan));
            Assert.DoesNotThrow(() => store.CheckBredditWrite(Cmd("reply", thread), account, alt));

            Moderate(store, Cmd("br_ban", thread) with { Target = "player", Minutes = 0 });
            Assert.That(Assert.Throws<ArgumentException>(() =>
                store.CheckBredditWrite(Cmd("reply", thread), null, writer))!.Message, Is.EqualTo("blocked"));
            Assert.DoesNotThrow(() => store.CheckBredditWrite(Cmd("reply", thread), account, alt));
            Assert.That(Rows(store, "br_bans")[0].GetProperty("subject").GetString(), Is.EqualTo(writer.Uid));
            return true;
        });
    }

    [Test]
    public async Task AnOldArchiveWithAnOpenCaseStaysAvailableOnlyForModeration()
    {
        var folder = Directory.CreateTempSubdirectory("breddit-moderation");
        try
        {
            var path = Path.Combine(folder.FullName, "sites.sqlite");
            using var store = new LagoonSitesStore(path);
            var writer = Actor("Writer");
            var visitor = Actor("Visitor");
            var other = Actor("Other");
            var photo = Photo();
            await store.Run(() =>
            {
                var thread = Write(store, Cmd("create") with { Board = "b", Title = "Thread" }, writer, photos: [photo]);
                var reply = Write(store, Cmd("reply", thread), writer);
                Read(store, Cmd("report", thread), visitor);
                Assert.That(Assert.Throws<ArgumentException>(() =>
                    Read(store, Cmd("report", thread), visitor with { Uid = visitor.Uid.ToUpperInvariant() }))!.Message,
                    Is.EqualTo("already_done"));
                Assert.That(Assert.Throws<ArgumentException>(() =>
                    Read(store, Cmd("report", reply), visitor))!.Message, Is.EqualTo("rate_limited"));
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                using (var fixture = new SqliteConnection(new SqliteConnectionStringBuilder
                       { DataSource = path, Pooling = false }.ToString()))
                {
                    fixture.Open();
                    using var command = fixture.CreateCommand();
                    command.CommandText = "UPDATE br_threads SET archived=$archived WHERE id=$id";
                    command.Parameters.AddWithValue("$archived", now - 91 * 86400);
                    command.Parameters.AddWithValue("$id", thread);
                    command.ExecuteNonQuery();
                }

                store.PruneContent(now);
                Assert.That(Assert.Throws<ArgumentException>(() =>
                    Read(store, Cmd("report", reply), other))!.Message, Is.EqualTo("not_found"));
                var photoRequest = Cmd("image", thread) with { Target = "post" };
                Assert.Throws<ArgumentException>(() => store.BredditImage(photoRequest));
                Assert.That(store.BredditImage(photoRequest, moderate: true), Is.EqualTo(photo.Original));
                Assert.That(Moderate(store, photoRequest with { Action = "media_preview" }, true)
                    .GetProperty("data").GetBytesFromBase64(), Is.EqualTo(photo.Original));

                var report = Rows(store, "br_reports").Single();
                Assert.That(report.GetProperty("reporter_uid").GetString(), Is.EqualTo(visitor.Uid));
                Moderate(store, Cmd("br_resolve", report.GetProperty("id").GetInt64()), control: true);
                store.PruneContent(now + 89 * 86400);
                Assert.That(Rows(store, "br_reports").Single().GetProperty("resolved").GetBoolean(), Is.True);
                store.PruneContent(now + 91 * 86400);
                Assert.That(Rows(store, "br_reports"), Is.Empty);
                Assert.That(Rows(store, "br_threads"), Is.Empty);
                Assert.That(store.UsedBredditPhotoBytes(), Is.Zero);
                return true;
            });
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
