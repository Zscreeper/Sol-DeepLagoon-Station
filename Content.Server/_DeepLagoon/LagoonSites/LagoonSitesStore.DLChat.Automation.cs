using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object SaveDLChatScheduled(SiteRequest req, SiteIdentity identity, SiteActor actor, string uid, TwinkerPhoto[] photos, long now)
    {
        var account = identity.Id;
        var access = RequireDLChatMember(req.Id, account);
        RequireDLChatPublication(uid, account, now);
        if (access.Kind == "direct" && DLChatBlocked(account, DLChatPeer(req.Id, account)))
            throw new ArgumentException("blocked");
        if (access.Kind == "channel" && req.Kind != "comment" && !access.Admin ||
            req.ReplyId > 0 && !CanReadDLChatMessage(req.Id, req.ReplyId, account))
            throw new ArgumentException("forbidden");
        var limit = PremiumLimit("dlchat.scheduled", OwnerTier(account), 0, 0, 5, 20, 50);
        if (Number("SELECT COUNT(*) FROM dl_scheduled WHERE account_id=$p0", account) >= limit)
            throw new ArgumentException("limit");
        var text = DLChatText(req.Text, 4096, unicode: true);
        if (req.After <= now || req.After > now + 90 * 86400 || text.Length == 0 && photos.Length == 0)
            throw SiteRequest.Invalid();
        var id = Number("""
            INSERT INTO dl_scheduled(account_id,chat_id,due,uid,name,character,body,reply,kind)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8) RETURNING id
            """, account, req.Id, req.After, uid, LimitActorText(actor.Name), LimitActorText(actor.Character), text,
            req.ReplyId, req.Kind);
        for (var slot = 0; slot < photos.Length; slot++)
            ExecuteContent("INSERT INTO dl_scheduled_photos VALUES($p0,$p1,$p2)", id, slot, SaveDLChatPhoto(photos[slot]));
        return new { ok = true, id };
    }

    private object DLChatScheduled(long account, long chat)
    {
        if (chat != 0)
            RequireDLChatMember(chat, account);
        var rows = ContentRows("""
            SELECT s.id,s.chat_id,s.due,substr(s.body,1,160),s.failed FROM dl_scheduled s
            WHERE s.account_id=$p0 AND ($p1=0 OR s.chat_id=$p1) ORDER BY s.due LIMIT 50
            """, row => new
        {
            id = row.GetInt64(0), chat_id = row.GetInt64(1), due = row.GetInt64(2), text = row.GetString(3), failed = row.GetBoolean(4),
        }, account, chat);
        return new { ok = true, rows };
    }

    private sealed record DLScheduled(long Id, SiteIdentity Identity, SiteActor Actor, SiteRequest Request);

    private List<DLChatChanges> TickDLChatScheduled(long now)
    {
        var result = new List<DLChatChanges>();
        var due = ContentRows("""
            SELECT s.id,a.id,a.login,a.revision,s.uid,s.name,s.character,s.chat_id,s.body,s.reply,s.kind
            FROM dl_scheduled s JOIN accounts a ON a.id=s.account_id
            WHERE s.failed=0 AND s.due<=$p0 ORDER BY s.due,s.id LIMIT 50
            """, row => new DLScheduled(row.GetInt64(0),
            new SiteIdentity(DLChatSite, row.GetInt64(1), row.GetString(2), row.GetInt32(3)),
            new SiteActor(row.GetString(4), row.GetString(5), row.GetString(6)),
            new SiteRequest("send", Site: DLChatSite, Id: row.GetInt64(7), Text: row.GetString(8), ReplyId: row.GetInt64(9),
                Kind: row.GetString(10), Nonce: "scheduled:" + row.GetInt64(0))), now);
        foreach (DLScheduled row in due)
        {
            var change = new DLChatChanges();
            try
            {
                InContentTransaction(() =>
                {
                    SendDLChat(row.Request, row.Identity, row.Actor, row.Actor.Uid, [], now, change, scheduled: row.Id);
                    ExecuteContent("DELETE FROM dl_scheduled WHERE id=$p0", row.Id);
                    Audit("player:" + row.Actor.Uid, "dc_scheduled_send", DLChatSite, row.Identity.Id, change.SentId, "");
                    return true;
                });
                if (change.Accounts.Count != 0)
                    result.Add(change);
            }
            catch (ArgumentException e)
            {
                if (e.Message == "rate_limited")
                    ExecuteContent("UPDATE dl_scheduled SET due=$p1 WHERE id=$p0", row.Id, now + 15);
                else
                    ExecuteContent("UPDATE dl_scheduled SET failed=1 WHERE id=$p0", row.Id);
            }
        }
        return result;
    }

    private object DLChatBusiness(SiteRequest req, SiteIdentity identity, string uid, long now)
    {
        var account = identity.Id;
        var business = req.Id == 0 ? account : req.Id;
        var tier = OwnerTier(business);
        var own = account == business;
        if (req.Action == "staff_accept")
        {
            if (req.Enabled)
            {
                if (tier < 3 || DLChatBlocked(account, business) || !DLBusinessVisible(business))
                    throw new ArgumentException("forbidden");
                if (ExecuteContent("UPDATE dl_business_staff SET accepted=1 WHERE business=$p0 AND staff=$p1", business, account) == 0)
                    throw new ArgumentException("not_found");
            }
            else
            {
                ExecuteContent("DELETE FROM dl_business_staff WHERE business=$p0 AND staff=$p1", business, account);
                ReleaseDLBusinessRequests(business, account);
            }
            return new { ok = true };
        }

        if (req.Action == "business" && own)
        {
            var teams = ContentRows("""
                SELECT s.business,a.login,s.accepted,
                    COALESCE(x.tier>=3,0) AND COALESCE(p.appearance_hidden,0)=0 AND NOT EXISTS (
                        SELECT 1 FROM dl_blocks WHERE (account_id=$p0 AND target_id=s.business)
                            OR (account_id=s.business AND target_id=$p0))
                FROM dl_business_staff s JOIN accounts a ON a.id=s.business
                LEFT JOIN dl_profiles p ON p.account_id=s.business
                LEFT JOIN plus_access x ON x.uid=a.owner_uid AND x.until>CAST(strftime('%s','now') AS INTEGER)
                WHERE s.staff=$p0 ORDER BY s.business LIMIT 50
                """, r => new { id = r.GetInt64(0), login = r.GetString(1), accepted = r.GetBoolean(2), active = r.GetBoolean(3) }, account);
            return new { ok = true, teams, card = ReadDLBusinessCard(account, account), can_manage = tier >= 3,
                queue = tier >= 3 ? DLBusinessQueue(business, account, staff: false) : Array.Empty<object>(),
                templates = tier >= 3 ? DLBusinessTemplates(business) : Array.Empty<object>(),
                staff = tier >= 3 ? ContentRows("""
                    SELECT s.staff,a.login,s.accepted FROM dl_business_staff s JOIN accounts a ON a.id=s.staff
                    WHERE s.business=$p0 ORDER BY s.staff LIMIT 30
                    """, r => new { id = r.GetInt64(0), login = r.GetString(1), accepted = r.GetBoolean(2) }, account).ToArray()
                    : Array.Empty<object>() };
        }

        if (req.Action == "business_save")
        {
            RequireDLChatPublication(uid, account, now);
            if (!own || tier < 3)
                throw new ArgumentException("forbidden");
            if (req.Kind is not ("" or "shift") || req.Kind == "shift" &&
                (req.ReplyId is < 1 or > 127 || req.After is < 0 or >= 1440 || req.Minutes <= req.After || req.Minutes > 1440))
                throw SiteRequest.Invalid();
            if (req.Kind == "shift")
                ExecuteContent("""
                    INSERT INTO dl_business_hours VALUES($p0,$p1,$p2,$p3) ON CONFLICT(account_id) DO UPDATE SET
                        weekdays=excluded.weekdays,opens=excluded.opens,closes=excluded.closes
                    """, account, req.ReplyId, req.After, req.Minutes);
            else
                ExecuteContent("DELETE FROM dl_business_hours WHERE account_id=$p0", account);
            ExecuteContent("""
                INSERT INTO dl_business(account_id,greeting,hours,card,prices,auto_text,catalog)
                    VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6) ON CONFLICT(account_id) DO UPDATE SET
                    greeting=excluded.greeting,hours=excluded.hours,card=excluded.card,prices=excluded.prices,
                    auto_text=excluded.auto_text,catalog=excluded.catalog
                """, account, DLChatText(req.Display, 96), DLChatText(req.Title, 128), DLChatText(req.Bio, 600),
                DLChatText(req.Query, 120), DLChatText(req.Text, 500), DLChatText(req.Material, 600));
            return new { ok = true };
        }

        if (tier < 3 || !own && (DLChatBlocked(account, business) || !DLBusinessVisible(business)))
            throw new ArgumentException("forbidden");
        var staff = Number("SELECT 1 FROM dl_business_staff WHERE business=$p0 AND staff=$p1 AND accepted=1", business, account) != 0;
        if (req.Action == "business")
        {
            var card = ReadDLBusinessCard(business, account);
            var canOpen = !staff && card != null && Number("""
                SELECT 1 FROM dl_business_queue WHERE business=$p0 AND requester=$p1 AND status<>'closed'
                """, business, account) == 0;
            return new { ok = true, card, can_open = canOpen, staff_member = staff,
                queue = DLBusinessQueue(business, account, staff), templates = staff ? DLBusinessTemplates(business) : Array.Empty<object>() };
        }

        RequireDLChatPublication(uid, account, now);
        switch (req.Action)
        {
            case "staff_set" when own:
                if (req.ReplyId == account || !DLChatAccountExists(req.ReplyId) || DLChatBlocked(account, req.ReplyId))
                    throw new ArgumentException("not_found");
                if (req.Enabled)
                {
                    if (Number("SELECT COUNT(*) FROM dl_business_staff WHERE business=$p0", business) >= 30)
                        throw new ArgumentException("limit");
                    ExecuteContent("INSERT OR IGNORE INTO dl_business_staff(business,staff) VALUES($p0,$p1)", business, req.ReplyId);
                }
                else
                {
                    ExecuteContent("DELETE FROM dl_business_staff WHERE business=$p0 AND staff=$p1", business, req.ReplyId);
                    ReleaseDLBusinessRequests(business, req.ReplyId);
                }
                break;
            case "template_save" when own:
                var name = DLChatText(req.Title, 48, multiLine: false);
                var body = DLChatText(req.Text, 500);
                if (name.Length == 0 || body.Length == 0)
                    throw SiteRequest.Invalid();
                if (Number("SELECT COUNT(*) FROM dl_business_templates WHERE business=$p0", business) >= 30 &&
                    Number("SELECT 1 FROM dl_business_templates WHERE business=$p0 AND label=$p1", business, name) == 0)
                    throw new ArgumentException("limit");
                ExecuteContent("""
                    INSERT INTO dl_business_templates(business,label,body) VALUES($p0,$p1,$p2)
                    ON CONFLICT(business,label) DO UPDATE SET body=excluded.body
                    """, business, name, body);
                break;
            case "template_delete" when own:
                ExecuteContent("DELETE FROM dl_business_templates WHERE business=$p0 AND id=$p1", business, req.ReplyId);
                break;
            case "queue_open" when !own && !staff:
                if (Number("SELECT 1 FROM dl_business WHERE account_id=$p0", business) == 0)
                    throw new ArgumentException("not_found");
                var label = DLChatText(req.Title, 96, multiLine: false);
                if (label.Length == 0)
                    throw SiteRequest.Invalid();
                if (Number("SELECT 1 FROM dl_business_queue WHERE business=$p0 AND requester=$p1 AND status<>'closed'", business, account) != 0)
                    throw new ArgumentException("already_done");
                ExecuteContent("INSERT INTO dl_business_queue(business,requester,label,created) VALUES($p0,$p1,$p2,$p3)",
                    business, account, label, now);
                break;
            case "queue_state":
                if (req.Target is not ("open" or "active" or "closed"))
                    throw SiteRequest.Invalid();
                if (ExecuteContent("""
                        UPDATE dl_business_queue SET status=$p3,assignee=CASE WHEN $p3='active' THEN $p2 ELSE 0 END
                        WHERE business=$p0 AND id=$p1 AND ($p4 OR ($p5 AND (assignee=0 OR assignee=$p2))
                            OR (requester=$p2 AND $p3='closed'))
                        """, business, req.ReplyId, account, req.Target, own, staff) == 0)
                    throw new ArgumentException("not_found");
                break;
            case "queue_label" when own || staff:
                var nameLabel = DLChatText(req.Title, 48, multiLine: false);
                if (ExecuteContent("""
                        INSERT INTO dl_business_queue_tags(request,label) SELECT id,$p3 FROM dl_business_queue
                        WHERE id=$p1 AND business=$p0 AND ($p4 OR assignee=$p2)
                        ON CONFLICT(request) DO UPDATE SET label=excluded.label
                        """, business, req.ReplyId, account, nameLabel, own) == 0)
                    throw new ArgumentException("not_found");
                break;
            default:
                throw new ArgumentException("forbidden");
        }
        return new { ok = true };
    }

    private bool DLBusinessVisible(long account) =>
        Number("SELECT 1 FROM dl_profiles WHERE account_id=$p0 AND appearance_hidden>0", account) == 0;

    private void ReleaseDLBusinessRequests(long business, long staff) => ExecuteContent("""
        UPDATE dl_business_queue SET status='open',assignee=0 WHERE business=$p0 AND assignee=$p1 AND status='active'
        """, business, staff);

    private object? ReadDLBusinessCard(long business, long viewer)
    {
        var tier = OwnerTier(business);
        var own = business == viewer;
        if (tier < 3 || !own && DLChatBlocked(business, viewer) || !DLBusinessVisible(business))
            return null;
        var shift = ReadDLBusinessShift(business);
        return ContentRows("SELECT greeting,hours,card,prices,auto_text,catalog FROM dl_business WHERE account_id=$p0",
            row => new { greeting = row.GetString(0), hours = row.GetString(1), card = row.GetString(2), prices = row.GetString(3),
                auto_text = own ? row.GetString(4) : "", catalog = row.GetString(5), shift, open_now = shift?.IsOpen(Now) }, business).SingleOrDefault();
    }

    private sealed record DLBusinessShift(int weekdays, int opens, int closes)
    {
        internal bool IsOpen(long now)
        {
            var date = DateTimeOffset.FromUnixTimeSeconds(now);
            var day = ((int) date.DayOfWeek + 6) % 7;
            var minute = date.Hour * 60 + date.Minute;
            return (weekdays & (1 << day)) != 0 && minute >= opens && minute < closes;
        }
    }

    private DLBusinessShift? ReadDLBusinessShift(long account) => (DLBusinessShift?) ContentRows("""
        SELECT weekdays,opens,closes FROM dl_business_hours WHERE account_id=$p0
        """, row => new DLBusinessShift(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2)), account).SingleOrDefault();

    private object[] DLBusinessQueue(long business, long viewer, bool staff) => ContentRows("""
        SELECT q.id,q.label,q.created,q.status,q.assignee,a.login,q.requester,COALESCE(tag.label,'')
        FROM dl_business_queue q JOIN accounts a ON a.id=q.requester
        LEFT JOIN dl_business_queue_tags tag ON tag.request=q.id
        WHERE q.business=$p0 AND ($p2 OR q.business=$p1 OR q.requester=$p1) ORDER BY q.id DESC LIMIT 50
        """, row =>
        {
            var assignee = row.GetInt64(4);
            var requester = row.GetInt64(6);
            var manager = viewer == business;
            var operate = manager || staff && (assignee == 0 || assignee == viewer);
            return new { id = row.GetInt64(0), label = row.GetString(1), created = row.GetInt64(2), status = row.GetString(3),
                login = row.GetString(5), requester, tag = staff || manager ? row.GetString(7) : "",
                can_operate = operate, can_label = manager || staff && assignee == viewer, can_close = operate || requester == viewer };
        }, business, viewer, staff).ToArray();

    private object[] DLBusinessTemplates(long business) => ContentRows("""
        SELECT id,label,body FROM dl_business_templates WHERE business=$p0 ORDER BY id
        """, row => new { id = row.GetInt64(0), label = row.GetString(1), text = row.GetString(2) }, business).ToArray();

    private long DLChatAutoReply(long chat, long sender, long now)
    {
        var peer = DLChatPeer(chat, sender);
        var tier = peer == 0 ? 0 : OwnerTier(peer);
        if (tier < 3)
            return 0;
        var last = Number("SELECT sent FROM dl_business_replies WHERE business=$p0 AND peer=$p1", peer, sender);
        if (last > now - 86400)
            return 0;
        var uid = TubeString("SELECT owner_uid FROM accounts WHERE id=$p0", peer);
        if (uid == null || DLChatPublicationBlocked(uid, peer, now) || DLChatBlocked(peer, sender) ||
            Number("SELECT 1 FROM dl_profiles WHERE account_id=$p0 AND appearance_hidden>0", peer) != 0)
            return 0;
        var auto = ReadDLBusinessShift(peer)?.IsOpen(now) == true ? "" :
            TubeString("SELECT auto_text FROM dl_business WHERE account_id=$p0", peer) ?? "";
        if (last == 0)
        {
            var greeting = TubeString("SELECT greeting FROM dl_business WHERE account_id=$p0", peer);
            if (!string.IsNullOrEmpty(greeting))
                auto = greeting;
        }
        if (auto.Length == 0)
            return 0;
        ExecuteContent("""
            INSERT INTO dl_business_replies VALUES($p0,$p1,$p2)
            ON CONFLICT(business,peer) DO UPDATE SET sent=excluded.sent
            """, peer, sender, now);
        return Number("""
            INSERT INTO dl_messages(chat_id,account_id,actor_uid,actor_name,character,body,created,nonce)
            SELECT $p0,id,owner_uid,owner_name,owner_character,$p2,$p3,$p4 FROM accounts WHERE id=$p1 RETURNING id
            """, chat, peer, auto, now, $"auto:{sender}:{now}");
    }
}
