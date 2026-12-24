using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class NewsModerationTests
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

    private static SiteRequest Cmd(string action, long id = 0, long version = 0) =>
        new(action, 1, 16, id, Text: "Reason", Version: version);

    private static JsonElement Moderate(LagoonSitesStore store, SiteRequest req, bool control = false) =>
        JsonSerializer.SerializeToElement(store.Moderate(req, control ? "control:operator" : "admin:test", control));

    private static JsonElement Rows(LagoonSitesStore store, string action, long article = 0, bool control = false) =>
        Moderate(store, Cmd(action, article), control).GetProperty("rows");

    private static long Id(JsonElement element, string property = "id") => element.GetProperty(property).GetInt64();

    private static long GrantAndAddCategory(LagoonSitesStore store, SiteActor writer)
    {
        Moderate(store, Cmd("grant_editor") with { Uid = writer.Uid }, control: true);
        return Id(JsonSerializer.SerializeToElement(store.News(Cmd("category") with { Title = "Station" }, writer)));
    }

    private static JsonElement Draft(LagoonSitesStore store, SiteActor writer, long category,
        string title, long article = 0, long version = 0, int photo = 0) =>
        JsonSerializer.SerializeToElement(store.News(Cmd("save", article, version) with
        {
            Category = category, Title = title, Bio = "Lead", Text = title + " body", Photos = photo == 0 ? [] : [photo],
        }, writer));

    [Test]
    public async Task ReportsUseReaderUidAndPublishedVersionWithItsExactPhoto()
    {
        using var store = new LagoonSitesStore(":memory:");
        var writer = Actor("Writer");
        var reader = Actor("Visitor");
        var other = Actor("Other reader");
        await store.Run(() =>
        {
            var category = GrantAndAddCategory(store, writer);
            using var image = new Image<Rgba32>(640, 360);
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            var photo = TwinkerPhoto.Prepare(stream.ToArray());
            var photoId = (int) Id(JsonSerializer.SerializeToElement(store.News(Cmd("photo"), writer, photo)));
            var first = Draft(store, writer, category, "First edition", photo: photoId);
            var article = Id(first);
            var v1 = Id(first, "version");
            store.News(Cmd("publish", article, v1), writer);
            var second = Draft(store, writer, category, "Second edition", article, v1);
            var v2 = Id(second, "version");
            store.News(Cmd("publish", article, v2), writer);
            var draft = Id(Draft(store, writer, category, "Private draft", article, v2, photoId), "version");
            Draft(store, writer, category, "First draft");

            var report = Cmd("report", article, v1);
            Assert.That(Assert.Throws<ArgumentException>(() => store.ReportNews(report with { Id = article + 1 }, reader))!.Message,
                Is.EqualTo("not_found"));
            Assert.That(Assert.Throws<ArgumentException>(() => store.ReportNews(report with { Version = draft }, reader))!.Message,
                Is.EqualTo("not_found"));
            store.ReportNews(report, reader);
            Assert.That(Assert.Throws<ArgumentException>(() => store.ReportNews(report,
                reader with { Uid = reader.Uid.ToUpperInvariant(), Name = "Renamed" }))!.Message, Is.EqualTo("already_done"));
            store.ReportNews(report with { Version = v2 }, reader);

            var cases = Rows(store, "news_reports", control: true);
            Assert.That(cases.GetArrayLength(), Is.EqualTo(2));
            Assert.That(Id(cases[1], "version_id"), Is.EqualTo(v1));
            Assert.That(cases[1].GetProperty("article_text").GetString(), Is.EqualTo("First edition body"));
            Assert.That(cases[1].GetProperty("actor_uid").GetString(), Is.EqualTo(reader.Uid));
            Assert.That(cases[1].GetProperty("photo_mask").GetInt32(), Is.EqualTo(1 << 1));
            Assert.That(Rows(store, "news_articles").GetArrayLength(), Is.EqualTo(1));
            Assert.That(Rows(store, "news_versions", article).GetArrayLength(), Is.EqualTo(2));

            var photoRequest = Cmd("image", v1) with { Target = "news_photo", Slot = 1 };
            Assert.That(store.ReadNewsModerationPhoto(photoRequest), Is.EqualTo(photo.Original));
            Assert.That(store.ReadNewsModerationPhoto(photoRequest with { Preview = true }), Is.EqualTo(photo.Thumbnail));
            Assert.That(Moderate(store, photoRequest with { Action = "media_preview" }, true)
                .GetProperty("data").GetBytesFromBase64(), Is.EqualTo(photo.Original));
            Assert.Throws<ArgumentException>(() => store.ReadNewsModerationPhoto(photoRequest with { Id = draft }));

            store.News(Cmd("pin", article) with { Enabled = true }, writer);
            Assert.That(Rows(store, "news_articles")[0].GetProperty("pinned").GetBoolean(), Is.True);
            Assert.That(Assert.Throws<ArgumentException>(() =>
                Moderate(store, Cmd("news_unpin", article) with { Text = " " }))!.Message, Is.EqualTo("invalid_reason"));
            Moderate(store, Cmd("news_unpin", article), control: true);
            Assert.That(Rows(store, "news_articles")[0].GetProperty("pinned").GetBoolean(), Is.False);
            store.News(Cmd("pin", article) with { Enabled = true }, writer);
            Moderate(store, Cmd("news_hide", article));
            var hidden = Rows(store, "news_articles")[0];
            Assert.That(hidden.GetProperty("hidden").GetBoolean(), Is.True);
            Assert.That(hidden.GetProperty("pinned").GetBoolean(), Is.False);
            Assert.Throws<ArgumentException>(() => store.ReportNews(report, other));
            Assert.Throws<ArgumentException>(() => store.NewsImage(Cmd("image", article, v1) with { Slot = 1 }, other.Uid));
            Assert.That(store.ReadNewsModerationPhoto(photoRequest), Is.EqualTo(photo.Original));
            Assert.That(Rows(store, "journal")[0].GetProperty("action").GetString(), Is.EqualTo("news_hide"));
            Assert.That(Rows(store, "journal")[0].GetProperty("details").GetString(), Is.EqualTo("Reason"));

            var withdrawn = store.News(Cmd("withdraw", article, draft), writer);
            // Withdrawing invalidates outstanding saves even if an unpublished
            // revision was already in progress. Preserve its content privately.
            var replacement = Id(JsonSerializer.SerializeToElement(withdrawn), "version");
            Assert.That(replacement, Is.Not.EqualTo(draft));
            var current = JsonSerializer.SerializeToElement(store.News(Cmd("draft", article), writer)).GetProperty("article");
            Assert.That(Id(current, "version"), Is.EqualTo(replacement));
            Assert.That(current.GetProperty("text").GetString(), Is.EqualTo("Private draft body"));
            Assert.That(store.NewsImage(Cmd("image", article, replacement) with { Slot = 1 }, writer.Uid),
                Is.EqualTo(photo.Original));
            Assert.Throws<ArgumentException>(() => store.ReadNewsModerationPhoto(photoRequest with { Id = replacement }));
            Moderate(store, Cmd("news_restore", article), control: true);
            Assert.That(Assert.Throws<ArgumentException>(() => store.News(Cmd("publish", article, draft), writer))!.Message,
                Is.EqualTo("conflict"));
            var restored = Rows(store, "news_articles")[0];
            Assert.That(restored.GetProperty("hidden").GetBoolean(), Is.False);
            Assert.That(restored.GetProperty("withdrawn").GetBoolean(), Is.True);
            Assert.Throws<ArgumentException>(() => store.ReportNews(report, other));
            return true;
        });
    }

    [Test]
    public async Task PruningKeepsAnOpenReportAndItsPhotoUntilNinetyDaysAfterClosure()
    {
        using var store = new LagoonSitesStore(":memory:");
        var writer = Actor("Editor");
        var reader = Actor("Reader");
        await store.Run(() =>
        {
            var category = GrantAndAddCategory(store, writer);
            using var image = new Image<Rgba32>(640, 360);
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            var photo = TwinkerPhoto.Prepare(stream.ToArray());
            var photoId = (int) Id(JsonSerializer.SerializeToElement(store.News(Cmd("photo"), writer, photo)));
            var first = Draft(store, writer, category, "Old", photo: photoId);
            var article = Id(first);
            var v1 = Id(first, "version");
            store.News(Cmd("publish", article, v1), writer);
            store.ReportNews(Cmd("report", article, v1), reader);
            var caseId = Id(Rows(store, "news_reports")[0]);
            var second = Id(Draft(store, writer, category, "Current", article, v1), "version");
            store.News(Cmd("publish", article, second), writer);

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var preview = Cmd("image", v1) with { Target = "news_photo", Slot = 1 };
            store.PruneContent(now + 180 * 86400);
            Assert.That(Rows(store, "news_reports").GetArrayLength(), Is.EqualTo(1));
            Assert.That(store.ReadNewsModerationPhoto(preview), Is.EqualTo(photo.Original));

            Moderate(store, Cmd("news_resolve", caseId), control: true);
            store.PruneContent(now + 89 * 86400);
            Assert.That(Rows(store, "news_reports")[0].GetProperty("resolved").GetBoolean(), Is.True);
            Assert.That(store.ReadNewsModerationPhoto(preview), Is.EqualTo(photo.Original));
            store.PruneContent(now + 91 * 86400);
            Assert.That(Rows(store, "news_reports").GetArrayLength(), Is.Zero);
            Assert.That(Rows(store, "news_versions", article).GetArrayLength(), Is.EqualTo(1));
            Assert.Throws<ArgumentException>(() => store.ReadNewsModerationPhoto(preview));
            Assert.That(store.UsedNewsPhotoBytes(), Is.Zero);
            return true;
        });
    }
}
