using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int DLChatPage = 20;
    private const long DLChatPinnedCursor = 1L << 52;
    private static readonly JsonSerializerOptions DLChatJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const int DLChatReadBudget = 44 * 1024;
    private const string DLChatMessageVisible = """
        m.deleted=0 AND m.moderated=0 AND m.id>a.visible_after
        AND NOT EXISTS (SELECT 1 FROM dl_hidden_messages h WHERE h.message_id=m.id AND h.account_id=a.account_id)
        """;
    private const string DLChatThreadVisible = """
        (m.comment_root=0 OR EXISTS (SELECT 1 FROM dl_messages r WHERE r.id=m.comment_root AND r.chat_id=m.chat_id
            AND r.id>a.visible_after AND r.deleted=0 AND r.moderated=0 AND NOT EXISTS (
                SELECT 1 FROM dl_hidden_messages h WHERE h.message_id=r.id AND h.account_id=a.account_id)))
        """;
    private const string DLChatDisplay = "COALESCE(NULLIF(CASE WHEN p.appearance_hidden=0 THEN p.display ELSE '' END,''),u.login)";

    private sealed record DLProfile(long id, string login, string display, string bio, long avatar, bool blocked)
    {
        public object? style { get; init; }
        public object? business { get; init; }
    }

    private object DLChatProfile(long id, long viewer)
    {
        var profile = ContentRows($"""
            SELECT u.id,u.login,{DLChatDisplay},
                COALESCE(CASE WHEN p.appearance_hidden=0 THEN p.bio ELSE '' END,''),
                COALESCE(p.appearance_hidden=0 AND p.avatar>0,0),
                EXISTS(SELECT 1 FROM dl_blocks WHERE account_id=$p1 AND target_id=u.id)
            FROM accounts u LEFT JOIN dl_profiles p ON p.account_id=u.id
            WHERE u.id=$p0 AND u.site=15 AND u.password_hash IS NOT NULL
            """, ReadDLProfile, id, viewer).SingleOrDefault() ?? throw new ArgumentException("not_found");
        return ((DLProfile) profile) with { style = ReadDLChatStyle(id, viewer), business = ReadDLBusinessCard(id, viewer) };
    }

    private static DLProfile ReadDLProfile(SqliteDataReader row) => new(row.GetInt64(0), row.GetString(1),
        row.GetString(2), row.GetString(3), row.GetInt64(4), row.GetBoolean(5));

    private object SaveDLChatProfile(SiteRequest req, long account, SiteActor actor, string uid, long now,
        TwinkerPhoto[] photos, DLChatChanges changes)
    {
        if (photos.Length > 1)
            throw SiteRequest.Invalid();
        RequireDLChatPublication(uid, account, now);
        var display = DLChatText(req.Display, 96, multiLine: false);
        var bio = DLChatText(req.Bio, 600);
        var avatar = photos.Length == 1 ? SaveDLChatPhoto(photos[0]) : req.Target == "remove" ? 0 : -1;
        ExecuteContent("""
            INSERT INTO dl_profiles(account_id,display,bio,avatar,actor_uid,actor_name)
            VALUES($p0,$p1,$p2,MAX($p3,0),$p4,$p5)
            ON CONFLICT(account_id) DO UPDATE SET display=excluded.display,bio=excluded.bio,
                avatar=CASE WHEN $p3<0 THEN dl_profiles.avatar ELSE $p3 END,
                actor_uid=excluded.actor_uid,actor_name=excluded.actor_name
            """, account, display, bio, avatar, uid, LimitActorText(actor.Name));
        TouchDLChatProfileReaders(account, changes);
        return new { ok = true, profile = DLChatProfile(account, account) };
    }

    private void TouchDLChatProfileReaders(long account, DLChatChanges changes)
    {
        changes.Accounts.Add(account);
        foreach (var member in ContentRows("""
                     SELECT DISTINCT other.account_id FROM dl_members mine JOIN dl_members other ON other.chat_id=mine.chat_id
                     WHERE mine.account_id=$p0 AND mine.left_at=0 AND mine.banned=0 AND other.left_at=0 AND other.banned=0
                     """, row => row.GetInt64(0), account))
            changes.Accounts.Add((long) member);
        changes.Invalidate = true;
    }

    private const string DLChatCardFrom = """
        FROM dl_chats c
        LEFT JOIN dl_members a ON a.chat_id=c.id AND a.account_id=$p0 AND a.left_at=0 AND a.banned=0
        LEFT JOIN dl_directs d ON d.chat_id=c.id
        LEFT JOIN accounts u ON u.id=CASE WHEN d.first_id=$p0 THEN d.second_id ELSE d.first_id END
        LEFT JOIN dl_profiles p ON p.account_id=u.id
        LEFT JOIN dl_styles s ON s.account_id=u.id
        LEFT JOIN plus_access x ON x.uid=u.owner_uid AND x.until>CAST(strftime('%s','now') AS INTEGER)
        LEFT JOIN dl_members peer ON peer.chat_id=c.id AND peer.account_id=u.id
        """;

    private const string DLChatPeerBlocked = """
        EXISTS(SELECT 1 FROM dl_blocks WHERE (account_id=$p0 AND target_id=u.id) OR (account_id=u.id AND target_id=$p0))
        """;

    private const string DLChatCardColumns = $"""
        c.id,c.kind,CASE WHEN c.kind='direct' THEN {DLChatDisplay} WHEN c.kind='saved' THEN ''
            WHEN c.appearance_hidden>0 THEN '' ELSE c.title END,
        CASE WHEN c.appearance_hidden=0 THEN c.bio ELSE '' END,
        CASE WHEN c.kind='direct' AND p.appearance_hidden=0 THEN p.avatar>0
            WHEN c.kind='direct' OR c.appearance_hidden>0 THEN 0 ELSE c.avatar>0 END,
        c.public,c.owner_id,c.kind IN ('group','channel') AND COALESCE(c.owner_id=$p0 OR a.role>0,0),
        COALESCE(a.muted,0),COALESCE(a.pinned,0),
        COALESCE(a.favorite,0),
        (SELECT COUNT(*) FROM dl_messages m WHERE m.chat_id=c.id AND m.comment_root=0 AND m.account_id<>$p0
            AND m.id>a.read_id AND {DLChatMessageVisible}),
        COALESCE(a.read_id,0),COALESCE(u.id,0),
        CASE WHEN {DLChatPeerBlocked} THEN 0 ELSE COALESCE(peer.read_id,0) END,
        {DLChatPeerBlocked},
        CASE WHEN a.account_id IS NOT NULL AND EXISTS (SELECT 1 FROM dl_messages m
            WHERE m.id=c.pin AND {DLChatMessageVisible}) THEN c.pin ELSE 0 END,
        COALESCE((SELECT m.id FROM dl_messages m WHERE m.chat_id=c.id AND m.comment_root=0 AND {DLChatMessageVisible}
            ORDER BY m.id DESC LIMIT 1),0),
        a.account_id IS NOT NULL,c.activity,COALESCE(u.login,''),
        COALESCE((SELECT substr(m.body,1,120) FROM dl_messages m WHERE m.chat_id=c.id AND m.comment_root=0
            AND {DLChatMessageVisible} ORDER BY m.id DESC LIMIT 1),''),
        CASE WHEN c.kind='direct' AND COALESCE(p.appearance_hidden,0)=0 AND x.tier>=1 AND NOT {DLChatPeerBlocked}
            THEN COALESCE(s.status,'') ELSE '' END,
        COALESCE(c.kind='direct' AND p.appearance_hidden=0 AND p.avatar>0 AND x.tier>=3 AND s.animation>0
            AND NOT {DLChatPeerBlocked},0),
        CASE WHEN c.kind='direct' AND COALESCE(p.appearance_hidden,0)=0 AND x.tier>=1 AND NOT {DLChatPeerBlocked}
            AND (x.tier>=3 OR s.color<>'aurora') THEN COALESCE(s.color,'') ELSE '' END
        """;

    private sealed record DLChatCard(long id, string kind, string title, string bio, long avatar, bool @public,
        long owner_id, bool admin, bool muted, bool pinned, bool favorite, long unread, long read_id,
        long peer_id, long peer_read, bool blocked, long pin, long last_message, bool joined, string login, string last_text,
        string status, bool avatar_animated, string name_color)
    {
        internal long Activity { get; init; }
    }

    private static DLChatCard ReadDLChatCard(SqliteDataReader row) => new(
        row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetInt64(4), row.GetBoolean(5),
        row.GetInt64(6), row.GetBoolean(7), row.GetBoolean(8), row.GetBoolean(9), row.GetBoolean(10), row.GetInt64(11),
        row.GetInt64(12), row.GetInt64(13), row.GetInt64(14), row.GetBoolean(15), row.GetInt64(16), row.GetInt64(17),
        row.GetBoolean(18), row.GetString(20), row.GetString(21), row.GetString(22), row.GetBoolean(23), row.GetString(24))
        { Activity = row.GetInt64(19) };

    private object DLChatInbox(SiteRequest req, long account)
    {
        var folder = req.Id;
        if (folder > 0 && Number("SELECT 1 FROM dl_folders WHERE id=$p0 AND account_id=$p1", folder, account) == 0)
            throw new ArgumentException("not_found");
        var before = req.Before;
        var rows = new List<object>(DLChatPage + 1);
        if (before == 0 || before >= DLChatPinnedCursor)
        {
            rows.AddRange(ReadDLChatInbox(account, true, before == 0 ? long.MaxValue : before - DLChatPinnedCursor,
                DLChatPage + 1, folder));
            before = 0;
        }
        if (rows.Count <= DLChatPage)
            rows.AddRange(ReadDLChatInbox(account, false, Cursor(before), DLChatPage + 1 - rows.Count, folder));
        var next = 0L;
        if (rows.Count > DLChatPage)
        {
            rows.RemoveAt(DLChatPage);
            var last = (DLChatCard) rows[^1];
            next = last.Activity + (last.pinned ? DLChatPinnedCursor : 0);
        }
        return new { ok = true, rows, next, profile = DLChatProfile(account, account), unread = DLChatUnread(account),
            folders = DLChatFolders(account), capabilities = DLChatCapabilities(account),
            business_teams = Number("SELECT 1 FROM dl_business_staff WHERE staff=$p0 LIMIT 1", account) != 0,
            notifications = TubeString("SELECT mode FROM dl_notifications WHERE account_id=$p0", account) ?? "all" };
    }

    private List<object> ReadDLChatInbox(long account, bool pinned, long before, int limit, long folder) => ContentRows($"""
        SELECT {DLChatCardColumns} {DLChatCardFrom}
        WHERE a.account_id=$p0 AND a.pinned=$p1 AND c.activity<$p2 AND c.deleted=0 AND c.moderated=0
            AND ($p4=0 OR EXISTS (SELECT 1 FROM dl_folder_chats f WHERE f.folder_id=$p4 AND f.chat_id=c.id))
        ORDER BY c.activity DESC LIMIT $p3
        """, ReadDLChatCard, account, pinned, before, limit, folder);

    private DLChatCard ReadDLChat(long account, long chat) => (DLChatCard) (ContentRows($"""
        SELECT {DLChatCardColumns} {DLChatCardFrom} WHERE c.id=$p1 AND c.deleted=0 AND c.moderated=0
        """, ReadDLChatCard, account, chat).SingleOrDefault() ?? throw new ArgumentException("not_found"));

    private const string DLChatMessageColumns = $"""
        m.id,m.chat_id,CASE WHEN c.kind='channel' AND m.comment_root=0 THEN 0 ELSE m.account_id END,
        CASE WHEN c.kind='channel' AND m.comment_root=0 THEN CASE WHEN c.appearance_hidden=0 THEN c.title ELSE '' END
            ELSE {DLChatDisplay} END,
        m.body,m.created,m.edited,m.account_id=$p0,
        (SELECT COUNT(*) FROM dl_message_photos f WHERE f.message_id=m.id),
        COALESCE((SELECT r.id FROM dl_messages r WHERE r.id=m.reply_id AND r.chat_id=m.chat_id
            AND r.id>a.visible_after AND r.deleted=0 AND r.moderated=0 AND NOT EXISTS (
                SELECT 1 FROM dl_hidden_messages h WHERE h.message_id=r.id AND h.account_id=$p0)),0),
        m.forward_name,m.comment_root,
        CASE WHEN c.kind='channel' AND m.comment_root=0 THEN (SELECT COUNT(*) FROM dl_messages cc
            WHERE cc.chat_id=m.chat_id AND cc.comment_root=m.id AND cc.deleted=0 AND cc.moderated=0
                AND NOT EXISTS (SELECT 1 FROM dl_hidden_messages h WHERE h.message_id=cc.id AND h.account_id=$p0)) ELSE 0 END,
        CASE WHEN c.kind='direct' AND m.account_id=$p0 THEN EXISTS (SELECT 1 FROM dl_members other
            WHERE other.chat_id=m.chat_id AND other.account_id<>$p0 AND other.left_at=0 AND other.read_id>=m.id
                AND NOT EXISTS (SELECT 1 FROM dl_blocks WHERE
                    (account_id=$p0 AND target_id=other.account_id) OR
                    (account_id=other.account_id AND target_id=$p0))) ELSE 0 END,
        COALESCE(NOT (c.kind='channel' AND m.comment_root=0) AND p.appearance_hidden=0 AND p.avatar>0,0),
        COALESCE(NOT (c.kind='channel' AND m.comment_root=0) AND p.appearance_hidden=0 AND p.avatar>0 AND x.tier>=3
            AND s.animation>0 AND NOT {DLChatPeerBlocked},0),
        CASE WHEN NOT (c.kind='channel' AND m.comment_root=0) AND COALESCE(p.appearance_hidden,0)=0 AND x.tier>=1
            AND (x.tier>=3 OR s.color<>'aurora') AND NOT {DLChatPeerBlocked} THEN COALESCE(s.color,'') ELSE '' END
        """;

    private const string DLChatMessageFrom = """
        FROM dl_messages m JOIN dl_chats c ON c.id=m.chat_id
        JOIN dl_members a ON a.chat_id=c.id AND a.account_id=$p0 AND a.left_at=0 AND a.banned=0
        JOIN accounts u ON u.id=m.account_id LEFT JOIN dl_profiles p ON p.account_id=u.id
        LEFT JOIN dl_styles s ON s.account_id=u.id
        LEFT JOIN plus_access x ON x.uid=u.owner_uid AND x.until>CAST(strftime('%s','now') AS INTEGER)
        """;

    private sealed record DLChatMessageRow(long id, long chat_id, long account_id, string name, string text, long created,
        long edited, bool own, long photos, long reply_id, string forward_name, long comment_root, long comments,
        bool read, long avatar, bool avatar_animated, string name_color)
    {
        public List<object> reactions { get; set; } = [];
    }

    private static DLChatMessageRow ReadDLChatMessage(SqliteDataReader row) => new(
        row.GetInt64(0), row.GetInt64(1), row.GetInt64(2), row.GetString(3), row.GetString(4), row.GetInt64(5),
        row.GetInt64(6), row.GetBoolean(7), row.GetInt64(8), row.GetInt64(9), row.GetString(10), row.GetInt64(11),
        row.GetInt64(12), row.GetBoolean(13), row.GetInt64(14), row.GetBoolean(15), row.GetString(16));

    private object DLChatRead(SiteRequest req, long account, string uid)
    {
        var card = ReadDLChat(account, req.Id);
        var style = card.kind is "group" or "channel" ? ReadDLChatGroupStyle(card.id) : null;
        var organization = card.kind is "group" or "channel" ? DLChatOrganizationView(card.id, account, uid, card.admin, card.joined) : null;
        if (!card.joined)
        {
            if (req.Action != "chat" || !CanViewDLChatCommunity(req.Id, account))
                throw new ArgumentException("not_found");
            return new { ok = true, chat = card, rows = Array.Empty<object>(), next = 0, prev = 0, style, organization };
        }
        var comment = req.Action == "comments";
        var root = comment ? req.ReplyId : 0;
        if (comment && (card.kind != "channel" || root <= 0 || !CanReadDLChatMessage(req.Id, root, account) ||
            Number("SELECT comment_root FROM dl_messages WHERE id=$p0", root) != 0))
            throw new ArgumentException("not_found");
        var ascending = req.After > 0;
        var focus = !comment && !ascending && req.Before == 0 && req.ReplyId > 0;
        var bound = ascending ? req.After : focus ? req.ReplyId : Cursor(req.Before);
        var comparison = ascending ? ">" : focus ? "<=" : "<";
        var order = ascending ? "ASC" : "DESC";
        var rows = ContentRows($"""
            SELECT {DLChatMessageColumns} {DLChatMessageFrom}
            WHERE m.chat_id=$p1 AND m.comment_root=$p2 AND m.id{comparison}$p3 AND {DLChatMessageVisible}
            ORDER BY m.id {order} LIMIT $p4
            """, ReadDLChatMessage, account, card.id, root, bound, DLChatPage);
        if (focus && (rows.Count == 0 || ((DLChatMessageRow) rows[0]).id != req.ReplyId))
            throw new ArgumentException("not_found");
        LimitDLChatRead(rows, account);
        if (!ascending)
            rows.Reverse();
        var first = rows.Count == 0 ? 0 : ((DLChatMessageRow) rows[0]).id;
        var last = rows.Count == 0 ? 0 : ((DLChatMessageRow) rows[^1]).id;
        var next = DLChatHasMessages(card.id, account, root, first, before: true) ? first : 0;
        var prev = DLChatHasMessages(card.id, account, root, last, before: false) ? last : 0;
        return new { ok = true, chat = card, rows, next, prev, style, organization };
    }

    private bool DLChatHasMessages(long chat, long account, long root, long cursor, bool before)
    {
        if (cursor == 0)
            return false;
        var comparison = before ? "<" : ">";
        return Number($"""
            SELECT 1 FROM dl_messages m JOIN dl_members a ON a.chat_id=m.chat_id AND a.account_id=$p0
            WHERE m.chat_id=$p1 AND m.comment_root=$p2 AND m.id{comparison}$p3 AND {DLChatMessageVisible} LIMIT 1
            """, account, chat, root, cursor) == 1;
    }

    private object DLChatSearch(SiteRequest req, long account)
    {
        var query = req.Query.Trim();
        if (query.Length == 0)
            return new { ok = true, rows = Array.Empty<object>(), next = 0L };
        var before = Cursor(req.Before);
        List<object> rows;
        var next = 0L;
        switch (req.Kind)
        {
            case "handle":
                // Invitations must find an exact login even outside the first search window.
                var match = Number("""
                    SELECT id FROM accounts WHERE site=15 AND login_key=$p0 AND id<>$p1 AND password_hash IS NOT NULL
                    """, query.TrimStart('@').ToUpperInvariant(), account);
                rows = match > 0 ? [DLChatProfile(match, account)] : [];
                break;
            case "people":
                query = query.TrimStart('@');
                if (query.Length == 0)
                    return new { ok = true, rows = Array.Empty<object>(), next = 0L };
                var lowestAccount = Number("""
                    SELECT id FROM accounts WHERE site=15 AND id<$p0 ORDER BY id DESC LIMIT 1 OFFSET 255
                    """, before);
                rows = ContentRows($"""
                    SELECT u.id,u.login,{DLChatDisplay},COALESCE(CASE WHEN p.appearance_hidden=0 THEN p.bio END,''),
                        COALESCE(p.appearance_hidden=0 AND p.avatar>0,0),
                        EXISTS(SELECT 1 FROM dl_blocks WHERE account_id=$p0 AND target_id=u.id)
                    FROM accounts u LEFT JOIN dl_profiles p ON p.account_id=u.id
                    WHERE u.site=15 AND u.password_hash IS NOT NULL AND u.id<>$p0 AND u.id<$p1 AND u.id>=$p4
                        AND (lagoon_contains(u.login,$p2) OR lagoon_contains({DLChatDisplay},$p2))
                    ORDER BY u.id DESC LIMIT $p3
                    """, ReadDLProfile, account, before, query, DLChatPage + 1, lowestAccount);
                next = DLChatPageCursor(rows, row => ((DLProfile) row).id);
                if (next == 0)
                    next = lowestAccount;
                break;
            case "public":
                var lowestCommunity = Number("""
                    SELECT id FROM dl_chats WHERE public=1 AND deleted=0 AND id<$p0
                    ORDER BY id DESC LIMIT 1 OFFSET 255
                    """, before);
                rows = ContentRows($"""
                    SELECT {DLChatCardColumns} {DLChatCardFrom}
                    WHERE c.public=1 AND c.deleted=0 AND c.moderated=0 AND c.appearance_hidden=0 AND c.id<$p1 AND c.id>=$p4
                        AND NOT EXISTS (SELECT 1 FROM dl_members b WHERE b.chat_id=c.id AND b.account_id=$p0 AND b.banned>0)
                        AND (lagoon_contains(c.title,$p2) OR lagoon_contains(c.bio,$p2))
                    ORDER BY c.id DESC LIMIT $p3
                    """, ReadDLChatCard, account, before, query, DLChatPage + 1, lowestCommunity);
                next = DLChatPageCursor(rows, row => ((DLChatCard) row).id);
                if (next == 0)
                    next = lowestCommunity;
                break;
            case "messages":
                // Anchor windows to messages the account may see. A cursor can
                // neither enumerate private activity nor depend on another conversation's traffic.
                var latest = LastVisibleDLChatSearchMessage(account, before);
                if (latest == 0)
                    return new { ok = true, rows = Array.Empty<object>(), next = 0L };
                var lower = Math.Max(1, latest - 255);
                rows = ContentRows($"""
                    SELECT {DLChatMessageColumns} {DLChatMessageFrom}
                    WHERE m.id<=$p1 AND m.id>=$p2 AND c.deleted=0 AND c.moderated=0 AND {DLChatMessageVisible}
                        AND lagoon_contains(m.body,$p3) AND {DLChatThreadVisible}
                    ORDER BY m.id DESC LIMIT $p4
                    """, ReadDLChatMessage, account, latest, lower, query, DLChatPage + 1);
                var count = rows.Count;
                if (count > DLChatPage)
                    rows.RemoveAt(DLChatPage);
                LimitDLChatRead(rows, account);
                next = rows.Count < count ? ((DLChatMessageRow) rows[^1]).id :
                    LastVisibleDLChatSearchMessage(account, lower) > 0 ? lower : 0;
                break;
            default:
                throw SiteRequest.Invalid();
        }
        return new { ok = true, rows, next };
    }

    private long LastVisibleDLChatSearchMessage(long account, long before) => Number($"""
        SELECT COALESCE(MAX((SELECT m.id FROM dl_messages m
            WHERE m.chat_id=a.chat_id AND m.id<$p1 AND {DLChatMessageVisible} AND {DLChatThreadVisible}
            ORDER BY m.id DESC LIMIT 1)),0)
        FROM dl_members a JOIN dl_chats c ON c.id=a.chat_id
        WHERE a.account_id=$p0 AND a.left_at=0 AND a.banned=0 AND c.deleted=0 AND c.moderated=0
        """, account, before);

    private static long DLChatPageCursor(List<object> rows, Func<object, long> id)
    {
        if (rows.Count <= DLChatPage)
            return 0;
        rows.RemoveAt(DLChatPage);
        return id(rows[^1]);
    }

    private void LimitDLChatRead(List<object> rows, long account)
    {
        var bytes = 0;
        var emojiOrganizations = new Dictionary<long,long>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = (DLChatMessageRow) rows[i];
            if(!emojiOrganizations.TryGetValue(row.chat_id,out var organization))
            {
                organization=DLChatEmojiOrganization(row.chat_id);
                emojiOrganizations[row.chat_id]=organization;
            }
            row.reactions = ContentRows("""
                SELECT reaction,COUNT(*),MAX(account_id=$p1) FROM dl_reactions WHERE message_id=$p0
                AND (reaction IN ('👍','❤️','😂','😮','😢','🔥','✨','🎉','🤝') OR
                    EXISTS(SELECT 1 FROM plus_emoji e WHERE e.club=$p2 AND e.emoji=dl_reactions.reaction))
                GROUP BY reaction ORDER BY COUNT(*) DESC,reaction LIMIT 32
                """, r => new { reaction = r.GetString(0), count = r.GetInt64(1), own = r.GetBoolean(2) }, row.id, account, organization);
            bytes += JsonSerializer.SerializeToUtf8Bytes(row, DLChatJson).Length + 1;
            if (i > 0 && bytes > DLChatReadBudget)
            {
                rows.RemoveRange(i, rows.Count - i);
                break;
            }
        }
    }

    private sealed record DLChatMemberRow(long id, string login, string display, long avatar, string role, bool owner,
        bool banned);

    private sealed record DLChatInviteRow(long id, long chat_id, string title, string name, long created);

    private object DLChatMembers(SiteRequest req, long account)
    {
        var access = RequireDLChatMember(req.Id, account);
        var rows = ContentRows($"""
            SELECT u.id,u.login,{DLChatDisplay},COALESCE(p.appearance_hidden=0 AND p.avatar>0,0),
                CASE WHEN a.banned>0 THEN 'banned' WHEN c.owner_id=u.id THEN 'owner'
                    WHEN a.role>0 THEN 'admin' ELSE 'member' END, c.owner_id=u.id,a.banned>0
            FROM dl_members a JOIN dl_chats c ON c.id=a.chat_id JOIN accounts u ON u.id=a.account_id
            LEFT JOIN dl_profiles p ON p.account_id=u.id
            WHERE a.chat_id=$p0 AND ((a.left_at=0 AND a.banned=0) OR ($p3 AND a.banned>0)) AND a.account_id<$p1
            ORDER BY a.account_id DESC LIMIT $p2
            """, row => new DLChatMemberRow(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetInt64(3),
                row.GetString(4), row.GetBoolean(5), row.GetBoolean(6)), req.Id, Cursor(req.Before), DLChatPage + 1,
            access.Admin);
        var next = DLChatPageCursor(rows, row => ((DLChatMemberRow) row).id);
        return new { ok = true, rows, next };
    }

    private object DLChatInvitations(SiteRequest req, long account)
    {
        var rows = ContentRows($"""
            SELECT i.id,c.id,CASE WHEN c.appearance_hidden=0 THEN c.title ELSE '' END,{DLChatDisplay},i.created
            FROM dl_invites i JOIN dl_chats c ON c.id=i.chat_id JOIN accounts u ON u.id=i.inviter
            LEFT JOIN dl_profiles p ON p.account_id=u.id
            JOIN dl_members a ON a.chat_id=c.id AND a.account_id=i.inviter AND a.left_at=0 AND a.banned=0
            WHERE i.account_id=$p0 AND i.closed=0 AND i.id<$p1 AND c.deleted=0 AND c.moderated=0
                AND (a.role>0 OR c.owner_id=i.inviter)
            ORDER BY i.id DESC LIMIT $p2
            """, row => new DLChatInviteRow(row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3),
                row.GetInt64(4)), account, Cursor(req.Before), DLChatPage + 1);
        var next = DLChatPageCursor(rows, row => ((DLChatInviteRow) row).id);
        return new { ok = true, rows, next };
    }

    public int DLChatUnread(long accountId) => (int) Number($"""
        SELECT MIN(COUNT(*),2147483647) FROM dl_messages m JOIN dl_members a ON a.chat_id=m.chat_id
        JOIN dl_chats c ON c.id=m.chat_id
        WHERE a.account_id=$p0 AND a.left_at=0 AND a.banned=0 AND a.muted=0 AND c.deleted=0 AND c.moderated=0
            AND m.id>a.read_id AND m.account_id<>$p0 AND m.comment_root=0 AND {DLChatMessageVisible}
            AND NOT EXISTS (SELECT 1 FROM dl_notifications n WHERE n.account_id=$p0 AND n.mode='silent')
        """, accountId);

    public object? DLChatPreview(long accountId, long chat, long message)
    {
        if (!CanReadDLChatMessage(chat, message, accountId))
            return null;
        return ContentRows($"""
            SELECT CASE WHEN c.kind='direct' THEN {DLChatDisplay} WHEN c.appearance_hidden=0 THEN c.title ELSE '' END,
                substr(m.body,1,160)
            FROM dl_messages m JOIN dl_chats c ON c.id=m.chat_id
            JOIN dl_members a ON a.chat_id=m.chat_id AND a.account_id=$p0
            JOIN accounts u ON u.id=m.account_id LEFT JOIN dl_profiles p ON p.account_id=u.id
            WHERE m.id=$p1 AND m.account_id<>$p0 AND m.id>a.read_id AND a.muted=0
                AND NOT EXISTS (SELECT 1 FROM dl_notifications n WHERE n.account_id=$p0 AND n.mode<>'all')
            """, row => new { title = row.GetString(0), text = row.GetString(1) }, accountId, message)
            .SingleOrDefault();
    }

    private List<long> DLChatEvidenceNeighbors(long chat, long message, long account, bool before)
    {
        var comparison = before ? "<" : ">";
        var order = before ? "DESC" : "ASC";
        return ContentRows($"""
            SELECT m.id FROM dl_messages m JOIN dl_members a ON a.chat_id=m.chat_id AND a.account_id=$p0
            WHERE m.chat_id=$p1 AND m.comment_root=(SELECT comment_root FROM dl_messages WHERE id=$p2)
                AND m.id{comparison}$p2 AND {DLChatMessageVisible} ORDER BY m.id {order} LIMIT 5
            """, row => row.GetInt64(0), account, chat, message).Cast<long>().ToList();
    }
}
