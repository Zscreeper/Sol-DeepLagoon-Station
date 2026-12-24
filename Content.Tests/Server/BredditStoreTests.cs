#nullable enable annotations

using System;
using System.IO;
using System.Linq;
using System.Text;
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
public sealed class BredditStoreTests
{
    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static SiteActor Player(string name = "Player") => new(Guid.NewGuid().ToString(), name, "Character");
    private static SiteRequest Cmd(string action, long id = 0) => new(action, 1, 14, id);

    private static JsonElement Act(LagoonSitesStore store, SiteRequest req, SiteActor actor, SiteIdentity? account = null,
        params TwinkerPhoto[] photos) => JsonSerializer.SerializeToElement(store.Breddit(req, account, actor, photos));

    private static long Id(JsonElement value) => value.GetProperty("id").GetInt64();
    private static SiteRequest NewThread(string title = "Тема", string body = "Сообщение") =>
        Cmd("create") with { Board = "b", Title = title, Text = body };

    private static void Fails(string code, TestDelegate act) =>
        Assert.That(Assert.Throws<ArgumentException>(act)!.Message, Is.EqualTo(code));

    [Test]
    public async Task GuestIdentityIsThreadLocalAndDeletingRootKeepsRepliesAndQuotesPrivate()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var author = Player("PrivateName");
            var other = Player();
            var root = Id(Act(store, NewThread(), author));
            Fails("rate_limited", () => Act(store, NewThread() with { Board = "news" }, author));
            var reply = Id(Act(store, Cmd("reply", root) with { Text = $"Текст >>{root}" }, author));
            Fails("rate_limited", () => Act(store, Cmd("reply", root) with { Text = "Too soon" }, author));
            var recent = Act(store, Cmd("thread", root), other);
            var first = recent.GetProperty("root");
            var second = recent.GetProperty("rows")[0];
            Assert.That(first.GetProperty("anon_id").GetString(), Is.EqualTo(second.GetProperty("anon_id").GetString()));
            Assert.That(first.GetProperty("login").GetString(), Is.Empty);
            Assert.That(first.GetProperty("backlinks")[0].GetInt64(), Is.EqualTo(reply));
            Assert.That(second.GetProperty("quotes")[0].GetInt64(), Is.EqualTo(root));
            Assert.That(recent.GetRawText(), Does.Not.Contain("PrivateName").And.Not.Contain(author.Uid));
            var delta = Act(store, Cmd("thread", root) with { After = root }, other);
            Assert.That(delta.TryGetProperty("root", out _), Is.False);
            Assert.That(delta.TryGetProperty("boards", out _), Is.False);
            Assert.That(Id(delta.GetProperty("backlink_updates")[0]), Is.EqualTo(root));
            Assert.That(delta.GetProperty("backlink_updates")[0].GetProperty("backlinks")[0].GetInt64(), Is.EqualTo(reply));
            Fails("not_found", () => Act(store, Cmd("delete", root), other));
            Act(store, Cmd("delete", root), author);

