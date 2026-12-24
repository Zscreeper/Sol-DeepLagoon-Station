namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int ArcadeAdminPageSize = 50;

    public object ModerateArcade(SiteRequest cmd, string moderator)
    {
        if (cmd.Site != ArcadeSite || cmd.Before < 0 ||
            cmd.Query is not { Length: <= 120 } || string.IsNullOrWhiteSpace(moderator))
            throw SiteRequest.Invalid();

        return cmd.Action switch
        {
            "scores" or "reports" or "bans" or "journal" => ReadArcadeModeration(cmd),
            "hide" or "restore" or "resolve" or "ban" or "unban" =>
                InContentTransaction(() => ApplyArcadeDecision(cmd, moderator)),
            _ => throw new ArgumentException("invalid_action"),
        };
    }

    private object ReadArcadeModeration(SiteRequest cmd)
    {
        var before = Cursor(cmd.Before);
        var query = cmd.Query.Trim();
        long next = 0;
        var rows = cmd.Action switch
        {
            "scores" => ContentRows("""
                SELECT id,alias,character,score,created,hidden,active,owner_uid,owner_name
                FROM arcade_scores WHERE id<$p0 AND ($p1='' OR lagoon_contains(
                    alias||' '||character||' '||owner_uid||' '||owner_name||' '||id,$p1))
                ORDER BY id DESC LIMIT $p2
                """, row => new
                {
                    id = next = row.GetInt64(0), alias = row.GetString(1), character = row.GetString(2),
                    score = row.GetInt32(3), created = row.GetInt64(4), hidden = row.GetBoolean(5),
                    active = row.GetBoolean(6), owner_uid = row.GetString(7), owner_name = row.GetString(8),
                }, before, query, ArcadeAdminPageSize),
            "reports" => ContentRows("""
                SELECT r.id,r.score_id,s.alias,s.character,s.score,r.reason,r.created,r.resolved,
                       r.resolution,r.actor_uid,r.actor_name,s.owner_uid,s.owner_name
                FROM arcade_reports r JOIN arcade_scores s ON s.id=r.score_id
                WHERE r.id<$p0 AND ($p1='' OR lagoon_contains(
                    s.alias||' '||s.character||' '||r.actor_uid||' '||r.actor_name||' '||r.reason||' '||
                    s.owner_uid||' '||s.owner_name||' '||r.id,$p1))
                ORDER BY r.id DESC LIMIT $p2
                """, row => new
                {
                    id = next = row.GetInt64(0), score_id = row.GetInt64(1), alias = row.GetString(2),
                    character = row.GetString(3), score = row.GetInt32(4), reason = row.GetString(5),
                    created = row.GetInt64(6), resolved = row.GetInt64(7), resolution = row.GetString(8),
                    actor_uid = row.GetString(9), actor_name = row.GetString(10),
                    owner_uid = row.GetString(11), owner_name = row.GetString(12),
                }, before, query, ArcadeAdminPageSize),
            "bans" => ContentRows("""
                SELECT id,score_id,owner_uid,owner_name,reason,created,expires,lifted
                FROM arcade_bans WHERE id<$p0 AND ($p1='' OR lagoon_contains(
                    owner_uid||' '||owner_name||' '||reason||' '||id,$p1))
                ORDER BY id DESC LIMIT $p2
                """, row => new
                {
                    id = next = row.GetInt64(0), score_id = row.GetInt64(1), owner_uid = row.GetString(2),
                    owner_name = row.GetString(3), reason = row.GetString(4), created = row.GetInt64(5),
                    expires = row.GetInt64(6), lifted = row.GetInt64(7),
                }, before, query, ArcadeAdminPageSize),
            _ => ContentRows("""
                SELECT id,at,actor,action,item_id,details FROM lagoon_site_audit WHERE site=18 AND id<$p0
                    AND ($p1='' OR lagoon_contains(actor||' '||action||' '||item_id||' '||details,$p1))
                ORDER BY id DESC LIMIT $p2
                """, row => new
                {
                    id = next = row.GetInt64(0), at = row.GetInt64(1), actor = row.GetString(2),
                    action = row.GetString(3), item_id = row.GetInt64(4), details = row.GetString(5),
                }, before, query, ArcadeAdminPageSize),
        };
        return new { ok = true, rows, next = rows.Count == ArcadeAdminPageSize ? next : 0 };
    }

    private object ApplyArcadeDecision(SiteRequest cmd, string moderator)
    {
        if (cmd.Id <= 0 || cmd.Minutes is < 0 or > 5256000)
            throw SiteRequest.Invalid();
        var reason = cmd.Body();
        var id = cmd.Id;
        var now = Now;
        switch (cmd.Action)
        {
            case "hide":
                RequireArcadeChange(ExecuteContent("UPDATE arcade_scores SET hidden=1 WHERE id=$p0 AND hidden=0", id),
                    "arcade_scores", id);
                break;
            case "restore":
                RestoreArcadeScore(id);
                break;
            case "resolve":
                RequireArcadeChange(ExecuteContent("""
                    UPDATE arcade_reports SET resolved=$p1,resolution=$p2 WHERE id=$p0 AND resolved=0
                    """, id, now, reason), "arcade_reports", id);
                break;
            case "ban":
                id = BanArcadePublication(id, now, cmd.Minutes, reason);
                break;
            case "unban":
                RequireArcadeChange(ExecuteContent("""
                    UPDATE arcade_bans SET lifted=$p1 WHERE id=$p0 AND lifted=0 AND (expires=0 OR expires>$p1)
                    """, id, now), "arcade_bans", id);
                break;
        }
        Audit(moderator, cmd.Action, ArcadeSite, 0, id, reason);
        return new { ok = true, id };
    }

    private void RequireArcadeChange(int changes, string table, long id)
    {
        // Call sites pass only fixed table names from the moderation switch.
        if (changes == 0)
            throw new ArgumentException(Number($"SELECT 1 FROM {table} WHERE id=$p0", id) == 1
                ? "already_done" : "not_found");
    }

    private void RestoreArcadeScore(long id)
    {
        string aliasKey;
        using (var cmd = ContentCommand("SELECT alias_key,active,hidden FROM arcade_scores WHERE id=$p0", id))
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read())
                throw new ArgumentException("not_found");
            if (!row.GetBoolean(2))
                throw new ArgumentException("already_done");
            if (!row.GetBoolean(1))
                throw new ArgumentException("forbidden");
            aliasKey = row.GetString(0);
        }
        ClaimArcadeAlias(aliasKey, id);
        ExecuteContent("UPDATE arcade_scores SET hidden=0 WHERE id=$p0", id);
    }

    private long BanArcadePublication(long scoreId, long now, int minutes, string reason)
    {
        string uid;
        string name;
        using (var cmd = ContentCommand("SELECT owner_uid,owner_name FROM arcade_scores WHERE id=$p0", scoreId))
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read())
                throw new ArgumentException("not_found");
            uid = row.GetString(0);
            name = row.GetString(1);
        }
        if (ArcadeBanned(uid))
            throw new ArgumentException("already_done");
        return Number("""
            INSERT INTO arcade_bans(score_id,owner_uid,owner_name,reason,created,expires)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5) RETURNING id
            """, scoreId, uid, name, reason, now, minutes == 0 ? 0 : now + minutes * 60L);
    }
}
