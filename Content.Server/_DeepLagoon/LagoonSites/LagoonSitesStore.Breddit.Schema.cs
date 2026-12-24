namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int BredditSite = 14;
    private const int BredditActiveLimit = 100;
    private const int BredditBumpLimit = 300;
    private const long BredditRetention = 90 * 86400;
    internal const long BredditPhotoCapacity = 4L * 1024 * 1024 * 1024;
    private const string BredditPublicPost = "b.hidden=0 AND t.hidden=0 AND p.hidden=0 AND p.deleted=0";

    private void InitializeBreddit()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS br_boards (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, name_en TEXT NOT NULL,
                position INTEGER NOT NULL, hidden INTEGER NOT NULL DEFAULT 0
            ) WITHOUT ROWID;
            INSERT OR IGNORE INTO br_boards(id,name,name_en,position) VALUES
                ('b','Общее','General',1),('news','Новости','News',2),('trade','Торговля','Trade',3),
                ('tech','Техника','Technology',4),('art','Творчество','Arts',5),('sos','Помощь','Help',6);
            CREATE TABLE IF NOT EXISTS br_board_styles (
                board_id TEXT PRIMARY KEY REFERENCES br_boards(id) ON DELETE CASCADE,
                theme TEXT NOT NULL, accent TEXT NOT NULL, banner TEXT NOT NULL, banner_en TEXT NOT NULL
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS br_threads (
                id INTEGER PRIMARY KEY, board_id TEXT NOT NULL REFERENCES br_boards(id),
                created INTEGER NOT NULL, bumped INTEGER NOT NULL, bump_order INTEGER NOT NULL,
                archived INTEGER NOT NULL DEFAULT 0, pinned INTEGER NOT NULL DEFAULT 0,
                closed INTEGER NOT NULL DEFAULT 0, hidden INTEGER NOT NULL DEFAULT 0,
                reply_count INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS br_active_catalog ON br_threads(board_id,bump_order DESC)
                WHERE archived=0 AND pinned=0 AND hidden=0;
            CREATE INDEX IF NOT EXISTS br_archive_catalog ON br_threads(board_id,bump_order DESC)
                WHERE archived>0 AND hidden=0;
            CREATE INDEX IF NOT EXISTS br_archive_expiry ON br_threads(archived) WHERE archived>0;
            CREATE INDEX IF NOT EXISTS br_pinned_catalog ON br_threads(board_id,bump_order DESC)
                WHERE archived=0 AND pinned>0 AND hidden=0;
            CREATE TABLE IF NOT EXISTS br_posts (
                id INTEGER PRIMARY KEY AUTOINCREMENT, thread_id INTEGER REFERENCES br_threads(id) ON DELETE CASCADE,
                account_id INTEGER REFERENCES accounts(id), actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL,
                character TEXT NOT NULL, anon_id TEXT NOT NULL, login TEXT NOT NULL,
                title TEXT NOT NULL, body TEXT NOT NULL, created INTEGER NOT NULL, spoiler INTEGER NOT NULL,
                hidden INTEGER NOT NULL DEFAULT 0, deleted INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS br_posts_thread ON br_posts(thread_id,id);
            CREATE INDEX IF NOT EXISTS br_visible_replies ON br_posts(thread_id,id) WHERE hidden=0 AND deleted=0;
            CREATE INDEX IF NOT EXISTS br_post_expiry ON br_posts(deleted) WHERE deleted>0;
            CREATE TABLE IF NOT EXISTS br_anonymous (
                thread_id INTEGER NOT NULL REFERENCES br_threads(id) ON DELETE CASCADE,
                actor_uid TEXT NOT NULL, anon_id TEXT NOT NULL,
                PRIMARY KEY(thread_id,actor_uid), UNIQUE(thread_id,anon_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS br_quotes (
                source_id INTEGER NOT NULL REFERENCES br_posts(id) ON DELETE CASCADE,
                target_id INTEGER NOT NULL REFERENCES br_posts(id) ON DELETE CASCADE,
                PRIMARY KEY(source_id,target_id)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS br_quote_backlinks ON br_quotes(target_id,source_id);
            CREATE TABLE IF NOT EXISTS br_collections (
                account_id INTEGER NOT NULL REFERENCES accounts(id), thread_id INTEGER NOT NULL REFERENCES br_threads(id) ON DELETE CASCADE,
                PRIMARY KEY(account_id,thread_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS br_named_collections (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES accounts(id),
                title TEXT NOT NULL, UNIQUE(account_id,title)
            );
            CREATE TABLE IF NOT EXISTS br_named_collection_threads (
                collection_id INTEGER NOT NULL REFERENCES br_named_collections(id) ON DELETE CASCADE,
                thread_id INTEGER NOT NULL REFERENCES br_threads(id) ON DELETE CASCADE,
                PRIMARY KEY(collection_id,thread_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS br_notice_reads (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), seen INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS br_display (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), theme TEXT NOT NULL, accent TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS br_cooldowns (
                actor_uid TEXT NOT NULL, action TEXT NOT NULL, at INTEGER NOT NULL,
                PRIMARY KEY(actor_uid,action)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS br_cooldown_expiry ON br_cooldowns(at);
            CREATE TABLE IF NOT EXISTS br_media (
                id INTEGER PRIMARY KEY AUTOINCREMENT, digest BLOB NOT NULL UNIQUE,
                original BLOB NOT NULL, thumbnail BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS br_media_usage (
                id INTEGER PRIMARY KEY CHECK(id=1), bytes INTEGER NOT NULL CHECK(bytes>=0)
            );
            INSERT OR IGNORE INTO br_media_usage VALUES(1,0);
            CREATE TRIGGER IF NOT EXISTS br_media_add AFTER INSERT ON br_media BEGIN
                UPDATE br_media_usage SET bytes=bytes+length(new.original)+length(new.thumbnail) WHERE id=1;
            END;
            CREATE TRIGGER IF NOT EXISTS br_media_remove AFTER DELETE ON br_media BEGIN
                UPDATE br_media_usage SET bytes=bytes-length(old.original)-length(old.thumbnail) WHERE id=1;
            END;
            CREATE TABLE IF NOT EXISTS br_post_photos (
                post_id INTEGER NOT NULL REFERENCES br_posts(id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 3),
                media_id INTEGER NOT NULL REFERENCES br_media(id),
                PRIMARY KEY(post_id,slot)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS br_photo_references ON br_post_photos(media_id);
            """);
        InitializeBredditCases();
    }

    private void TrimBredditBoard(string board, long now)
    {
        ExecuteContent("""
            UPDATE br_threads SET archived=$p1 WHERE id IN (
                SELECT id FROM br_threads WHERE board_id=$p0 AND archived=0 AND pinned=0 AND hidden=0
                ORDER BY bump_order DESC LIMIT -1 OFFSET $p2
            )
            """, board, now, BredditActiveLimit);
    }

    private void PruneBreddit(long cutoff)
    {
        PruneBredditCases(cutoff);
        ExecuteContent("""
            DELETE FROM br_threads AS t WHERE t.archived>0 AND t.archived<=$p0 AND t.hidden=0
                AND NOT EXISTS (SELECT 1 FROM br_posts p
                    WHERE p.thread_id=t.id AND (p.hidden>0 OR p.deleted>$p0
                        OR EXISTS (SELECT 1 FROM br_cases c WHERE c.post_id=p.id)));
            DELETE FROM br_posts AS p WHERE p.id<>p.thread_id AND p.deleted>0 AND p.deleted<=$p0 AND p.hidden=0
                AND NOT EXISTS (SELECT 1 FROM br_cases c WHERE c.post_id=p.id);
            DELETE FROM br_post_photos WHERE post_id IN (
                SELECT p.id FROM br_posts p WHERE p.id=p.thread_id AND p.deleted>0 AND p.deleted<=$p0 AND p.hidden=0
                    AND NOT EXISTS (SELECT 1 FROM br_cases c WHERE c.post_id=p.id));
            DELETE FROM br_quotes WHERE source_id IN (
                SELECT p.id FROM br_posts p WHERE p.id=p.thread_id AND p.deleted>0 AND p.deleted<=$p0 AND p.hidden=0
                    AND NOT EXISTS (SELECT 1 FROM br_cases c WHERE c.post_id=p.id));
            UPDATE br_posts AS p SET account_id=NULL,actor_uid='',actor_name='',character='',
                anon_id='',login='',title='',body='',spoiler=0
                WHERE p.id=p.thread_id AND p.deleted>0 AND p.deleted<=$p0 AND p.hidden=0 AND p.actor_uid<>''
                    AND NOT EXISTS (SELECT 1 FROM br_cases c WHERE c.post_id=p.id);
            DELETE FROM br_media WHERE NOT EXISTS (SELECT 1 FROM br_post_photos f WHERE f.media_id=br_media.id);
            DELETE FROM br_cooldowns WHERE at<=$p0;
            """, cutoff);
    }
}
