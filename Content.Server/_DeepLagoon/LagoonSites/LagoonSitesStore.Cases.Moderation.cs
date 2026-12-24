namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object ModeratorProfiles(long cursor) => new
    {
        ok = true,
        rows = ContentRows("""
            SELECT v.id,a.login,v.account_id,a.owner_uid,v.actor_uid,v.actor_name,v.character,
                v.display,v.bio,v.avatar>0,v.cover>0,v.created,
                COALESCE(p.private,0),v.hidden,v.retired>0
            FROM tw_versions v JOIN accounts a ON v.account_id=a.id
            LEFT JOIN tw_profiles p ON p.account_id=v.account_id
            WHERE a.site=12 AND v.id<$p0 ORDER BY v.id DESC LIMIT 20
            """, r => new
            {
                id = r.GetInt64(0), site = Twinker, login = r.GetString(1), account_id = r.GetInt64(2),
                owner_uid = r.GetString(3), actor_uid = r.GetString(4), actor_name = r.GetString(5),
                character = r.GetString(6), display = r.GetString(7), bio = r.GetString(8),
                avatar = r.GetBoolean(9), cover = r.GetBoolean(10), created = r.GetInt64(11),
                @private = r.GetBoolean(12), hidden = r.GetBoolean(13), retired = r.GetBoolean(14),
            }, cursor),
    };

    private object ModeratorComments(long cursor) => new
    {
        ok = true,
        rows = ContentRows("""
            SELECT c.id,c.post_id,c.reply_id,a.login,c.account_id,a.owner_uid,c.actor_uid,c.actor_name,
                c.character,c.body,c.created,c.hidden,c.deleted>0
            FROM tw_comments c JOIN accounts a ON c.account_id=a.id
            JOIN posts p ON p.id=c.post_id
            WHERE p.site=12 AND c.id<$p0 ORDER BY c.id DESC LIMIT 20
            """, r => new
            {
                id = r.GetInt64(0), site = Twinker, post_id = r.GetInt64(1), reply_id = r.GetInt64(2),
                login = r.GetString(3), account_id = r.GetInt64(4), owner_uid = r.GetString(5),
                actor_uid = r.GetString(6), actor_name = r.GetString(7), character = r.GetString(8),
                text = r.GetString(9), created = r.GetInt64(10), hidden = r.GetBoolean(11),
                deleted = r.GetBoolean(12),
            }, cursor),
    };

    private object ModeratorCases(long cursor) => new
    {
        ok = true,
        rows = ContentRows("""
            SELECT r.id,r.kind,r.item_id,COALESCE(c.post_id,0),a.login,r.actor_uid,r.actor_name,r.body,
                COALESCE(c.body,v.bio,''),COALESCE(subject.login,''),COALESCE(v.display,''),
                COALESCE(v.avatar,0)>0,COALESCE(v.cover,0)>0,r.created,r.resolved>0,r.resolution
            FROM tw_cases r JOIN accounts a ON a.id=r.account_id
            LEFT JOIN tw_comments c ON r.kind='comment' AND c.id=r.item_id
            LEFT JOIN tw_versions v ON r.kind='profile' AND v.id=r.item_id
            LEFT JOIN accounts subject ON subject.id=COALESCE(c.account_id,v.account_id)
            WHERE a.site=12 AND r.id<$p0 ORDER BY r.id DESC LIMIT 20
            """, r => new
            {
                id = r.GetInt64(0), site = Twinker, kind = r.GetString(1), item_id = r.GetInt64(2),
                post_id = r.GetInt64(3), login = r.GetString(4), actor_uid = r.GetString(5),
                actor_name = r.GetString(6), text = r.GetString(7), item_text = r.GetString(8),
                item_login = r.GetString(9), display = r.GetString(10), avatar = r.GetBoolean(11),
                cover = r.GetBoolean(12), created = r.GetInt64(13), resolved = r.GetBoolean(14),
                resolution = r.GetString(15),
            }, cursor),
    };

    private long ChangeCaseVisibility(string kind, long id, bool hide)
    {
        var changed = kind == "comment"
            ? ExecuteContent("UPDATE tw_comments SET hidden=$p0 WHERE id=$p1 AND hidden=$p2 AND deleted=0",
                hide ? 1 : 0, id, hide ? 0 : 1)
            : ExecuteContent("UPDATE tw_versions SET hidden=$p0 WHERE id=$p1 AND hidden=$p2",
                hide ? 1 : 0, id, hide ? 0 : 1);
        RequireChange(changed);
        return kind == "comment"
            ? Number("SELECT account_id FROM tw_comments WHERE id=$p0", id)
            : Number("SELECT account_id FROM tw_versions WHERE id=$p0", id);
    }

    private readonly record struct ModerationAuthor(long AccountId, string Uid, string Login, long PostId);

    private ModerationAuthor FindModerationAuthor(string kind, long id)
    {
        var sql = kind switch
        {
            "comment" => """
                SELECT c.account_id,c.actor_uid,a.login,c.post_id
                FROM tw_comments c JOIN accounts a ON a.id=c.account_id
                JOIN posts p ON p.id=c.post_id WHERE p.site=12 AND c.id=$p0
                """,
            "profile" => """
                SELECT v.account_id,v.actor_uid,a.login,0
                FROM tw_versions v JOIN accounts a ON a.id=v.account_id WHERE a.site=12 AND v.id=$p0
                """,
            "post" => """
                SELECT p.account_id,p.actor_uid,a.login,p.id
                FROM posts p JOIN accounts a ON a.id=p.account_id WHERE p.site=12 AND p.id=$p0
                """,
            _ => throw SiteRequest.Invalid(),
        };
        using var cmd = ContentCommand(sql, id);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            throw new ArgumentException("not_found");

        return new ModerationAuthor(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3));
    }

    private (long AccountId, string Reason) ApplyPublicationBan(SiteRequest req, long now, string reason)
    {
        if (req.Target is not ("account" or "player") || req.Minutes is < 0 or > 5256000)
            throw SiteRequest.Invalid();

        var kind = req.Action switch { "ban_comment" => "comment", "ban_profile" => "profile", _ => "post" };
        var author = FindModerationAuthor(kind, req.Id);
        var subject = req.Target == "account" ? author.AccountId.ToString() : author.Uid;
        var label = req.Target == "account" ? author.Login : subject;
        var expiry = req.Minutes == 0 ? 0 : now + req.Minutes * 60L;
        RequireChange(ExecuteContent("""
            INSERT INTO publication_bans(site,post_id,target,subject,label,reason,created,expires)
            SELECT 12,$p0,$p1,$p2,$p3,$p4,$p5,$p6 WHERE NOT EXISTS (
                SELECT 1 FROM publication_bans WHERE site=12 AND target=$p1 AND subject=$p2
                AND lifted=0 AND (expires=0 OR expires>$p5))
            """, author.PostId, req.Target, subject, label, reason, now, expiry));
        var id = Number("SELECT last_insert_rowid()");
        if (kind != "post")
            ExecuteContent("INSERT INTO tw_ban_sources(ban_id,kind,item_id) VALUES ($p0,$p1,$p2)", id, kind, req.Id);

        return (author.AccountId, $"#{id} {kind} {req.Target} {label} until {expiry} / {reason}");
    }
}
