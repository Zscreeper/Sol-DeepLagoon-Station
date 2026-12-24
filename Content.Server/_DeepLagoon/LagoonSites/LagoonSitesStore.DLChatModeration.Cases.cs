using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitializeDLChatCases()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS dl_cases (
                id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, item_id INTEGER NOT NULL,
                reporter_account INTEGER NOT NULL, reporter_uid TEXT NOT NULL,
                reporter_name TEXT NOT NULL, reason TEXT NOT NULL, created INTEGER NOT NULL,
                resolved INTEGER NOT NULL DEFAULT 0, resolution TEXT NOT NULL DEFAULT '',
                UNIQUE(kind,item_id,reporter_uid)
            );
            CREATE INDEX IF NOT EXISTS dl_case_expiry ON dl_cases(resolved) WHERE resolved>0;
            CREATE TABLE IF NOT EXISTS dl_case_items (
                id INTEGER PRIMARY KEY AUTOINCREMENT, case_id INTEGER NOT NULL REFERENCES dl_cases(id) ON DELETE CASCADE,
                item_id INTEGER NOT NULL, role TEXT NOT NULL, author_account INTEGER NOT NULL, actor_uid TEXT NOT NULL,
                actor_name TEXT NOT NULL, login TEXT NOT NULL, title TEXT NOT NULL, body TEXT NOT NULL,
                created INTEGER NOT NULL, edited INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS dl_case_items_parent ON dl_case_items(case_id,id DESC);
            CREATE UNIQUE INDEX IF NOT EXISTS dl_case_target ON dl_case_items(case_id) WHERE role='target';
            CREATE TABLE IF NOT EXISTS dl_case_photos (
                item_id INTEGER NOT NULL REFERENCES dl_case_items(id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 3),
                media_id INTEGER NOT NULL REFERENCES dl_media(id),
                PRIMARY KEY(item_id,slot)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS dl_case_photo_references ON dl_case_photos(media_id);
            CREATE TABLE IF NOT EXISTS dl_ban_sources (
                ban_id INTEGER PRIMARY KEY REFERENCES publication_bans(id) ON DELETE CASCADE,
                kind TEXT NOT NULL
            );
            """);
    }

    private void PruneDLChatCases(long cutoff) =>
        ExecuteContent("DELETE FROM dl_cases WHERE resolved>0 AND resolved<=$p0", cutoff);

    private bool DLChatPublicationBlocked(string uid, long accountId, long now) => Number("""
        SELECT 1 FROM publication_bans WHERE site=15 AND lifted=0 AND (expires=0 OR expires>$p0)
        AND ((target='account' AND $p1>0 AND subject=CAST($p1 AS TEXT)) OR (target='player' AND subject=$p2))
        LIMIT 1
        """, now, accountId, uid) == 1;

    private object ReportDLChat(SiteRequest req, SiteIdentity account, SiteActor actor)
    {
        if (req.Site != 15 || account.Site != 15 || !IsCurrent(account) || req.Id <= 0 ||
            req.Target is not ("message" or "profile" or "community") ||
            !Guid.TryParseExact(actor.Uid, "D", out var guid) || guid == Guid.Empty)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        var uid = guid.ToString();
        return InContentTransaction(() =>
        {
            long chat;
            switch (req.Target)
            {
                case "message":
                    chat = Number("SELECT chat_id FROM dl_messages WHERE id=$p0", req.Id);
                    if (chat == 0 || !CanReadDLChatMessage(chat, req.Id, account.Id))
                        throw new ArgumentException("not_found");
                    break;
                case "community":
                    chat = req.Id;
                    if (!CanViewDLChatCommunity(chat, account.Id) ||
                        Number("SELECT 1 FROM dl_chats WHERE id=$p0 AND appearance_hidden=0", chat) == 0)
                        throw new ArgumentException("not_found");
                    break;
                default:
                    chat = 0;
                    if (Number("""
                        SELECT 1 FROM accounts a LEFT JOIN dl_profiles p ON a.id=p.account_id
                        WHERE a.id=$p0 AND a.site=15 AND a.password_hash IS NOT NULL AND COALESCE(p.appearance_hidden,0)=0
                        """, req.Id) == 0)
                        throw new ArgumentException("not_found");
                    break;
            }

            var now = Now;
            RequireChange(ExecuteContent("""
                INSERT INTO dl_cases(kind,item_id,reporter_account,reporter_uid,reporter_name,reason,created)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6) ON CONFLICT(kind,item_id,reporter_uid) DO NOTHING
                """, req.Target, req.Id, account.Id, uid, LimitActorText(actor.Name), reason, now));
            var id = Number("SELECT last_insert_rowid()");
            switch (req.Target)
            {
                case "message":
                    // Capture only messages the reporter can currently see. Put the
                    // subject first in descending case-item order, ahead of context.
                    foreach (var neighbor in Enumerable.Reverse(DLChatEvidenceNeighbors(chat, req.Id, account.Id, false)))
                        SnapshotDLChatMessage(id, neighbor, "after");
                    foreach (var neighbor in Enumerable.Reverse(DLChatEvidenceNeighbors(chat, req.Id, account.Id, true)))
                        SnapshotDLChatMessage(id, neighbor, "before");
                    SnapshotDLChatMessage(id, req.Id, "target");
                    break;
                case "community":
                    SnapshotDLChatCommunity(id, req.Id);
                    break;
                case "profile":
                    SnapshotDLChatProfile(id, req.Id, now);
                    break;
            }
            Audit("player:" + uid, "dc_report", 15, account.Id, id, $"{req.Target} #{req.Id}");
            return new { ok = true };
        });
    }

    private void SnapshotDLChatMessage(long report, long message, string role)
    {
        RequireChange(ExecuteContent("""
            INSERT INTO dl_case_items(case_id,item_id,role,author_account,actor_uid,actor_name,login,title,body,
                created,edited)
            SELECT $p0,m.id,$p2,m.account_id,m.actor_uid,m.actor_name,COALESCE(a.login,''),'',m.body,
                m.created,m.edited
            FROM dl_messages m LEFT JOIN accounts a ON a.site=15 AND a.id=m.account_id WHERE m.id=$p1
            """, report, message, role));
        var evidence = Number("SELECT last_insert_rowid()");
        ExecuteContent("""
            INSERT INTO dl_case_photos(item_id,slot,media_id)
            SELECT $p0,p.slot,p.media_id FROM dl_message_photos p WHERE p.message_id=$p1
            """, evidence, message);
    }

    private void SnapshotDLChatCommunity(long report, long chat)
    {
        RequireChange(ExecuteContent("""
            INSERT INTO dl_case_items(case_id,item_id,role,author_account,actor_uid,actor_name,login,title,body,created,edited)
            SELECT $p0,c.id,'target',COALESCE(NULLIF(c.actor_account,0),c.owner_id),c.actor_uid,c.actor_name,
                COALESCE(a.login,''),c.title,c.bio,c.created,0
            FROM dl_chats c LEFT JOIN accounts a ON a.site=15 AND a.id=COALESCE(NULLIF(c.actor_account,0),c.owner_id)
            WHERE c.id=$p1
            """, report, chat));
        var evidence = Number("SELECT last_insert_rowid()");
        ExecuteContent("""
            INSERT INTO dl_case_photos(item_id,slot,media_id)
            SELECT $p0,0,avatar FROM dl_chats WHERE id=$p1 AND avatar>0
            UNION ALL SELECT $p0,1,banner FROM dl_org_styles WHERE chat_id=$p1 AND banner>0
            """, evidence, chat);
    }

    private void SnapshotDLChatProfile(long report, long account, long now)
    {
        RequireChange(ExecuteContent("""
            INSERT INTO dl_case_items(case_id,item_id,role,author_account,actor_uid,actor_name,login,title,body,created,edited)
            SELECT $p0,a.id,'target',a.id,COALESCE(p.actor_uid,''),COALESCE(p.actor_name,''),a.login,
                COALESCE(p.display,a.login),trim(COALESCE(p.bio,'') || char(10) || COALESCE(s.status,'') || char(10) ||
                    COALESCE(b.card,'') || char(10) || COALESCE(b.prices,'') || char(10) || COALESCE(b.hours,'') || char(10) ||
                    COALESCE(b.greeting,'') || char(10) || COALESCE(b.auto_text,''),char(10)),$p2,0
            FROM accounts a LEFT JOIN dl_profiles p ON p.account_id=a.id LEFT JOIN dl_styles s ON s.account_id=a.id
            LEFT JOIN dl_business b ON b.account_id=a.id WHERE a.id=$p1 AND a.site=15
            """, report, account, now));
        var evidence = Number("SELECT last_insert_rowid()");
        ExecuteContent("""
            INSERT INTO dl_case_photos(item_id,slot,media_id)
            SELECT $p0,0,avatar FROM dl_profiles WHERE account_id=$p1 AND avatar>0
            UNION ALL SELECT $p0,1,banner FROM dl_styles WHERE account_id=$p1 AND banner>0
            """, evidence, account);
    }
}
