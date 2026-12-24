using System;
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
public sealed class CaelestinusNewsStoreTests
{
    private static readonly SiteActor Author = new(Guid.NewGuid().ToString(), "author", "Автор первого выпуска");
    private static readonly SiteActor Other = new(Guid.NewGuid().ToString(), "other", "Другой редактор");

    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static SiteRequest Cmd(string action, long id = 0, long version = 0) =>
        new(action, 1, 16, id, Version: version);

    private static JsonElement Read(LagoonSitesStore store, SiteRequest req, SiteActor? actor = null,
        TwinkerPhoto? photo = null) =>
        JsonSerializer.SerializeToElement(store.News(req, actor ?? Author, photo));

    private static void SetRole(LagoonSitesStore store, SiteActor actor, bool grant = true) =>
        store.Moderate(Cmd(grant ? "grant_editor" : "remove_editor") with { Uid = actor.Uid, Text = "test" },
            "moderator", control: true);

    private static (long Id, long Version) Saved(JsonElement response) =>
        (response.GetProperty("id").GetInt64(), response.GetProperty("version").GetInt64());

    private static long Category(LagoonSitesStore store) =>
        Read(store, Cmd("category") with { Title = "Порт" }).GetProperty("id").GetInt64();

    private static SiteRequest ArticleDraft(long category, long id = 0, long version = 0) =>
        Cmd("save", id, version) with
        {
            Category = category,
            Title = "Пресс-релиз",
            Bio = "Смена в порту",
            Text = "Альфа BRAVO",
        };

