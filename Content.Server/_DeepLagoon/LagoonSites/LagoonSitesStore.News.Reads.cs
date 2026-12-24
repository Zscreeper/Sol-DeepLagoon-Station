using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const string NewsCardColumns = """
        a.id,v.id,v.title,v.lead,COALESCE(v.category_id,0),COALESCE(c.name,''),a.signature,
        a.first_published,COALESCE(NULLIF(v.published,0),v.created),v.published>0 AND v.id<>a.published_order,
        a.pinned>0,COALESCE((SELECT media_id FROM news_version_photos f WHERE f.version_id=v.id AND f.slot=0),0),
        a.published_order
        """;

    private sealed record NewsCard(long id, long version, string title, string lead, long category,
        string category_name, string signature, long published, long updated, bool edited, bool pinned, long cover,
        long cursor);

    private static NewsCard ReadNewsCard(SqliteDataReader row) => new(
        row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3), row.GetInt64(4), row.GetString(5),
        row.GetString(6), row.GetInt64(7), row.GetInt64(8), row.GetBoolean(9), row.GetBoolean(10), row.GetInt64(11),
        row.GetInt64(12));

    private object NewsList(SiteRequest req, bool editor, string uid)
    {
        var feed = req.Action == "feed";
        var query = req.Action == "search" ? req.Query.Trim() : "";
        var category = req.Action == "archive" ? req.Category : 0;
        var after = req.Action == "archive" ? req.After : 0;
        var until = req.Action == "archive" && req.Until != 0 ? req.Until : long.MaxValue;
        if (req.Action == "collection" && Number("SELECT 1 FROM news_collections WHERE uid=$p0 AND id=$p1", uid, req.Id) == 0)
            throw new ArgumentException("not_found");
        if (after >= until)
            throw SiteRequest.Invalid();

        var pinned = feed && req.Before == 0 ? ContentRows($"""
            SELECT {NewsCardColumns} FROM news_articles a
            JOIN news_versions v ON v.id=a.published_version
            LEFT JOIN news_categories c ON c.id=v.category_id
            WHERE {NewsPublic} AND a.pinned>0
            ORDER BY a.pinned DESC LIMIT 3
            """, ReadNewsCard) : [];

        var rows = ContentRows($"""
            SELECT {NewsCardColumns} FROM news_articles a
            JOIN news_versions v ON v.id=a.published_version
            LEFT JOIN news_categories c ON c.id=v.category_id
            WHERE {NewsPublic} AND a.published_order<$p0 AND (NOT $p1 OR a.pinned=0)
                AND ($p2=0 OR v.category_id=$p2)
                AND a.first_published>=$p3 AND a.first_published<$p4
                AND ($p5='' OR lagoon_contains(v.title,$p5) OR lagoon_contains(v.lead,$p5) OR lagoon_contains(v.body,$p5))
                AND ($p8<>'personal' OR EXISTS (SELECT 1 FROM news_followed_categories f WHERE f.uid=$p7 AND f.category_id=v.category_id))
                AND ($p8<>'bookmarks' OR EXISTS (SELECT 1 FROM news_bookmarks b WHERE b.uid=$p7 AND b.article_id=a.id))
                AND ($p8<>'collection' OR EXISTS (SELECT 1 FROM news_collection_articles m WHERE m.collection=$p9 AND m.article=a.id))
            ORDER BY a.published_order DESC LIMIT $p6
            """, ReadNewsCard, Cursor(req.Before), feed, category, after, until, query, NewsPageSize + 1, uid, req.Action, req.Id);
        var next = NewsPageCursor(rows, row => ((NewsCard) row).cursor);
        var followed = ContentRows("SELECT category_id FROM news_followed_categories WHERE uid=$p0",
            row => row.GetInt64(0), uid);
        return new { ok = true, editor, categories = NewsCategories(), rules = NewsRules, rules_en = NewsRulesEn,
            pinned, rows, next, followed, collections = NewsCollections(uid) };
    }

    private static long NewsPageCursor(List<object> rows, Func<object, long> cursor)
    {
        if (rows.Count <= NewsPageSize)
            return 0;
        rows.RemoveAt(NewsPageSize);
        return cursor(rows[^1]);
    }

    private sealed record NewsDraftRow(long id, long version, string title, long updated, long published, bool hidden)
    {
        public long published_version => published;
    }

    private object NewsDrafts(SiteRequest req, string uid)
    {
        var rows = ContentRows("""
            SELECT a.id,v.id,v.title,v.created,a.published_version,a.hidden<>0
            FROM news_articles a JOIN news_versions v ON v.id=a.working_version
            WHERE a.author_uid=$p0 AND a.removed=0 AND a.id<$p1
            ORDER BY a.id DESC LIMIT $p2
            """, row => new NewsDraftRow(row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetInt64(3),
                row.GetInt64(4), row.GetBoolean(5)), uid, Cursor(req.Before), NewsPageSize + 1);
        var next = NewsPageCursor(rows, row => ((NewsDraftRow) row).id);
        return new { ok = true, editor = true, categories = NewsCategories(), rules = NewsRules, rules_en = NewsRulesEn,
            rows, next };
    }

    private object NewsArticle(SiteRequest req, string uid, bool editor, bool draft)
    {
        if (req.Id <= 0)
            throw new ArgumentException("not_found");

        var filter = draft
            ? "a.removed=0 AND a.author_uid=$p1 AND v.id=a.working_version"
            : $"""
                {NewsPublic} AND v.id=COALESCE(NULLIF($p2,0),a.published_version) AND v.published>0
                    AND (v.retired=0 OR v.retired>$p3)
                """;
        const string visibleAnnouncement = """
            COALESCE((SELECT p.id FROM posts p
                WHERE p.id=a.post_id AND p.site=12 AND p.hidden=0 AND p.deleted=0),0)
            """;
        NewsCard card;
        string body;
        long publishedVersion;
        long postId;
        bool own;
        bool hidden;
        using (var command = ContentCommand($"""
            SELECT {NewsCardColumns},v.body,a.published_version,{visibleAnnouncement},a.author_uid=$p1,a.hidden<>0
            FROM news_articles a JOIN news_versions v ON v.article_id=a.id
            LEFT JOIN news_categories c ON c.id=v.category_id
            WHERE a.id=$p0 AND ({filter})
            """, req.Id, uid, req.Version, Now - NewsRetentionSeconds))
        using (var row = command.ExecuteReader())
        {
            if (!row.Read())
                throw new ArgumentException("not_found");
            card = ReadNewsCard(row);
            body = row.GetString(13);
            publishedVersion = row.GetInt64(14);
            postId = row.GetInt64(15);
            own = editor && row.GetBoolean(16);
            hidden = row.GetBoolean(17);
        }

        var photos = ContentRows("""
            SELECT media_id,slot FROM news_version_photos WHERE version_id=$p0 ORDER BY slot
            """, row => new { id = row.GetInt64(0), slot = row.GetInt32(1) }, card.version);
        var videos = ContentRows("""
            SELECT q.video_id,EXISTS(SELECT 1 FROM tube_videos v
                WHERE v.id=q.video_id AND v.live=0 AND v.rotated=0 AND v.asset IS NOT NULL AND v.hidden=0 AND v.deleted=0)
            FROM news_version_videos q WHERE q.version_id=$p0 ORDER BY q.slot
            """, row => new { id = row.GetInt64(0), available = row.GetBoolean(1) }, card.version);
        var article = new
        {
            card.id, card.version, card.title, card.lead, card.category, card.category_name, card.signature,
            card.published, card.updated, card.edited, card.pinned, card.cover, card.cursor,
            reported = Number("SELECT 1 FROM news_cases WHERE version_id=$p0 AND actor_uid=$p1", card.version, uid) != 0,
            bookmarked = !draft && Number("SELECT 1 FROM news_bookmarks WHERE article_id=$p0 AND uid=$p1", card.id, uid) != 0,
            text = body, photos, videos, own, hidden, published_version = publishedVersion, post_id = postId,
        };
        return new { ok = true, editor, categories = NewsCategories(), rules = NewsRules, rules_en = NewsRulesEn,
            article, collections = draft ? [] : NewsCollections(uid, card.id) };
    }

    private sealed record NewsHistoryRow(long version, long published);

    private object NewsVideo(long id)
    {
        var available = TubeCanWatch(id, false, false);
        var title = available ? TubeString("SELECT title FROM tube_videos WHERE id=$p0", id) ?? "" : "";
        return new { ok = true, available, title };
    }

    private object NewsHistory(SiteRequest req)
    {
        if (Number($"SELECT 1 FROM news_articles a WHERE a.id=$p0 AND {NewsPublic}", req.Id) != 1)
            throw new ArgumentException("not_found");
        var rows = ContentRows("""
            SELECT id,published FROM news_versions
            WHERE article_id=$p0 AND id<$p1 AND published>0 AND (retired=0 OR retired>$p2)
            ORDER BY id DESC LIMIT $p3
            """, row => new NewsHistoryRow(row.GetInt64(0), row.GetInt64(1)),
            req.Id, Cursor(req.Before), Now - NewsRetentionSeconds, NewsPageSize + 1);
        var next = NewsPageCursor(rows, row => ((NewsHistoryRow) row).version);
        return new { ok = true, rows, next };
    }
}
