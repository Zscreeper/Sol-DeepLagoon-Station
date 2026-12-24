using System.Security.Cryptography;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object StartDLChatDirect(long account, long peer, string uid, long now, DLChatChanges changes)
    {
        if (!DLChatAccountExists(peer))
            throw new ArgumentException("not_found");
        var first = Math.Min(account, peer);
        var second = Math.Max(account, peer);
        var existing = Number("SELECT chat_id FROM dl_directs WHERE first_id=$p0 AND second_id=$p1", first, second);
        if (existing != 0)
            return new { ok = true, id = existing };
        RequireDLChatPublication(uid, account, now);
        if (account != peer && DLChatBlocked(account, peer))
            throw new ArgumentException("blocked");
        if (account != peer)
            CheckDLChatLimit(uid, "direct", now, ChatLimits.DirectSeconds, ChatLimits.Directs);
        var chat = Number("""
            INSERT INTO dl_chats(kind,title,bio,owner_id,created,activity) VALUES($p0,'','',$p1,$p2,$p3)
            RETURNING id
            """, account == peer ? "saved" : "direct", account, now, NextDLChatActivity());
        ExecuteContent("INSERT INTO dl_directs VALUES($p0,$p1,$p2)", first, second, chat);
        AddDLChatMember(chat, account, now, 0, 0);
        if (account != peer)
        {
            AddDLChatMember(chat, peer, now, 0, 0);
            RecordDLChatLimit(uid, "direct", now);
        }
        ChangeDLChatReaders(changes, chat);
        return new { ok = true, id = chat };
    }

    private object StartDLChatCommunity(SiteRequest req, long account, SiteActor actor, string uid, long now,
        TwinkerPhoto[] photos, DLChatChanges changes)
    {
        var title = DLChatText(req.Title, 128, multiLine: false);
        var bio = DLChatText(req.Bio, 600);
        if (title.Length == 0 || photos.Length > 1)
            throw SiteRequest.Invalid();
        RequireDLChatPublication(uid, account, now);
        var avatar = photos.Length == 1 ? SaveDLChatPhoto(photos[0]) : 0;
        var chat = Number("""
            INSERT INTO dl_chats(kind,title,bio,public,owner_id,created,activity,avatar,actor_uid,actor_name,actor_account)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p4)
            RETURNING id
            """, req.Action, title, bio, req.Enabled, account, now, NextDLChatActivity(), avatar, uid,
            LimitActorText(actor.Name));
        AddDLChatMember(chat, account, now, 0, 0);
        ChangeDLChatReaders(changes, chat);
        return new { ok = true, id = chat };
    }

    private object UpdateDLChatCommunity(SiteRequest req, long account, SiteActor actor, string uid, TwinkerPhoto[] photos,
        long now, DLChatChanges changes)
    {
        var access = RequireDLChatMember(req.Id, account, admin: true);
        RequireCommunity(access);
        RequireDLChatPublication(uid, account, now);
        var title = DLChatText(req.Title, 128, multiLine: false);
        var bio = DLChatText(req.Bio, 600);
        if (title.Length == 0 || photos.Length > 1)
            throw SiteRequest.Invalid();
        var avatar = photos.Length == 1 ? SaveDLChatPhoto(photos[0]) : req.Target == "remove" ? 0 : -1;
        ExecuteContent("""
            UPDATE dl_chats SET title=$p1,bio=$p2,avatar=CASE WHEN $p3<0 THEN avatar ELSE $p3 END,
                actor_uid=$p4,actor_name=$p5,actor_account=$p6 WHERE id=$p0
            """, req.Id, title, bio, avatar, uid, LimitActorText(actor.Name), account);
        ChangeDLChatReaders(changes, req.Id, invalidate: true);
        return new { ok = true, id = req.Id };
    }

    private static void RequireCommunity(DLChatAccess access)
    {
        if (access.Kind is not ("group" or "channel"))
            throw new ArgumentException("forbidden");
    }

    private void AddDLChatMember(long chat, long account, long now, long visibleAfter, long read)
    {
        ExecuteContent("""
            INSERT INTO dl_members(chat_id,account_id,joined,visible_after,read_id) VALUES($p0,$p1,$p2,$p3,$p4)
            ON CONFLICT(chat_id,account_id) DO UPDATE SET joined=excluded.joined,visible_after=excluded.visible_after,
                read_id=excluded.read_id,left_at=0,role=0
            WHERE dl_members.left_at>0 AND dl_members.banned=0
            """, chat, account, now, visibleAfter, read);
    }

    private void EnterDLChatCommunity(long chat, long account, long now)
    {
        using var cmd = ContentCommand("""
            SELECT c.kind,c.public,c.last_message,a.left_at,COALESCE(a.banned,0)
            FROM dl_chats c LEFT JOIN dl_members a ON a.chat_id=c.id AND a.account_id=$p1
            WHERE c.id=$p0 AND c.deleted=0 AND c.moderated=0 AND c.kind IN ('group','channel')
            """, chat, account);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        var kind = row.GetString(0);
        var publicChat = row.GetBoolean(1);
        var last = row.GetInt64(2);
        var alreadyJoined = !row.IsDBNull(3) && row.GetInt64(3) == 0;
        var banned = row.GetInt64(4) != 0;
        row.Close();
        if (banned)
            throw new ArgumentException("blocked");
        if (alreadyJoined)
            return;
        var limit = kind == "channel" ? ChatLimits.Channel : ChatLimits.Group;
        if (Number("SELECT COUNT(*) FROM dl_members WHERE chat_id=$p0 AND left_at=0 AND banned=0", chat) >= limit)
            throw new ArgumentException("chat_full");
        var visibleAfter = kind == "group" && !publicChat
            ? Number("SELECT COALESCE(MAX(id),0) FROM dl_messages WHERE chat_id=$p0", chat)
            : 0;
        AddDLChatMember(chat, account, now, visibleAfter, Math.Max(last, visibleAfter));
    }

    private object DLChatMembershipRequest(SiteRequest req, long account, string uid, long now, DLChatChanges changes)
    {
        var chat = req.Id;
        switch (req.Action)
        {
            case "join":
                if (req.Token.Length > 0)
                {
                    if (TryDLChatLink(req.Token, account) is not { } link)
                        throw new ArgumentException("not_found");
                    chat = link;
                }
                else if (Number("""
                    SELECT 1 FROM dl_chats WHERE id=$p0 AND public=1 AND deleted=0 AND moderated=0
                    """, chat) != 1)
                {
                    throw new ArgumentException("not_found");
                }
                EnterDLChatCommunity(chat, account, now);
                ChangeDLChatReaders(changes, chat, invalidate: true);
                return new { ok = true, id = chat };
            case "invite":
                return InviteDLChat(req, account, uid, now, changes);
            case "accept":
            case "decline":
                return RespondDLChatInvitation(req, account, now, changes);
        }

        var access = RequireDLChatMember(chat, account, admin: true);
        RequireCommunity(access);
        if (req.Action == "links")
        {
            var rows = ContentRows("""
                SELECT token,created FROM dl_links WHERE chat_id=$p0 AND revoked=0 ORDER BY created DESC,token LIMIT 20
                """, row => new { token = row.GetString(0), created = row.GetInt64(1) }, chat);
            return new { ok = true, rows, next = 0 };
        }
        RequireDLChatPublication(uid, account, now);
        if (req.Action == "link")
        {
            CheckDLChatLimit(uid, "invite", now, ChatLimits.InviteSeconds, ChatLimits.Invites);
            if (Number("SELECT COUNT(*) FROM dl_links WHERE chat_id=$p0 AND revoked=0", chat) >= 20)
                throw new ArgumentException("chat_full");
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant();
            ExecuteContent("INSERT INTO dl_links(token,chat_id,issuer,created) VALUES($p0,$p1,$p2,$p3)",
                token, chat, account, now);
            RecordDLChatLimit(uid, "invite", now);
            return new { ok = true, token };
        }
        RequireChange(ExecuteContent("UPDATE dl_links SET revoked=$p2 WHERE chat_id=$p0 AND token=$p1 AND revoked=0",
            chat, req.Token, now));
        return new { ok = true };
    }

    private long? TryDLChatLink(string token, long account)
    {
        using var cmd = ContentCommand("""
            SELECT l.chat_id,l.issuer FROM dl_links l JOIN dl_chats c ON c.id=l.chat_id
            JOIN dl_members a ON a.chat_id=c.id AND a.account_id=l.issuer
            WHERE l.token=$p0 AND l.revoked=0 AND c.deleted=0 AND c.moderated=0 AND a.left_at=0 AND a.banned=0
                AND (a.role>0 OR c.owner_id=l.issuer)
            """, token);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            return null;
        var chat = row.GetInt64(0);
        var issuer = row.GetInt64(1);
        row.Close();
        return DLChatBlocked(account, issuer) ? null : chat;
    }

    private object InviteDLChat(SiteRequest req, long account, string uid, long now, DLChatChanges changes)
    {
        var chat = req.Id;
        var peer = req.ReplyId;
        RequireCommunity(RequireDLChatMember(chat, account, admin: true));
        RequireDLChatPublication(uid, account, now);
        if (!DLChatAccountExists(peer) || peer == account)
            throw new ArgumentException("not_found");
        if (DLChatBlocked(account, peer) || Number("""
                SELECT 1 FROM dl_members WHERE chat_id=$p0 AND account_id=$p1 AND banned>0
                """, chat, peer) == 1)
            throw new ArgumentException("blocked");
        if (Number("""
                SELECT 1 FROM dl_members WHERE chat_id=$p0 AND account_id=$p1 AND left_at=0
                """, chat, peer) == 1)
            throw new ArgumentException("already_done");
        CheckDLChatLimit(uid, "invite", now, ChatLimits.InviteSeconds, ChatLimits.Invites);
        var invitation = Number("""
            INSERT OR IGNORE INTO dl_invites(chat_id,account_id,inviter,created) VALUES($p0,$p1,$p2,$p3)
            RETURNING id
            """, chat, peer, account, now);
        if (invitation == 0)
            throw new ArgumentException("already_done");
        RecordDLChatLimit(uid, "invite", now);
        changes.Accounts.Add(peer);
        changes.Accounts.Add(account);
        changes.Chat = chat;
        return new { ok = true, id = invitation };
    }

    private object RespondDLChatInvitation(SiteRequest req, long account, long now, DLChatChanges changes)
    {
        using var cmd = ContentCommand("""
            SELECT chat_id,inviter FROM dl_invites WHERE id=$p0 AND account_id=$p1 AND closed=0
            """, req.Id, account);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        var chat = row.GetInt64(0);
        var inviter = row.GetInt64(1);
        row.Close();
        if (req.Action == "accept")
        {
            RequireDLChatMember(chat, inviter, admin: true);
            if (DLChatBlocked(account, inviter))
                throw new ArgumentException("blocked");
            EnterDLChatCommunity(chat, account, now);
            ChangeDLChatReaders(changes, chat, invalidate: true);
        }
        ExecuteContent("UPDATE dl_invites SET closed=$p1 WHERE id=$p0", req.Id, now);
        changes.Accounts.Add(account);
        changes.Accounts.Add(inviter);
        changes.Chat = chat;
        return new { ok = true, id = chat };
    }

    private object ChangeDLChatMembership(SiteRequest req, long account, long now, DLChatChanges changes)
    {
        var leave = req.Action == "leave";
        var chat = req.Id;
        var member = leave ? account : req.ReplyId;
        var access = RequireDLChatMember(chat, account, admin: !leave);
        RequireCommunity(access);
        if (leave && access.Owner == account)
        {
            if (Number("""
                    SELECT COUNT(*) FROM dl_members WHERE chat_id=$p0 AND left_at=0 AND banned=0
                    """, chat) > 1)
                throw new ArgumentException("transfer_required");
            ExecuteContent("""
                UPDATE dl_chats SET deleted=$p1 WHERE id=$p0;
                UPDATE dl_messages SET deleted=$p1 WHERE chat_id=$p0 AND deleted=0
                """, chat, now);
        }
        else if (!leave && (member == account || member == access.Owner))
        {
            throw new ArgumentException("forbidden");
        }
        if (!leave && access.Owner != account && (req.Action is "admin" or "transfer" ||
            Number("SELECT role FROM dl_members WHERE chat_id=$p0 AND account_id=$p1", chat, member) > 0))
            throw new ArgumentException("forbidden");

        var changed = req.Action switch
        {
            "leave" or "kick" => ExecuteContent("""
                UPDATE dl_members SET left_at=$p2,role=0 WHERE chat_id=$p0 AND account_id=$p1 AND left_at=0
                """, chat, member, now),
            "ban" when DLChatAccountExists(member) => ExecuteContent("""
                INSERT INTO dl_members(chat_id,account_id,joined,banned,left_at) VALUES($p0,$p1,$p2,$p2,$p2)
                ON CONFLICT(chat_id,account_id) DO UPDATE SET left_at=$p2,banned=$p2,role=0
                    WHERE dl_members.banned=0
                """, chat, member, now),
            "unban" => ExecuteContent("""
                UPDATE dl_members SET banned=0 WHERE chat_id=$p0 AND account_id=$p1 AND banned>0
                """, chat, member),
            "admin" => ExecuteContent("""
                UPDATE dl_members SET role=$p2 WHERE chat_id=$p0 AND account_id=$p1 AND left_at=0 AND banned=0 AND role<>$p2
                """, chat, member, req.Enabled),
            "transfer" => ExecuteContent("""
                UPDATE dl_chats SET owner_id=$p1 WHERE id=$p0 AND EXISTS (SELECT 1 FROM dl_members
                    WHERE chat_id=$p0 AND account_id=$p1 AND left_at=0 AND banned=0)
                """, chat, member),
            _ => throw SiteRequest.Invalid(),
        };
        RequireChange(changed);
        if (req.Action is "kick" or "ban" or "leave")
            ExecuteContent("UPDATE dl_invites SET closed=$p2 WHERE chat_id=$p0 AND account_id=$p1 AND closed=0",
                chat, member, now);
        ChangeDLChatReaders(changes, chat, invalidate: true);
        changes.Accounts.Add(member);
        return new { ok = true, id = chat };
    }

    private object SetDLChatMemberState(SiteRequest req, long account, DLChatChanges changes)
    {
        RequireDLChatMember(req.Id, account);
        var column = req.Action switch
        {
            "pin" => "pinned",
            "mute" => "muted",
            "favorite" => "favorite",
            _ => throw SiteRequest.Invalid(),
        };
        ExecuteContent($"UPDATE dl_members SET {column}=$p2 WHERE chat_id=$p0 AND account_id=$p1",
            req.Id, account, req.Enabled);
        changes.Accounts.Add(account);
        changes.Chat = req.Id;
        return new { ok = true };
    }

    private object SetDLChatBlock(SiteRequest req, long account, long now, DLChatChanges changes)
    {
        var peer = req.Id;
        if (!DLChatAccountExists(peer) || account == peer)
            throw new ArgumentException("not_found");
        if (req.Enabled)
        {
            ExecuteContent("INSERT OR IGNORE INTO dl_blocks VALUES($p0,$p1)", account, peer);
            ExecuteContent("""
                UPDATE dl_invites SET closed=$p2 WHERE closed=0
                AND ((account_id=$p0 AND inviter=$p1) OR (account_id=$p1 AND inviter=$p0))
                """, account, peer, now);
        }
        else
        {
            ExecuteContent("DELETE FROM dl_blocks WHERE account_id=$p0 AND target_id=$p1", account, peer);
        }
        changes.Accounts.Add(account);
        changes.Accounts.Add(peer);
        changes.Invalidate = true;
        return new { ok = true };
    }
}