    [Test]
    public async Task PrivateCollectionsCannotBeReadOrModifiedByOtherReaders()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            SetRole(store, Author);
            var article = Saved(Read(store, ArticleDraft(Category(store))));
            Read(store, Cmd("publish", article.Id, article.Version));
            Read(store, Cmd("collection_save") with { Title = "События порта" }, Other);
            var collection = Read(store, Cmd("bookmarks"), Other).GetProperty("collections")
                .EnumerateArray().Single().GetProperty("id").GetInt64();
            var add = Cmd("collection_article", article.Id) with { Category = collection, Enabled = true };
            Assert.Throws<ArgumentException>(() => Read(store, add));
            Read(store, add, Other);
            Assert.That(Read(store, Cmd("collection", collection), Other).GetProperty("rows").GetArrayLength(), Is.EqualTo(1));
            Assert.Throws<ArgumentException>(() => Read(store, Cmd("collection", collection)));
            Assert.Throws<ArgumentException>(() => Read(store, Cmd("collection_delete", collection)));
            Read(store, Cmd("withdraw", article.Id, article.Version));
            Assert.That(Read(store, Cmd("collection", collection), Other).GetProperty("rows").GetArrayLength(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task AnnouncementIsUniqueAndCannotBypassBothModerationFlags()
    {
        using var store = new LagoonSitesStore(":memory:");
        var player = await store.Authenticate(12, "register", "Caelestinus.News", "TestPass123!", "", Other);
        await store.Run(() =>
        {
            JsonElement Feed() => JsonSerializer.SerializeToElement(store.Social(new SiteRequest("page", 1, 12),
                null, Other, TwinkerImages.Empty, [])).GetProperty("rows");
            SetRole(store, Author);
            var category = Category(store);
            var first = Saved(Read(store, ArticleDraft(category)));
            Assert.That(Feed().GetArrayLength(), Is.Zero);
            Read(store, Cmd("publish", first.Id, first.Version));
            var announcement = Feed().EnumerateArray().Single();
            var post = announcement.GetProperty("id").GetInt64();
            var publisher = announcement.GetProperty("author").GetProperty("id").GetInt64();
            Assert.That(publisher, Is.Not.EqualTo(player.Id));
            Assert.That(announcement.GetProperty("news_id").GetInt64(), Is.EqualTo(first.Id));
            Assert.Throws<ArgumentException>(() => store.IssueReset(publisher, "admin"));
            var revision = Saved(Read(store, ArticleDraft(category, first.Id, first.Version) with { Title = "Правка" }));
            Read(store, Cmd("publish", first.Id, revision.Version));
            var changed = Feed().EnumerateArray().Single();
            Assert.That(changed.GetProperty("id").GetInt64(), Is.EqualTo(post));
            Assert.That(changed.GetProperty("text").GetString(), Does.StartWith("Правка"));
            void Moderate(string action, int site, long id) =>
                store.Moderate(new SiteRequest(action, 1, site, id, Text: "Проверка"), "admin", false);
            Moderate("news_hide", 16, first.Id);
            Assert.That(Feed().GetArrayLength(), Is.Zero);
            Moderate("news_restore", 16, first.Id);
            Assert.That(Feed().GetArrayLength(), Is.EqualTo(1));
            Moderate("hide", 12, post);
            Moderate("news_hide", 16, first.Id);
            Moderate("news_restore", 16, first.Id);
            Assert.That(Feed().GetArrayLength(), Is.Zero);
            Moderate("restore", 12, post);
            var draft = Saved(Read(store, Cmd("withdraw", first.Id, revision.Version)));
            Assert.That(Feed().GetArrayLength(), Is.Zero);
            Read(store, Cmd("publish", first.Id, draft.Version));
            Assert.That(Feed().EnumerateArray().Single().GetProperty("id").GetInt64(), Is.EqualTo(post));
            return true;
        });
    }

    [Test]
    public async Task DraftPersistsAcrossReopenAndRoleRevocationTakesEffectImmediately()
    {
        var root = Path.Combine(Path.GetTempPath(), $"caelestinus-news-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "store.sqlite");
        try
        {
            (long Id, long Version) initial;
            using (var store = new LagoonSitesStore(path))
            {
                initial = await store.Run(() =>
                {
                    SetRole(store, Author);
                    SetRole(store, Other);
                    var draft = Saved(Read(store, ArticleDraft(Category(store))));
                    Assert.That(Read(store, Cmd("feed"), Other).GetProperty("rows").GetArrayLength(), Is.Zero);
                    Assert.That(Assert.Throws<ArgumentException>(() => Read(store, Cmd("draft", draft.Id), Other))!
                        .Message, Is.EqualTo("not_found"));
                    SetRole(store, Author, grant: false);
                    Assert.That(store.IsNewsEditor(Author.Uid), Is.False);
                    Assert.That(Assert.Throws<ArgumentException>(() => Read(store, Cmd("draft", draft.Id)))!
                        .Message, Is.EqualTo("forbidden"));
                    return draft;
                });
            }

            using (var reopened = new LagoonSitesStore(path))
            {
                await reopened.Run(() =>
                {
                    SetRole(reopened, Author);
                    var draft = Read(reopened, Cmd("draft", initial.Id)).GetProperty("article");
                    Assert.That(draft.GetProperty("version").GetInt64(), Is.EqualTo(initial.Version));
                    Assert.That(draft.GetProperty("text").GetString(), Is.EqualTo("Альфа BRAVO"));
                    return true;
                });
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task PublishesExactRevisionAndKeepsSignatureThroughRevisionAndWithdrawal()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            SetRole(store, Author);
            var category = Category(store);
            var first = Saved(Read(store, ArticleDraft(category)));
            Read(store, Cmd("publish", first.Id, first.Version));
            var next = Saved(Read(store, ArticleDraft(category, first.Id, first.Version) with { Text = "Обновление" }));
            Assert.That(Assert.Throws<ArgumentException>(() => Read(store, Cmd("publish", first.Id, first.Version)))!
                .Message, Is.EqualTo("conflict"));
            Assert.That(Read(store, Cmd("search") with { Query = "аЛЬФа bravo" }, Other)
                .GetProperty("rows").GetArrayLength(), Is.EqualTo(1));
            Assert.That(Read(store, Cmd("search") with { Query = "Обновление" }, Other)
                .GetProperty("rows").GetArrayLength(), Is.Zero);

            var changedCharacter = Author with { Character = "Другое имя" };
            Read(store, Cmd("publish", next.Id, next.Version), changedCharacter);
            var current = Read(store, Cmd("article", first.Id), Other).GetProperty("article");
            Assert.That(current.GetProperty("edited").GetBoolean(), Is.True);
            Assert.That(current.GetProperty("signature").GetString(), Is.EqualTo(Author.Character));
            Assert.That(Read(store, Cmd("history", first.Id), Other).GetProperty("rows").GetArrayLength(), Is.EqualTo(2));
            var old = Read(store, Cmd("article", first.Id, first.Version), Other).GetProperty("article");
            Assert.That(old.GetProperty("text").GetString(), Is.EqualTo("Альфа BRAVO"));

            var withdrawn = Saved(Read(store, Cmd("withdraw", next.Id, next.Version)));
            Assert.That(withdrawn.Version, Is.Not.EqualTo(next.Version));
            Assert.That(Assert.Throws<ArgumentException>(() => Read(store, Cmd("article", first.Id), Other))!
                .Message, Is.EqualTo("not_found"));
            Read(store, Cmd("publish", withdrawn.Id, withdrawn.Version), changedCharacter);
            Assert.That(Read(store, Cmd("article", first.Id), Other).GetProperty("article")
                .GetProperty("signature").GetString(), Is.EqualTo(Author.Character));
            return true;
        });
    }

    [Test]
    public async Task SharedPinsReplaceOldestAndArchiveAndSearchUseOnlyPublishedRevisions()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            SetRole(store, Author);
            SetRole(store, Other);
            var category = Category(store);
            var ids = new long[4];
            for (var i = 0; i < ids.Length; i++)
            {
                var editor = i % 2 == 0 ? Author : Other;
                var article = Saved(Read(store, ArticleDraft(category), editor));
                Read(store, Cmd("publish", article.Id, article.Version), editor);
                Read(store, Cmd("pin", article.Id) with { Enabled = true }, editor);
                ids[i] = article.Id;
            }

            var feed = Read(store, Cmd("feed"), Other);
            Assert.That(feed.GetProperty("pinned").EnumerateArray().Select(p => p.GetProperty("id").GetInt64()),
                Is.EqualTo(new[] { ids[3], ids[2], ids[1] }));
            Assert.That(feed.GetProperty("rows")[0].GetProperty("id").GetInt64(), Is.EqualTo(ids[0]));
            Assert.That(Assert.Throws<ArgumentException>(() => Read(store, Cmd("pin", ids[3]) with { Enabled = true }))!
                .Message, Is.EqualTo("not_found"));
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert.That(Read(store, Cmd("archive") with { Category = category, After = now - 60, Until = now + 60 })
                .GetProperty("rows").GetArrayLength(), Is.EqualTo(4));
            Assert.That(Read(store, Cmd("search") with { Query = "сМЕНА" })
                .GetProperty("rows").GetArrayLength(), Is.EqualTo(4));
            return true;
        });
    }

