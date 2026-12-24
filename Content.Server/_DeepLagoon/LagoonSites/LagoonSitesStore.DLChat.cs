using System.Linq;
using System.Text;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private sealed record DLChatAccess(long Id, string Kind, long Owner, bool Public, long VisibleAfter,
        long Read, bool Admin);

    private static string DLChatUid(string uid) =>
        Guid.TryParseExact(uid, "D", out var guid) && guid != Guid.Empty ? guid.ToString() : "";

    private void RequireDLChatAccount(SiteIdentity account)
    {
        if (account.Site != DLChatSite || !IsCurrent(account))
            throw new ArgumentException("forbidden");
    }

    private bool DLChatAccountExists(long id) =>
        Number("SELECT 1 FROM accounts WHERE id=$p0 AND site=15 AND password_hash IS NOT NULL", id) == 1;

    public object DLChat(SiteRequest req, SiteIdentity account, SiteActor actor, TwinkerPhoto[] photos,
        DLChatChanges changes)
    {
        if (req.Site != DLChatSite)
            throw SiteRequest.Invalid();
        RequireDLChatAccount(account);
        var id = account.Id;
        switch (req.Action)
        {
            case "page":
            case "inbox":
                return DLChatInbox(req, id);
            case "chat":
            case "comments":
                return DLChatRead(req, id, actor.Uid);
            case "search":
                return DLChatSearch(req, id);
            case "profile":
                return new { ok = true, profile = DLChatProfile(req.Id == 0 ? id : req.Id, id), capabilities = DLChatCapabilities(id) };
            case "packs":
                return DLChatStickerPacks(id);
            case "org_stickers":
                return DLChatOrganizationStickers(req.Id, id);
            case "scheduled":
                return DLChatScheduled(id, req.Id);
            case "members":
                return DLChatMembers(req, id);
            case "invites":
                return DLChatInvitations(req, id);
            case "report":
                return ReportDLChat(req, account, actor);
        }

        var uid = DLChatUid(actor.Uid);
        if (uid.Length == 0)
            throw new ArgumentException("forbidden");
        var now = Now;
        return InContentTransaction(() =>
        {
            var result = ApplyDLChatAction(req, account, actor, uid, now, photos, changes);
            // The audit stores references, never the conversation, search
            // terms, draft, invitation token, or the recipient's identity.
            if (req.Action is not ("read" or "links") &&
                (req.Action is not ("send" or "forward") || changes.Chat != 0))
            {
                var item = req.Action is "send" or "forward" ? changes.SentId : req.Id;
                Audit("player:" + uid, "dc_" + req.Action, DLChatSite, id, item, "");
            }
            return result;
        });
    }

    private object ApplyDLChatAction(SiteRequest req, SiteIdentity account, SiteActor actor, string uid, long now,
        TwinkerPhoto[] photos, DLChatChanges changes)
    {
        var id = account.Id;
        return req.Action switch
        {
            "profile_save" => SaveDLChatProfile(req, id, actor, uid, now, photos, changes),
            "direct" => StartDLChatDirect(id, req.Id, uid, now, changes),
            "favorite" when req.Id == 0 => StartDLChatDirect(id, id, uid, now, changes),
            "group" or "channel" => StartDLChatCommunity(req, id, actor, uid, now, photos, changes),
            "settings" => UpdateDLChatCommunity(req, id, actor, uid, photos, now, changes),
            "send" or "forward" => SendDLChat(req, account, actor, uid, photos, now, changes),
            "sticker_send" or "org_sticker_send" => SendDLChat(req, account, actor, uid, [], now, changes, sticker: req.File),
            "schedule_save" => SaveDLChatScheduled(req, account, actor, uid, photos, now),
            "schedule_delete" => new { ok = true, removed = ExecuteContent("DELETE FROM dl_scheduled WHERE id=$p0 AND account_id=$p1", req.Id, id) > 0 },
            "chat_style" or "group_style" => WriteDLChatStyle(req, id, uid, photos, now, changes),
            "chat_background" => WriteDLChatBackground(id, uid, photos, now, changes),
            "group_link" or "org_chat_style" or "org_sticker_add" or "org_sticker_delete" =>
                DLChatOrganizationWrite(req, id, uid, now, photos, changes),
            "folder_save" or "folder_remove" or "folder_chat" => ChangeDLChatFolder(req, id),
            "pack_create" or "pack_delete" or "sticker_add" => ChangeDLChatSticker(req, id, uid, photos, now),
            "notify" => SetDLChatNotifications(req, id, changes),
            "business" or "business_save" or "staff_set" or "staff_accept" or "template_save" or "template_delete" or "queue_open" or "queue_state" or "queue_label" =>
                DLChatBusiness(req, account, uid, now),
            "edit" or "delete" => ChangeDLChatMessage(req, id, actor, uid, now, changes),
            "read" or "react" or "pin_message" => SetDLChatMessageState(req, id, uid, now, changes),
            "pin" or "mute" or "favorite" => SetDLChatMemberState(req, id, changes),
            "block" => SetDLChatBlock(req, id, now, changes),
            "join" or "invite" or "accept" or "decline" or "link" or "unlink" or "links" =>
                DLChatMembershipRequest(req, id, uid, now, changes),
            "kick" or "ban" or "unban" or "admin" or "transfer" or "leave" =>
                ChangeDLChatMembership(req, id, now, changes),
            _ => throw SiteRequest.Invalid(),
        };
    }

    private object SetDLChatNotifications(SiteRequest req, long account, DLChatChanges changes)
    {
        if (req.Target is not ("all" or "silent" or "badge"))
            throw SiteRequest.Invalid();
        ExecuteContent("""
            INSERT INTO dl_notifications VALUES($p0,$p1) ON CONFLICT(account_id) DO UPDATE SET mode=excluded.mode
            """, account, req.Target);
        changes.Accounts.Add(account);
        return new { ok = true };
    }

    private DLChatAccess RequireDLChatMember(long chat, long account, bool admin = false)
    {
        using var cmd = ContentCommand("""
            SELECT c.kind,c.owner_id,c.public,a.visible_after,a.read_id,(c.owner_id=$p1 OR a.role>0)
            FROM dl_chats c JOIN dl_members a ON a.chat_id=c.id AND a.account_id=$p1
            WHERE c.id=$p0 AND c.deleted=0 AND c.moderated=0 AND a.left_at=0 AND a.banned=0
            """, chat, account);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        var access = new DLChatAccess(chat, row.GetString(0), row.GetInt64(1), row.GetBoolean(2), row.GetInt64(3),
            row.GetInt64(4), row.GetBoolean(5));
        if (admin && !access.Admin)
            throw new ArgumentException("forbidden");
        return access;
    }

    private bool CanViewDLChatCommunity(long chat, long account) => Number("""
        SELECT 1 FROM dl_chats c
        LEFT JOIN dl_members a ON a.chat_id=c.id AND a.account_id=$p1
        WHERE c.id=$p0 AND c.kind IN ('group','channel') AND c.deleted=0 AND c.moderated=0
            AND COALESCE(a.banned,0)=0 AND (c.public=1 OR a.left_at=0)
        """, chat, account) == 1;

    private bool CanReadDLChatMessage(long chat, long message, long account) => Number("""
        SELECT 1 FROM dl_messages m JOIN dl_chats c ON c.id=m.chat_id
        JOIN dl_members a ON a.chat_id=c.id AND a.account_id=$p2
        WHERE m.id=$p1 AND ($p0=0 OR m.chat_id=$p0) AND m.id>a.visible_after
            AND c.deleted=0 AND c.moderated=0 AND a.left_at=0 AND a.banned=0
            AND m.deleted=0 AND m.moderated=0
            AND NOT EXISTS (SELECT 1 FROM dl_hidden_messages h WHERE h.message_id=m.id AND h.account_id=$p2)
            AND (m.comment_root=0 OR EXISTS (SELECT 1 FROM dl_messages r WHERE r.id=m.comment_root
                AND r.chat_id=m.chat_id AND r.id>a.visible_after AND r.deleted=0 AND r.moderated=0
                AND NOT EXISTS (SELECT 1 FROM dl_hidden_messages h WHERE h.message_id=r.id AND h.account_id=$p2)))
        """, chat, message, account) == 1;

    private bool DLChatBlocked(long first, long second) => Number("""
        SELECT 1 FROM dl_blocks WHERE (account_id=$p0 AND target_id=$p1) OR (account_id=$p1 AND target_id=$p0)
        LIMIT 1
        """, first, second) == 1;

    private void RequireDLChatPublication(string uid, long account, long now)
    {
        if (DLChatPublicationBlocked(uid, account, now))
            throw new ArgumentException("blocked");
    }

    private void CheckDLChatLimit(string uid, string action, long now, int seconds, int maximum)
    {
        if (maximum <= 0 || Number("""
                SELECT COUNT(*) FROM dl_limits WHERE actor_uid=$p0 AND action=$p1 AND at>$p2
                """, uid, action, now - seconds) >= maximum)
            throw new ArgumentException("rate_limited");
    }

    private void RecordDLChatLimit(string uid, string action, long now) =>
        ExecuteContent("INSERT INTO dl_limits(actor_uid,action,at) VALUES($p0,$p1,$p2)", uid, action, now);

    private void ChangeDLChatReaders(DLChatChanges changes, long chat, bool invalidate = false, long message = 0)
    {
        changes.Chat = chat;
        changes.Invalidate |= invalidate;
        changes.Message = message;
        foreach (var account in ContentRows("""
                     SELECT account_id FROM dl_members WHERE chat_id=$p0 AND left_at=0 AND banned=0
                     """, row => row.GetInt64(0), chat))
            changes.Accounts.Add((long) account);
    }

    private static string DLChatText(string text, int limit, bool multiLine = true, bool unicode = false)
    {
        if ((unicode ? text.EnumerateRunes().Count() : text.Length) > limit)
            throw SiteRequest.Invalid();
        foreach (var c in text)
        {
            if (char.IsControl(c) && (!multiLine || c is not ('\n' or '\r' or '\t')))
                throw SiteRequest.Invalid();
        }
        return text.Trim();
    }
}
