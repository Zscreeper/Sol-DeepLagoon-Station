namespace Content.Server._DeepLagoon.LagoonSites;

public sealed record TubeOptions(
    string ArchiveRoot,
    string CacheRoot,
    long ArchiveBytes = 160_000_000_000,
    long CacheBytes = 35_000_000_000,
    long ArchiveReserveBytes = 0,
    long CacheReserveBytes = 0,
    int PublicLimit = 20_000,
    int TopLimit = 100);

public sealed partial class LagoonSitesStore
{
    private const int DeepTube = 13;
    private const int TubeSecondsPerDay = 86400;
    private const int TubeRetention = 90 * TubeSecondsPerDay;
    private const int TubeColdAge = 30 * TubeSecondsPerDay;
    private readonly TubeOptions? _tubeOptions;

    private void InitializeTube()
    {
        _db.CreateFunction<string?, string?, bool>("lagoon_tube_match",
            static (value, query) => value != null && query != null && value.Contains(query, StringComparison.OrdinalIgnoreCase),
            isDeterministic: true);
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS tube_assets (
                key TEXT PRIMARY KEY, bytes INTEGER NOT NULL CHECK(bytes>0), pending INTEGER NOT NULL DEFAULT 1
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS tube_assets_pending ON tube_assets(pending,key);
            CREATE TABLE IF NOT EXISTS tube_cache (
                key TEXT PRIMARY KEY REFERENCES tube_assets(key) ON DELETE CASCADE,
                bytes INTEGER NOT NULL, accessed INTEGER NOT NULL
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tube_usage (
                id INTEGER PRIMARY KEY CHECK(id=1), archived INTEGER NOT NULL, cached INTEGER NOT NULL
            );
            INSERT OR IGNORE INTO tube_usage VALUES(1, (SELECT coalesce(sum(bytes),0) FROM tube_assets),
                (SELECT coalesce(sum(bytes),0) FROM tube_cache));
            CREATE TRIGGER IF NOT EXISTS tube_usage_archive_add AFTER INSERT ON tube_assets BEGIN
                UPDATE tube_usage SET archived=archived+new.bytes WHERE id=1;
            END;
            CREATE TRIGGER IF NOT EXISTS tube_usage_archive_remove AFTER DELETE ON tube_assets BEGIN
                UPDATE tube_usage SET archived=archived-old.bytes WHERE id=1;
            END;
            CREATE TRIGGER IF NOT EXISTS tube_usage_cache_add AFTER INSERT ON tube_cache BEGIN
                UPDATE tube_usage SET cached=cached+new.bytes WHERE id=1;
            END;
            CREATE TRIGGER IF NOT EXISTS tube_usage_cache_remove AFTER DELETE ON tube_cache BEGIN
                UPDATE tube_usage SET cached=cached-old.bytes WHERE id=1;
            END;
            CREATE INDEX IF NOT EXISTS tube_cache_lru ON tube_cache(accessed,key);
            CREATE TABLE IF NOT EXISTS tube_channels (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL UNIQUE REFERENCES accounts(id),
                actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL, character TEXT NOT NULL,
                name TEXT NOT NULL, description TEXT NOT NULL, created INTEGER NOT NULL,
                avatar TEXT REFERENCES tube_assets(key), cover TEXT REFERENCES tube_assets(key),
                hidden INTEGER NOT NULL DEFAULT 0, version INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS tube_videos (
                id INTEGER PRIMARY KEY AUTOINCREMENT, channel_id INTEGER NOT NULL REFERENCES tube_channels(id),
                actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL, character TEXT NOT NULL,
                title TEXT NOT NULL, description TEXT NOT NULL, created INTEGER NOT NULL,
                live INTEGER NOT NULL CHECK(live IN(0,1)), ended INTEGER NOT NULL DEFAULT 0,
                duration INTEGER NOT NULL DEFAULT 0, asset TEXT REFERENCES tube_assets(key),
                thumbnail TEXT REFERENCES tube_assets(key),
                views INTEGER NOT NULL DEFAULT 0, last_view INTEGER NOT NULL DEFAULT 0,
                hidden INTEGER NOT NULL DEFAULT 0, deleted INTEGER NOT NULL DEFAULT 0,
                rotated INTEGER NOT NULL DEFAULT 0, protected_until INTEGER NOT NULL DEFAULT 0,
                version INTEGER NOT NULL DEFAULT 0, ended_reason TEXT NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS tube_channel_versions (
                id INTEGER PRIMARY KEY AUTOINCREMENT, channel_id INTEGER NOT NULL REFERENCES tube_channels(id),
                name TEXT NOT NULL, description TEXT NOT NULL, avatar TEXT REFERENCES tube_assets(key),
                cover TEXT REFERENCES tube_assets(key), retired INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tube_channel_versions_retired ON tube_channel_versions(retired);
            CREATE TABLE IF NOT EXISTS tube_video_versions (
                id INTEGER PRIMARY KEY AUTOINCREMENT, video_id INTEGER NOT NULL REFERENCES tube_videos(id),
                title TEXT NOT NULL, description TEXT NOT NULL, thumbnail TEXT REFERENCES tube_assets(key),
                retired INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tube_video_versions_retired ON tube_video_versions(retired);
            CREATE INDEX IF NOT EXISTS tube_video_versions_item ON tube_video_versions(video_id);
            CREATE INDEX IF NOT EXISTS tube_videos_channel ON tube_videos(channel_id,id DESC);
            CREATE INDEX IF NOT EXISTS tube_videos_asset ON tube_videos(asset) WHERE asset IS NOT NULL;
            CREATE INDEX IF NOT EXISTS tube_videos_thumbnail ON tube_videos(thumbnail) WHERE thumbnail IS NOT NULL;
            CREATE INDEX IF NOT EXISTS tube_channels_avatar ON tube_channels(avatar) WHERE avatar IS NOT NULL;
            CREATE INDEX IF NOT EXISTS tube_channels_cover ON tube_channels(cover) WHERE cover IS NOT NULL;
            CREATE INDEX IF NOT EXISTS tube_versions_thumbnail ON tube_video_versions(thumbnail) WHERE thumbnail IS NOT NULL;
            CREATE INDEX IF NOT EXISTS tube_versions_avatar ON tube_channel_versions(avatar) WHERE avatar IS NOT NULL;
            CREATE INDEX IF NOT EXISTS tube_versions_cover ON tube_channel_versions(cover) WHERE cover IS NOT NULL;
            CREATE INDEX IF NOT EXISTS tube_videos_catalog ON tube_videos(id DESC)
                WHERE live=0 AND hidden=0 AND deleted=0 AND rotated=0;
            CREATE INDEX IF NOT EXISTS tube_videos_top ON tube_videos(views DESC,created,id)
                WHERE live=0 AND hidden=0 AND deleted=0 AND rotated=0;
            CREATE INDEX IF NOT EXISTS tube_videos_lru ON tube_videos(last_view,created,id)
                WHERE live=0 AND hidden=0 AND deleted=0 AND rotated=0;
            CREATE TABLE IF NOT EXISTS tube_viewers (
                video_id INTEGER NOT NULL REFERENCES tube_videos(id) ON DELETE CASCADE,
                uid TEXT NOT NULL, PRIMARY KEY(video_id,uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tube_votes (
                video_id INTEGER NOT NULL REFERENCES tube_videos(id) ON DELETE CASCADE,
                uid TEXT NOT NULL, vote INTEGER NOT NULL CHECK(vote IN(-1,1)),
                PRIMARY KEY(video_id,uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tube_subscriptions (
                channel_id INTEGER NOT NULL REFERENCES tube_channels(id),
                account_id INTEGER NOT NULL REFERENCES accounts(id),
                PRIMARY KEY(channel_id,account_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tube_notifications (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES accounts(id),
                video_id INTEGER NOT NULL, comment_id INTEGER NOT NULL, channel_id INTEGER NOT NULL REFERENCES tube_channels(id),
                kind TEXT NOT NULL, created INTEGER NOT NULL, seen INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tube_notifications_account ON tube_notifications(account_id,id DESC);
            CREATE INDEX IF NOT EXISTS tube_notifications_retention ON tube_notifications(created);
            CREATE TABLE IF NOT EXISTS tube_chat (
                id INTEGER PRIMARY KEY AUTOINCREMENT, video_id INTEGER NOT NULL REFERENCES tube_videos(id),
                account_id INTEGER NOT NULL REFERENCES accounts(id), actor_uid TEXT NOT NULL,
                actor_name TEXT NOT NULL, character TEXT NOT NULL,
                body TEXT NOT NULL, created INTEGER NOT NULL, hidden INTEGER NOT NULL DEFAULT 0,
                deleted INTEGER NOT NULL DEFAULT 0, reply_id INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tube_chat_video ON tube_chat(video_id,id);
            CREATE TABLE IF NOT EXISTS tube_comment_votes (
                comment_id INTEGER NOT NULL REFERENCES tube_chat(id) ON DELETE CASCADE,
                uid TEXT NOT NULL, vote INTEGER NOT NULL CHECK(vote IN(-1,1)),
                PRIMARY KEY(comment_id,uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tube_reports (
                id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, item_id INTEGER NOT NULL,
                video_id INTEGER REFERENCES tube_videos(id), account_id INTEGER NOT NULL REFERENCES accounts(id),
                uid TEXT NOT NULL, actor_name TEXT NOT NULL, reason TEXT NOT NULL, created INTEGER NOT NULL,
                resolved INTEGER NOT NULL DEFAULT 0, resolution TEXT NOT NULL DEFAULT '',
                version INTEGER NOT NULL DEFAULT 0, snapshot TEXT NOT NULL DEFAULT '',
                UNIQUE(kind,item_id,uid)
            );
            CREATE INDEX IF NOT EXISTS tube_reports_video ON tube_reports(video_id,resolved);
            CREATE INDEX IF NOT EXISTS tube_reports_version ON tube_reports(kind,version,resolved);
            CREATE INDEX IF NOT EXISTS tube_reports_state ON tube_reports(resolved,id);
            CREATE TABLE IF NOT EXISTS tube_reported (
                kind TEXT NOT NULL, item_id INTEGER NOT NULL, uid TEXT NOT NULL,
                PRIMARY KEY(kind,item_id,uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tube_ban_sources (
                ban_id INTEGER PRIMARY KEY REFERENCES publication_bans(id) ON DELETE CASCADE,
                kind TEXT NOT NULL, item_id INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS tube_rotations (
                id INTEGER PRIMARY KEY AUTOINCREMENT, video_id INTEGER NOT NULL REFERENCES tube_videos(id),
                at INTEGER NOT NULL, reason TEXT NOT NULL, bytes INTEGER NOT NULL,
                asset TEXT, thumbnail TEXT, completed INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tube_rotations_pending ON tube_rotations(id) WHERE completed=0;
            """);
    }

    private void RecoverTube()
    {
        foreach (var id in ContentRows("SELECT id FROM tube_videos WHERE live=1 AND ended=0", row => row.GetInt64(0)))
            EndTube((long) id, "restart");
        RetryTubeDeletes();
    }

    private void PruneTube(long now)
    {
        var cutoff = now - TubeRetention;
        InContentTransaction(() =>
        {
            ExecuteContent("""
                UPDATE tube_videos SET asset=NULL,thumbnail=NULL WHERE deleted>0 AND deleted<=$p0 AND hidden=0
                    AND protected_until<=$p1 AND NOT EXISTS (
                        SELECT 1 FROM tube_reports WHERE video_id=tube_videos.id AND resolved=0)
                """, cutoff, now);
            ExecuteContent("""
                DELETE FROM tube_video_versions WHERE
                    (retired>0 AND retired<=$p0 OR EXISTS (SELECT 1 FROM tube_videos v
                        WHERE v.id=video_id AND ((v.deleted>0 AND v.deleted<=$p0 AND v.asset IS NULL)
                            OR (v.live=1 AND v.ended>0 AND v.ended<=$p0 AND v.hidden=0 AND v.protected_until<=$p1))))
                    AND NOT EXISTS (SELECT 1 FROM tube_reports r WHERE r.kind='video' AND r.version=tube_video_versions.id
                        AND (r.resolved=0 OR r.resolved>$p0))
                """, cutoff, now);
            ExecuteContent("""
                DELETE FROM tube_channel_versions WHERE retired>0 AND retired<=$p0
                    AND NOT EXISTS (SELECT 1 FROM tube_reports r WHERE r.kind='channel' AND r.version=tube_channel_versions.id
                        AND (r.resolved=0 OR r.resolved>$p0))
                """, cutoff);
            ExecuteContent("""
                UPDATE tube_videos SET thumbnail=NULL WHERE live=1 AND ended>0 AND ended<=$p0 AND hidden=0
                    AND protected_until<=$p1 AND NOT EXISTS (
                        SELECT 1 FROM tube_reports WHERE video_id=tube_videos.id AND resolved=0)
                """, cutoff, now);
            ExecuteContent("""
                DELETE FROM tube_chat WHERE deleted>0 AND deleted<=$p0 AND hidden=0
                    AND NOT EXISTS (SELECT 1 FROM tube_reports r WHERE r.kind='comment' AND r.item_id=tube_chat.id
                        AND (r.resolved=0 OR r.resolved>$p0))
                """, cutoff);
            ExecuteContent("""
                DELETE FROM tube_chat WHERE EXISTS (
                    SELECT 1 FROM tube_videos v WHERE v.id=tube_chat.video_id AND v.live=1 AND v.ended>0 AND v.ended<=$p0
                    AND v.hidden=0 AND v.protected_until<=$p1
                    AND NOT EXISTS (SELECT 1 FROM tube_reports WHERE video_id=v.id AND resolved=0))
                """, cutoff, now);
            ExecuteContent("DELETE FROM tube_notifications WHERE created<=$p0", cutoff);
            ExecuteContent("DELETE FROM tube_reports WHERE resolved>0 AND resolved<=$p0", cutoff);
            MarkUnusedTubeAssets();
            return true;
        });
        RetryTubeDeletes();
    }
}