    [Test]
    public async Task PhotoIdsAreOwnedAndNewsPayloadIsDeduplicatedAcrossAuthors()
    {
        using var jpeg = new MemoryStream();
        using (var image = new Image<Rgba32>(640, 360, new Rgba32(12, 42, 84)))
            image.SaveAsJpeg(jpeg);
        var photo = TwinkerPhoto.Prepare(jpeg.ToArray());
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            SetRole(store, Author);
            SetRole(store, Other);
            var category = Category(store);
            var media = Read(store, Cmd("photo"), photo: photo).GetProperty("id").GetInt32();
            Assert.That(Assert.Throws<ArgumentException>(() =>
                Read(store, ArticleDraft(category) with { Cover = media }, Other))!.Message, Is.EqualTo("invalid_photo"));
            var draft = Saved(Read(store, ArticleDraft(category) with { Cover = media }));
            var imageRequest = Cmd("image", draft.Id, draft.Version);
            Assert.That(store.NewsImage(imageRequest, Author.Uid), Is.EqualTo(photo.Original));
            Assert.That(Assert.Throws<ArgumentException>(() => store.NewsImage(imageRequest, Other.Uid))!
                .Message, Is.EqualTo("not_found"));
            var duplicate = Read(store, Cmd("photo"), Other, photo).GetProperty("id").GetInt32();
            Assert.That(duplicate, Is.EqualTo(media));
            Assert.That(store.UsedNewsPhotoBytes(), Is.EqualTo(photo.Original.LongLength + photo.Thumbnail.LongLength));
            Assert.That(store.UsedPhotoBytes(), Is.Zero);
            Read(store, Cmd("publish", draft.Id, draft.Version));
            Assert.That(store.NewsImage(imageRequest, Other.Uid), Is.EqualTo(photo.Original));
            Read(store, Cmd("withdraw", draft.Id, draft.Version));
            Assert.That(Assert.Throws<ArgumentException>(() => store.NewsImage(imageRequest, Other.Uid))!
                .Message, Is.EqualTo("not_found"));
            return true;
        });
    }
}
