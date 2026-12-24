namespace Content.Server._DeepLagoon.LagoonSites;

public sealed record DLChatLimits(int Group = 200, int Channel = 1000, int Messages = 5, int Directs = 10, int Invites = 10,
    int MessageSeconds = 5, int DirectSeconds = 600, int InviteSeconds = 600);

public sealed class DLChatChanges
{
    public readonly HashSet<long> Accounts = new();
    public long Chat;
    public long Message;
    internal long SentId;
    public bool Invalidate;
}

public sealed partial class LagoonSitesStore
{
    private const int DLChatSite = 15;
    private const long DLChatRetention = 90 * 86400;
    internal const long DLChatPhotoCapacity = 6L * 1024 * 1024 * 1024;
    public DLChatLimits ChatLimits { get; set; } = new();

    private void InitializeDLChat()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS dl_profiles (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), display TEXT NOT NULL, bio TEXT NOT NULL,
                avatar INTEGER NOT NULL DEFAULT 0, appearance_hidden INTEGER NOT NULL DEFAULT 0,
                actor_uid TEXT NOT NULL DEFAULT '', actor_name TEXT NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS dl_chats (
                id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL CHECK(kind IN ('direct','group','channel','saved')),
                title TEXT NOT NULL, bio TEXT NOT NULL, avatar INTEGER NOT NULL DEFAULT 0, public INTEGER NOT NULL DEFAULT 0,
                owner_id INTEGER NOT NULL REFERENCES accounts(id), created INTEGER NOT NULL,
                last_message INTEGER NOT NULL DEFAULT 0, activity INTEGER NOT NULL DEFAULT 0,
                deleted INTEGER NOT NULL DEFAULT 0, pin INTEGER NOT NULL DEFAULT 0,
                moderated INTEGER NOT NULL DEFAULT 0, appearance_hidden INTEGER NOT NULL DEFAULT 0,
                actor_uid TEXT NOT NULL DEFAULT '', actor_name TEXT NOT NULL DEFAULT '', actor_account INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS dl_deleted_chats ON dl_chats(deleted) WHERE deleted>0;
            CREATE INDEX IF NOT EXISTS dl_public_chats ON dl_chats(id DESC) WHERE public=1 AND deleted=0;
            CREATE TABLE IF NOT EXISTS dl_order (id INTEGER PRIMARY KEY CHECK(id=1), current INTEGER NOT NULL);
            INSERT OR IGNORE INTO dl_order VALUES(1,0);
            CREATE TABLE IF NOT EXISTS dl_directs (
                first_id INTEGER NOT NULL REFERENCES accounts(id), second_id INTEGER NOT NULL REFERENCES accounts(id),
                chat_id INTEGER NOT NULL UNIQUE REFERENCES dl_chats(id) ON DELETE CASCADE,
                PRIMARY KEY(first_id,second_id), CHECK(first_id<=second_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dl_members (
                chat_id INTEGER NOT NULL REFERENCES dl_chats(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id), role INTEGER NOT NULL DEFAULT 0,
                joined INTEGER NOT NULL, visible_after INTEGER NOT NULL DEFAULT 0, read_id INTEGER NOT NULL DEFAULT 0,
                muted INTEGER NOT NULL DEFAULT 0, pinned INTEGER NOT NULL DEFAULT 0, favorite INTEGER NOT NULL DEFAULT 0,
                banned INTEGER NOT NULL DEFAULT 0, left_at INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY(chat_id,account_id)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS dl_member_inbox ON dl_members(account_id,chat_id) WHERE left_at=0 AND banned=0;
            CREATE TABLE IF NOT EXISTS dl_messages (
                id INTEGER PRIMARY KEY AUTOINCREMENT, chat_id INTEGER NOT NULL REFERENCES dl_chats(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id), actor_uid TEXT NOT NULL,
                actor_name TEXT NOT NULL, character TEXT NOT NULL, body TEXT NOT NULL, created INTEGER NOT NULL,
                edited INTEGER NOT NULL DEFAULT 0, deleted INTEGER NOT NULL DEFAULT 0,
                reply_id INTEGER NOT NULL DEFAULT 0, forward_name TEXT NOT NULL DEFAULT '',
                comment_root INTEGER NOT NULL DEFAULT 0, nonce TEXT NOT NULL DEFAULT '', moderated INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS dl_messages_chat ON dl_messages(chat_id,comment_root,id);
            CREATE INDEX IF NOT EXISTS dl_visible_history ON dl_messages(chat_id,id) WHERE deleted=0 AND moderated=0;
            CREATE INDEX IF NOT EXISTS dl_message_expiry ON dl_messages(deleted) WHERE deleted>0;
            CREATE UNIQUE INDEX IF NOT EXISTS dl_message_nonce ON dl_messages(chat_id,account_id,nonce) WHERE nonce<>'';
            CREATE TABLE IF NOT EXISTS dl_hidden_messages (
                message_id INTEGER NOT NULL REFERENCES dl_messages(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id), hidden_at INTEGER NOT NULL,
                PRIMARY KEY(message_id,account_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dl_blocks (
                account_id INTEGER NOT NULL REFERENCES accounts(id), target_id INTEGER NOT NULL REFERENCES accounts(id),
                PRIMARY KEY(account_id,target_id), CHECK(account_id<>target_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dl_invites (
                id INTEGER PRIMARY KEY AUTOINCREMENT, chat_id INTEGER NOT NULL REFERENCES dl_chats(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id), inviter INTEGER NOT NULL REFERENCES accounts(id),
                created INTEGER NOT NULL, closed INTEGER NOT NULL DEFAULT 0
            );
            CREATE UNIQUE INDEX IF NOT EXISTS dl_invite_pending ON dl_invites(chat_id,account_id) WHERE closed=0;
            CREATE INDEX IF NOT EXISTS dl_invites_account ON dl_invites(account_id,id) WHERE closed=0;
            CREATE TABLE IF NOT EXISTS dl_links (
                token TEXT PRIMARY KEY, chat_id INTEGER NOT NULL REFERENCES dl_chats(id) ON DELETE CASCADE,
                issuer INTEGER NOT NULL REFERENCES accounts(id), created INTEGER NOT NULL, revoked INTEGER NOT NULL DEFAULT 0
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS dl_links_chat ON dl_links(chat_id,created);
            CREATE TABLE IF NOT EXISTS dl_limits (
                id INTEGER PRIMARY KEY AUTOINCREMENT, actor_uid TEXT NOT NULL, action TEXT NOT NULL, at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS dl_limits_lookup ON dl_limits(actor_uid,action,at);
            CREATE INDEX IF NOT EXISTS dl_limits_expiry ON dl_limits(at);
            CREATE TABLE IF NOT EXISTS dl_reactions (
                message_id INTEGER NOT NULL REFERENCES dl_messages(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id), reaction TEXT NOT NULL,
                PRIMARY KEY(message_id,account_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dl_media (
                id INTEGER PRIMARY KEY AUTOINCREMENT, digest BLOB NOT NULL UNIQUE,
                original BLOB NOT NULL, thumbnail BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS dl_media_usage (
                id INTEGER PRIMARY KEY CHECK(id=1), bytes INTEGER NOT NULL CHECK(bytes>=0)
            );
            INSERT OR IGNORE INTO dl_media_usage VALUES(1,0);
            CREATE TRIGGER IF NOT EXISTS dl_media_add AFTER INSERT ON dl_media BEGIN
                UPDATE dl_media_usage SET bytes=bytes+length(new.original)+length(new.thumbnail) WHERE id=1;
            END;
            CREATE TRIGGER IF NOT EXISTS dl_media_remove AFTER DELETE ON dl_media BEGIN
                UPDATE dl_media_usage SET bytes=bytes-length(old.original)-length(old.thumbnail) WHERE id=1;
            END;
            CREATE TABLE IF NOT EXISTS dl_message_photos (
                message_id INTEGER NOT NULL REFERENCES dl_messages(id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 3), media_id INTEGER NOT NULL REFERENCES dl_media(id),
                PRIMARY KEY(message_id,slot)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS dl_photo_references ON dl_message_photos(media_id);
            CREATE INDEX IF NOT EXISTS dl_profile_photo ON dl_profiles(avatar) WHERE avatar>0;
            CREATE INDEX IF NOT EXISTS dl_chat_photo ON dl_chats(avatar) WHERE avatar>0;
            """);
        InitializeDLChatCases();
        InitializeDLChatPreferences();
        InitializeDLChatOrganizations();
    }

    private long NextDLChatActivity() => Number("UPDATE dl_order SET current=current+1 WHERE id=1 RETURNING current");

    private void PruneDLChat(long cutoff)
    {
        PruneDLChatCases(cutoff);
        ExecuteContent("""
            DELETE FROM dl_limits WHERE at<=$p1;
            DELETE FROM dl_invites WHERE closed>0 AND closed<=$p0;
            DELETE FROM dl_links WHERE revoked>0 AND revoked<=$p0;
            """, cutoff, cutoff + DLChatRetention -
                Math.Max(ChatLimits.MessageSeconds, Math.Max(ChatLimits.DirectSeconds, ChatLimits.InviteSeconds)));
        PruneDLChatMessages(cutoff);
        ExecuteContent("""
            DELETE FROM dl_chats AS c WHERE deleted>0 AND deleted<=$p0 AND moderated=0
                AND NOT EXISTS (SELECT 1 FROM dl_messages m WHERE m.chat_id=c.id)
            """, cutoff);
    }
}
