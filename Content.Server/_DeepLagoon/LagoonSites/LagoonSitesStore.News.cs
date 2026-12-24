using System.Linq;
using System.Text;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int NewsSite = 16;
    private const int NewsPageSize = 20;

    private static readonly string[] NewsRules =
    [
        "Публикуйте новости от лица своего персонажа.",
        "Уважайте участников, проверяйте факты и отмечайте правки.",
        "Не публикуйте личные данные и материалы вне игры.",
    ];

    private static readonly string[] NewsRulesEn =
    [
        "Publish news in character.",
        "Respect participants, verify facts, and note corrections.",
        "Keep personal information and out-of-game material out of articles.",
    ];

    private static string NewsUid(string uid) =>
        Guid.TryParseExact(uid, "D", out var guid) && guid != Guid.Empty ? guid.ToString() : "";

    public bool IsNewsEditor(string uid) =>
        NewsUid(uid) is { Length: > 0 } key && Number("SELECT 1 FROM news_editors WHERE uid=$p0", key) == 1;

    public object News(SiteRequest req, SiteActor actor, TwinkerPhoto? photo = null)
    {
        if (req.Site != NewsSite)
            throw SiteRequest.Invalid();

        var editor = IsNewsEditor(actor.Uid);
        var uid = NewsUid(actor.Uid);
        switch (req.Action)
        {
            case "state":
                return new { ok = true, editor, categories = NewsCategories(), rules = NewsRules, rules_en = NewsRulesEn };
            case "search" when req.Target == "web":
                return SearchLagoon(req.Query);
            case "feed" or "archive" or "search" or "personal" or "bookmarks" or "collection":
                return NewsList(req, editor, uid);
            case "article":
                return NewsArticle(req, uid, editor, draft: false);
            case "history":
                return NewsHistory(req);
            case "follow_category" or "bookmark":
                return ChangeNewsPreference(req, uid);
            case "collection_save" or "collection_delete" or "collection_article":
                return ChangeNewsCollection(req, uid);
        }

        if (!editor)
            throw new ArgumentException("forbidden");

        if (req.Action == "drafts")
            return NewsDrafts(req, uid);
        if (req.Action == "draft")
            return NewsArticle(req, uid, editor, draft: true);
        if (req.Action == "video")
            return NewsVideo(req.Id);

        return InContentTransaction(() => req.Action switch
        {
            "category" => AddNewsCategory(req.Title, uid),
            "save" => SaveNewsDraft(req, uid),
            "publish" => PublishNewsDraft(req, uid, actor.Character),
            "withdraw" => WithdrawNews(req, uid),
            "discard" => DiscardNewsDraft(req, uid),
            "pin" => PinNews(req, uid),
            "photo" => UploadNewsPhoto(photo ?? throw SiteRequest.Invalid(), uid),
            _ => throw SiteRequest.Invalid(),
        });
    }

    private List<object> NewsCategories() => ContentRows(
        "SELECT id,name FROM news_categories ORDER BY name_key,id",
        row => new { id = row.GetInt64(0), name = row.GetString(1) });

    private object AddNewsCategory(string name, string uid)
    {
        name = CleanNewsText(name, 128, singleLine: true);
        if (name.Length == 0)
            throw SiteRequest.Invalid();
        if (ExecuteContent("""
                INSERT OR IGNORE INTO news_categories(name,name_key,author_uid,created) VALUES($p0,$p1,$p2,$p3)
                """, name, name.Normalize().ToUpperInvariant(), uid, Now) != 1)
            throw new ArgumentException("already_done");
        var id = Number("SELECT last_insert_rowid()");
        Audit(uid, "category", NewsSite, 0, id, name);
        return new { ok = true, id, name };
    }

    private static string CleanNewsText(string value, int limit, bool singleLine = false)
    {
        if (Encoding.UTF8.GetByteCount(value) > limit ||
            value.Any(c => char.IsControl(c) && (singleLine || c is not ('\t' or '\n' or '\r'))))
            throw SiteRequest.Invalid();
        return value.Trim();
    }

    private sealed record NewsDraft(long Working, long Published, long FirstPublished, bool Hidden);

    private NewsDraft RequireNewsDraft(long id, string uid)
    {
        using var cmd = ContentCommand("""
            SELECT working_version,published_version,first_published,hidden FROM news_articles
            WHERE id=$p0 AND author_uid=$p1 AND removed=0
            """, id, uid);
        using var rows = cmd.ExecuteReader();
        if (!rows.Read())
            throw new ArgumentException("not_found");
        return new NewsDraft(rows.GetInt64(0), rows.GetInt64(1), rows.GetInt64(2), rows.GetInt64(3) != 0);
    }

    private static void CheckNewsVersion(long actual, long expected)
    {
        if (actual != expected)
            throw new ArgumentException("conflict");
    }

    private object SaveNewsDraft(SiteRequest req, string uid)
    {
        if (req.Title.Length > 128 || req.Bio.Length > 600)
            throw SiteRequest.Invalid();
        var title = CleanNewsText(req.Title, 512, singleLine: true);
        var lead = CleanNewsText(req.Bio, 2400);
        var body = CleanNewsText(req.Text, 12288);
        var photos = req.Photos ?? [];
        var videos = req.Videos ?? [];
        if (req.Category < 0 || req.Category > 0 && Number("SELECT id FROM news_categories WHERE id=$p0", req.Category) == 0 ||
            req.Cover < 0 || photos.Length > 7 || photos.Any(id => id <= 0 || id == req.Cover) ||
            photos.Distinct().Count() != photos.Length ||
            videos.Length > 3 || videos.Any(id => id <= 0) || videos.Distinct().Count() != videos.Length)
            throw SiteRequest.Invalid();

        var id = req.Id;
        var now = Now;
        NewsDraft? draft = null;
        if (id == 0)
        {
            CheckNewsVersion(0, req.Version);
            ExecuteContent("INSERT INTO news_articles(author_uid,created) VALUES($p0,$p1)", uid, now);
            id = Number("SELECT last_insert_rowid()");
        }
        else
        {
            draft = RequireNewsDraft(id, uid);
            CheckNewsVersion(draft.Working, req.Version);
        }

        foreach (var video in videos)
        {
            if (!TubeCanWatch(video, false, false) && Number("""
                    SELECT 1 FROM news_version_videos WHERE version_id=$p0 AND video_id=$p1
                    """, req.Version, video) != 1)
                throw new ArgumentException("invalid_video");
        }

        if (req.Cover != 0)
            RequireNewsPhoto(uid, req.Cover);
        foreach (var photo in photos)
            RequireNewsPhoto(uid, photo);

        ExecuteContent("""
            INSERT INTO news_versions(article_id,category_id,title,lead,body,created)
            VALUES($p0,NULLIF($p1,0),$p2,$p3,$p4,$p5)
            """, id, req.Category, title, lead, body, now);
        var version = Number("SELECT last_insert_rowid()");
        if (req.Cover != 0)
            ExecuteContent("INSERT INTO news_version_photos VALUES($p0,0,$p1)", version, req.Cover);
        for (var i = 0; i < photos.Length; i++)
            ExecuteContent("INSERT INTO news_version_photos VALUES($p0,$p1,$p2)", version, i + 1, photos[i]);
        for (var i = 0; i < videos.Length; i++)
            ExecuteContent("INSERT INTO news_version_videos VALUES($p0,$p1,$p2)", version, i, videos[i]);

        ExecuteContent("UPDATE news_articles SET working_version=$p1 WHERE id=$p0", id, version);
        // Autosaves replace private snapshots. Editions visible to readers have their own retention.
        if (draft != null)
            ExecuteContent("DELETE FROM news_versions WHERE id=$p0 AND published=0", draft.Working);
        return new { ok = true, id, version };
    }

    private object PublishNewsDraft(SiteRequest req, string uid, string signature)
    {
        var id = req.Id;
        var draft = RequireNewsDraft(id, uid);
        var version = draft.Working;
        CheckNewsVersion(version, req.Version);
        if (draft.Hidden)
            throw new ArgumentException("forbidden");
        if (version == draft.Published && version != 0)
            return new { ok = true, id, version };
        if (Number("""
                SELECT 1 FROM news_versions WHERE id=$p0 AND category_id IS NOT NULL AND title<>'' AND lead<>'' AND body<>''
                """, version) != 1)
            throw new ArgumentException("invalid_article");
        foreach (var video in ContentRows("SELECT video_id FROM news_version_videos WHERE version_id=$p0",
                     row => row.GetInt64(0), version))
        {
            if (!TubeCanWatch((long) video, false, false))
                throw new ArgumentException("invalid_video");
        }

        var now = Now;
        ExecuteContent("UPDATE news_versions SET retired=$p1 WHERE id=$p0", draft.Published, now);
        ExecuteContent("UPDATE news_versions SET published=$p1 WHERE id=$p0", version, now);
        ExecuteContent("""
            UPDATE news_articles SET published_version=$p1,
                signature=CASE WHEN first_published=0 THEN $p2 ELSE signature END,
                published_order=CASE WHEN first_published=0 THEN $p1 ELSE published_order END,
                first_published=CASE WHEN first_published=0 THEN $p3 ELSE first_published END
            WHERE id=$p0
            """, id, version, signature, now);
        SyncNewsAnnouncement(id);
        Audit(uid, draft.FirstPublished == 0 ? "publish" : "edit", NewsSite, 0, id, version.ToString());
        return new { ok = true, id, version };
    }

    private object WithdrawNews(SiteRequest req, string uid)
    {
        var id = req.Id;
        var draft = RequireNewsDraft(id, uid);
        CheckNewsVersion(draft.Working, req.Version);
        var version = draft.Working;
        if (draft.Published == 0)
            return new { ok = true, id, version };

        var now = Now;
        ExecuteContent("""
            INSERT INTO news_versions(article_id,category_id,title,lead,body,created)
            SELECT article_id,category_id,title,lead,body,$p1 FROM news_versions WHERE id=$p0
            """, version, now);
        var copy = Number("SELECT last_insert_rowid()");
        ExecuteContent("""
            INSERT INTO news_version_photos
            SELECT $p1,slot,media_id FROM news_version_photos WHERE version_id=$p0;
            INSERT INTO news_version_videos
            SELECT $p1,slot,video_id FROM news_version_videos WHERE version_id=$p0;
            DELETE FROM news_versions WHERE id=$p0 AND published=0
            """, version, copy);
        version = copy;
        ExecuteContent("UPDATE news_versions SET retired=$p1 WHERE id=$p0", draft.Published, now);
        ExecuteContent("""
            UPDATE news_articles SET published_version=0,working_version=$p1,pinned=0 WHERE id=$p0
            """, id, version);
        SyncNewsAnnouncement(id);
        Audit(uid, "withdraw", NewsSite, 0, id, "");
        return new { ok = true, id, version };
    }

    private object DiscardNewsDraft(SiteRequest req, string uid)
    {
        var draft = RequireNewsDraft(req.Id, uid);
        CheckNewsVersion(draft.Working, req.Version);
        if (draft.Published != 0)
            throw new ArgumentException("forbidden");
        ExecuteContent("UPDATE news_articles SET removed=$p1 WHERE id=$p0", req.Id, Now);
        Audit(uid, "discard", NewsSite, 0, req.Id, "");
        return new { ok = true };
    }

    private object PinNews(SiteRequest req, string uid)
    {
        var draft = RequireNewsDraft(req.Id, uid);
        if (draft.Hidden || draft.Published == 0)
            throw new ArgumentException("not_found");
        if (req.Enabled)
        {
            // A sequence avoids ties when different editors pin within the same second.
            ExecuteContent("""
                UPDATE news_articles SET pinned=(SELECT COALESCE(MAX(pinned),0)+1 FROM news_articles)
                    WHERE id=$p0 AND pinned=0;
                UPDATE news_articles SET pinned=0 WHERE id IN
                    (SELECT id FROM news_articles WHERE pinned>0 ORDER BY pinned DESC LIMIT -1 OFFSET 3)
                """, req.Id);
        }
        else
        {
            ExecuteContent("UPDATE news_articles SET pinned=0 WHERE id=$p0", req.Id);
        }
        Audit(uid, req.Enabled ? "pin" : "unpin", NewsSite, 0, req.Id, "");
        return new { ok = true };
    }
}
