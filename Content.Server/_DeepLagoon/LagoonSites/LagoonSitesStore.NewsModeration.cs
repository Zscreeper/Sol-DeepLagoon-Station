namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitializeNewsCases()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS news_cases (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                article_id INTEGER NOT NULL REFERENCES news_articles(id),
                version_id INTEGER NOT NULL REFERENCES news_versions(id),
                actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL,
                body TEXT NOT NULL, created INTEGER NOT NULL,
                resolved INTEGER NOT NULL DEFAULT 0, resolution TEXT NOT NULL DEFAULT '',
                UNIQUE(version_id,actor_uid)
            );
            CREATE INDEX IF NOT EXISTS news_case_article ON news_cases(article_id);
            CREATE INDEX IF NOT EXISTS news_case_expiry ON news_cases(resolved) WHERE resolved>0;
            """);
    }

    private void PruneNewsCases(long cutoff) =>
        ExecuteContent("DELETE FROM news_cases WHERE resolved>0 AND resolved<=$p0", cutoff);

    public object ReportNews(SiteRequest req, SiteActor actor)
    {
        var uid = NewsUid(actor.Uid);
        if (req.Site != NewsSite || req.Id <= 0 || req.Version <= 0 || uid.Length == 0)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        return InContentTransaction(() =>
        {
            var now = Now;
            if (Number($"""
                SELECT 1 FROM news_versions v JOIN news_articles a ON a.id=v.article_id
                WHERE v.id=$p0 AND v.published>0 AND a.id=$p1 AND ({NewsPublic})
                    AND (v.retired=0 OR v.retired>$p2)
                """, req.Version, req.Id, now - NewsRetentionSeconds) == 0)
                throw new ArgumentException("not_found");

            RequireChange(ExecuteContent("""
                INSERT INTO news_cases(article_id,version_id,actor_uid,actor_name,body,created)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5)
                ON CONFLICT(version_id,actor_uid) DO NOTHING
                """, req.Id, req.Version, uid, LimitActorText(actor.Name), reason, now));
            Audit("player:" + uid, "news_report", NewsSite, 0, Number("SELECT last_insert_rowid()"),
                $"#{req.Id} / v{req.Version}");
            return new { ok = true };
        });
    }

    public byte[] ReadNewsModerationPhoto(SiteRequest req)
    {
        if (req.Site != NewsSite || req.Target != "news_photo" || req.Id <= 0 || req.Slot is < 0 or > 7)
            throw SiteRequest.Invalid();

        using var cmd = ContentCommand(req.Preview
            ? """
                SELECT m.thumbnail FROM news_version_photos p JOIN news_versions v ON v.id=p.version_id
                JOIN news_media m ON m.id=p.media_id WHERE v.published>0 AND v.id=$p0 AND p.slot=$p1
                """
            : """
                SELECT m.original FROM news_version_photos p JOIN news_versions v ON v.id=p.version_id
                JOIN news_media m ON m.id=p.media_id WHERE v.published>0 AND v.id=$p0 AND p.slot=$p1
                """, req.Id, req.Slot);
        return cmd.ExecuteScalar() as byte[] ?? throw new ArgumentException("not_found");
    }

    private object ModerateNews(SiteRequest req, string moderator, bool control)
    {
        switch (req.Action)
        {
            case "news_articles":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT a.id,v.id,v.title,a.signature,a.author_uid,a.first_published,a.hidden,a.removed,a.pinned,
                            (SELECT COALESCE(SUM(1 << slot),0) FROM news_version_photos WHERE version_id=v.id),
                            a.published_version=0
                        FROM news_articles a JOIN news_versions v ON v.id=(
                            SELECT id FROM news_versions WHERE article_id=a.id AND published>0 ORDER BY id DESC LIMIT 1)
                        WHERE a.id<$p0 ORDER BY a.id DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = NewsSite, version_id = r.GetInt64(1), title = r.GetString(2),
                            signature = r.GetString(3), author_uid = r.GetString(4), created = r.GetInt64(5),
                            hidden = r.GetInt64(6) > 0, removed = r.GetInt64(7) > 0, pinned = r.GetInt64(8) > 0,
                            photo_mask = r.GetInt32(9), withdrawn = r.GetBoolean(10),
                        }, Cursor(req.Before)),
                };
            case "news_versions":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT v.id,a.id,v.title,v.lead,v.body,v.published,v.retired,
                            (SELECT COALESCE(SUM(1 << slot),0) FROM news_version_photos WHERE version_id=v.id)
                        FROM news_versions v JOIN news_articles a ON a.id=v.article_id
                        WHERE v.id<$p0 AND v.published>0 AND ($p1=0 OR a.id=$p1)
                        ORDER BY v.id DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = NewsSite, article_id = r.GetInt64(1), title = r.GetString(2),
                            lead = r.GetString(3), text = r.GetString(4), created = r.GetInt64(5),
                            retired = r.GetInt64(6) > 0, photo_mask = r.GetInt32(7),
                        }, Cursor(req.Before), req.Id),
                };
            case "news_reports":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT c.id,a.id,v.id,v.title,v.lead,v.body,c.actor_uid,c.actor_name,c.body,c.created,
                            c.resolved,c.resolution,a.hidden,a.removed,a.pinned,
                            (SELECT COALESCE(SUM(1 << slot),0) FROM news_version_photos WHERE version_id=v.id),
                            a.published_version=0
                        FROM news_cases c JOIN news_versions v ON c.version_id=v.id
                        JOIN news_articles a ON a.id=c.article_id
                        WHERE c.id<$p0 ORDER BY c.id DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = NewsSite, article_id = r.GetInt64(1), version_id = r.GetInt64(2),
                            title = r.GetString(3), lead = r.GetString(4), article_text = r.GetString(5),
                            actor_uid = r.GetString(6), actor_name = r.GetString(7), text = r.GetString(8),
                            created = r.GetInt64(9), resolved = r.GetInt64(10) > 0, resolution = r.GetString(11),
                            hidden = r.GetInt64(12) > 0, removed = r.GetInt64(13) > 0, pinned = r.GetInt64(14) > 0,
                            photo_mask = r.GetInt32(15), withdrawn = r.GetBoolean(16),
                        }, Cursor(req.Before)),
                };
            case "media_preview" when control:
                return new { ok = true, data = Convert.ToBase64String(ReadNewsModerationPhoto(req)) };
            case "news_hide" or "news_restore" or "news_unpin" or "news_resolve":
                return InContentTransaction(() => ApplyNewsDecision(req, moderator));
            default:
                throw SiteRequest.Invalid();
        }
    }

    private object ApplyNewsDecision(SiteRequest req, string moderator)
    {
        if (req.Id <= 0)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        var changed = req.Action switch
        {
            "news_hide" => ExecuteContent("""
                UPDATE news_articles SET hidden=$p0,pinned=0
                WHERE id=$p1 AND hidden=0 AND removed=0 AND published_version>0
                """, Now, req.Id),
            "news_restore" => ExecuteContent("""
                UPDATE news_articles SET hidden=0
                WHERE id=$p0 AND hidden>0 AND removed=0
                """, req.Id),
            "news_unpin" => ExecuteContent("""
                UPDATE news_articles SET pinned=0 WHERE id=$p0 AND pinned>0 AND removed=0 AND published_version>0
                """, req.Id),
            "news_resolve" => ExecuteContent("""
                UPDATE news_cases SET resolved=$p0,resolution=$p1 WHERE id=$p2 AND resolved=0
                """, Now, reason, req.Id),
            _ => throw SiteRequest.Invalid(),
        };
        RequireChange(changed);
        if (req.Action is "news_hide" or "news_restore")
            SyncNewsAnnouncement(req.Id);
        Audit(moderator, req.Action, NewsSite, 0, req.Id, reason);
        return new { ok = true };
    }
}
