using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int SocialPageSize = 20;

    // a is the public author account; pr and v are its current visible appearance.
    private const string SocialUserColumns = """
        a.id,a.login,COALESCE(v.display,''),COALESCE(v.avatar,0)>0,COALESCE(v.id,0),COALESCE(pr.private,0),
        COALESCE(vf.accepted,0),vf.id IS NOT NULL AND vf.accepted=0,a.id=$p0,
        CASE WHEN appearance_access.tier>=1 AND (appearance_access.tier>=3 OR appearance.style<>'aurora')
            AND (COALESCE(pr.private,0)=0 OR a.id=$p0 OR vf.accepted=1)
            AND (COALESCE(pr.version_id,0)=0 OR v.id IS NOT NULL) THEN COALESCE(appearance.style,'') ELSE '' END
        """;

    private const string SocialUserJoins = """
        LEFT JOIN tw_profiles pr ON pr.account_id=a.id
        LEFT JOIN tw_versions v ON v.id=pr.version_id AND v.account_id=a.id AND v.hidden=0
        LEFT JOIN tw_follows vf ON vf.follower_id=$p0 AND vf.followed_id=a.id
        LEFT JOIN tw_profile_styles appearance ON appearance.account_id=a.id
        LEFT JOIN plus_access appearance_access ON appearance_access.uid=a.owner_uid
            AND appearance_access.until>CAST(strftime('%s','now') AS INTEGER)
        """;

    private const string VisibleSocialNotification = """
        n.created>$p2 AND (n.post_id=0 OR EXISTS (
            SELECT 1 FROM posts p LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
            WHERE p.id=n.post_id AND
        """ + " " + VisibleTwinkerPost + """
        )) AND (n.comment_id=0 OR EXISTS (
            SELECT 1 FROM tw_comments c WHERE c.id=n.comment_id AND c.post_id=n.post_id AND c.hidden=0 AND c.deleted=0
        ))
        """;

    private sealed record SocialUser(long id, string login, string display, bool avatar, long version, bool @private,
        bool following, bool pending, bool own, string name_color)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long cursor { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? reaction { get; init; }
    }

    private static SocialUser ReadSocialUser(SqliteDataReader row, int i = 0) => new(
        row.GetInt64(i), row.GetString(i + 1), row.GetString(i + 2), row.GetBoolean(i + 3), row.GetInt64(i + 4),
        row.GetBoolean(i + 5), row.GetBoolean(i + 6), row.GetBoolean(i + 7), row.GetBoolean(i + 8), row.GetString(i + 9));

    private static Dictionary<string, int> SocialReactionTotals(string json)
    {
        var counts = JsonSerializer.Deserialize<Dictionary<string, int>>(json)!;
        counts.TryAdd("heart", 0);
        counts.TryAdd("laugh", 0);
        counts.TryAdd("wow", 0);
        counts.TryAdd("sad", 0);
        counts.TryAdd("angry", 0);
        counts.TryAdd("fire", 0);
        return counts;
    }

    private List<object> SocialPosts(string filter, long viewer, string uid, params object[] parameters)
    {
        var args = new object[2 + parameters.Length];
        args[0] = viewer;
        args[1] = uid;
        parameters.CopyTo(args, 2);
        return ContentRows($"""
            SELECT p.id,{SocialUserColumns},{(filter == "p.id=$p2" ? "p.body" : "substr(p.body,1,500)")},p.created,p.account_id=$p0,
                $p0>0 AND EXISTS (SELECT 1 FROM reported r WHERE r.post_id=p.id AND r.uid=$p1),
                (SELECT COUNT(*) FROM tw_post_photos ph WHERE ph.post_id=p.id),
                (SELECT COUNT(*) FROM tw_comments c WHERE c.post_id=p.id AND c.hidden=0 AND c.deleted=0),
                (SELECT json_group_object(reaction,count) FROM tw_reaction_counts WHERE kind='post' AND item_id=p.id),
                COALESCE((SELECT reaction FROM tw_reactions WHERE kind='post' AND item_id=p.id AND account_id=$p0),''),
                COALESCE((SELECT id FROM news_articles WHERE post_id=p.id AND post_id>0),0),
                COALESCE(rp.original_id,0),COALESCE(src_account.login,''),COALESCE(substr(src.body,1,160),''),
                COALESCE(pr.private,0)=0,
                EXISTS (SELECT 1 FROM tw_pins pin WHERE pin.post_id=p.id)
            FROM posts p JOIN accounts a ON a.id=p.account_id AND a.site=12
            {SocialUserJoins}
            LEFT JOIN tw_reposts rp ON rp.post_id=p.id
            LEFT JOIN posts src ON src.id=rp.original_id
            LEFT JOIN accounts src_account ON src_account.id=src.account_id
            WHERE {VisibleTwinkerPost} AND ({filter}) ORDER BY p.id DESC LIMIT {SocialPageSize}
            """, row => SocialPostRowFrom(row), args);
    }

    private sealed record SocialPostRow(long id, SocialUser author, string text, long created, bool own, bool reported,
        int photos, int comments, Dictionary<string, int> reactions, string reaction, long news_id, long original_id,
        string original_login, string original_text, bool shareable, bool pinned, bool promoted = false);

    private static SocialPostRow SocialPostRowFrom(SqliteDataReader row) => new(row.GetInt64(0), ReadSocialUser(row, 1),
        row.GetString(11), row.GetInt64(12), row.GetBoolean(13), row.GetBoolean(14), row.GetInt32(15), row.GetInt32(16),
        SocialReactionTotals(row.GetString(17)), row.GetString(18), row.GetInt64(19), row.GetInt64(20), row.GetString(21),
        row.GetString(22), row.GetBoolean(23), row.GetBoolean(24));

    private object SocialFeed(SiteRequest req, long viewer, string uid)
    {
        var organic = req.Target switch
        {
            "" or "all" => SocialPosts("p.id<$p2", viewer, uid, Cursor(req.Before)),
            "following" when viewer != 0 => SocialPosts("p.id<$p2 AND vf.accepted=1", viewer, uid, Cursor(req.Before)),
            "following" => throw new ArgumentException("forbidden"),
            _ => throw SiteRequest.Invalid(),
        };
        var count = organic.Count;
        var next = count == SocialPageSize ? ((SocialPostRow) organic[^1]).id : 0;
        var offset = req.Before == 0 ? 0 : Math.Clamp(req.After, 0, 1_000_000);
        SocialPostRow? banner = null;
        if (req.Target == "all")
        {
            var now = Now;
            var ads = offset / 8 != (offset + count) / 8 ? ActiveTwinkerAds("promote", now) : [];
            if (ads.Count > 0)
            {
                var rows = new List<object>(count + count / 8 + 1);
                for (var i = 0; i < count; i++)
                {
                    rows.Add(organic[i]);
                    var position = offset + i + 1;
                    if (position % 8 == 0)
                    {
                        var ad = SocialAd(ads, now / 600 + position / 8, viewer, uid);
                        if (ad != null)
                            rows.Add(ad);
                    }
                }
                organic = rows;
            }
            if (req.Before == 0)
            {
                var banners = ActiveTwinkerAds("banner", now);
                if (banners.Count > 0)
                    banner = SocialAd(banners, now / 300, viewer, uid);
            }
        }
        return new { rows = organic, next, organic_count = offset + count, banner };
    }

    private List<object> ActiveTwinkerAds(string placement, long now) => ContentRows($"""
        SELECT DISTINCT p.id FROM tw_promotions promo JOIN posts p ON p.id=promo.post_id
        LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
        WHERE promo.placement=$p1 AND promo.expires>$p2 AND COALESCE(pr.private,0)=0 AND {VisibleTwinkerPost}
        ORDER BY p.id
        """, row => row.GetInt64(0), 0, placement, now);

    private SocialPostRow? SocialAd(List<object> ads, long offset, long viewer, string uid)
    {
        var id = (long) ads[(int) (offset % ads.Count)];
        var row = (SocialPostRow?) SocialPosts("p.id=$p2 AND COALESCE(pr.private,0)=0", viewer, uid, id).SingleOrDefault();
        return row == null ? null : row with { promoted = true };
    }

    private object SocialProfile(SiteRequest req, long viewer, string uid)
    {
        var target = req.Id == 0 ? viewer : req.Id;
        RequireTwinkerAccount(target);
        var visible = CanViewProfile(target, viewer);
        var pins = visible ? SocialPosts("p.account_id=$p2 AND EXISTS (SELECT 1 FROM tw_pins pin WHERE pin.post_id=p.id)",
            viewer, uid, target).Cast<SocialPostRow>().Take(SocialLimits(target).Pins).ToArray() : [];
        var pinned = pins.FirstOrDefault()?.id ?? 0;
        var style = visible ? ReadSocialStyle(target) : null;
        var profile = ContentRows($"""
            SELECT {SocialUserColumns},v.cover,COALESCE(v.bio,''),a.created,
                CASE WHEN $p2 THEN (SELECT COUNT(*) FROM tw_follows f WHERE f.followed_id=a.id AND f.accepted=1) ELSE 0 END,
                CASE WHEN $p2 THEN (SELECT COUNT(*) FROM tw_follows f WHERE f.follower_id=a.id AND f.accepted=1) ELSE 0 END,
                $p0>0 AND EXISTS (SELECT 1 FROM tw_case_seen s WHERE s.kind='profile' AND s.item_id=v.id AND s.actor_uid=$p3)
            FROM accounts a {SocialUserJoins} WHERE a.site=12 AND a.id=$p1
            """, row =>
        {
            var user = ReadSocialUser(row);
            return new
            {
                user.id, user.login, user.display, user.avatar, user.version, user.@private, user.following, user.pending, user.own, user.name_color,
                visible,
                cover = visible && !row.IsDBNull(10) && row.GetInt64(10) > 0,
                bio = visible ? row.GetString(11) : "",
                created = visible ? row.GetInt64(12) : 0,
                followers = row.GetInt32(13),
                following_count = row.GetInt32(14),
                pinned_id = pinned,
                style,
                reported = row.GetBoolean(15),
            };
        }, viewer, target, visible, uid).Single();
        var pinIds = string.Join(',', pins.Select(pin => pin.id));
        var rows = visible
            ? SocialPosts($"p.account_id=$p2 AND p.id<$p3 {(pins.Length > 0 ? $"AND p.id NOT IN ({pinIds})" : "")}",
                viewer, uid, target, Cursor(req.Before))
            : [];
        return new { profile, rows, pinned = req.Before == 0 ? pins.FirstOrDefault() : null, pins = req.Before == 0 ? pins : [] };
    }

    private List<object> SocialSearch(SiteRequest req, long viewer)
    {
        var query = req.Query.Trim();
        if (query.Length > 120 || query.Any(char.IsControl))
            throw SiteRequest.Invalid();
        var loginOnly = query.StartsWith('@');
        if (loginOnly)
            query = query[1..];
        if (query.Length == 0)
            return [];

        return ContentRows($"""
            SELECT {SocialUserColumns} FROM accounts a {SocialUserJoins}
            WHERE a.site=12 AND a.id<$p1 AND (
                lagoon_contains(a.login,$p2) OR ($p3=0 AND lagoon_contains(COALESCE(v.display,''),$p2))
            ) ORDER BY a.id DESC LIMIT {SocialPageSize}
            """, row => ReadSocialUser(row), viewer, Cursor(req.Before), query, loginOnly ? 1 : 0);
    }

    private List<object> SocialConnections(SiteRequest req, long viewer)
    {
        var target = req.Id == 0 ? viewer : req.Id;
        if (req.Action == "requests" ? viewer == 0 || target != viewer : !CanViewProfile(target, viewer))
            throw new ArgumentException("forbidden");

        var outbound = req.Action == "following";
        var viewedAccount = outbound ? "f.followed_id" : "f.follower_id";
        var filterAccount = outbound ? "f.follower_id" : "f.followed_id";
        return ContentRows($"""
            SELECT {SocialUserColumns},f.id FROM tw_follows f JOIN accounts a ON a.id={viewedAccount} AND a.site=12
            {SocialUserJoins}
            WHERE {filterAccount}=$p1 AND f.accepted=$p2 AND f.id<$p3 ORDER BY f.id DESC LIMIT {SocialPageSize}
            """, row => ReadSocialUser(row) with { cursor = row.GetInt64(10) }, viewer, target,
            req.Action == "requests" ? 0 : 1, Cursor(req.Before));
    }

    internal void RecordTwinkerCardReach(long[] posts, long viewer, string uid)
    {
        if (uid.Length == 0 || posts is not { Length: > 0 and <= SiteRequest.TwinkerReachBatch })
            return;

        ExecuteContent($"""
            INSERT OR IGNORE INTO tw_feed_reach
            SELECT p.id,$p2
            FROM json_each($p1) requested JOIN posts p ON p.id=requested.value
            JOIN accounts a ON a.id=p.account_id AND a.site=12
            LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
            WHERE {VisibleTwinkerPost}
                AND p.account_id<>$p0 AND p.actor_uid<>$p2 AND a.owner_uid<>$p2
            """, viewer, JsonSerializer.Serialize(posts), uid);
    }

    private object SocialThread(SiteRequest req, long viewer, string uid)
    {
        var post = SocialPosts("p.id=$p2", viewer, uid, req.Id).SingleOrDefault()
            ?? throw new ArgumentException("not_found");
        if (req.Before == 0 && uid.Length > 0 && !((SocialPostRow) post).own)
            ExecuteContent("""
                INSERT OR IGNORE INTO tw_impressions
                SELECT p.id,$p1 FROM posts p JOIN accounts a ON a.id=p.account_id
                WHERE p.id=$p0 AND p.actor_uid<>$p1 AND a.owner_uid<>$p1
                """, req.Id, uid);
        // A notification can refer to an older reply. Resolve that one row
        // with the same visibility predicate, without walking intervening pages.
        var oldest = long.MaxValue;
        List<object> Comments(bool focus) => ContentRows($"""
            SELECT c.id,{SocialUserColumns},substr(c.body,1,500),c.created,c.account_id=$p0,
                $p0>0 AND EXISTS (SELECT 1 FROM tw_case_seen s WHERE s.kind='comment' AND s.item_id=c.id AND s.actor_uid=$p1),
                COALESCE(parent.id,0),COALESCE(parent_author.login,''),c.deleted>0,
                (SELECT json_group_object(reaction,count) FROM tw_reaction_counts WHERE kind='comment' AND item_id=c.id),
                COALESCE((SELECT reaction FROM tw_reactions WHERE kind='comment' AND item_id=c.id AND account_id=$p0),'')
            FROM tw_comments c JOIN accounts a ON a.id=c.account_id AND a.site=12
            {SocialUserJoins}
            LEFT JOIN tw_comments parent ON parent.id=c.reply_id AND parent.post_id=c.post_id AND parent.hidden=0
            LEFT JOIN accounts parent_author ON parent_author.id=parent.account_id AND parent.deleted=0
            WHERE c.post_id=$p2 AND c.hidden=0 AND c.id{(focus ? "=" : "<")}$p3 AND (c.deleted=0 OR EXISTS (
                SELECT 1 FROM tw_comments reply WHERE reply.reply_id>0 AND reply.reply_id=c.id AND reply.hidden=0
            )) ORDER BY c.id DESC LIMIT {SocialPageSize}
            """, row =>
        {
            oldest = row.GetInt64(0);
            var deleted = row.GetBoolean(17);
            return new
            {
                id = row.GetInt64(0),
                author = deleted ? null : ReadSocialUser(row, 1),
                text = deleted ? "" : row.GetString(11),
                created = row.GetInt64(12),
                own = !deleted && row.GetBoolean(13),
                reported = !deleted && row.GetBoolean(14),
                reply_id = row.GetInt64(15),
                reply_login = deleted ? "" : row.GetString(16),
                deleted,
                reactions = SocialReactionTotals(deleted ? "{}" : row.GetString(18)),
                reaction = deleted ? "" : row.GetString(19),
            };
        }, viewer, uid, req.Id, focus ? req.ReplyId : Cursor(req.Before));
        var rows = Comments(false);
        var focused = req.ReplyId > 0 && req.Before == 0 && rows.Count == SocialPageSize && req.ReplyId < oldest
            ? Comments(true).SingleOrDefault()
            : null;
        return new { post, rows, focused };
    }

    private List<object> SocialReactors(SiteRequest req, long viewer)
    {
        SocialReactionPost(req.Target, req.Id, viewer);
        return ContentRows($"""
            SELECT {SocialUserColumns},r.id,r.reaction FROM tw_reactions r JOIN accounts a ON a.id=r.account_id AND a.site=12
            {SocialUserJoins} WHERE r.kind=$p1 AND r.item_id=$p2 AND r.id<$p3 ORDER BY r.id DESC LIMIT {SocialPageSize}
            """, row => ReadSocialUser(row) with { cursor = row.GetInt64(10), reaction = row.GetString(11) },
            viewer, req.Target, req.Id, Cursor(req.Before));
    }

    public int Unread(long viewerId) => viewerId == 0 ? 0 : checked((int) Number($"""
        SELECT COUNT(*) FROM tw_notifications n WHERE n.recipient_id=$p0 AND n.id<$p1 AND n.read=0 AND {VisibleSocialNotification}
        """, viewerId, long.MaxValue, Now - SocialHistorySeconds));

    private List<object> SocialNotifications(SiteRequest req, long viewer) => ContentRows($"""
        SELECT n.id,n.kind,{SocialUserColumns},n.post_id,n.comment_id,n.created,n.count,n.read
        FROM tw_notifications n JOIN accounts a ON a.id=n.author_id AND a.site=12 {SocialUserJoins}
        WHERE n.recipient_id=$p0 AND n.id<$p1 AND {VisibleSocialNotification} ORDER BY n.id DESC LIMIT {SocialPageSize}
        """, row => new
    {
        id = row.GetInt64(0),
        kind = row.GetString(1),
        author = ReadSocialUser(row, 2),
        post_id = row.GetInt64(12),
        comment_id = row.GetInt64(13),
        created = row.GetInt64(14),
        count = row.GetInt32(15),
        read = row.GetBoolean(16),
    }, viewer, Cursor(req.Before), Now - SocialHistorySeconds);
}