            var deleted = Act(store, Cmd("thread", root), other);
            var tombstone = deleted.GetProperty("root");
            Assert.That(tombstone.GetProperty("deleted").GetBoolean(), Is.True);
            Assert.That(tombstone.GetProperty("text").GetString(), Is.Empty);
            Assert.That(tombstone.GetProperty("anon_id").GetString(), Is.Empty);
            Assert.That(deleted.GetProperty("thread").GetProperty("title").GetString(), Is.Empty);
            Assert.That(Id(deleted.GetProperty("rows")[0]), Is.EqualTo(reply));
            Assert.That(deleted.GetProperty("rows")[0].GetProperty("quotes").GetArrayLength(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task SignedDeleteUsesAccountButAnonymousDeleteUsesActualPlayer()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = Player();
        var secondPlayer = Player();
        var account = await store.Authenticate(14, "register", "board.login", "password-for-test", "", author);
        await store.Run(() =>
        {
            Fails("forbidden", () => Act(store, NewThread() with { Signed = true }, author));
            var signed = Id(Act(store, NewThread() with { Signed = true }, author, account));
            var signedPost = Act(store, Cmd("thread", signed), secondPlayer).GetProperty("root");
            Assert.That(signedPost.GetProperty("login").GetString(), Is.EqualTo("board.login"));
            Assert.That(signedPost.GetProperty("anon_id").GetString(), Is.Empty);
            Fails("not_found", () => Act(store, Cmd("delete", signed), author));
            Act(store, Cmd("delete", signed), secondPlayer, account);

            var anonymous = Id(Act(store, Cmd("reply", signed) with { Text = "Анон" }, author, account));
            Fails("not_found", () => Act(store, Cmd("delete", anonymous), secondPlayer, account));
            Act(store, Cmd("delete", anonymous), author);
            return true;
        });
    }

    [Test]
    public async Task CatalogueKeepsHundredUnpinnedAndPaginatesSearchAcrossEmptyArchiveWindow()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var spectator = Player();
            var oldest = Id(Act(store, NewThread("Давняя Игла"), Player()));
            var stream = Id(Act(store, NewThread(), Player()));
            for (var i = 0; i < 21; i++)
            {
                var pin = Id(Act(store, NewThread(), Player()));
                store.Moderate(Cmd("br_pin", pin) with { Text = "test" }, "moderator", control: true);
            }
            for (var i = 0; i < 98; i++)
                Act(store, NewThread(), Player());
            for (var i = 0; i < 257; i++)
                Act(store, Cmd("reply", stream) with { Text = "Шум", Sage = true }, Player());
            Act(store, NewThread(), Player());

            var board = Cmd("board") with { Board = "b" };
            var page = Act(store, board, spectator);
            Assert.That(page.GetProperty("rows").EnumerateArray().All(
                row => row.GetProperty("pinned").GetBoolean()), Is.True);
            var next = page.GetProperty("next").GetInt64();
            Assert.That(next, Is.GreaterThan(0).And.LessThanOrEqualTo((1L << 53) - 1));
            var secondPage = Act(store, board with { Before = next }, spectator);
            Assert.That(secondPage.GetProperty("rows").EnumerateArray().Count(
                row => row.GetProperty("pinned").GetBoolean()), Is.EqualTo(1));
            var archive = Act(store, board with { Kind = "archive" }, spectator).GetProperty("rows");
            Assert.That(Id(archive[0]), Is.EqualTo(oldest));
            Fails("archived", () => Act(store, Cmd("reply", oldest) with { Text = "Нет" }, spectator));

            var search = Cmd("search") with { Query = "иГлА" };
            var firstSearch = Act(store, search, spectator);
            Assert.That(firstSearch.GetProperty("rows").GetArrayLength(), Is.Zero);
            next = firstSearch.GetProperty("next").GetInt64();
            Assert.That(next, Is.GreaterThan(0));
            var archivedMatch = Act(store, search with { Before = next }, spectator);
            Assert.That(Id(archivedMatch.GetProperty("rows")[0]), Is.EqualTo(oldest));
            return true;
        });
    }

    [Test]
    public async Task PhotosDeduplicateAndOpenReportKeepsDeletedEvidenceBeyondRetention()
    {
        using var jpeg = new MemoryStream();
        using (var image = new Image<Rgba32>(640, 360, new Rgba32(12, 42, 84)))
            image.SaveAsJpeg(jpeg);
        var photo = TwinkerPhoto.Prepare(jpeg.ToArray());
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var author = Player();
            var witness = Player();
            var root = Id(Act(store, NewThread() with { Spoiler = true }, author, null, photo));
            var reply = Id(Act(store, Cmd("reply", root), witness, null, photo));
            Assert.That(store.UsedBredditPhotoBytes(), Is.EqualTo(photo.Original.LongLength + photo.Thumbnail.LongLength));
            Assert.That(store.UsedPhotoBytes(), Is.Zero);
            Assert.That(Act(store, Cmd("board") with { Board = "b" }, witness).GetProperty("rows")[0]
                .GetProperty("spoiler").GetBoolean(), Is.True);
            var imageRequest = Cmd("image", root) with { Target = "post" };
            Assert.That(store.BredditImage(imageRequest), Is.EqualTo(photo.Original));

            Act(store, Cmd("report", root) with { Text = "Report" }, witness);
            Fails("rate_limited", () => Act(store, Cmd("report", reply) with { Text = "Another report" }, witness));
            Act(store, Cmd("delete", root), author);
            Fails("not_found", () => store.BredditImage(imageRequest));
            var beyondRetention = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 91 * 86400;
            store.PruneContent(beyondRetention);
            Assert.That(store.BredditImage(imageRequest, moderate: true), Is.EqualTo(photo.Original));
            var reports = JsonSerializer.SerializeToElement(store.Moderate(Cmd("br_reports"), "moderator", control: true));
            store.Moderate(Cmd("br_resolve", Id(reports.GetProperty("rows")[0])) with { Text = "Resolved" },
                "moderator", control: true);
            store.PruneContent(beyondRetention);
            Fails("not_found", () => store.BredditImage(imageRequest, moderate: true));
            Assert.That(store.UsedBredditPhotoBytes(), Is.EqualTo(photo.Original.LongLength + photo.Thumbnail.LongLength));
            return true;
        });
    }

    [Test]
    public async Task FullUnicodePostsFitStableThreadPaginationAndCompactDeltas()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var emoji = string.Concat(Enumerable.Repeat("😀", 2000));
            var root = Id(Act(store, NewThread(body: emoji), Player()));
            for (var i = 0; i < 3; i++)
                Act(store, Cmd("reply", root) with { Text = emoji }, Player());
            Fails("invalid_request", () => Act(store, Cmd("reply", root) with { Text = emoji + "😀" }, Player()));

            var viewer = Player();
            var full = Act(store, Cmd("thread", root), viewer);
            Assert.That(full.GetProperty("root").GetProperty("text").GetString(), Is.EqualTo(emoji));
            Assert.That(full.GetProperty("rows").GetArrayLength(), Is.EqualTo(1));
            Assert.That(full.GetProperty("next").GetInt64(), Is.GreaterThan(root));
            var delta = Act(store, Cmd("thread", root) with { After = root }, viewer);
            Assert.That(delta.GetProperty("rows").GetArrayLength(), Is.EqualTo(2));
            Assert.That(delta.GetProperty("prev").GetInt64(), Is.GreaterThan(root));
            Assert.That(delta.TryGetProperty("root", out _), Is.False);
            Assert.That(delta.GetProperty("rows")[0].GetProperty("text").GetString(), Is.EqualTo(emoji));
            var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            foreach (var response in new[] { full, delta })
                Assert.That(Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(response, options)), Is.LessThan(64 * 1024));
            return true;
        });
    }

    [Test]
    public async Task ExistingSiteAccountsSurviveSchemaUpgradeAndQuotaFailureDoesNotConsumeCooldown()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"breddit-migration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "lagoon.sqlite");
        try
        {
            var author = Player();
            long accountId;
            using (var original = new LagoonSitesStore(database))
            {
                var account = await original.Authenticate(14, "register", "board.login", "password-for-test", "", author);
                accountId = account.Id;
            }

            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                       { DataSource = database, Pooling = false, ForeignKeys = false }.ToString()))
            {
                connection.Open();
                using var deleteBreddit = connection.CreateCommand();
                deleteBreddit.CommandText = """
                    DROP TABLE br_cases; DROP TABLE br_reported; DROP TABLE br_anonymous; DROP TABLE br_quotes;
                    DROP TABLE br_post_photos; DROP TABLE br_posts; DROP TABLE br_threads; DROP TABLE br_boards;
                    DROP TABLE br_cooldowns; DROP TABLE br_media; DROP TABLE br_media_usage;
                    """;
                deleteBreddit.ExecuteNonQuery();
            }

            using (var migrated = new LagoonSitesStore(database))
            {
                var recovered = await migrated.Authenticate(14, "login", "board.login", "password-for-test", "", author);
                Assert.That(recovered.Id, Is.EqualTo(accountId));
                await migrated.Run(() =>
                {
                    Assert.That(Act(migrated, Cmd("page"), author).GetProperty("boards").GetArrayLength(), Is.EqualTo(6));
                    return true;
                });
            }

            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                       { DataSource = database, Pooling = false }.ToString()))
            {
                connection.Open();
                using var simulateFullStorage = connection.CreateCommand();
                simulateFullStorage.CommandText = "UPDATE br_media_usage SET bytes=$capacity WHERE id=1";
                simulateFullStorage.Parameters.AddWithValue("$capacity", LagoonSitesStore.BredditPhotoCapacity);
                simulateFullStorage.ExecuteNonQuery();
            }

            using var full = new LagoonSitesStore(database);
            using var jpeg = new MemoryStream();
            using (var image = new Image<Rgba32>(640, 360, new Rgba32(12, 42, 84)))
                image.SaveAsJpeg(jpeg);
            var photo = TwinkerPhoto.Prepare(jpeg.ToArray());
            await full.Run(() =>
            {
                var root = Id(Act(full, NewThread(), Player()));
                Fails("photo_quota", () => Act(full, Cmd("reply", root), author, null, photo));
                var reply = Id(Act(full, Cmd("reply", root) with { Text = "Text only" }, author));
                var rows = Act(full, Cmd("thread", root), author).GetProperty("rows");
                Assert.That(rows.GetArrayLength(), Is.EqualTo(1));
                Assert.That(Id(rows[0]), Is.EqualTo(reply));
                return true;
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
