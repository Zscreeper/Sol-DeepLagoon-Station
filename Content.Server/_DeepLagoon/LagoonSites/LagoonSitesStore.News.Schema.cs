namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    internal const long NewsPhotoCapacity = 5L * 1024 * 1024 * 1024;
    private const long NewsRetentionSeconds = 90 * 86400;
    private const long NewsUploadLifetimeSeconds = 86400;
    private const string NewsPublic = "a.published_version>0 AND a.hidden=0 AND a.removed=0";

    private void InitializeNews()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS news_categories (
                id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, name_key TEXT NOT NULL UNIQUE,
                author_uid TEXT NOT NULL, created INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS news_articles (
                id INTEGER PRIMARY KEY AUTOINCREMENT, author_uid TEXT NOT NULL, signature TEXT NOT NULL DEFAULT '',
                created INTEGER NOT NULL, first_published INTEGER NOT NULL DEFAULT 0,
                published_order INTEGER NOT NULL DEFAULT 0, published_version INTEGER NOT NULL DEFAULT 0,
                working_version INTEGER NOT NULL DEFAULT 0, hidden INTEGER NOT NULL DEFAULT 0,
                removed INTEGER NOT NULL DEFAULT 0, pinned INTEGER NOT NULL DEFAULT 0,
                post_id INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS news_articles_owner ON news_articles(author_uid,id DESC);
            CREATE INDEX IF NOT EXISTS news_articles_public ON news_articles(published_order DESC)
                WHERE published_version>0 AND hidden=0 AND removed=0;
            CREATE INDEX IF NOT EXISTS news_articles_pins ON news_articles(pinned) WHERE pinned>0;
            CREATE INDEX IF NOT EXISTS news_articles_expiry ON news_articles(removed) WHERE removed>0;
            CREATE UNIQUE INDEX IF NOT EXISTS news_by_announcement ON news_articles(post_id) WHERE post_id>0;
            CREATE TABLE IF NOT EXISTS news_versions (
                id INTEGER PRIMARY KEY AUTOINCREMENT, article_id INTEGER NOT NULL REFERENCES news_articles(id) ON DELETE CASCADE,
                category_id INTEGER REFERENCES news_categories(id), title TEXT NOT NULL, lead TEXT NOT NULL, body TEXT NOT NULL,
                created INTEGER NOT NULL, published INTEGER NOT NULL DEFAULT 0, retired INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS news_versions_article ON news_versions(article_id,id DESC);
            CREATE INDEX IF NOT EXISTS news_versions_expiry ON news_versions(retired) WHERE retired>0;
            CREATE TABLE IF NOT EXISTS news_media (
                id INTEGER PRIMARY KEY AUTOINCREMENT, digest BLOB NOT NULL UNIQUE,
                original BLOB NOT NULL, thumbnail BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS news_media_usage (
                id INTEGER PRIMARY KEY CHECK(id=1), bytes INTEGER NOT NULL CHECK(bytes>=0)
            );
            INSERT OR IGNORE INTO news_media_usage VALUES(1,0);
            CREATE TRIGGER IF NOT EXISTS news_media_add AFTER INSERT ON news_media BEGIN
                UPDATE news_media_usage SET bytes=bytes+length(new.original)+length(new.thumbnail) WHERE id=1;
            END;
            CREATE TRIGGER IF NOT EXISTS news_media_remove AFTER DELETE ON news_media BEGIN
                UPDATE news_media_usage SET bytes=bytes-length(old.original)-length(old.thumbnail) WHERE id=1;
            END;
            CREATE TABLE IF NOT EXISTS news_version_photos (
                version_id INTEGER NOT NULL REFERENCES news_versions(id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 7),
                media_id INTEGER NOT NULL REFERENCES news_media(id),
                PRIMARY KEY(version_id,slot)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS news_photo_references ON news_version_photos(media_id);
            CREATE TABLE IF NOT EXISTS news_photo_uploads (
                author_uid TEXT NOT NULL, media_id INTEGER NOT NULL REFERENCES news_media(id) ON DELETE CASCADE,
                touched INTEGER NOT NULL, PRIMARY KEY(author_uid,media_id)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS news_photo_upload_expiry ON news_photo_uploads(touched);
            CREATE INDEX IF NOT EXISTS news_photo_upload_media ON news_photo_uploads(media_id);
            CREATE TABLE IF NOT EXISTS news_version_videos (
                version_id INTEGER NOT NULL REFERENCES news_versions(id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 2), video_id INTEGER NOT NULL,
                PRIMARY KEY(version_id,slot)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS news_followed_categories (
                uid TEXT NOT NULL, category_id INTEGER NOT NULL REFERENCES news_categories(id) ON DELETE CASCADE,
                PRIMARY KEY(uid,category_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS news_bookmarks (
                uid TEXT NOT NULL, article_id INTEGER NOT NULL REFERENCES news_articles(id) ON DELETE CASCADE,
                PRIMARY KEY(uid,article_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS news_collections (
                id INTEGER PRIMARY KEY AUTOINCREMENT, uid TEXT NOT NULL, title TEXT NOT NULL,
                UNIQUE(uid,title)
            );
            CREATE TABLE IF NOT EXISTS news_collection_articles (
                collection INTEGER NOT NULL REFERENCES news_collections(id) ON DELETE CASCADE,
                article INTEGER NOT NULL REFERENCES news_articles(id) ON DELETE CASCADE,
                PRIMARY KEY(collection,article)
            ) WITHOUT ROWID;
            """);
        InitializeNewsCases();
    }

    private void PruneNews(long cutoff)
    {
        PruneNewsCases(cutoff);
        ExecuteContent("""
            UPDATE posts SET deleted=$p1 WHERE deleted=-1 AND id IN (
                SELECT post_id FROM news_articles WHERE post_id>0 AND removed>0 AND removed<=$p0
                    AND NOT EXISTS (SELECT 1 FROM news_cases WHERE article_id=news_articles.id)
            )
            """, cutoff, cutoff + NewsRetentionSeconds);
        ExecuteContent("""
            DELETE FROM news_versions
            WHERE retired>0 AND retired<=$p0
                AND NOT EXISTS (SELECT 1 FROM news_cases WHERE version_id=news_versions.id)
                AND EXISTS (SELECT 1 FROM news_articles a WHERE a.id=news_versions.article_id
                    AND a.published_version<>news_versions.id AND a.working_version<>news_versions.id)
            """, cutoff);
        ExecuteContent("""
            DELETE FROM news_articles WHERE removed>0 AND removed<=$p0
                AND NOT EXISTS (SELECT 1 FROM news_cases WHERE article_id=news_articles.id)
            """, cutoff);
        PruneNewsMedia(cutoff + NewsRetentionSeconds - NewsUploadLifetimeSeconds);
    }

    private void PruneNewsMedia(long uploadCutoff)
    {
        ExecuteContent("DELETE FROM news_photo_uploads WHERE touched<=$p0", uploadCutoff);
        ExecuteContent("""
            DELETE FROM news_media
            WHERE NOT EXISTS (SELECT 1 FROM news_version_photos WHERE media_id=news_media.id)
              AND NOT EXISTS (SELECT 1 FROM news_photo_uploads WHERE media_id=news_media.id)
            """);
    }
}
