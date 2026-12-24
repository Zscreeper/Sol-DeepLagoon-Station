using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private readonly Dictionary<long, int> _seenDLChatOrgRanks = new();
    private readonly HashSet<long> _changedDLChatOrganizationAssets = [];

    private void InitializeDLChatOrganizations()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS dl_org_links (
                chat_id INTEGER PRIMARY KEY REFERENCES dl_chats(id) ON DELETE CASCADE,
                org_id INTEGER NOT NULL, editor_uid TEXT NOT NULL, editor_account INTEGER NOT NULL REFERENCES accounts(id)
            );
            CREATE TABLE IF NOT EXISTS dl_org_styles (
                chat_id INTEGER PRIMARY KEY REFERENCES dl_org_links(chat_id) ON DELETE CASCADE,
                color TEXT NOT NULL, banner INTEGER NOT NULL DEFAULT 0, effects INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS dl_org_stickers (
                id INTEGER PRIMARY KEY AUTOINCREMENT, chat_id INTEGER NOT NULL REFERENCES dl_org_links(chat_id) ON DELETE CASCADE,
                label TEXT NOT NULL, media_id INTEGER NOT NULL REFERENCES dl_media(id), UNIQUE(chat_id,label)
            );
            CREATE INDEX IF NOT EXISTS dl_org_sticker_media ON dl_org_stickers(media_id);
            """);
    }

    private long DLChatOrganization(long chat) => Number("""
        SELECT l.org_id FROM dl_org_links l JOIN dl_chats c ON c.id=l.chat_id
        JOIN dl_members m ON m.chat_id=l.chat_id AND m.account_id=l.editor_account
        JOIN plus_members p ON p.club=l.org_id AND p.uid=l.editor_uid AND p.role>=2
        WHERE l.chat_id=$p0 AND m.left_at=0 AND m.banned=0 AND (c.owner_id=m.account_id OR m.role>0)
            AND c.moderated=0 AND c.deleted=0
        """, chat);

    private int DLChatOrganizationRank(long chat)
    {
        var org = DLChatOrganization(chat);
        return org == 0 ? 0 : OrgLevel(org);
    }

    private object DLChatOrganizationView(long chat, long account, string uid, bool admin, bool member)
    {
        var org = DLChatOrganization(chat);
        var rank = org == 0 ? 0 : OrgLevel(org);
        if (org != 0)
            _seenDLChatOrgRanks.TryAdd(chat, rank);
        var visible = rank > 0 && CanViewDLChatCommunity(chat, account) &&
            Number("SELECT appearance_hidden FROM dl_chats WHERE id=$p0", chat) == 0;
        var style = visible ? ContentRows("SELECT color,banner,effects FROM dl_org_styles WHERE chat_id=$p0",
            row => new { color = row.GetString(0), banner = row.GetInt64(1) > 0, effects = rank >= 5 && row.GetBoolean(2) }, chat)
            .SingleOrDefault() : null;
        var branding=visible?ContentRows("SELECT name,brand,color FROM plus_clubs WHERE id=$p0",
            row=>new {name=row.GetString(0),text=row.GetString(1),
                color=OrganizationColors[Math.Clamp(row.GetInt32(2),0,OrganizationColors.Length-1)]},org).SingleOrDefault():null;
        var options = admin ? MyOrganizations(uid).Where(entry => IsOrgMember(entry.Id, uid, editor: true))
            .Select(entry => new { id = entry.Id, name = entry.Name }).ToArray() : [];
        return new
        {
            id = org, rank, name = org == 0 ? "" : TubeString("SELECT name FROM plus_clubs WHERE id=$p0", org), style, options, branding,
            emoji = visible && member && rank >= 2 ? OrganizationEmoji(org) : [],
            can_style = admin && rank > 0 && IsOrgMember(org, uid, editor: true),
            can_unlink = admin && Number("SELECT 1 FROM dl_org_links WHERE chat_id=$p0", chat) != 0 &&
                (IsOrgMember(org, uid, editor: true) || Number("SELECT owner_id FROM dl_chats WHERE id=$p0", chat) == account),
        };
    }

    private long DLChatEmojiOrganization(long chat)
    {
        var org=DLChatOrganization(chat);
        return OrgLevel(org)>=2 && Number("SELECT appearance_hidden FROM dl_chats WHERE id=$p0",chat)==0?org:0;
    }

    private bool DLChatHasOrganizationEmoji(long chat,string emoji) =>
        Number("SELECT 1 FROM plus_emoji WHERE club=$p0 AND emoji=$p1",DLChatEmojiOrganization(chat),emoji)>0;

    private object DLChatOrganizationWrite(SiteRequest req, long account, string uid, long now, TwinkerPhoto[] photos,
        DLChatChanges changes)
    {
        var chat = req.Id;
        var role = RequireDLChatMember(chat, account, admin: true);
        RequireCommunity(role);
        RequireDLChatPublication(uid, account, now);
        var org = DLChatOrganization(chat);
        if (req.Action == "group_link")
        {
            if (req.ReplyId == 0)
            {
                // A chat owner can always sever its connection, even if the club has lost its editor.
                if (role.Owner != account && !IsOrgMember(org, uid, editor: true))
                    throw new ArgumentException("forbidden");
                ExecuteContent("DELETE FROM dl_org_links WHERE chat_id=$p0", chat);
            }
            else
            {
                if (!IsOrgMember(req.ReplyId, uid, editor: true) ||
                    org > 0 && org != req.ReplyId && role.Owner != account && !IsOrgMember(org, uid, editor: true))
                    throw new ArgumentException("forbidden");
                ExecuteContent("DELETE FROM dl_org_links WHERE chat_id=$p0 AND org_id<>$p1", chat, req.ReplyId);
                ExecuteContent("""
                    INSERT INTO dl_org_links VALUES($p0,$p1,$p2,$p3) ON CONFLICT(chat_id) DO UPDATE SET
                        editor_uid=excluded.editor_uid,editor_account=excluded.editor_account
                    """, chat, req.ReplyId, uid, account);
            }
        }
        else
        {
            var rank = org == 0 ? 0 : OrgLevel(org);
            if (rank == 0 || !IsOrgMember(org, uid, editor: true))
                throw new ArgumentException("forbidden");
            if (req.Action == "org_chat_style")
            {
                CheckDLChatStyle(req);
                if (req.Enabled && rank < 5 || photos.Length > 1)
                    throw new ArgumentException("forbidden");
                var banner = photos.Length > 0 ? SaveDLChatPhoto(photos[0]) : req.Cover == -1 ? 0 : -1;
                ExecuteContent("""
                    INSERT INTO dl_org_styles VALUES($p0,$p1,MAX($p2,0),$p3) ON CONFLICT(chat_id) DO UPDATE SET
                        color=excluded.color,banner=CASE WHEN $p2<0 THEN dl_org_styles.banner ELSE $p2 END,effects=excluded.effects
                    """, chat, req.Target, banner, req.Enabled);
            }
            else if (req.Action == "org_sticker_delete")
                ExecuteContent("DELETE FROM dl_org_stickers WHERE chat_id=$p0 AND id=$p1", chat, req.ReplyId);
            else
            {
                if (rank < 2 || photos.Length != 1)
                    throw new ArgumentException("forbidden");
                var title = DLChatText(req.Title, 48, multiLine: false);
                if (title.Length == 0)
                    throw SiteRequest.Invalid();
                if (Number("SELECT COUNT(*) FROM dl_org_stickers WHERE chat_id=$p0", chat) >= 20)
                    throw new ArgumentException("limit");
                if (ExecuteContent("INSERT OR IGNORE INTO dl_org_stickers(chat_id,label,media_id) VALUES($p0,$p1,$p2)",
                        chat, title, SaveDLChatPhoto(photos[0])) == 0)
                    throw new ArgumentException("already_done");
            }
        }
        ChangeDLChatReaders(changes, chat, invalidate: true);
        return new { ok = true };
    }

    private object DLChatOrganizationStickers(long chat, long account)
    {
        RequireDLChatMember(chat, account);
        if (DLChatOrganizationRank(chat) < 2)
            throw new ArgumentException("forbidden");
        var rows = ContentRows("SELECT id,label FROM dl_org_stickers WHERE chat_id=$p0 ORDER BY id",
            row => new { id = row.GetInt64(0), label = row.GetString(1) }, chat);
        return new { ok = true, rows };
    }

    private long DLChatOrganizationStickerImage(long id, long account)
    {
        var chat = Number("SELECT chat_id FROM dl_org_stickers WHERE id=$p0", id);
        if (chat == 0 || DLChatOrganizationRank(chat) < 2)
            return 0;
        RequireDLChatMember(chat, account);
        return Number("SELECT media_id FROM dl_org_stickers WHERE id=$p0", id);
    }

    private void TickDLChatOrganizations(List<DLChatChanges> updates)
    {
        foreach (var chat in _seenDLChatOrgRanks.Keys.ToArray())
        {
            var org = DLChatOrganization(chat);
            var rank = org == 0 ? 0 : OrgLevel(org);
            var oldRank = _seenDLChatOrgRanks[chat];
            if (org == 0)
                _seenDLChatOrgRanks.Remove(chat);
            else
                _seenDLChatOrgRanks[chat] = rank;
            if (rank == oldRank && !_changedDLChatOrganizationAssets.Contains(org))
                continue;
            var update = new DLChatChanges();
            ChangeDLChatReaders(update, chat, invalidate: true);
            updates.Add(update);
        }
        _changedDLChatOrganizationAssets.Clear();
    }
}
