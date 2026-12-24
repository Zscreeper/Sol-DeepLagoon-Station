namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitializeBredditCases()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS br_cases (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                post_id INTEGER NOT NULL REFERENCES br_posts(id),
                actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL,
                body TEXT NOT NULL, created INTEGER NOT NULL,
                resolved INTEGER NOT NULL DEFAULT 0, resolution TEXT NOT NULL DEFAULT '',
                UNIQUE(post_id,actor_uid)
            );
            CREATE INDEX IF NOT EXISTS br_case_expiry ON br_cases(resolved) WHERE resolved>0;
            CREATE TABLE IF NOT EXISTS br_reported (
                post_id INTEGER NOT NULL REFERENCES br_posts(id) ON DELETE CASCADE,
                uid TEXT NOT NULL, PRIMARY KEY(post_id,uid)
            ) WITHOUT ROWID;
            """);
    }

    private void PruneBredditCases(long cutoff) =>
        ExecuteContent("DELETE FROM br_cases WHERE resolved>0 AND resolved<=$p0", cutoff);

    private object ReportBreddit(SiteRequest req, SiteActor actor)
    {
        if (req.Id <= 0 || !Guid.TryParseExact(actor.Uid, "D", out var guid) || guid == Guid.Empty)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        var uid = guid.ToString();
        return InContentTransaction(() =>
        {
            var now = Now;
            if (Number($"""
                SELECT 1 FROM br_posts p JOIN br_threads t ON t.id=p.thread_id
                JOIN br_boards b ON b.id=t.board_id WHERE p.id=$p0 AND ({BredditPublicPost})
                    AND (t.archived=0 OR t.archived>$p1)
                """, req.Id, now - BredditRetention) == 0)
                throw new ArgumentException("not_found");

            RequireChange(ExecuteContent("INSERT OR IGNORE INTO br_reported(post_id,uid) VALUES($p0,$p1)", req.Id, uid));
            CheckBredditCooldown(uid, "report", now, 60);
            ExecuteContent("""
                INSERT INTO br_cases(post_id,actor_uid,actor_name,body,created)
                VALUES($p0,$p1,$p2,$p3,$p4)
                """, req.Id, uid, LimitActorText(actor.Name), reason, now);
            var id = Number("SELECT last_insert_rowid()");
            SetBredditCooldown(uid, "report", now);
            Audit("player:" + uid, "br_report", 14, 0, id, $"#{req.Id}");
            return new { ok = true };
        });
    }

    private bool BredditPublicationBlocked(string uid, long accountId, long now) => Number("""
        SELECT 1 FROM publication_bans WHERE site=14 AND lifted=0 AND (expires=0 OR expires>$p0)
        AND ((target='account' AND $p1>0 AND subject=CAST($p1 AS TEXT)) OR (target='player' AND subject=$p2))
        LIMIT 1
        """, now, accountId, uid) == 1;
}
