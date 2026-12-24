using System.Linq;
using System.Text;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private sealed record TwinkerLimits(int Text, int Pins, int Drafts, int Scheduled, bool Analytics, int Style);

    private TwinkerLimits SocialLimits(long account)
    {
        var tier = account == 0 ? 0 : OwnerTier(account);
        return new TwinkerLimits(
            PremiumLimit("twinker.text", tier, 500, 500, 1000, 2000, 4000),
            PremiumLimit("twinker.pins", tier, 1, 2, 3, 5, 10),
            PremiumLimit("twinker.drafts", tier, 3, 5, 15, 30, 100),
            PremiumLimit("twinker.scheduled", tier, 0, 0, 3, 15, 50), tier >= 2, tier);
    }

    internal object SocialCapabilities(long account)
    {
        var limits = SocialLimits(account);
        var (loyaltyFrame, loyaltyMotion) = SocialLoyalty(account);
        var editorManagement = limits.Style >= 4 || account != 0 &&
            Number("SELECT 1 FROM tw_editors WHERE profile_id=$p0 LIMIT 1", account) != 0;
        return new { text = limits.Text, pins = limits.Pins, drafts = limits.Drafts, scheduled = limits.Scheduled,
            analytics = limits.Analytics, audience = limits.Style >= 3, style = limits.Style, editors = limits.Style >= 4, editor_management = editorManagement,
            loyalty_frame = loyaltyFrame, loyalty_motion = loyaltyMotion };
    }

    private (bool Frame, bool Motion) SocialLoyalty(long account)
    {
        const long month = 30 * 86400;
        var tenure = account == 0 ? 0 : Number("""
            SELECT COALESCE(p.tenure,0) FROM accounts a LEFT JOIN plus_access p ON p.uid=a.owner_uid WHERE a.id=$p0
            """, account);
        return (tenure >= 2 * month, tenure >= 9 * month);
    }

    internal sealed record PromotionPlan(string Nonce, string Sku, bool Paid, bool Active);

    internal PromotionPlan PrepareSocialPromotion(SiteRequest req, SiteIdentity identity, SiteActor actor)
    {
        if (identity.Site != Twinker || !IsCurrent(identity) || req.Id <= 0 ||
            !Guid.TryParseExact(req.Nonce, "N", out var receipt) || receipt == Guid.Empty || req.Kind is not ("" or "banner"))
            throw SiteRequest.Invalid();
        var nonce = receipt.ToString("N");
        var sku = req.Kind == "banner" ? "banner" : "promote";
        if (PublicationBlocked(identity, actor.Uid))
            throw new ArgumentException("blocked");
        if (!CanViewPost(req.Id, 0) || Number("SELECT 1 FROM posts WHERE id=$p0 AND account_id=$p1", req.Id, identity.Id) == 0)
            throw new ArgumentException("not_found");

        var now = Now;
        using (var command = ContentCommand("SELECT post_id,account_id,spender,paid,expires,placement FROM tw_promotions WHERE nonce=$p0", nonce))
        using (var row = command.ExecuteReader())
        {
            if (row.Read())
            {
                if (row.GetInt64(0) != req.Id || row.GetInt64(1) != identity.Id || row.GetString(2) != actor.Uid || row.GetString(5) != sku)
                    throw SiteRequest.Invalid();
                if (row.GetInt64(4) == 0 && !req.Enabled)
                    throw new ArgumentException("promotion_quote");
                return new(nonce, sku, row.GetBoolean(3), row.GetInt64(4) != 0);
            }
        }

        var pending = TubeString("""
            SELECT nonce FROM tw_promotions WHERE post_id=$p0 AND account_id=$p1 AND spender=$p2 AND placement=$p3 AND expires=0
            """, req.Id, identity.Id, actor.Uid, sku);
        if (pending != null)
        {
            if (!req.Enabled)
                throw new ArgumentException("promotion_quote");
            return new(pending, sku, true, false);
        }
        if (Number("SELECT 1 FROM tw_promotions WHERE post_id=$p0 AND placement=$p2 AND (expires>$p1 OR expires=0)", req.Id, now, sku) != 0)
            throw new ArgumentException("already_done");

        var creator = TubeString("SELECT owner_uid FROM accounts WHERE id=$p0", identity.Id) ?? throw SiteRequest.Invalid();
        var allowance = PremiumLimit("twinker.promotions", OwnerTier(identity.Id), 0, 1, 5, 15, 40);
        var paid = sku == "banner" || Number("SELECT COUNT(*) FROM tw_promotions WHERE creator=$p0 AND started>$p1 AND paid=0",
            creator, now - 30 * 86400) >= allowance;
        if (paid && !req.Enabled)
            throw new ArgumentException("promotion_quote");
        ExecuteContent("""
            INSERT INTO tw_promotions(nonce,post_id,creator,account_id,spender,started,expires,paid,placement)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8)
            """, nonce, req.Id, creator, identity.Id, actor.Uid, now, paid ? 0 : now + 12 * 3600, paid, sku);
        return new(nonce, sku, paid, !paid);
    }

    internal void FinishSocialPromotion(string nonce, string uid, bool paid)
    {
        if (paid)
            ExecuteContent("""
                UPDATE tw_promotions SET expires=$p2 + CASE WHEN placement='banner' THEN 86400 ELSE 43200 END
                WHERE nonce=$p0 AND spender=$p1 AND expires=0
                """, nonce, uid, Now);
        else
            ExecuteContent("DELETE FROM tw_promotions WHERE nonce=$p0 AND spender=$p1 AND expires=0", nonce, uid);
    }

    private static string SocialText(string value, int maximum, bool allowEmpty = false)
    {
        var text = value.Trim();
        if (!allowEmpty && text.Length == 0 || text.EnumerateRunes().Count() > maximum ||
            text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            throw SiteRequest.Invalid();
        return text;
    }

    private int PinSocialPost(long post, long account)
    {
        if (Number("SELECT 1 FROM tw_pins WHERE post_id=$p0 AND account_id=$p1", post, account) != 0)
            return 0;
        if (Number($"""
                SELECT COUNT(*) FROM tw_pins pin JOIN posts p ON p.id=pin.post_id
                LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
                WHERE pin.account_id=$p0 AND {VisibleTwinkerPost}
                """, account) >= SocialLimits(account).Pins)
            throw new ArgumentException("limit");
        return ExecuteContent("INSERT INTO tw_pins VALUES($p0,$p1,$p2)", post, account, Now);
    }

    private void RepostSocial(SiteRequest req, long account, SiteActor actor)
    {
        RequireVisiblePost(req.Id, account);
        var original = Number("SELECT original_id FROM tw_reposts WHERE post_id=$p0", req.Id);
        if (original == 0)
            original = req.Id;
        if (!CanViewPost(original, 0))
            throw new ArgumentException("not_found");
        if (Number("SELECT 1 FROM tw_reposts WHERE original_id=$p0 AND account_id=$p1", original, account) != 0)
            throw new ArgumentException("already_done");

        var post = Number("""
            INSERT INTO posts(site,account_id,actor_uid,actor_name,character,body,created)
            VALUES(12,$p0,$p1,$p2,$p3,$p4,$p5) RETURNING id
            """, account, actor.Uid, actor.Name, actor.Character,
            SocialText(req.Text, SocialLimits(account).Text, true), Now);
        ExecuteContent("INSERT INTO tw_reposts VALUES($p0,$p1,$p2)", post, original, account);
        AuditSocial(actor, "repost", account, post, original.ToString());
    }

    private object ReadSocialWork(SiteRequest req, long account)
    {
        var scheduled = req.Target == "scheduled";
        var single = req.Action == "work_item";
        var rows = ContentRows($"""
            SELECT d.id,{(single ? "d.body" : "substr(d.body,1,160)")},d.due,d.failed,
                (SELECT COUNT(*) FROM tw_work_photos f WHERE f.work_id=d.id)
            FROM tw_work d WHERE d.account_id=$p0 AND {(single ? "d.id=$p2" : "(d.due>0)=$p1 AND d.id<$p2")}
            ORDER BY d.id DESC LIMIT 20
            """, row => new
        {
            id = row.GetInt64(0), text = row.GetString(1), due = row.GetInt64(2), failed = row.GetBoolean(3), photos = row.GetInt32(4),
        }, account, scheduled, single ? req.Id : Cursor(req.Before));
        return new { rows };
    }

    private void SaveSocialWork(SiteRequest req, long account, SiteActor actor, TwinkerImages images)
    {
        var limits = SocialLimits(account);
        var scheduled = req.Action == "schedule_save";
        var now = Now;
        var due = scheduled ? req.After : 0;
        if (scheduled && (due <= now || due > now + 90 * 86400) || images.Posts.Length != (req.Photos?.Length ?? 0))
            throw SiteRequest.Invalid();
        var existingPhotos = 0L;
        if (req.Id > 0)
        {
            if (Number("SELECT 1 FROM tw_work WHERE id=$p0 AND account_id=$p1", req.Id, account) == 0)
                throw new ArgumentException("not_found");
            if (req.Photos == null)
                existingPhotos = Number("SELECT COUNT(*) FROM tw_work_photos WHERE work_id=$p0", req.Id);
        }
        var limit = scheduled ? limits.Scheduled : limits.Drafts;
        if (limit == 0 || Number("SELECT COUNT(*) FROM tw_work WHERE account_id=$p0 AND (due>0)=$p1 AND id<>$p2",
                account, scheduled, req.Id) >= limit)
            throw new ArgumentException("limit");

        var text = SocialText(req.Text, limits.Text, existingPhotos > 0 || images.Posts.Length > 0);
        var id = req.Id;
        if (id == 0)
            id = Number("""
                INSERT INTO tw_work(account_id,actor_uid,actor_name,character,body,due,touched)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6) RETURNING id
                """, account, actor.Uid, actor.Name, actor.Character, text, due, now);
        else
            ExecuteContent("""
                UPDATE tw_work SET body=$p1,due=$p2,touched=$p3,failed=0,actor_uid=$p4,actor_name=$p5,character=$p6 WHERE id=$p0
                """, id, text, due, now, actor.Uid, actor.Name, actor.Character);
        if (req.Photos != null)
        {
            ExecuteContent("DELETE FROM tw_work_photos WHERE work_id=$p0", id);
            for (var slot = 0; slot < images.Posts.Length; slot++)
                ExecuteContent("INSERT INTO tw_work_photos VALUES($p0,$p1,$p2)", id, slot, SavePhoto(images.Posts[slot]));
        }
    }

    private void PublishSocialWorkManually(SiteRequest req, SiteIdentity identity, SiteActor actor, TwinkerImages images)
    {
        if (PublicationBlocked(identity, actor.Uid))
            throw new ArgumentException("blocked");
        var id = req.Id;
        if (req.Enabled)
        {
            var due = Number("SELECT due FROM tw_work WHERE id=$p0 AND account_id=$p1", id, identity.Id);
            SaveSocialWork(req with { Action = due > Now ? "schedule_save" : "draft_save", After = due }, identity.Id, actor, images);
        }
        using (var command = ContentCommand("SELECT body FROM tw_work WHERE id=$p0 AND account_id=$p1", id, identity.Id))
        {
            if (command.ExecuteScalar() is not string text)
                throw new ArgumentException("not_found");
            SocialText(text, SocialLimits(identity.Id).Text, allowEmpty: true);
        }
        ExecuteContent("UPDATE tw_work SET actor_uid=$p1,actor_name=$p2,character=$p3 WHERE id=$p0",
            id, actor.Uid, actor.Name, actor.Character);
        PublishSocialWork(id, Now);
    }

    private void PublishSocialWork(long id, long now)
    {
        var post = Number("""
            INSERT INTO posts(site,account_id,actor_uid,actor_name,character,body,created)
            SELECT 12,account_id,actor_uid,actor_name,character,body,$p1 FROM tw_work WHERE id=$p0 RETURNING id
            """, id, now);
        ExecuteContent("""
            INSERT INTO tw_post_photos(post_id,slot,media_id) SELECT $p1,slot,media_id FROM tw_work_photos WHERE work_id=$p0
            """, id, post);
        ExecuteContent("DELETE FROM tw_work WHERE id=$p0", id);
    }

    internal List<DLChatChanges> TickSocial(long now)
    {
        var ready = ContentRows("SELECT id FROM tw_work WHERE due>0 AND due<=$p0 AND failed=0 ORDER BY due,id LIMIT 100",
            row => row.GetInt64(0), now);
        foreach (long id in ready)
        {
            InContentTransaction(() =>
            {
                if (ExecuteContent("""
                        UPDATE tw_work SET failed=1,touched=$p1 WHERE id=$p0 AND EXISTS (
                            SELECT 1 FROM publication_bans b WHERE b.site=12 AND b.lifted=0 AND (b.expires=0 OR b.expires>$p1)
                            AND ((b.target='account' AND b.subject=CAST(tw_work.account_id AS TEXT)) OR
                                   (b.target='player' AND b.subject=tw_work.actor_uid))
                        )
                        """, id, now) == 0)
                    PublishSocialWork(id, now);
                return true;
            });
        }
        var updates = TickDLChatScheduled(now);
        TickDLChatOrganizations(updates);
        return updates;
    }

    private object ReadSocialAnalytics(long post, long account)
    {
        var limits = SocialLimits(account);
        if (!limits.Analytics)
            throw new ArgumentException("forbidden");
        var values = ContentRows("""
            SELECT
                (SELECT COUNT(*) FROM (
                    SELECT uid FROM tw_feed_reach WHERE post_id=p.id AND uid<>a.owner_uid AND uid<>p.actor_uid
                    UNION
                    SELECT uid FROM tw_impressions WHERE post_id=p.id AND uid<>a.owner_uid AND uid<>p.actor_uid
                )),
                (SELECT COUNT(*) FROM tw_impressions WHERE post_id=p.id AND uid<>a.owner_uid AND uid<>p.actor_uid),
                (SELECT COUNT(*) FROM tw_comments WHERE post_id=p.id AND deleted=0 AND hidden=0),
                (SELECT COUNT(*) FROM tw_reactions WHERE post_id=p.id AND kind='post'),
                (SELECT COUNT(*) FROM tw_reposts r JOIN posts re ON re.id=r.post_id WHERE r.original_id=p.id AND re.hidden=0 AND re.deleted=0)
            FROM posts p JOIN accounts a ON a.id=p.account_id
            WHERE p.id=$p0 AND p.site=12 AND p.account_id=$p1 AND p.hidden=0 AND p.deleted=0
            """, row => new Dictionary<string, object> { ["reach"] = row.GetInt64(0), ["views"] = row.GetInt64(1),
                ["comments"] = row.GetInt64(2), ["reactions"] = row.GetInt64(3), ["reposts"] = row.GetInt64(4) },
            post, account);
        var totals = (Dictionary<string, object>?) values.SingleOrDefault() ?? throw new ArgumentException("not_found");
        if (limits.Style >= 3)
            totals["audience"] = ContentRows("""
                SELECT COUNT(*),COUNT(visit.uid) FROM tw_feed_reach feed
                JOIN posts p ON p.id=feed.post_id JOIN accounts a ON a.id=p.account_id
                LEFT JOIN tw_impressions visit ON visit.post_id=feed.post_id AND visit.uid=feed.uid
                WHERE feed.post_id=$p0 AND feed.uid<>a.owner_uid AND feed.uid<>p.actor_uid
                """, row => new { feed = row.GetInt64(0), feed_and_opened = row.GetInt64(1) }, post).Single();
        return totals;
    }

    private static bool IsTwinkerCustomTheme(string theme) =>
        theme.Length == 7 && theme[0] == '#' && theme[1..].All(char.IsAsciiHexDigit);

    private void SaveSocialStyle(SiteRequest req, long account)
    {
        var tier = OwnerTier(account);
        var (loyaltyFrame, loyaltyMotion) = SocialLoyalty(account);
        var customTheme = IsTwinkerCustomTheme(req.Display);
        if (req.Target is not ("" or "amber" or "lagoon" or "violet" or "aurora") ||
            req.Kind is not ("" or "fine" or "bright" or "service" or "servicefx") ||
            req.Display is not ("" or "dusk" or "dawn" or "ocean") && !customTheme)
            throw SiteRequest.Invalid();
        if (tier < 1 && req.Target != "" || tier < 2 && (req.Kind == "fine" || req.Display != "") ||
            tier < 3 && (req.Target == "aurora" || req.Kind == "bright" || req.Enabled || customTheme) ||
            req.Kind == "service" && !loyaltyFrame || req.Kind == "servicefx" && !loyaltyMotion)
            throw new ArgumentException("forbidden");
        ExecuteContent("""
            INSERT INTO tw_profile_styles VALUES($p0,$p1,$p2,$p3,$p4) ON CONFLICT(account_id) DO UPDATE SET
                style=CASE WHEN $p5<1 THEN tw_profile_styles.style ELSE excluded.style END,
                frame=CASE WHEN $p5<2 AND $p6=0 THEN tw_profile_styles.frame ELSE excluded.frame END,
                theme=CASE WHEN $p5<2 OR ($p5<3 AND tw_profile_styles.theme LIKE '#%' AND excluded.theme='')
                    THEN tw_profile_styles.theme ELSE excluded.theme END,
                animate=CASE WHEN $p5<3 THEN tw_profile_styles.animate ELSE excluded.animate END
            """, account, req.Target, req.Kind, req.Display, req.Enabled, tier, loyaltyFrame);
    }

    private object? ReadSocialStyle(long account)
    {
        var tier = OwnerTier(account);
        var (loyaltyFrame, loyaltyMotion) = SocialLoyalty(account);
        if (tier == 0 && !loyaltyFrame || Number("""
                SELECT 1 FROM tw_profiles p JOIN tw_versions v ON v.id=p.version_id
                WHERE p.account_id=$p0 AND v.hidden>0
                """, account) != 0)
            return null;
        return ContentRows("SELECT style,frame,theme,animate FROM tw_profile_styles WHERE account_id=$p0",
            row => new
            {
                color = tier == 0 || row.GetString(0) == "aurora" && tier < 3 ? "" : row.GetString(0),
                frame = row.GetString(1) switch
                {
                    "fine" when tier >= 2 => "fine",
                    "bright" when tier >= 3 => "bright",
                    "service" when loyaltyFrame => "service",
                    "servicefx" when loyaltyMotion => "servicefx",
                    _ => "",
                },
                theme = tier >= 2 && !IsTwinkerCustomTheme(row.GetString(2)) ? row.GetString(2) : "",
                theme_color = tier >= 3 && IsTwinkerCustomTheme(row.GetString(2)) ? row.GetString(2) : "",
                animate = tier >= 3 && row.GetBoolean(3),
            }, account).SingleOrDefault();
    }
}
