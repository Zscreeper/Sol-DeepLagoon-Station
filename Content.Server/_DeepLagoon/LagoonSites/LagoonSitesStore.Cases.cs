namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitializeCases()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS tw_cases (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind TEXT NOT NULL CHECK(kind IN ('comment','profile')),
                item_id INTEGER NOT NULL,
                account_id INTEGER NOT NULL REFERENCES accounts(id),
                actor_uid TEXT NOT NULL,
                actor_name TEXT NOT NULL,
                body TEXT NOT NULL,
                created INTEGER NOT NULL,
                resolved INTEGER NOT NULL DEFAULT 0,
                resolution TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX IF NOT EXISTS tw_cases_item ON tw_cases(kind,item_id);
            CREATE INDEX IF NOT EXISTS tw_cases_expiry ON tw_cases(resolved) WHERE resolved>0;
            CREATE TABLE IF NOT EXISTS tw_case_seen (
                kind TEXT NOT NULL CHECK(kind IN ('comment','profile')),
                item_id INTEGER NOT NULL,
                actor_uid TEXT NOT NULL,
                PRIMARY KEY(kind,item_id,actor_uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tw_ban_sources (
                ban_id INTEGER PRIMARY KEY REFERENCES publication_bans(id) ON DELETE CASCADE,
                kind TEXT NOT NULL CHECK(kind IN ('comment','profile')),
                item_id INTEGER NOT NULL
            );
            """);
    }

    // The remaining case rows pin the reported version, comment and its parent post.
    // Social retention removes those objects once both retention periods are over.
    private void PruneCases(long cutoff)
    {
        ExecuteContent("DELETE FROM tw_cases WHERE resolved>0 AND resolved<=$p0", cutoff);
        ExecuteContent("""
            DELETE FROM tw_case_seen WHERE kind='comment'
                AND NOT EXISTS (SELECT 1 FROM tw_comments WHERE id=tw_case_seen.item_id)
            """);
        ExecuteContent("""
            DELETE FROM tw_case_seen WHERE kind='profile'
                AND NOT EXISTS (SELECT 1 FROM tw_versions WHERE id=tw_case_seen.item_id)
            """);
    }

    public object ReportCase(SiteRequest req, SiteIdentity identity, SiteActor actor)
    {
        if (req.Site != Twinker || identity.Site != Twinker || !IsCurrent(identity) || req.Id <= 0)
            throw new ArgumentException("forbidden");
        if (string.IsNullOrWhiteSpace(actor.Uid))
            throw new ArgumentException("invalid_actor");

        var kind = req.Action switch
        {
            "report_comment" => "comment",
            "report_profile" => "profile",
            _ => throw SiteRequest.Invalid(),
        };
        var reason = req.Body();
        return InContentTransaction(() =>
        {
            if (!CanReportCase(kind, req.Id, identity.Id))
                throw new ArgumentException("not_found");

            if (ExecuteContent("""
                    INSERT OR IGNORE INTO tw_case_seen(kind,item_id,actor_uid) VALUES ($p0,$p1,$p2)
                    """, kind, req.Id, actor.Uid) != 1)
                throw new ArgumentException("already_done");

            ExecuteContent("""
                INSERT INTO tw_cases(kind,item_id,account_id,actor_uid,actor_name,body,created)
                VALUES ($p0,$p1,$p2,$p3,$p4,$p5,$p6)
                """, kind, req.Id, identity.Id, actor.Uid, actor.Name, reason, Now);
            var id = Number("SELECT last_insert_rowid()");
            Audit(actor.Uid, req.Action, Twinker, identity.Id, req.Id, actor.Name + " / " + actor.Character);
            return new { ok = true, id };
        });
    }

    private bool CanReportCase(string kind, long id, long viewer)
    {
        if (kind == "comment")
        {
            var post = Number("""
                SELECT post_id FROM tw_comments WHERE id=$p0 AND hidden=0 AND deleted=0
                """, id);
            return post > 0 && CanViewPost(post, viewer);
        }

        // Even a closed profile has a public display name and avatar. A report
        // may address its current version without revealing the full profile.
        return Number("""
            SELECT 1 FROM tw_versions v
            JOIN tw_profiles p ON p.account_id=v.account_id AND p.version_id=v.id
            WHERE v.id=$p0 AND v.hidden=0 AND v.retired=0
            """, id) == 1;
    }
}
