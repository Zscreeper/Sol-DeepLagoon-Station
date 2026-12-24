namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    // All public identifiers are derived from a row in this database.
    // In particular a moderator cannot substitute an unrelated SS14 player.
    public object Moderate(SiteRequest req, string moderator, bool control)
    {
        if (control)
        {
            switch (req.Action)
            {
                case "accounts":
                    return FindAccounts(req.Site, req.Query, req.Before);
                case "media_preview" when req.Site is not (14 or 15 or 16):
                    return AdminImage(req);
                case "reset":
                    if (req.Id <= 0)
                        throw SiteRequest.Invalid();
                    if (req.Site is 14 or 15 && Number("SELECT 1 FROM accounts WHERE id=$p0 AND site=$p1", req.Id, req.Site) == 0)
                        throw new ArgumentException("account_not_found");
                    return new { ok = true, code = IssueReset(req.Id, moderator) };
                case "editors":
                    return new
                    {
                        ok = true,
                        rows = ContentRows("SELECT id,uid,created FROM news_editors WHERE id<$p0 ORDER BY id DESC LIMIT 20",
                            r => new { id = r.GetInt64(0), uid = r.GetString(1), created = r.GetInt64(2) }, Cursor(req.Before)),
                    };
                case "grant_editor" or "remove_editor":
                    if (!Guid.TryParseExact(req.Uid, "D", out var guid) || guid == Guid.Empty)
                        throw SiteRequest.Invalid();
                    return InContentTransaction(() =>
                    {
                        var uid = guid.ToString();
                        var changed = req.Action == "grant_editor"
                            ? ExecuteContent("INSERT OR IGNORE INTO news_editors(uid,created) VALUES ($p0,$p1)", uid, Now)
                            : ExecuteContent("DELETE FROM news_editors WHERE uid=$p0", uid);
                        RequireChange(changed);
                        Audit(moderator, req.Action, 16, 0, 0, uid + " / " + req.Body());
                        return new { ok = true };
                    });
            }
        }

        if (req.Action == "journal")
            return Journal(control || req.Site is 14 or 15 or 16 ? req.Site : 0, req.Query, req.Before);
        if (req.Site == 14)
            return ModerateBreddit(req, moderator, control);
        if (req.Site == 15)
            return ModerateDLChat(req, moderator, control);
        if (req.Site == 16)
            return ModerateNews(req, moderator, control);
        if (req.Site != Twinker && !(control && req.Site == 0))
            throw SiteRequest.Invalid();

        var cursor = Cursor(req.Before);
        switch (req.Action)
        {
            case "profiles":
                return ModeratorProfiles(cursor);
            case "comments":
                return ModeratorComments(cursor);
            case "cases":
                return ModeratorCases(cursor);
            case "posts":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT p.id,a.login,p.account_id,a.owner_uid,p.actor_uid,p.actor_name,p.character,
                            p.body,p.created,p.hidden,p.deleted>0,COALESCE(f.private,0),
                            (SELECT COUNT(*) FROM tw_post_photos WHERE post_id=p.id)
                        FROM posts p JOIN accounts a ON p.account_id=a.id
                        LEFT JOIN tw_profiles f ON f.account_id=p.account_id
                        WHERE p.site=12 AND p.id<$p0 ORDER BY p.id DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = Twinker, login = r.GetString(1), account_id = r.GetInt64(2),
                            owner_uid = r.GetString(3), actor_uid = r.GetString(4), actor_name = r.GetString(5),
                            character = r.GetString(6), text = r.GetString(7), created = r.GetInt64(8),
                            hidden = r.GetBoolean(9), deleted = r.GetBoolean(10),
                            @private = r.GetBoolean(11), photos = r.GetInt64(12),
                        }, cursor),
                };
            case "reports":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT r.id,r.post_id,a.login,r.actor_uid,r.actor_name,r.body,p.body,r.created,r.resolved>0,r.resolution,
                            (SELECT COUNT(*) FROM tw_post_photos WHERE post_id=p.id)
                        FROM reports r JOIN posts p ON p.id=r.post_id JOIN accounts a ON a.id=r.account_id
                        WHERE p.site=12 AND r.id<$p0 ORDER BY r.id DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = Twinker, post_id = r.GetInt64(1), login = r.GetString(2),
                            actor_uid = r.GetString(3), actor_name = r.GetString(4), text = r.GetString(5),
                            post_text = r.GetString(6), created = r.GetInt64(7), resolved = r.GetBoolean(8),
                            resolution = r.GetString(9), photos = r.GetInt64(10),
                        }, cursor),
                };
            case "bans":
                var now = Now;
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT b.id,b.post_id,b.target,b.label,b.reason,b.created,b.expires,b.lifted,
                            COALESCE(s.kind,'post'),COALESCE(s.item_id,b.post_id)
                        FROM publication_bans b LEFT JOIN tw_ban_sources s ON s.ban_id=b.id
                        WHERE b.site=12 AND b.id<$p0 ORDER BY b.id DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = Twinker, post_id = r.GetInt64(1), target = r.GetString(2),
                            subject = r.GetString(3), text = r.GetString(4), created = r.GetInt64(5), expires = r.GetInt64(6),
                            active = !r.GetBoolean(7) && (r.GetInt64(6) == 0 || r.GetInt64(6) > now),
                            kind = r.GetString(8), item_id = r.GetInt64(9),
                        }, cursor),
                };
            case "hide" or "restore" or "resolve" or "ban" or "unban"
                or "hide_comment" or "restore_comment" or "ban_comment"
                or "hide_profile" or "restore_profile" or "ban_profile" or "resolve_case":
                return InContentTransaction(() => ApplyDecision(req, moderator));
            default:
                throw SiteRequest.Invalid();
        }
    }

    private static void RequireChange(int count)
    {
        if (count != 1)
            throw new ArgumentException("already_done");
    }

    private object ApplyDecision(SiteRequest req, string moderator)
    {
        if (req.Id <= 0)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        var now = Now;
        var id = req.Id;
        long accountId = 0;
        switch (req.Action)
        {
            case "hide" or "restore":
                var hide = req.Action == "hide";
                RequireChange(ExecuteContent("""
                    UPDATE posts SET hidden=$p0 WHERE site=12 AND id=$p1 AND hidden=$p2 AND deleted=0
                    """, hide ? 1 : 0, id, hide ? 0 : 1));
                accountId = Number("SELECT account_id FROM posts WHERE id=$p0", id);
                break;
            case "hide_comment" or "restore_comment":
                accountId = ChangeCaseVisibility("comment", id, req.Action == "hide_comment");
                break;
            case "hide_profile" or "restore_profile":
                accountId = ChangeCaseVisibility("profile", id, req.Action == "hide_profile");
                break;
            case "resolve":
                RequireChange(ExecuteContent("""
                    UPDATE reports SET resolved=$p0,resolution=$p1 WHERE id=$p2 AND resolved=0
                    """, now, reason, id));
                break;
            case "resolve_case":
                RequireChange(ExecuteContent("""
                    UPDATE tw_cases SET resolved=$p0,resolution=$p1 WHERE id=$p2 AND resolved=0
                    """, now, reason, id));
                accountId = Number("SELECT account_id FROM tw_cases WHERE id=$p0", id);
                break;
            case "unban":
                RequireChange(ExecuteContent("""
                    UPDATE publication_bans SET lifted=$p0 WHERE site=12 AND id=$p1 AND lifted=0
                    AND (expires=0 OR expires>$p0)
                    """, now, id));
                break;
            case "ban" or "ban_comment" or "ban_profile":
                (accountId, reason) = ApplyPublicationBan(req, now, reason);
                break;
            default:
                throw SiteRequest.Invalid();
        }
        Audit(moderator, req.Action, Twinker, accountId, id, reason);
        return new { ok = true };
    }
}
