namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object SendDLChat(SiteRequest req, SiteIdentity account, SiteActor actor, string uid, TwinkerPhoto[] photos,
        long now, DLChatChanges changes, long scheduled = 0, long sticker = 0)
    {
        var chat = req.Id;
        var sender = account.Id;
        var access = RequireDLChatMember(chat, sender);
        var nonce = DLChatText(req.Nonce, 64, multiLine: false);
        if (nonce.Length != 0)
        {
            var duplicate = Number("""
                SELECT id FROM dl_messages WHERE chat_id=$p0 AND account_id=$p1 AND nonce=$p2
                """, chat, sender, nonce);
            if (duplicate != 0)
                return new { ok = true, id = duplicate };
        }

        RequireDLChatPublication(uid, sender, now);
        if (access.Kind == "direct" && DLChatBlocked(sender, DLChatPeer(chat, sender)))
            throw new ArgumentException("blocked");

        var forward = req.Action == "forward";
        var reply = forward ? 0 : req.ReplyId;
        var comment = req.Kind == "comment" && access.Kind == "channel";
        if (req.Kind == "comment" && !comment || access.Kind == "channel" && !comment && !access.Admin)
            throw new ArgumentException("forbidden");
        if (reply > 0 && !CanReadDLChatMessage(chat, reply, sender))
            throw new ArgumentException("not_found");

        var commentRoot = 0L;
        if (comment)
        {
            commentRoot = Number("""
                SELECT CASE WHEN comment_root=0 THEN id ELSE comment_root END FROM dl_messages WHERE id=$p0 AND chat_id=$p1
                """, reply, chat);
            if (commentRoot == 0)
                throw SiteRequest.Invalid();
        }
        else if (reply > 0 && Number("SELECT comment_root FROM dl_messages WHERE id=$p0", reply) != 0)
        {
            throw SiteRequest.Invalid();
        }

        var text = DLChatText(req.Text, 4096, unicode: true);
        var source = 0L;
        var sourceName = "";
        if (forward)
        {
            source = req.ReplyId;
            if (!CanReadDLChatMessage(0, source, sender))
                throw new ArgumentException("not_found");
            using var cmd = ContentCommand("""
                SELECT m.body,COALESCE(NULLIF(m.forward_name,''),
                    CASE WHEN c.kind='channel' AND m.comment_root=0
                        THEN CASE WHEN c.appearance_hidden=0 THEN c.title ELSE 'Channel' END
                        ELSE COALESCE(NULLIF(CASE WHEN p.appearance_hidden=0 THEN p.display ELSE '' END,''),a.login) END)
                FROM dl_messages m JOIN dl_chats c ON c.id=m.chat_id JOIN accounts a ON a.id=m.account_id
                LEFT JOIN dl_profiles p ON p.account_id=a.id WHERE m.id=$p0
                """, source);
            using var row = cmd.ExecuteReader();
            if (!row.Read())
                throw new ArgumentException("not_found");
            text = row.GetString(0);
            sourceName = row.GetString(1);
        }
        var organizationSticker = req.Action == "org_sticker_send";
        var stickerMedia = organizationSticker && sticker > 0 && DLChatOrganizationRank(chat) >= 2 ?
            Number("SELECT media_id FROM dl_org_stickers WHERE chat_id=$p0 AND id=$p1", chat, sticker) :
            !organizationSticker && sticker > 0 && OwnerTier(sender) >= 2 ? Number("""
            SELECT s.media_id FROM dl_stickers s JOIN dl_sticker_packs p ON p.id=s.pack_id
            WHERE s.id=$p0 AND p.account_id=$p1
            """, sticker, sender) : 0;
        if (req.Action is "sticker_send" or "org_sticker_send" && stickerMedia == 0)
            throw new ArgumentException("not_found");
        if (photos.Length > 4 || !forward && text.Length == 0 && photos.Length == 0 && stickerMedia == 0 &&
            (scheduled == 0 || Number("SELECT 1 FROM dl_scheduled_photos WHERE scheduled_id=$p0 LIMIT 1", scheduled) == 0))
            throw SiteRequest.Invalid();
        CheckDLChatLimit(uid, "message", now, ChatLimits.MessageSeconds, ChatLimits.Messages);

        var message = Number("""
            INSERT INTO dl_messages(chat_id,account_id,actor_uid,actor_name,character,body,created,
                reply_id,forward_name,comment_root,nonce)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10)
            RETURNING id
            """, chat, sender, uid, LimitActorText(actor.Name), LimitActorText(actor.Character), text, now,
            reply, sourceName, commentRoot, nonce);
        if (forward)
        {
            ExecuteContent("""
                INSERT INTO dl_message_photos SELECT $p0,slot,media_id FROM dl_message_photos WHERE message_id=$p1
                """, message, source);
        }
        else if (scheduled > 0)
            ExecuteContent("INSERT INTO dl_message_photos SELECT $p0,slot,media_id FROM dl_scheduled_photos WHERE scheduled_id=$p1",
                message, scheduled);
        else if (stickerMedia > 0)
            ExecuteContent("INSERT INTO dl_message_photos VALUES($p0,0,$p1)", message, stickerMedia);
        else
        {
            SaveDLChatPhotos(message, photos);
        }
        if (!comment)
            ExecuteContent("UPDATE dl_chats SET last_message=$p1,activity=$p2 WHERE id=$p0",
                chat, message, NextDLChatActivity());
        changes.SentId = message;
        RecordDLChatLimit(uid, "message", now);
        var auto = access.Kind == "direct" ? DLChatAutoReply(chat, sender, now) : 0;
        if (auto > 0)
            ExecuteContent("UPDATE dl_chats SET last_message=$p1 WHERE id=$p0", chat, auto);
        ChangeDLChatReaders(changes, chat, message: comment ? 0 : message);
        return new { ok = true, id = message, chat_id = chat };
    }

    private long DLChatPeer(long chat, long account) => Number("""
        SELECT CASE WHEN first_id=$p1 THEN second_id ELSE first_id END FROM dl_directs WHERE chat_id=$p0
        """, chat, account);

    private object ChangeDLChatMessage(SiteRequest req, long account, SiteActor actor, string uid, long now,
        DLChatChanges changes)
    {
        var message = req.Id;
        var chat = Number("SELECT chat_id FROM dl_messages WHERE id=$p0", message);
        if (!CanReadDLChatMessage(chat, message, account))
            throw new ArgumentException("not_found");
        var access = RequireDLChatMember(chat, account);
        var own = Number("SELECT account_id FROM dl_messages WHERE id=$p0", message) == account;
        switch (req.Action)
        {
            case "edit":
                if (!own || access.Kind == "channel" && !access.Admin &&
                    Number("SELECT comment_root FROM dl_messages WHERE id=$p0", message) == 0)
                    throw new ArgumentException("forbidden");
                if (access.Kind == "direct" && DLChatBlocked(account, DLChatPeer(chat, account)))
                    throw new ArgumentException("blocked");
                RequireDLChatPublication(uid, account, now);
                var text = DLChatText(req.Text, 4096, unicode: true);
                if (text.Length == 0 && Number("SELECT COUNT(*) FROM dl_message_photos WHERE message_id=$p0", message) == 0)
                    throw SiteRequest.Invalid();
                ExecuteContent("""
                    UPDATE dl_messages SET body=$p1,edited=$p2,actor_uid=$p3,actor_name=$p4,character=$p5
                    WHERE id=$p0 AND body<>$p1
                    """, message, text, now, uid, LimitActorText(actor.Name), LimitActorText(actor.Character));
                ChangeDLChatReaders(changes, chat, invalidate: true);
                break;
            case "delete" when req.Enabled:
                if (!own && (!(access.Kind is "group" or "channel") || !access.Admin))
                    throw new ArgumentException("forbidden");
                ExecuteContent("""
                    UPDATE dl_messages SET deleted=$p1 WHERE (id=$p0 OR (chat_id=$p2 AND comment_root=$p0)) AND deleted=0;
                    UPDATE dl_chats SET pin=0 WHERE id=$p2 AND pin=$p0
                    """, message, now, chat);
                ChangeDLChatReaders(changes, chat, invalidate: true);
                break;
            case "delete":
                ExecuteContent("INSERT OR IGNORE INTO dl_hidden_messages VALUES($p0,$p1,$p2)", message, account, now);
                changes.Accounts.Add(account);
                changes.Chat = chat;
                changes.Invalidate = true;
                break;
        }
        return new { ok = true, id = message };
    }

    private object SetDLChatMessageState(SiteRequest req, long account, string uid, long now, DLChatChanges changes)
    {
        var message = req.Action == "read" ? req.ReplyId : req.Id;
        var chat = req.Action == "read" ? req.Id : Number("SELECT chat_id FROM dl_messages WHERE id=$p0", message);
        if (!CanReadDLChatMessage(chat, message, account))
            throw new ArgumentException("not_found");
        var access = RequireDLChatMember(chat, account);
        switch (req.Action)
        {
            case "read":
                // A public channel's comment stream does not advance the root feed's read cursor.
                if (Number("SELECT comment_root FROM dl_messages WHERE id=$p0", message) != 0)
                    return new { ok = true };
                if (ExecuteContent("""
                        UPDATE dl_members SET read_id=$p2 WHERE chat_id=$p0 AND account_id=$p1 AND read_id<$p2
                        """, chat, account, message) > 0)
                {
                    if (access.Kind == "direct" && !DLChatBlocked(account, DLChatPeer(chat, account)))
                        ChangeDLChatReaders(changes, chat);
                    else
                        changes.Accounts.Add(account);
                    changes.Chat = chat;
                }
                break;
            case "react":
                RequireDLChatPublication(uid, account, now);
                if (access.Kind == "direct" && DLChatBlocked(account, DLChatPeer(chat, account)))
                    throw new ArgumentException("blocked");
                var reaction = DLChatText(req.Reaction, 12, multiLine: false);
                if (reaction is not ("" or "👍" or "❤️" or "😂" or "😮" or "😢" or "🔥") &&
                    ((OwnerTier(account) < 1 && DLChatOrganizationRank(chat) < 2 || reaction is not ("✨" or "🎉" or "🤝")) &&
                     !DLChatHasOrganizationEmoji(chat,reaction)))
                    throw new ArgumentException("invalid_reaction");
                if (reaction.Length == 0)
                    ExecuteContent("DELETE FROM dl_reactions WHERE message_id=$p0 AND account_id=$p1", message, account);
                else
                    ExecuteContent("""
                        INSERT INTO dl_reactions VALUES($p0,$p1,$p2)
                        ON CONFLICT(message_id,account_id) DO UPDATE SET reaction=excluded.reaction
                        """, message, account, reaction);
                ChangeDLChatReaders(changes, chat);
                break;
            case "pin_message":
                if (!access.Admin || access.Kind is not ("group" or "channel") ||
                    Number("SELECT comment_root FROM dl_messages WHERE id=$p0", message) != 0)
                    throw new ArgumentException("forbidden");
                if (req.Enabled)
                    ExecuteContent("UPDATE dl_chats SET pin=$p1 WHERE id=$p0", chat, message);
                else
                    ExecuteContent("UPDATE dl_chats SET pin=0 WHERE id=$p0 AND pin=$p1", chat, message);
                ChangeDLChatReaders(changes, chat);
                break;
        }
        return new { ok = true };
    }
}
