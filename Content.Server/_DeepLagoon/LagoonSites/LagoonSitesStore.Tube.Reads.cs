using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object TubeChannel(long id, long viewer, bool moderate)
    {
        var rows = ContentRows("""
            SELECT a.id,a.login,CASE WHEN $p2 OR c.hidden=0 THEN coalesce(c.name,a.login) ELSE a.login END,
                CASE WHEN $p2 OR c.hidden=0 THEN coalesce(c.description,'') ELSE '' END,
                c.avatar IS NOT NULL AND ($p2 OR c.hidden=0),
                c.cover IS NOT NULL AND ($p2 OR c.hidden=0), (SELECT count(*) FROM tube_subscriptions WHERE channel_id=c.id),
                EXISTS(SELECT 1 FROM tube_subscriptions WHERE channel_id=c.id AND account_id=$p1),
                coalesce(c.version,0),coalesce(c.created,a.created),
                CASE WHEN c.hidden=0 AND x.until>$p3 AND x.tier>=1 THEN st.style END,
                coalesce(c.hidden=0 AND x.until>$p3 AND x.tier>=3 AND st.motion=1,0),
                CASE WHEN c.hidden=0 AND x.until>$p3 AND x.tier>=2 AND (x.tier>=3 OR st.channel_theme<>'marquee')
                    THEN COALESCE(st.channel_theme,'') ELSE '' END,
                CASE WHEN c.hidden=0 AND x.until>$p3 AND x.tier>=3 THEN st.secondary END
            FROM accounts a LEFT JOIN tube_channels c ON c.account_id=a.id
            LEFT JOIN plus_studio st ON st.account=a.id LEFT JOIN plus_access x ON x.uid=a.owner_uid
            WHERE a.id=$p0 AND a.site=13
            """, r => new
        {
            id = r.GetInt64(0), login = r.GetString(1), display = r.GetString(2), bio = r.GetString(3),
            avatar = r.GetBoolean(4), banner = r.GetBoolean(5), followers = r.GetInt64(6),
            following = r.GetBoolean(7), own = viewer == r.GetInt64(0), version = r.GetInt64(8), created = r.GetInt64(9),
            style = r.IsDBNull(10) ? (int?) null : r.GetInt32(10), motion = r.GetBoolean(11), theme = r.GetString(12),
            secondary = r.IsDBNull(13) ? (int?) null : r.GetInt32(13)
        }, id, viewer, moderate, Now);
        return rows.Count == 1 ? rows[0] : throw new ArgumentException("not_found");
    }

    private object TubePage(SiteRequest req, long account, string uid)
    {
        switch (req.Target)
        {
            case "":
            case "new":
                return new { rows = TubeVideos("v.live=0", req.Before, account, uid) };
            case "live":
                return new { rows = TubeVideos("v.live=1", req.Before, account, uid) };
            case "following":
                return new { rows = TubeVideos("EXISTS(SELECT 1 FROM tube_subscriptions WHERE channel_id=c.id AND account_id=$p1)", req.Before, account, uid) };
            case "top":
                return new { rows = TubeVideos("v.live=0 AND v.views>0", req.Before, account, uid, top: true) };
            case "search":
                var query = TubeText(req.Query.Trim().TrimStart('@'), 120, false);
                var ids = ContentRows("""
                    SELECT a.id FROM accounts a LEFT JOIN tube_channels c ON a.id=c.account_id
                    WHERE a.site=13 AND a.id<$p0 AND (lagoon_tube_match(a.login,$p1)
                        OR c.hidden=0 AND (lagoon_tube_match(c.name,$p1) OR lagoon_tube_match(c.description,$p1)))
                    ORDER BY a.id DESC LIMIT 20
                    """, r => r.GetInt64(0), Cursor(req.Before), query);
                return new
                {
                    rows = TubeVideos("""
                        (lagoon_tube_match(v.title,$p4) OR lagoon_tube_match(v.description,$p4)
                            OR (c.hidden=0 AND lagoon_tube_match(c.name,$p4))
                            OR c.account_id IN (SELECT id FROM accounts WHERE site=13 AND lagoon_tube_match(login,$p4)))
                        """,
                        req.Before, account, uid, query),
                    channels = ids.Select(id => TubeChannel((long) id, account, false)).ToList()
                };
            default:
                throw SiteRequest.Invalid();
        }
    }

    private List<object> TubeVideos(string predicate, long before, long account, string uid, object? filter = null, bool top = false)
    {
        var offset = top ? before : 0;
        var topLimit = Math.Max(0, _tubeOptions?.TopLimit ?? 100);
        var limit = top ? Math.Clamp(topLimit - offset, 0, 20) : 20;
        var ordering = top ? "v.views DESC,v.created,v.id" : "v.id DESC";
        var rows = ContentRows($"""
            SELECT v.id,v.title,v.description,v.created,v.duration,v.thumbnail IS NOT NULL,v.live,c.account_id,
                v.views, (SELECT count(*) FROM tube_chat WHERE video_id=v.id AND hidden=0 AND deleted=0),
                (SELECT count(*) FROM tube_votes WHERE video_id=v.id AND vote=1),
                (SELECT count(*) FROM tube_votes WHERE video_id=v.id AND vote=-1),
                coalesce((SELECT vote FROM tube_votes WHERE video_id=v.id AND uid=$p2),0),v.version,
                c.account_id=$p1
            FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id
            WHERE v.id<$p0 AND v.hidden=0 AND v.deleted=0 AND v.rotated=0 AND (v.live=0 OR v.ended=0)
                AND ({predicate})
            ORDER BY {ordering} LIMIT $p5 OFFSET $p3
            """, r => new TubeVideoRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt32(4),
                r.GetBoolean(5), r.GetBoolean(6), r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetInt64(10),
                r.GetInt64(11), r.GetInt64(12), r.GetInt64(13), r.GetBoolean(14)),
            top ? long.MaxValue : Cursor(before), account, uid, offset, filter ?? DBNull.Value, limit);
        return rows.Cast<TubeVideoRow>().Select((v, index) => (object) new
        {
            id = v.Id, title = v.Title, text = v.Text, created = v.Created, duration_ms = v.Duration,
            thumb = v.Thumb, live = v.Live, author = TubeChannel(v.Account, account, false), own = v.Own,
            views = v.Views, comments = v.Comments, likes = v.Likes, dislikes = v.Dislikes,
            reaction = TubeReaction(v.Reaction), version = v.Version, cursor = top ? offset + index + 1 : v.Id
        }).ToList();
    }

    private sealed record TubeVideoRow(long Id, string Title, string Text, long Created, int Duration, bool Thumb,
        bool Live, long Account, long Views, long Comments, long Likes, long Dislikes, long Reaction, long Version, bool Own);

    private static string TubeReaction(long vote) => vote switch { 1 => "like", -1 => "dislike", _ => "" };

    private List<object> TubeComments(long video, long before, long account, string uid)
    {
        var rows = ContentRows("""
            SELECT m.id,m.account_id,m.body,m.created,m.deleted>0,m.reply_id,coalesce(a.login,''),
                (SELECT count(*) FROM tube_comment_votes WHERE comment_id=m.id AND vote=1),
                (SELECT count(*) FROM tube_comment_votes WHERE comment_id=m.id AND vote=-1),
                coalesce((SELECT vote FROM tube_comment_votes WHERE comment_id=m.id AND uid=$p2),0)
            FROM tube_chat m JOIN tube_channels c ON c.account_id=m.account_id
            LEFT JOIN tube_chat p ON p.id=m.reply_id AND p.hidden=0
            LEFT JOIN accounts a ON a.id=p.account_id
            WHERE m.video_id=$p0 AND m.id<$p1 AND m.hidden=0
            ORDER BY m.id DESC LIMIT 20
            """, r => new TubeCommentRow(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3),
                r.GetBoolean(4), r.GetInt64(5), r.GetString(6), r.GetInt64(7), r.GetInt64(8), r.GetInt64(9)),
            video, Cursor(before), uid);
        return rows.Cast<TubeCommentRow>().Select(row => (object) new
        {
            id = row.Id, author = TubeChannel(row.Account, account, false), text = row.Deleted ? "" : row.Text,
            created = row.Created, own = account == row.Account, deleted = row.Deleted, reply_id = row.Reply,
            reply_login = row.ReplyLogin, likes = row.Likes, dislikes = row.Dislikes, reaction = TubeReaction(row.Reaction)
        }).ToList();
    }

    private sealed record TubeCommentRow(long Id, long Account, string Text, long Created, bool Deleted,
        long Reply, string ReplyLogin, long Likes, long Dislikes, long Reaction);
}
