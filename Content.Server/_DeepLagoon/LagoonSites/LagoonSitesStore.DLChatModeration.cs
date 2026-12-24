using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const string DLChatModerationPublic = "c.public=1 AND c.kind IN ('group','channel') AND c.deleted=0";
    private static readonly JsonSerializerOptions DLChatModerationJson =
        new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private object ModerateDLChat(SiteRequest req, string moderator, bool control)
    {
        var cursor = Cursor(req.Before);
        switch (req.Action)
        {
            case "dc_public":
                return DLChatModerationPage($"""
                        SELECT c.id,c.title,c.bio,c.kind,c.created,c.moderated,c.appearance_hidden,c.avatar>0,
                            COALESCE(NULLIF(c.actor_account,0),c.owner_id),COALESCE(a.login,''),c.actor_uid,c.actor_name
                        FROM dl_chats c LEFT JOIN accounts a ON a.site=15 AND a.id=COALESCE(NULLIF(c.actor_account,0),c.owner_id)
                        WHERE ({DLChatModerationPublic}) AND c.id<$p0 ORDER BY c.id DESC LIMIT 21
                        """, r => new
                        {
                            id = r.GetInt64(0), site = 15, title = r.GetString(1), text = r.GetString(2),
                            kind = r.GetString(3), created = r.GetInt64(4), closed = r.GetInt64(5) > 0,
                            hidden = r.GetInt64(6) > 0, photo_mask = r.GetBoolean(7) ? 1 : 0,
                            account_id = r.GetInt64(8), login = r.GetString(9), actor_uid = r.GetString(10),
                            actor_name = r.GetString(11),
                        }, 20, cursor);
            case "dc_profiles":
                return DLChatModerationPage("""
                        SELECT a.id,COALESCE(p.display,a.login),COALESCE(p.bio,''),a.created,
                            COALESCE(p.appearance_hidden,0),COALESCE(p.avatar,0)>0,a.login,
                            COALESCE(p.actor_uid,''),COALESCE(p.actor_name,'')
                        FROM accounts a LEFT JOIN dl_profiles p ON p.account_id=a.id
                        WHERE a.site=15 AND a.password_hash IS NOT NULL AND a.id<$p0 ORDER BY a.id DESC LIMIT 21
                        """, r => new
                        {
                            id = r.GetInt64(0), site = 15, title = r.GetString(1), text = r.GetString(2), created = r.GetInt64(3),
                            hidden = r.GetInt64(4) > 0, photo_mask = r.GetBoolean(5) ? 1 : 0,
                            login = r.GetString(6), actor_uid = r.GetString(7), actor_name = r.GetString(8),
                            account_id = r.GetInt64(0),
                        }, 20, cursor);
            case "dc_posts":
                return DLChatModerationPage($"""
                    SELECT m.id,c.id,c.title,m.body,m.created,m.edited,m.moderated,
                        m.account_id,COALESCE(a.login,''),m.actor_uid,m.actor_name,
                        (SELECT COALESCE(SUM(1 << slot),0) FROM dl_message_photos WHERE message_id=m.id)
                    FROM dl_messages m JOIN dl_chats c ON c.id=m.chat_id
                    LEFT JOIN accounts a ON a.site=15 AND a.id=m.account_id
                    WHERE m.id<$p0 AND m.deleted=0 AND ({DLChatModerationPublic}) AND ($p1=0 OR c.id=$p1)
                    ORDER BY m.id DESC LIMIT 21
                    """, r => new
                    {
                        id = r.GetInt64(0), site = 15, chat_id = r.GetInt64(1), title = r.GetString(2),
                        text = r.GetString(3), created = r.GetInt64(4), edited = r.GetInt64(5), hidden = r.GetInt64(6) > 0,
                        account_id = r.GetInt64(7), login = r.GetString(8), actor_uid = r.GetString(9),
                        actor_name = r.GetString(10), photo_mask = r.GetInt32(11),
                    }, 20, cursor, req.Id);
            case "dc_reports":
                return DLChatReports(cursor);
            case "dc_evidence":
                return ReadDLChatEvidence(req, moderator);
            case "dc_bans":
                var now = Now;
                return DLChatModerationPage("""
                        SELECT b.id,b.post_id,b.target,b.label,b.reason,b.created,b.expires,b.lifted,s.kind
                        FROM publication_bans b JOIN dl_ban_sources s ON s.ban_id=b.id
                        WHERE b.site=15 AND b.id<$p0 ORDER BY b.id DESC LIMIT 21
                        """, r => new
                        {
                            id = r.GetInt64(0), site = 15, item_id = r.GetInt64(1), target = r.GetString(2),
                            subject = r.GetString(3), text = r.GetString(4), created = r.GetInt64(5), expires = r.GetInt64(6),
                            active = !r.GetBoolean(7) && (r.GetInt64(6) == 0 || r.GetInt64(6) > now),
                            kind = r.GetString(8),
                        }, 20, cursor);
            case "media_preview" when control:
                return new { ok = true, data = Convert.ToBase64String(DLChatModeratorImage(req, moderator)) };
            case "dc_hide" or "dc_restore" or "dc_close" or "dc_reopen" or "dc_hide_style" or "dc_restore_style"
                or "dc_hide_case" or "dc_restore_case" or "dc_close_case" or "dc_reopen_case"
                or "dc_ban" or "dc_unban" or "dc_resolve":
                return InContentTransaction(() => ApplyDLChatDecision(req, moderator));
            default:
                throw SiteRequest.Invalid();
        }
    }

    private object DLChatReports(long cursor) => DLChatModerationPage("""
        SELECT k.id,k.kind,k.item_id,k.reporter_account,k.reporter_uid,k.reporter_name,k.reason,
            k.created,k.resolved,k.resolution,i.author_account,i.actor_uid,i.actor_name,i.login,
            CASE k.kind WHEN 'message' THEN COALESCE(m.moderated,0)
                WHEN 'profile' THEN COALESCE(p.appearance_hidden,0) ELSE COALESCE(c.appearance_hidden,0) END,
            COALESCE(c.moderated,0),
            CASE k.kind WHEN 'message' THEN m.id IS NOT NULL AND m.deleted=0
                WHEN 'profile' THEN p.account_id IS NOT NULL ELSE c.id IS NOT NULL AND c.deleted=0 END
        FROM dl_cases k JOIN dl_case_items i ON i.case_id=k.id AND i.role='target'
        LEFT JOIN dl_messages m ON k.kind='message' AND m.id=k.item_id
        LEFT JOIN dl_profiles p ON k.kind='profile' AND p.account_id=k.item_id
        LEFT JOIN dl_chats c ON k.kind='community' AND c.id=k.item_id
        WHERE k.id<$p0 ORDER BY k.id DESC LIMIT 21
        """, r => new
        {
            id = r.GetInt64(0), site = 15, kind = r.GetString(1), item_id = r.GetInt64(2),
            reporter_account = r.GetInt64(3), reporter_uid = r.GetString(4), reporter_name = r.GetString(5),
            text = r.GetString(6), created = r.GetInt64(7), resolved = r.GetInt64(8) > 0, resolution = r.GetString(9),
            account_id = r.GetInt64(10), actor_uid = r.GetString(11), actor_name = r.GetString(12), login = r.GetString(13),
            hidden = r.GetInt64(14) > 0, closed = r.GetInt64(15) > 0, available = r.GetBoolean(16),
        }, 20, cursor);

    private object ReadDLChatEvidence(SiteRequest req, string moderator)
    {
        if (req.Id <= 0 || Number("SELECT 1 FROM dl_cases WHERE id=$p0", req.Id) == 0)
            throw new ArgumentException("not_found");
        var result = DLChatModerationPage("""
            SELECT i.id,i.case_id,i.item_id,i.role,i.author_account,i.actor_uid,i.actor_name,i.login,i.title,i.body,
                i.created,i.edited,
                (SELECT COALESCE(SUM(1 << slot),0) FROM dl_case_photos WHERE item_id=i.id)
            FROM dl_case_items i WHERE i.case_id=$p0 AND i.id<$p1 ORDER BY i.id DESC LIMIT 2
            """, r => new
            {
                id = r.GetInt64(0), site = 15, case_id = r.GetInt64(1), item_id = r.GetInt64(2), role = r.GetString(3),
                account_id = r.GetInt64(4), actor_uid = r.GetString(5), actor_name = r.GetString(6), login = r.GetString(7),
                title = r.GetString(8), text = r.GetString(9), created = r.GetInt64(10), edited = r.GetInt64(11),
                photo_mask = r.GetInt32(12),
            }, 1, req.Id, Cursor(req.Before));
        Audit(moderator, "dc_evidence_read", 15, 0, req.Id, req.Before == 0 ? "" : $"before #{req.Before}");
        return result;
    }

    private object DLChatModerationPage(string sql, Func<SqliteDataReader, object> read, int limit, params object[] args)
    {
        using var cmd = ContentCommand(sql, args);
        using var reader = cmd.ExecuteReader();
        var rows = new List<object>(limit);
        var bytes = 0;
        long last = 0;
        while (reader.Read())
        {
            if (rows.Count == limit)
                return new { ok = true, rows, next = last };
            var row = read(reader);
            bytes += JsonSerializer.SerializeToUtf8Bytes(row, DLChatModerationJson).Length + 1;
            if (rows.Count > 0 && bytes > 54 * 1024)
                return new { ok = true, rows, next = last };
            last = reader.GetInt64(0);
            rows.Add(row);
        }
        return new { ok = true, rows, next = 0L };
    }

    public byte[] DLChatModeratorImage(SiteRequest req, string moderator)
    {
        if (req.Site != 15 || req.Id <= 0 || req.Slot is < 0 or > 3)
            throw SiteRequest.Invalid();
        var column = req.Preview ? "m.thumbnail" : "m.original";
        if (req.Target == "evidence")
        {
            if (req.ReplyId <= 0)
                throw SiteRequest.Invalid();
            using var evidence = ContentCommand($"""
                SELECT {column} FROM dl_case_photos p JOIN dl_case_items i ON i.id=p.item_id
                JOIN dl_media m ON m.id=p.media_id
                WHERE i.case_id=$p0 AND i.id=$p1 AND p.slot=$p2
                """, req.Id, req.ReplyId, req.Slot);
            var image = evidence.ExecuteScalar() as byte[] ?? throw new ArgumentException("not_found");
            Audit(moderator, "dc_evidence_photo", 15, 0, req.Id, $"#{req.ReplyId}/{req.Slot}");
            return image;
        }

        if (req.ReplyId != 0 || req.Target != "post" && req.Slot != 0)
            throw SiteRequest.Invalid();
        var sql = req.Target switch
        {
            "post" => $"""
                SELECT {column} FROM dl_message_photos p JOIN dl_messages v ON v.id=p.message_id
                JOIN dl_chats c ON c.id=v.chat_id JOIN dl_media m ON m.id=p.media_id
                WHERE v.id=$p0 AND p.slot=$p1 AND v.deleted=0 AND ({DLChatModerationPublic})
                """,
            "avatar" => $"""
                SELECT {column} FROM dl_chats c JOIN dl_media m ON m.id=c.avatar
                WHERE c.id=$p0 AND ({DLChatModerationPublic})
                """,
            "profile" => $"""
                SELECT {column} FROM dl_profiles p JOIN dl_media m ON m.id=p.avatar JOIN accounts a ON a.id=p.account_id
                WHERE p.account_id=$p0 AND a.site=15 AND a.password_hash IS NOT NULL
                """,
            _ => throw SiteRequest.Invalid(),
        };
        using var cmd = req.Target == "post" ? ContentCommand(sql, req.Id, req.Slot) : ContentCommand(sql, req.Id);
        return cmd.ExecuteScalar() as byte[] ?? throw new ArgumentException("not_found");
    }
}
