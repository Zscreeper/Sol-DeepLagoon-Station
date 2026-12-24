using System.Globalization;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object ApplyDLChatDecision(SiteRequest req, string moderator)
    {
        if (req.Id <= 0)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        var now = Now;
        var id = req.Id;
        long accountId = 0;
        switch (req.Action)
        {
            case "dc_hide" or "dc_restore":
                SetDLChatModeration("message", id, req.Action == "dc_hide" ? now : 0, true);
                break;
            case "dc_close" or "dc_reopen":
                SetDLChatModeration("closed", id, req.Action == "dc_close" ? now : 0, true);
                break;
            case "dc_hide_style" or "dc_restore_style":
                if (req.Target is not ("profile" or "community"))
                    throw SiteRequest.Invalid();
                SetDLChatModeration(req.Target, id, req.Action == "dc_hide_style" ? now : 0, true);
                reason = req.Target + " / " + reason;
                break;
            case "dc_hide_case" or "dc_restore_case" or "dc_close_case" or "dc_reopen_case":
                var (kind, item) = DLChatCaseTarget(id);
                var close = req.Action is "dc_close_case" or "dc_reopen_case";
                if (close && kind != "community")
                    throw SiteRequest.Invalid();
                var apply = req.Action is "dc_hide_case" or "dc_close_case";
                SetDLChatModeration(close ? "closed" : kind, item, apply ? now : 0, false);
                reason = $"{kind} #{item} / {reason}";
                break;
            case "dc_resolve":
                RequireChange(ExecuteContent("""
                    UPDATE dl_cases SET resolved=$p1,resolution=$p2 WHERE id=$p0 AND resolved=0
                    """, id, now, reason));
                break;
            case "dc_ban":
                (accountId, reason) = BanDLChatWriter(req, now, reason);
                break;
            case "dc_unban":
                RequireChange(ExecuteContent("""
                    UPDATE publication_bans SET lifted=$p1 WHERE site=15 AND id=$p0 AND lifted=0
                    AND (expires=0 OR expires>$p1)
                    """, id, now));
                break;
            default:
                throw SiteRequest.Invalid();
        }
        Audit(moderator, req.Action, 15, accountId, id, reason);
        return new { ok = true };
    }

    private (string Kind, long Item) DLChatCaseTarget(long id)
    {
        using var cmd = ContentCommand("SELECT kind,item_id FROM dl_cases WHERE id=$p0", id);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        return (row.GetString(0), row.GetInt64(1));
    }

    private void SetDLChatModeration(string kind, long id, long value, bool publicOnly)
    {
        var changed = kind switch
        {
            "message" => ExecuteContent($"""
                UPDATE dl_messages AS m SET moderated=$p1 WHERE id=$p0 AND deleted=0 AND (moderated>0)<>($p1>0)
                AND ($p2=0 OR EXISTS (SELECT 1 FROM dl_chats c WHERE c.id=m.chat_id AND ({DLChatModerationPublic})))
                """, id, value, publicOnly),
            "community" => ExecuteContent($"""
                UPDATE dl_chats AS c SET appearance_hidden=$p1
                WHERE id=$p0 AND kind IN ('group','channel') AND deleted=0 AND (appearance_hidden>0)<>($p1>0)
                AND ($p2=0 OR ({DLChatModerationPublic}))
                """, id, value, publicOnly),
            "closed" => ExecuteContent($"""
                UPDATE dl_chats AS c SET moderated=$p1
                WHERE id=$p0 AND kind IN ('group','channel') AND deleted=0 AND (moderated>0)<>($p1>0)
                AND ($p2=0 OR ({DLChatModerationPublic}))
                """, id, value, publicOnly),
            "profile" => ExecuteContent("""
                UPDATE dl_profiles AS p SET appearance_hidden=$p1
                WHERE account_id=$p0 AND (appearance_hidden>0)<>($p1>0)
                AND EXISTS (SELECT 1 FROM accounts a WHERE a.id=p.account_id AND a.site=15)
                """, id, value),
            _ => throw SiteRequest.Invalid(),
        };
        RequireChange(changed);
    }

    private (long AccountId, string Reason) BanDLChatWriter(SiteRequest req, long now, string reason)
    {
        if (req.Target is not ("account" or "player") || req.Minutes is < 0 or > 5256000)
            throw SiteRequest.Invalid();
        var sql = req.Kind switch
        {
            "post" => $"""
                SELECT m.account_id,m.actor_uid FROM dl_messages m JOIN dl_chats c ON c.id=m.chat_id
                WHERE m.id=$p0 AND m.deleted=0 AND ({DLChatModerationPublic})
                """,
            "community" => $"""
                SELECT COALESCE(NULLIF(c.actor_account,0),c.owner_id),c.actor_uid
                FROM dl_chats c WHERE c.id=$p0 AND ({DLChatModerationPublic})
                """,
            "profile" => """
                SELECT a.id,COALESCE(p.actor_uid,'') FROM accounts a LEFT JOIN dl_profiles p ON a.id=p.account_id
                WHERE a.id=$p0 AND a.site=15 AND a.password_hash IS NOT NULL
                """,
            "case" => "SELECT author_account,actor_uid FROM dl_case_items WHERE case_id=$p0 AND role='target'",
            _ => throw SiteRequest.Invalid(),
        };

        using var cmd = ContentCommand(sql, req.Id);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        var accountId = row.GetInt64(0);
        var uid = row.GetString(1);
        row.Close();

        var account = req.Target == "account";
        var label = uid;
        var subject = uid;
        if (account)
        {
            using var login = ContentCommand("SELECT login FROM accounts WHERE id=$p0 AND site=15", accountId);
            label = login.ExecuteScalar() as string ?? throw new ArgumentException("not_found");
            subject = accountId.ToString(CultureInfo.InvariantCulture);
        }
        else if (!Guid.TryParseExact(uid, "D", out var guid) || guid == Guid.Empty)
        {
            throw new ArgumentException("not_found");
        }
        else
        {
            subject = guid.ToString();
            label = subject;
        }

        var expiry = req.Minutes == 0 ? 0 : now + req.Minutes * 60L;
        RequireChange(ExecuteContent("""
            INSERT INTO publication_bans(site,post_id,target,subject,label,reason,created,expires)
            SELECT 15,$p0,$p1,$p2,$p3,$p4,$p5,$p6 WHERE NOT EXISTS (
                SELECT 1 FROM publication_bans WHERE site=15 AND target=$p1 AND subject=$p2 AND lifted=0
                AND (expires=0 OR expires>$p5))
            """, req.Id, req.Target, subject, label, reason, now, expiry));
        var ban = Number("SELECT last_insert_rowid()");
        ExecuteContent("INSERT INTO dl_ban_sources(ban_id,kind) VALUES($p0,$p1)", ban, req.Kind);
        return (account ? accountId : 0, $"#{ban} {req.Kind} #{req.Id} {req.Target} {label} until {expiry} / {reason}");
    }
}
