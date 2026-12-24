using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private static readonly JsonSerializerOptions BredditModerationJson =
        new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private object ModerateBreddit(SiteRequest req, string moderator, bool control)
    {
        var cursor = Cursor(req.Before);
        switch (req.Action)
        {
            case "br_boards":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT b.position,b.id,b.name,b.hidden,
                            (SELECT COUNT(*) FROM br_threads t WHERE t.board_id=b.id),
                            COALESCE(s.theme,''),COALESCE(s.accent,''),COALESCE(s.banner,''),COALESCE(s.banner_en,'')
                        FROM br_boards b LEFT JOIN br_board_styles s ON s.board_id=b.id
                        WHERE b.position<$p0 ORDER BY b.position DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = 14, board = r.GetString(1), title = r.GetString(2),
                            hidden = r.GetInt64(3) > 0, threads = r.GetInt64(4),
                            theme = r.GetString(5), accent = r.GetString(6), banner = r.GetString(7), banner_en = r.GetString(8),
                        }, cursor),
                };
            case "br_threads" or "br_posts":
                var roots = req.Action == "br_threads";
                return BredditEvidenceRows("""
                        SELECT p.id,t.id,b.id,p.title,p.body,p.created,p.actor_uid,p.actor_name,p.character,
                            COALESCE(a.login,''),COALESCE(p.account_id,0),p.hidden,p.deleted,
                            t.archived,t.closed,t.pinned,t.hidden,b.hidden,
                            (SELECT COALESCE(SUM(1 << slot),0) FROM br_post_photos WHERE post_id=p.id)
                        FROM br_posts p JOIN br_threads t ON t.id=p.thread_id
                        JOIN br_boards b ON b.id=t.board_id LEFT JOIN accounts a ON a.id=p.account_id
                        WHERE p.id<$p0 AND ($p1=0 OR p.id=t.id) AND ($p2=0 OR t.id=$p2)
                            AND ($p3='' OR b.id=$p3)
                        ORDER BY p.id DESC LIMIT 21
                        """, r => new
                        {
                            id = r.GetInt64(0), site = 14, thread_id = r.GetInt64(1), board = r.GetString(2),
                            title = r.GetString(3), text = r.GetString(4), created = r.GetInt64(5),
                            actor_uid = r.GetString(6), actor_name = r.GetString(7), character = r.GetString(8),
                            login = r.GetString(9), account_id = r.GetInt64(10),
                            hidden = r.GetInt64(11) > 0 || r.GetInt64(0) == r.GetInt64(1) && r.GetInt64(16) > 0,
                            deleted = r.GetInt64(12) > 0, archived = r.GetInt64(13) > 0, closed = r.GetInt64(14) > 0,
                            pinned = r.GetInt64(15) > 0, thread_hidden = r.GetInt64(16) > 0,
                            board_hidden = r.GetInt64(17) > 0, photo_mask = r.GetInt32(18),
                        }, cursor, roots, req.Id, req.Board);
            case "br_reports":
                return BredditEvidenceRows("""
                        SELECT c.id,p.id,t.id,b.id,p.title,p.body,c.body,c.actor_uid,c.actor_name,
                            c.created,c.resolved,c.resolution,p.actor_uid,p.actor_name,p.character,COALESCE(a.login,''),
                            COALESCE(p.account_id,0),p.hidden,p.deleted,t.hidden,
                            (SELECT COALESCE(SUM(1 << slot),0) FROM br_post_photos WHERE post_id=p.id)
                        FROM br_cases c JOIN br_posts p ON p.id=c.post_id JOIN br_threads t ON t.id=p.thread_id
                        JOIN br_boards b ON b.id=t.board_id LEFT JOIN accounts a ON a.id=p.account_id
                        WHERE c.id<$p0 ORDER BY c.id DESC LIMIT 21
                        """, r => new
                        {
                            id = r.GetInt64(0), site = 14, post_id = r.GetInt64(1), thread_id = r.GetInt64(2),
                            board = r.GetString(3), title = r.GetString(4), post_text = r.GetString(5),
                            text = r.GetString(6), reporter_uid = r.GetString(7), reporter_name = r.GetString(8),
                            created = r.GetInt64(9), resolved = r.GetInt64(10) > 0, resolution = r.GetString(11),
                            actor_uid = r.GetString(12), actor_name = r.GetString(13), character = r.GetString(14),
                            login = r.GetString(15), account_id = r.GetInt64(16),
                            hidden = r.GetInt64(17) > 0 || r.GetInt64(1) == r.GetInt64(2) && r.GetInt64(19) > 0,
                            deleted = r.GetInt64(18) > 0, photo_mask = r.GetInt32(20),
                        }, cursor);
            case "br_bans":
                var now = Now;
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT id,post_id,target,label,reason,created,expires,lifted FROM publication_bans
                        WHERE site=14 AND id<$p0 ORDER BY id DESC LIMIT 20
                        """, r => new
                        {
                            id = r.GetInt64(0), site = 14, post_id = r.GetInt64(1), target = r.GetString(2),
                            subject = r.GetString(3), text = r.GetString(4), created = r.GetInt64(5), expires = r.GetInt64(6),
                            active = !r.GetBoolean(7) && (r.GetInt64(6) == 0 || r.GetInt64(6) > now),
                        }, cursor),
                };
            case "media_preview" when control && req.Target == "post":
                return new { ok = true, data = Convert.ToBase64String(BredditImage(req, moderate: true)) };
            case "br_board_add" or "br_board_rename" or "br_board_disable" or "br_board_enable" or "br_board_style":
                return InContentTransaction(() => ApplyBredditBoardDecision(req, moderator));
            case "br_hide" or "br_restore" or "br_pin" or "br_unpin" or "br_close" or "br_reopen"
                or "br_ban" or "br_unban" or "br_resolve":
                return InContentTransaction(() => ApplyBredditDecision(req, moderator));
            default:
                throw SiteRequest.Invalid();
        }
    }

    private object BredditEvidenceRows(string sql, Func<SqliteDataReader, object> read, params object[] args)
    {
        // Match the in-game encoder when budgeting heavily escaped text.
        using var cmd = ContentCommand(sql, args);
        using var reader = cmd.ExecuteReader();
        var rows = new List<object>(20);
        var bytes = 0;
        long last = 0;
        while (reader.Read())
        {
            if (rows.Count == 20)
                return new { ok = true, rows, next = last };
            var row = read(reader);
            bytes += JsonSerializer.SerializeToUtf8Bytes(row, BredditModerationJson).Length + 1;
            if (rows.Count > 0 && bytes > 54 * 1024)
                return new { ok = true, rows, next = last };
            last = reader.GetInt64(0);
            rows.Add(row);
        }
        return new { ok = true, rows, next = 0L };
    }

    private object ApplyBredditBoardDecision(SiteRequest req, string moderator)
    {
        var board = req.Board;
        if (board is "search" or "settings" or "moderate" or "collection" or "replies" || board.Length is 0 or > 16 ||
            board.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_')))
            throw SiteRequest.Invalid();

        var reason = req.Body();
        var add = req.Action == "br_board_add";
        if (req.Action == "br_board_style")
        {
            var banner = req.Title.Trim();
            var english = req.Bio.Trim();
            if (req.Target is not ("" or "paper" or "dusk" or "ocean" or "orbit" or "market" or "studio") ||
                req.Kind is not ("" or "amber" or "lagoon" or "violet") ||
                banner.Length > 120 || english.Length > 120 || banner.Any(char.IsControl) || english.Any(char.IsControl))
                throw SiteRequest.Invalid();
            if (Number("SELECT 1 FROM br_boards WHERE id=$p0", board) == 0)
                throw new ArgumentException("not_found");
            ExecuteContent("""
                INSERT INTO br_board_styles VALUES($p0,$p1,$p2,$p3,$p4) ON CONFLICT(board_id) DO UPDATE SET
                    theme=excluded.theme,accent=excluded.accent,banner=excluded.banner,banner_en=excluded.banner_en
                """, board, req.Target, req.Kind, banner, english);
        }
        else if (add || req.Action == "br_board_rename")
        {
            var title = req.Title.Trim();
            if (title.Length is 0 or > 80 || req.Title.Any(char.IsControl))
                throw SiteRequest.Invalid();
            RequireChange(add
                ? ExecuteContent("""
                    INSERT OR IGNORE INTO br_boards(id,name,name_en,position)
                    SELECT $p0,$p1,$p1,COALESCE(MAX(position),0)+1 FROM br_boards
                    """, board, title)
                : ExecuteContent("UPDATE br_boards SET name=$p1,name_en=$p1 WHERE id=$p0 AND name<>$p1", board, title));
            reason = title + " / " + reason;
        }
        else
        {
            var disable = req.Action == "br_board_disable";
            if (disable)
                RequireChange(ExecuteContent("UPDATE br_boards SET hidden=$p1 WHERE id=$p0 AND hidden=0", board, Now));
            else
            {
                RequireChange(ExecuteContent("UPDATE br_boards SET hidden=0 WHERE id=$p0 AND hidden>0", board));
                TrimBredditBoard(board, Now);
            }
        }

        Audit(moderator, req.Action, 14, 0, 0, $"/{board}/ / {reason}");
        return new { ok = true };
    }

    private object ApplyBredditDecision(SiteRequest req, string moderator)
    {
        if (req.Id <= 0)
            throw SiteRequest.Invalid();

        var reason = req.Body();
        var id = req.Id;
        var now = Now;
        long accountId = 0;
        switch (req.Action)
        {
            case "br_hide" or "br_restore":
                SetBredditVisibility(id, req.Action == "br_hide", now);
                break;
            case "br_pin" or "br_unpin" or "br_close" or "br_reopen":
                SetBredditThreadState(req.Action, id, now);
                break;
            case "br_resolve":
                RequireChange(ExecuteContent("""
                    UPDATE br_cases SET resolved=$p1,resolution=$p2 WHERE id=$p0 AND resolved=0
                    """, id, now, reason));
                reason = $"#{Number("SELECT post_id FROM br_cases WHERE id=$p0", id)} / {reason}";
                break;
            case "br_unban":
                RequireChange(ExecuteContent("""
                    UPDATE publication_bans SET lifted=$p1 WHERE site=14 AND id=$p0 AND lifted=0
                    AND (expires=0 OR expires>$p1)
                    """, id, now));
                break;
            case "br_ban":
                (accountId, reason) = BanBredditPoster(req, now, reason);
                break;
            default:
                throw SiteRequest.Invalid();
        }

        Audit(moderator, req.Action, 14, accountId, id, reason);
        return new { ok = true };
    }

    private void SetBredditVisibility(long post, bool hide, long now)
    {
        var thread = Number("""
            SELECT thread_id FROM br_posts WHERE id=$p0 AND ($p1=0 OR deleted=0 OR id=thread_id)
            """, post, hide);
        if (thread == 0)
            throw new ArgumentException("not_found");

        // The root's visibility is the thread hold. A reply hold is independent.
        var value = hide ? now : 0;
        RequireChange(thread == post
            ? ExecuteContent("""
                UPDATE br_threads SET hidden=$p1 WHERE id=$p0 AND (hidden>0)<>($p1>0)
                """, thread, value)
            : ExecuteContent("""
                UPDATE br_posts SET hidden=$p1 WHERE id=$p0 AND (hidden>0)<>($p1>0)
                """, post, value));
        if (thread == post && !hide)
            TrimBredditThreadBoard(thread, now);
    }

    private void SetBredditThreadState(string action, long id, long now)
    {
        var changed = action switch
        {
            "br_pin" => ExecuteContent("""
                UPDATE br_threads SET pinned=$p1 WHERE id=$p0 AND pinned=0 AND archived=0 AND hidden=0
                    AND EXISTS (SELECT 1 FROM br_posts WHERE id=$p0 AND deleted=0)
                """, id, now),
            "br_unpin" => ExecuteContent("UPDATE br_threads SET pinned=0 WHERE id=$p0 AND pinned>0", id),
            "br_close" => ExecuteContent("UPDATE br_threads SET closed=$p1 WHERE id=$p0 AND closed=0 AND archived=0", id, now),
            "br_reopen" => ExecuteContent("UPDATE br_threads SET closed=0 WHERE id=$p0 AND closed>0 AND archived=0", id),
            _ => throw SiteRequest.Invalid(),
        };
        RequireChange(changed);
        if (action == "br_unpin")
            TrimBredditThreadBoard(id, now);
    }

    private void TrimBredditThreadBoard(long id, long now)
    {
        using var cmd = ContentCommand("SELECT board_id FROM br_threads WHERE id=$p0", id);
        if (cmd.ExecuteScalar() is string board)
            TrimBredditBoard(board, now);
    }

    private (long AccountId, string Reason) BanBredditPoster(SiteRequest req, long now, string reason)
    {
        if (req.Target is not ("account" or "player") || req.Minutes is < 0 or > 5256000)
            throw SiteRequest.Invalid();
        using var cmd = ContentCommand("""
            SELECT COALESCE(a.id,0),COALESCE(a.login,''),p.actor_uid
            FROM br_posts p LEFT JOIN accounts a ON a.id=p.account_id AND a.site=14
            WHERE p.id=$p0 AND p.actor_uid<>''
            """, req.Id);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        var accountId = row.GetInt64(0);
        var account = req.Target == "account";
        if (account && accountId == 0)
            throw new ArgumentException("not_found");
        var subject = account ? accountId.ToString(System.Globalization.CultureInfo.InvariantCulture) : row.GetString(2);
        var label = account ? row.GetString(1) : subject;
        row.Close();
        var expiry = req.Minutes == 0 ? 0 : now + req.Minutes * 60L;
        RequireChange(ExecuteContent("""
            INSERT INTO publication_bans(site,post_id,target,subject,label,reason,created,expires)
            SELECT 14,$p0,$p1,$p2,$p3,$p4,$p5,$p6 WHERE NOT EXISTS (
                SELECT 1 FROM publication_bans WHERE site=14 AND target=$p1 AND subject=$p2 AND lifted=0
                AND (expires=0 OR expires>$p5))
            """, req.Id, req.Target, subject, label, reason, now, expiry));
        var ban = Number("SELECT last_insert_rowid()");
        return (account ? accountId : 0, $"#{ban} {req.Target} {label} until {expiry} / {reason}");
    }
}
