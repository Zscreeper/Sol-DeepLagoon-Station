using System.Linq;
using System.Text;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const long SocialHistorySeconds = 90L * 86400;

    private void SaveSocialProfile(SiteRequest req, long account, SiteActor actor, TwinkerImages images)
    {
        var display = req.Display.Trim();
        var bio = req.Bio.Trim();
        if (display.EnumerateRunes().Count() > 48 || display.Any(char.IsControl) ||
            bio.EnumerateRunes().Count() > 300 || bio.Any(c => char.IsControl(c) && c != '\n' && c != '\r') ||
            req.Avatar < -1 || req.Cover < -1)
            throw SiteRequest.Invalid();

        var previousAvatar = Number("""
            SELECT v.avatar FROM tw_profiles p JOIN tw_versions v ON v.id=p.version_id
            WHERE p.account_id=$p0 AND v.hidden=0
            """, account);
        var previousCover = Number("""
            SELECT v.cover FROM tw_profiles p JOIN tw_versions v ON v.id=p.version_id
            WHERE p.account_id=$p0 AND v.hidden=0
            """, account);
        var avatar = req.Avatar switch
        {
            0 => previousAvatar,
            -1 => 0,
            _ => SavePhoto(images.Avatar ?? throw SiteRequest.Invalid()),
        };
        var cover = req.Cover switch
        {
            0 => previousCover,
            -1 => 0,
            _ => SavePhoto(images.Cover ?? throw SiteRequest.Invalid()),
        };
        var now = Now;
        ExecuteContent("""
            UPDATE tw_versions SET retired=$p1
            WHERE id=(SELECT version_id FROM tw_profiles WHERE account_id=$p0)
            """, account, now);
        var version = Number("""
            INSERT INTO tw_versions(account_id,display,bio,avatar,cover,created,actor_uid,actor_name,character)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8) RETURNING id
            """, account, display, bio, avatar, cover, now, actor.Uid, actor.Name, actor.Character);
        ExecuteContent("""
            INSERT INTO tw_profiles(account_id,version_id) VALUES($p0,$p1)
            ON CONFLICT(account_id) DO UPDATE SET version_id=excluded.version_id
            """, account, version);
        AuditSocial(actor, "profile_save", account, version, "profile");
    }

    private void ChangeSocialPrivacy(SiteRequest req, long account, SiteActor actor, HashSet<long> affected)
    {
        var wasPrivate = Number("SELECT private FROM tw_profiles WHERE account_id=$p0", account) != 0;
        if (wasPrivate == req.Enabled)
            return;

        ExecuteContent("""
            INSERT INTO tw_profiles(account_id,private) VALUES($p0,$p1)
            ON CONFLICT(account_id) DO UPDATE SET private=excluded.private
            """, account, req.Enabled ? 1 : 0);
        if (!req.Enabled)
        {
            affected.UnionWith(SocialIds("SELECT follower_id FROM tw_follows WHERE followed_id=$p0 AND accepted=0", account));
            ExecuteContent("""
                INSERT INTO tw_notifications(recipient_id,author_id,kind,created)
                SELECT follower_id,$p0,'approved',$p1 FROM tw_follows WHERE followed_id=$p0 AND accepted=0
                """, account, Now);
            ExecuteContent("UPDATE tw_follows SET accepted=1 WHERE followed_id=$p0 AND accepted=0", account);
            if (ExecuteContent("DELETE FROM tw_notifications WHERE recipient_id=$p0 AND kind='request'", account) > 0)
                affected.Add(account);
        }

        affected.UnionWith(SocialIds("""
            SELECT DISTINCT n.recipient_id FROM posts p JOIN tw_notifications n ON n.post_id=p.id
            WHERE p.site=12 AND n.created>$p1 AND (p.account_id=$p0 OR EXISTS (
                SELECT 1 FROM tw_reposts rp JOIN posts original ON original.id=rp.original_id
                WHERE rp.post_id=p.id AND original.account_id=$p0))
            """, account, Now - SocialHistorySeconds));
        AuditSocial(actor, "privacy", account, account, req.Enabled ? "private profile" : "public profile");
    }

    private void UpdateSocialConnection(SiteRequest req, long account, SiteActor actor, HashSet<long> affected)
    {
        if (req.Id == account)
            throw SiteRequest.Invalid();
        RequireTwinkerAccount(req.Id);

        var target = req.Id;
        var now = Now;
        switch (req.Action)
        {
            case "follow":
                var accepted = Number("SELECT private FROM tw_profiles WHERE account_id=$p0", target) == 0;
                if (ExecuteContent("""
                        INSERT INTO tw_follows(follower_id,followed_id,accepted,created) VALUES($p0,$p1,$p2,$p3)
                        ON CONFLICT(follower_id,followed_id) DO NOTHING
                        """, account, target, accepted ? 1 : 0, now) == 0)
                    return;

                AddSocialNotification(target, account, accepted ? "follow" : "request", 0, 0, now, affected);
                break;
            case "unfollow":
                if (ExecuteContent("DELETE FROM tw_follows WHERE follower_id=$p0 AND followed_id=$p1", account, target) == 0)
                    return;

                RemoveFollowNotice(target, account, affected);
                affected.Add(account);
                break;
            case "approve":
                if (ExecuteContent("""
                        UPDATE tw_follows SET accepted=1 WHERE follower_id=$p0 AND followed_id=$p1 AND accepted=0
                        """, target, account) == 0)
                    return;

                RemoveFollowNotice(account, target, affected);
                AddSocialNotification(target, account, "approved", 0, 0, now, affected);
                break;
            default:
                if (ExecuteContent("""
                        DELETE FROM tw_follows WHERE follower_id=$p0 AND followed_id=$p1 AND accepted=$p2
                        """, target, account, req.Action == "remove_follower" ? 1 : 0) == 0)
                    return;

                RemoveFollowNotice(account, target, affected);
                affected.Add(target);
                break;
        }

        AuditSocial(actor, req.Action, account, target, "profile");
    }

    private void RemoveFollowNotice(long recipient, long author, HashSet<long> affected)
    {
        if (ExecuteContent("""
                DELETE FROM tw_notifications WHERE recipient_id=$p0 AND author_id=$p1 AND kind='request'
                """, recipient, author) > 0)
            affected.Add(recipient);
    }

    private void AddSocialComment(SiteRequest req, long account, SiteActor actor, HashSet<long> affected)
    {
        RequireVisiblePost(req.Id, account);
        var repliedAuthor = 0L;
        if (req.ReplyId != 0)
        {
            repliedAuthor = Number("""
                SELECT account_id FROM tw_comments WHERE id=$p0 AND post_id=$p1 AND hidden=0 AND deleted=0
                """, req.ReplyId, req.Id);
            if (repliedAuthor == 0)
                throw new ArgumentException("not_found");
        }

        var now = Now;
        var comment = Number("""
            INSERT INTO tw_comments(post_id,account_id,reply_id,body,created,actor_uid,actor_name,character)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7) RETURNING id
            """, req.Id, account, req.ReplyId, req.Body(false), now, actor.Uid, actor.Name, actor.Character);
        var postAuthor = Number("SELECT account_id FROM posts WHERE id=$p0", req.Id);
        if (repliedAuthor != postAuthor)
            AddSocialNotification(postAuthor, account, "comment", req.Id, comment, now, affected);
        AddSocialNotification(repliedAuthor, account, "reply", req.Id, comment, now, affected);
        AuditSocial(actor, "comment", account, comment, "comment");
    }

    private void DeleteSocialComment(SiteRequest req, long account, SiteActor actor, HashSet<long> affected)
    {
        var post = Number("""
            UPDATE tw_comments SET deleted=$p0 WHERE id=$p1 AND account_id=$p2 AND deleted=0
            AND EXISTS (SELECT 1 FROM posts p WHERE p.id=tw_comments.post_id AND p.site=12) RETURNING post_id
            """, Now, req.Id, account);
        if (post == 0)
            throw new ArgumentException("not_found");

        affected.UnionWith(SocialIds("""
            SELECT DISTINCT recipient_id FROM tw_notifications WHERE post_id=$p0 AND comment_id=$p1 AND created>$p2
            """, post, req.Id, Now - SocialHistorySeconds));
        AuditSocial(actor, "delete_comment", account, req.Id, "comment");
    }

    // Comment visibility follows its containing post, including comments written by private accounts.
    private long SocialReactionPost(string target, long id, long viewer)
    {
        var post = target switch
        {
            "post" => id,
            "comment" => Number("SELECT post_id FROM tw_comments WHERE id=$p0 AND hidden=0 AND deleted=0", id),
            _ => throw SiteRequest.Invalid(),
        };
        RequireVisiblePost(post, viewer);
        return post;
    }

    private void ReactSocial(SiteRequest req, long account, SiteActor actor, HashSet<long> affected)
    {
        if (req.Reaction is not ("" or "heart" or "laugh" or "wow" or "sad" or "angry" or "fire"))
            throw SiteRequest.Invalid();
        var post = SocialReactionPost(req.Target, req.Id, account);
        var comment = req.Target == "comment" ? req.Id : 0;
        var existing = Number("SELECT id FROM tw_reactions WHERE kind=$p0 AND item_id=$p1 AND account_id=$p2",
            req.Target, req.Id, account);
        int changed;
        if (req.Reaction.Length == 0)
        {
            changed = ExecuteContent("DELETE FROM tw_reactions WHERE id=$p0", existing);
        }
        else
        {
            changed = ExecuteContent("""
                INSERT INTO tw_reactions(kind,item_id,post_id,comment_id,account_id,reaction)
                VALUES($p0,$p1,$p2,NULLIF($p3,0),$p4,$p5)
                ON CONFLICT(kind,item_id,account_id) DO UPDATE SET reaction=excluded.reaction
                WHERE reaction<>excluded.reaction
                """, req.Target, req.Id, post, comment, account, req.Reaction);
        }
        if (changed == 0)
            return;

        if (existing == 0 && req.Reaction.Length > 0)
        {
            var author = comment == 0
                ? Number("SELECT account_id FROM posts WHERE id=$p0", post)
                : Number("SELECT account_id FROM tw_comments WHERE id=$p0", comment);
            GroupSocialReaction(author, account, post, comment, Now, affected);
        }

        AuditSocial(actor, "react", account, req.Id, req.Target);
    }

    private void AddSocialNotification(long recipient, long author, string kind, long post, long comment, long now,
        HashSet<long> affected)
    {
        if (recipient == 0 || recipient == author)
            return;

        ExecuteContent("""
            INSERT INTO tw_notifications(recipient_id,author_id,kind,post_id,comment_id,created) VALUES($p0,$p1,$p2,$p3,$p4,$p5)
            """, recipient, author, kind, post, comment, now);
        affected.Add(recipient);
    }

    private void GroupSocialReaction(long recipient, long author, long post, long comment, long now, HashSet<long> affected)
    {
        if (recipient == 0 || recipient == author)
            return;

        var notification = Number("""
            SELECT id FROM tw_notifications WHERE recipient_id=$p0 AND post_id=$p1 AND comment_id=$p2
            AND kind='reaction' AND read=0 AND created>$p3 ORDER BY id DESC LIMIT 1
            """, recipient, post, comment, now - SocialHistorySeconds);
        if (notification == 0)
        {
            notification = Number("""
                INSERT INTO tw_notifications(recipient_id,author_id,kind,post_id,comment_id,created,count)
                VALUES($p0,$p1,'reaction',$p2,$p3,$p4,0) RETURNING id
                """, recipient, author, post, comment, now);
        }

        if (ExecuteContent("INSERT OR IGNORE INTO tw_reaction_notifiers VALUES($p0,$p1)", notification, author) == 0)
            return;

        // Anchor retention and pagination to the first reaction in the group.
        ExecuteContent("UPDATE tw_notifications SET author_id=$p1,count=count+1 WHERE id=$p0", notification, author);
        affected.Add(recipient);
    }

    private void MarkSocialRead(SiteRequest req, long account, SiteActor actor, HashSet<long> affected)
    {
        if (ExecuteContent($"""
                UPDATE tw_notifications AS n SET read=1
                WHERE recipient_id=$p0 AND read=0 AND ($p1=0 OR id<=$p1) AND {VisibleSocialNotification}
                """, account, req.Id, Now - SocialHistorySeconds) == 0)
            return;

        affected.Add(account);
        AuditSocial(actor, "mark_read", account, req.Id, "notification");
    }

    private void SocialPostAudience(long post, HashSet<long> affected) =>
        affected.UnionWith(SocialIds("""
            SELECT DISTINCT recipient_id FROM tw_notifications WHERE created>$p1 AND
                (post_id=$p0 OR post_id IN (SELECT post_id FROM tw_reposts WHERE original_id=$p0))
            """,
            post, Now - SocialHistorySeconds));

    private IEnumerable<long> SocialIds(string sql, params object[] args)
    {
        using var command = ContentCommand(sql, args);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return reader.GetInt64(0);
    }
}
