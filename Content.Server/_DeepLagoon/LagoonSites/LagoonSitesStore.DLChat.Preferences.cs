using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitializeDLChatPreferences()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS dl_styles (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), color TEXT NOT NULL, status TEXT NOT NULL,
                animation INTEGER NOT NULL, banner INTEGER NOT NULL DEFAULT 0, background TEXT NOT NULL,
                banner_theme TEXT NOT NULL DEFAULT '', background_photo INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS dl_group_styles (
                chat_id INTEGER PRIMARY KEY REFERENCES dl_chats(id) ON DELETE CASCADE,
                color TEXT NOT NULL, background TEXT NOT NULL, banner_theme TEXT NOT NULL DEFAULT '', effects INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS dl_notifications (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), mode TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS dl_folders (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES accounts(id),
                title TEXT NOT NULL, UNIQUE(account_id,title)
            );
            CREATE TABLE IF NOT EXISTS dl_folder_chats (
                folder_id INTEGER NOT NULL REFERENCES dl_folders(id) ON DELETE CASCADE,
                chat_id INTEGER NOT NULL REFERENCES dl_chats(id) ON DELETE CASCADE, PRIMARY KEY(folder_id,chat_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dl_sticker_packs (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES accounts(id),
                title TEXT NOT NULL, UNIQUE(account_id,title)
            );
            CREATE TABLE IF NOT EXISTS dl_stickers (
                id INTEGER PRIMARY KEY AUTOINCREMENT, pack_id INTEGER NOT NULL REFERENCES dl_sticker_packs(id) ON DELETE CASCADE,
                label TEXT NOT NULL, media_id INTEGER NOT NULL REFERENCES dl_media(id), UNIQUE(pack_id,label)
            );
            CREATE INDEX IF NOT EXISTS dl_sticker_media ON dl_stickers(media_id);
            CREATE TABLE IF NOT EXISTS dl_scheduled (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES accounts(id),
                chat_id INTEGER NOT NULL REFERENCES dl_chats(id) ON DELETE CASCADE, due INTEGER NOT NULL,
                uid TEXT NOT NULL, name TEXT NOT NULL, character TEXT NOT NULL, body TEXT NOT NULL,
                reply INTEGER NOT NULL, kind TEXT NOT NULL, failed INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS dl_scheduled_owner ON dl_scheduled(account_id,id);
            CREATE INDEX IF NOT EXISTS dl_scheduled_due ON dl_scheduled(due,id) WHERE failed=0;
            CREATE TABLE IF NOT EXISTS dl_scheduled_photos (
                scheduled_id INTEGER NOT NULL REFERENCES dl_scheduled(id) ON DELETE CASCADE, slot INTEGER NOT NULL,
                media_id INTEGER NOT NULL REFERENCES dl_media(id), PRIMARY KEY(scheduled_id,slot)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS dl_scheduled_media ON dl_scheduled_photos(media_id);
            CREATE TABLE IF NOT EXISTS dl_business (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), greeting TEXT NOT NULL, hours TEXT NOT NULL,
                card TEXT NOT NULL, prices TEXT NOT NULL, auto_text TEXT NOT NULL, catalog TEXT NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS dl_business_hours (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), weekdays INTEGER NOT NULL,
                opens INTEGER NOT NULL, closes INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS dl_business_replies (
                business INTEGER NOT NULL REFERENCES accounts(id), peer INTEGER NOT NULL REFERENCES accounts(id),
                sent INTEGER NOT NULL, PRIMARY KEY(business,peer)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dl_business_templates (
                id INTEGER PRIMARY KEY AUTOINCREMENT, business INTEGER NOT NULL REFERENCES accounts(id),
                label TEXT NOT NULL, body TEXT NOT NULL, UNIQUE(business,label)
            );
            CREATE TABLE IF NOT EXISTS dl_business_staff (
                business INTEGER NOT NULL REFERENCES accounts(id), staff INTEGER NOT NULL REFERENCES accounts(id),
                accepted INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(business,staff)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dl_business_queue (
                id INTEGER PRIMARY KEY AUTOINCREMENT, business INTEGER NOT NULL REFERENCES accounts(id),
                requester INTEGER NOT NULL REFERENCES accounts(id), label TEXT NOT NULL, created INTEGER NOT NULL,
                status TEXT NOT NULL DEFAULT 'open', assignee INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS dl_business_queue_owner ON dl_business_queue(business,id);
            CREATE INDEX IF NOT EXISTS dl_business_queue_requester ON dl_business_queue(requester,id);
            CREATE TABLE IF NOT EXISTS dl_business_queue_tags (
                request INTEGER PRIMARY KEY REFERENCES dl_business_queue(id) ON DELETE CASCADE,
                label TEXT NOT NULL
            );
            """);
        if (Number("SELECT COUNT(*) FROM pragma_table_info('dl_styles') WHERE name='banner_theme'") == 0)
            ExecuteContent("ALTER TABLE dl_styles ADD COLUMN banner_theme TEXT NOT NULL DEFAULT ''");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('dl_styles') WHERE name='background_photo'") == 0)
            ExecuteContent("ALTER TABLE dl_styles ADD COLUMN background_photo INTEGER NOT NULL DEFAULT 0");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('dl_group_styles') WHERE name='banner_theme'") == 0)
            ExecuteContent("ALTER TABLE dl_group_styles ADD COLUMN banner_theme TEXT NOT NULL DEFAULT ''");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('dl_group_styles') WHERE name='effects'") == 0)
            ExecuteContent("ALTER TABLE dl_group_styles ADD COLUMN effects INTEGER NOT NULL DEFAULT 0");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('dl_business') WHERE name='catalog'") == 0)
            ExecuteContent("ALTER TABLE dl_business ADD COLUMN catalog TEXT NOT NULL DEFAULT ''");
    }

    private object DLChatCapabilities(long id)
    {
        var tier = OwnerTier(id);
        return new
        {
            folders = PremiumLimit("dlchat.folders", tier, 2, 4, 8, 15, 30),
            stickers = PremiumLimit("dlchat.stickers", tier, 0, 0, 2, 5, 15),
            schedule = PremiumLimit("dlchat.scheduled", tier, 0, 0, 5, 20, 50),
            color = tier >= 1, background = tier >= 2, banner = tier >= 2, animate = tier >= 3, gradient = tier >= 3,
            community_color = tier >= 2, community_theme = tier >= 3, community_effects = tier >= 4,
            reaction = tier >= 1, auto = tier >= 3, business = tier >= 3,
        };
    }

    private object? ReadDLChatStyle(long id, long viewer)
    {
        if (Number("SELECT 1 FROM dl_profiles WHERE account_id=$p0 AND appearance_hidden>0", id) != 0 ||
            id != viewer && DLChatBlocked(id, viewer))
            return null;
        var tier = OwnerTier(id);
        if (tier == 0)
            return null;
        return ContentRows("SELECT color,status,animation,banner,background,banner_theme,background_photo FROM dl_styles WHERE account_id=$p0",
            row => new
            {
                color = row.GetString(0) == "aurora" && tier < 3 ? "" : row.GetString(0),
                status = row.GetString(1), animate = tier >= 3 && row.GetBoolean(2),
                banner = tier >= 2 && row.GetInt64(3) > 0, background = id == viewer && tier >= 2 ? row.GetString(4) : "",
                banner_theme = tier >= 2 ? row.GetString(5) : "",
                background_photo = id == viewer && tier >= 2 && row.GetInt64(6) > 0,
            }, id).SingleOrDefault();
    }

    private static void CheckDLChatStyle(SiteRequest req)
    {
        if (req.Target is not ("" or "amber" or "lagoon" or "violet") || req.Kind is not ("" or "grid" or "waves" or "dusk"))
            throw SiteRequest.Invalid();
    }

    private object WriteDLChatStyle(SiteRequest req, long account, string uid, TwinkerPhoto[] photos, long now, DLChatChanges changes)
    {
        RequireDLChatPublication(uid, account, now);
        CheckDLChatStyle(req with { Target = req.Target == "aurora" && req.Action == "chat_style" ? "" : req.Target });
        if (req.Material is not ("" or "lagoon" or "orbit" or "dawn"))
            throw SiteRequest.Invalid();
        var tier = OwnerTier(account);
        if (req.Action == "group_style")
        {
            var group = RequireDLChatMember(req.Id, account, admin: true);
            RequireCommunity(group);
            if (group.Owner != account || tier < 2 || photos.Length != 0 ||
                tier < 3 && (req.Kind != "" || req.Material != "") || tier < 4 && req.Enabled)
                throw new ArgumentException("forbidden");
            ExecuteContent("""
                INSERT INTO dl_group_styles(chat_id,color,background,banner_theme,effects) VALUES($p0,$p1,$p2,$p3,$p4)
                ON CONFLICT(chat_id) DO UPDATE SET color=excluded.color,
                    background=CASE WHEN $p5<3 THEN dl_group_styles.background ELSE excluded.background END,
                    banner_theme=CASE WHEN $p5<3 THEN dl_group_styles.banner_theme ELSE excluded.banner_theme END,
                    effects=CASE WHEN $p5<4 THEN dl_group_styles.effects ELSE excluded.effects END
                """, req.Id, req.Target, req.Kind, req.Material, req.Enabled, tier);
            ChangeDLChatReaders(changes, req.Id, invalidate: true);
        }
        else
        {
            if (photos.Length > 1)
                throw SiteRequest.Invalid();
            if (tier < 1 || tier < 2 && (req.Kind != "" || req.Material != "" || photos.Length > 0) ||
                tier < 3 && (req.Enabled || req.Target == "aurora"))
                throw new ArgumentException("forbidden");
            var banner = photos.Length == 1 ? SaveDLChatPhoto(photos[0]) : req.Cover == -1 ? 0 : -1;
            ExecuteContent("""
                INSERT INTO dl_styles(account_id,color,status,animation,banner,background,banner_theme)
                    VALUES($p0,$p1,$p2,$p3,MAX($p4,0),$p5,$p6)
                ON CONFLICT(account_id) DO UPDATE SET color=excluded.color,status=excluded.status,
                    animation=CASE WHEN $p7<3 THEN dl_styles.animation ELSE excluded.animation END,
                    banner=CASE WHEN $p4<0 THEN dl_styles.banner ELSE $p4 END,
                    background=CASE WHEN $p7<2 THEN dl_styles.background ELSE excluded.background END,
                    banner_theme=CASE WHEN $p7<2 THEN dl_styles.banner_theme ELSE excluded.banner_theme END
                """, account, req.Target, DLChatText(req.Display, 48, multiLine: false), req.Enabled, banner, req.Kind, req.Material, tier);
            TouchDLChatProfileReaders(account, changes);
        }
        return new { ok = true };
    }

    private object? ReadDLChatGroupStyle(long chat)
    {
        var owner = Number("SELECT owner_id FROM dl_chats WHERE id=$p0 AND appearance_hidden=0 AND moderated=0 AND deleted=0", chat);
        var tier = owner != 0 ? OwnerTier(owner) : 0;
        return tier < 2 ? null : ContentRows("SELECT color,background,banner_theme,effects FROM dl_group_styles WHERE chat_id=$p0",
            row => new { color = row.GetString(0), background = tier >= 3 ? row.GetString(1) : "",
                banner_theme = tier >= 3 ? row.GetString(2) : "", effects = tier >= 4 && row.GetBoolean(3) }, chat).SingleOrDefault();
    }

    private object WriteDLChatBackground(long account, string uid, TwinkerPhoto[] photos, long now, DLChatChanges changes)
    {
        RequireDLChatPublication(uid, account, now);
        if (photos.Length > 1)
            throw SiteRequest.Invalid();
        if (photos.Length == 1 && OwnerTier(account) < 2)
            throw new ArgumentException("forbidden");
        var image = photos.Length == 1 ? SaveDLChatPhoto(photos[0]) : 0;
        ExecuteContent("""
            INSERT INTO dl_styles(account_id,color,status,animation,banner,background,background_photo)
                VALUES($p0,'','',0,0,'',$p1) ON CONFLICT(account_id) DO UPDATE SET background_photo=excluded.background_photo
            """, account, image);
        changes.Accounts.Add(account);
        changes.Invalidate = true;
        return new { ok = true };
    }

    private List<object> DLChatFolders(long account) => ContentRows("""
        SELECT id,title FROM dl_folders WHERE account_id=$p0 ORDER BY id
        """, row => new { id = row.GetInt64(0), title = row.GetString(1) }, account);

    private object ChangeDLChatFolder(SiteRequest req, long account)
    {
        var id = req.Id;
        switch (req.Action)
        {
            case "folder_save":
                var name = DLChatText(req.Title, 48, multiLine: false);
                if (name.Length == 0)
                    throw SiteRequest.Invalid();
                if (Number("SELECT 1 FROM dl_folders WHERE account_id=$p0 AND title=$p1 AND id<>$p2", account, name, id) > 0)
                    throw new ArgumentException("already_done");
                if (req.Id == 0)
                {
                    if (Number("SELECT COUNT(*) FROM dl_folders WHERE account_id=$p0", account) >=
                        PremiumLimit("dlchat.folders", OwnerTier(account), 2, 4, 8, 15, 30))
                        throw new ArgumentException("limit");
                    id = Number("INSERT INTO dl_folders(account_id,title) VALUES($p0,$p1) RETURNING id", account, name);
                }
                else if (ExecuteContent("UPDATE dl_folders SET title=$p2 WHERE id=$p0 AND account_id=$p1", id, account, name) == 0)
                    throw new ArgumentException("not_found");
                break;
            case "folder_remove":
                ExecuteContent("DELETE FROM dl_folders WHERE id=$p0 AND account_id=$p1", id, account);
                break;
            case "folder_chat":
                RequireDLChatMember(req.ReplyId, account);
                if (Number("SELECT 1 FROM dl_folders WHERE id=$p0 AND account_id=$p1", id, account) == 0)
                    throw new ArgumentException("not_found");
                if (req.Enabled)
                {
                    if (Number("SELECT COUNT(*) FROM dl_folder_chats WHERE folder_id=$p0", id) >= 500)
                        throw new ArgumentException("limit");
                    ExecuteContent("INSERT OR IGNORE INTO dl_folder_chats VALUES($p0,$p1)", id, req.ReplyId);
                }
                else
                    ExecuteContent("DELETE FROM dl_folder_chats WHERE folder_id=$p0 AND chat_id=$p1", id, req.ReplyId);
                break;
        }
        return new { ok = true, id };
    }

    private object DLChatStickerPacks(long account)
    {
        var packs = ContentRows("SELECT id,title FROM dl_sticker_packs WHERE account_id=$p0 ORDER BY id",
            row => new { id = row.GetInt64(0), title = row.GetString(1) }, account);
        var stickers = ContentRows("""
            SELECT s.id,s.pack_id,s.label FROM dl_stickers s JOIN dl_sticker_packs p ON p.id=s.pack_id
            WHERE p.account_id=$p0 ORDER BY s.id
            """, row => new { id = row.GetInt64(0), pack = row.GetInt64(1), label = row.GetString(2) }, account);
        return new { ok = true, packs, stickers };
    }

    private object ChangeDLChatSticker(SiteRequest req, long account, string uid, TwinkerPhoto[] photos, long now)
    {
        if (req.Action == "pack_delete")
        {
            ExecuteContent("DELETE FROM dl_sticker_packs WHERE id=$p0 AND account_id=$p1", req.Id, account);
            return new { ok = true };
        }

        RequireDLChatPublication(uid, account, now);
        var limit = PremiumLimit("dlchat.stickers", OwnerTier(account), 0, 0, 2, 5, 15);
        if (limit == 0)
            throw new ArgumentException("forbidden");
        var title = DLChatText(req.Title, 48, multiLine: false);
        if (title.Length == 0)
            throw SiteRequest.Invalid();
        if (req.Action == "pack_create")
        {
            if (Number("SELECT COUNT(*) FROM dl_sticker_packs WHERE account_id=$p0", account) >= limit)
                throw new ArgumentException("limit");
            if (ExecuteContent("INSERT OR IGNORE INTO dl_sticker_packs(account_id,title) VALUES($p0,$p1)", account, title) == 0)
                throw new ArgumentException("already_done");
        }
        else
        {
            if (photos.Length != 1 || Number("SELECT 1 FROM dl_sticker_packs WHERE id=$p0 AND account_id=$p1", req.Id, account) == 0)
                throw new ArgumentException("not_found");
            if (Number("SELECT COUNT(*) FROM dl_stickers WHERE pack_id=$p0", req.Id) >= 12)
                throw new ArgumentException("limit");
            if (ExecuteContent("INSERT OR IGNORE INTO dl_stickers(pack_id,label,media_id) VALUES($p0,$p1,$p2)",
                    req.Id, title, SaveDLChatPhoto(photos[0])) == 0)
                throw new ArgumentException("already_done");
        }
        return new { ok = true };
    }
}
