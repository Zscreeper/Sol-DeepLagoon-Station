using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object FollowTube(SiteRequest req, SiteIdentity identity, SiteActor actor, HashSet<long> notify)
    {
        if (identity.Id == req.Id || Number("SELECT 1 FROM accounts WHERE id=$p0 AND site=13", req.Id) == 0)
            throw new ArgumentException("not_found");
        return InContentTransaction(() =>
        {
            var target = EnsureTubeChannel(req.Id);
            if (req.Action == "unfollow")
            {
                if (ExecuteContent("DELETE FROM tube_subscriptions WHERE channel_id=$p0 AND account_id=$p1",
                        target, identity.Id) > 0)
                    Audit(actor.Uid, req.Action, DeepTube, identity.Id, req.Id, actor.Name);
            }
            else if (ExecuteContent("INSERT OR IGNORE INTO tube_subscriptions(channel_id,account_id) VALUES($p0,$p1)",
                         target, identity.Id) == 1)
            {
                var author = EnsureTubeChannel(identity, actor);
                AddTubeNotification(req.Id, author, "follow", 0, 0, notify);
                Audit(actor.Uid, req.Action, DeepTube, identity.Id, req.Id, actor.Name);
            }
            return new { ok = true };
        });
    }

    private void NotifyTubeFollowers(long channel, string kind, long video, HashSet<long> notify)
    {
        foreach (var account in ContentRows("SELECT account_id FROM tube_subscriptions WHERE channel_id=$p0",
                     row => row.GetInt64(0), channel))
            AddTubeNotification((long) account, channel, kind, video, 0, notify);
    }

    private void AddTubeNotification(long account, long author, string kind, long video, long comment, HashSet<long> notify)
    {
        if (account == 0 || Number("SELECT account_id FROM tube_channels WHERE id=$p0", author) == account)
            return;
        ExecuteContent("""
            INSERT INTO tube_notifications(account_id,channel_id,kind,video_id,comment_id,created)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5)
            """, account, author, kind, video, comment, Now);
        notify.Add(account);
    }

    public int TubeUnread(long accountId) => (int) Number("""
        SELECT count(*) FROM tube_notifications n JOIN tube_channels c ON c.id=n.channel_id
        WHERE n.account_id=$p0 AND n.seen=0 AND (n.video_id=0 OR EXISTS (
            SELECT 1 FROM tube_videos v JOIN tube_channels owner ON owner.id=v.channel_id
            WHERE v.id=n.video_id AND v.hidden=0 AND v.deleted=0 AND v.rotated=0))
        """, accountId);

    private object ReadTubeNotifications(SiteRequest req, long account)
    {
        var rows = ContentRows("""
            SELECT n.id,n.kind,c.account_id,n.video_id,n.comment_id,n.created,n.seen
            FROM tube_notifications n JOIN tube_channels c ON n.channel_id=c.id
            WHERE n.account_id=$p0 AND n.id<$p1 AND (n.video_id=0 OR EXISTS (
                SELECT 1 FROM tube_videos v JOIN tube_channels owner ON owner.id=v.channel_id
                WHERE v.id=n.video_id AND v.hidden=0 AND v.deleted=0 AND v.rotated=0))
            ORDER BY n.id DESC LIMIT 20
            """, r => new TubeNotificationRow(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3),
                r.GetInt64(4), r.GetInt64(5), r.GetBoolean(6)), account, Cursor(req.Before));
        return new
        {
            rows = rows.Cast<TubeNotificationRow>().Select(r => new
            {
                id = r.Id, kind = r.Kind, author = TubeChannel(r.Author, account, false), video_id = r.Video,
                comment_id = r.Comment, created = r.Created, read = r.Read
            }).ToList()
        };
    }

    private sealed record TubeNotificationRow(long Id, string Kind, long Author, long Video, long Comment, long Created, bool Read);

    private object MarkTubeNotifications(SiteIdentity identity, SiteActor actor) => InContentTransaction(() =>
    {
        if (ExecuteContent("UPDATE tube_notifications SET seen=1 WHERE account_id=$p0 AND seen=0", identity.Id) > 0)
            Audit(actor.Uid, "mark_read", DeepTube, identity.Id, 0, actor.Name);
        return new { ok = true };
    });

    private object AddTubeComment(SiteRequest req, SiteIdentity identity, SiteActor actor, HashSet<long> notify)
    {
        var body = req.Body(false);
        if (!TubeCanWatch(req.Id, false, false) && !TubeCanWatch(req.Id, true, false))
            throw new ArgumentException("not_found");
        if (req.ReplyId != 0 && Number("""
                SELECT 1 FROM tube_chat m JOIN tube_channels c ON c.account_id=m.account_id
                WHERE m.id=$p0 AND m.video_id=$p1 AND m.hidden=0 AND m.deleted=0
                """, req.ReplyId, req.Id) != 1)
            throw new ArgumentException("not_found");
        return InContentTransaction(() =>
        {
            var author = EnsureTubeChannel(identity, actor);
            ExecuteContent("""
                INSERT INTO tube_chat(video_id,account_id,actor_uid,actor_name,character,body,created,reply_id)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7)
                """, req.Id, identity.Id, actor.Uid, actor.Name, actor.Character, body, Now, req.ReplyId);
            var id = Number("SELECT last_insert_rowid()");
            var owner = TubeVideoAccount(req.Id);
            var reply = Number("SELECT account_id FROM tube_chat WHERE id=$p0", req.ReplyId);
            if (owner != reply)
                AddTubeNotification(owner, author, "comment", req.Id, id, notify);
            AddTubeNotification(reply, author, "reply", req.Id, id, notify);
            Audit(actor.Uid, req.Action, DeepTube, identity.Id, id, $"video #{req.Id} / {actor.Name}");
            return new { ok = true, id };
        });
    }

    private object DeleteTubeComment(SiteRequest req, SiteIdentity identity, SiteActor actor) => InContentTransaction(() =>
    {
        if (ExecuteContent("UPDATE tube_chat SET deleted=$p0 WHERE id=$p1 AND account_id=$p2 AND deleted=0",
                Now, req.Id, identity.Id) != 1)
            throw new ArgumentException("not_found");
        Audit(actor.Uid, "delete_comment", DeepTube, identity.Id, req.Id, actor.Name);
        return new { ok = true };
    });

    private object ReactTube(SiteRequest req, SiteIdentity identity, SiteActor actor, HashSet<long> notify)
    {
        var vote = req.Reaction switch { "like" => 1, "dislike" => -1, "" => 0, _ => throw SiteRequest.Invalid() };
        var video = req.Id;
        var comment = 0L;
        var owner = 0L;
        if (req.Target == "comment")
        {
            comment = req.Id;
            video = Number("""
                SELECT m.video_id FROM tube_chat m JOIN tube_channels c ON m.account_id=c.account_id
                WHERE m.id=$p0 AND m.hidden=0 AND m.deleted=0
                """, comment);
            owner = Number("SELECT account_id FROM tube_chat WHERE id=$p0", comment);
        }
        else if (req.Target != "video")
            throw SiteRequest.Invalid();
        if (!TubeCanWatch(video, false, false) && !TubeCanWatch(video, true, false))
            throw new ArgumentException("not_found");
        var table = comment > 0 ? "tube_comment_votes" : "tube_votes";
        var column = comment > 0 ? "comment_id" : "video_id";
        return InContentTransaction(() =>
        {
            var previous = Number($"SELECT vote FROM {table} WHERE {column}=$p0 AND uid=$p1", req.Id, actor.Uid);
            if (vote == previous)
                return new { ok = true };
            if (vote == 0)
                ExecuteContent($"DELETE FROM {table} WHERE {column}=$p0 AND uid=$p1", req.Id, actor.Uid);
            else
                ExecuteContent($"""
                    INSERT INTO {table}({column},uid,vote) VALUES($p0,$p1,$p2)
                    ON CONFLICT({column},uid) DO UPDATE SET vote=excluded.vote
                    """, req.Id, actor.Uid, vote);
            if (vote == 1)
            {
                var channel = EnsureTubeChannel(identity, actor);
                if (owner == 0)
                    owner = TubeVideoAccount(video);
                AddTubeNotification(owner, channel, "like", video, comment, notify);
            }
            Audit(actor.Uid, req.Action, DeepTube, identity.Id, req.Id, $"{req.Target} / {req.Reaction} / {actor.Name}");
            return new { ok = true };
        });
    }
}
