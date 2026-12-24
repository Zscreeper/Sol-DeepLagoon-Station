namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    // The viewer is always parameter zero. Keep the same gate for feeds, thread links,
    // notification counts and photo lookups.
    private const string VisibleTwinkerPost = """
        p.site=12 AND p.hidden=0 AND p.deleted=0 AND (
            COALESCE(pr.private,0)=0 OR p.account_id=$p0 OR EXISTS (
                SELECT 1 FROM tw_follows f WHERE f.follower_id=$p0 AND f.followed_id=p.account_id AND f.accepted=1
            )
        ) AND NOT EXISTS (
            SELECT 1 FROM tw_reposts rp WHERE rp.post_id=p.id AND NOT EXISTS (
                SELECT 1 FROM posts src LEFT JOIN tw_profiles sp ON sp.account_id=src.account_id
                WHERE src.id=rp.original_id AND src.site=12 AND src.hidden=0 AND src.deleted=0 AND COALESCE(sp.private,0)=0
            )
        )
        """;

    public bool CanViewProfile(long profileId, long viewerId) => Number("""
        SELECT 1 FROM accounts a LEFT JOIN tw_profiles pr ON pr.account_id=a.id
        WHERE a.site=12 AND a.id=$p1 AND (COALESCE(pr.private,0)=0 OR a.id=$p0 OR EXISTS (
            SELECT 1 FROM tw_follows f WHERE f.follower_id=$p0 AND f.followed_id=a.id AND f.accepted=1
        ))
        """, viewerId, profileId) == 1;

    public bool CanViewPost(long postId, long viewerId) => Number($"""
        SELECT 1 FROM posts p LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
        WHERE {VisibleTwinkerPost} AND p.id=$p1
        """, viewerId, postId) == 1;

    public object Social(SiteRequest req, SiteIdentity? identity, SiteActor actor, TwinkerImages images, HashSet<long> notify)
    {
        if (req.Site != Twinker || identity != null && (identity.Site != Twinker || !IsCurrent(identity)))
            throw new ArgumentException("forbidden");
        if (string.IsNullOrWhiteSpace(actor.Uid))
            throw new ArgumentException("invalid_actor");
        if (req.Id < 0 || req.Before < 0)
            throw SiteRequest.Invalid();

        var viewer = identity?.Id ?? 0;
        switch (req.Action)
        {
            case "page": return SocialFeed(req, viewer, actor.Uid);
            case "profile": return SocialProfile(req, viewer, actor.Uid);
            case "search": return new { rows = SocialSearch(req, viewer) };
            case "followers" or "following" or "requests": return new { rows = SocialConnections(req, viewer) };
            case "thread": return SocialThread(req, viewer, actor.Uid);
            case "reactors": return new { rows = SocialReactors(req, viewer) };
            case "notifications" when identity != null: return new { rows = SocialNotifications(req, viewer) };
            case "work" or "work_item" when identity != null: return ReadSocialWork(req, viewer);
            case "analytics" when identity != null: return ReadSocialAnalytics(req.Id, viewer);
            case "editors" when identity != null: return ReadSocialEditors(req, identity, actor);
            case "editor_profiles" when identity != null: return ReadSocialEditorProfiles(req, identity, actor);
        }

        if (identity == null)
            throw new ArgumentException("forbidden");

        if (req.Action is "post" or "comment" or "react" or "profile_save" or "style_save" or "repost" or "schedule_save" ||
            req.Action == "pin" && req.Id != 0)
        {
            if (PublicationBlocked(identity, actor.Uid))
                throw new ArgumentException("blocked");
        }

        var affected = new HashSet<long>();
        if (req.Action == "delete")
        {
            SocialPostAudience(req.Id, affected);
            Publish(req, identity, actor);
        }
        else if (req.Action == "report")
        {
            RequireVisiblePost(req.Id, viewer);
            Publish(req, identity, actor);
        }
        else
        {
            InContentTransaction(() =>
            {
                switch (req.Action)
                {
                    case "profile_save": SaveSocialProfile(req, viewer, actor, images); break;
                    case "privacy": ChangeSocialPrivacy(req, viewer, actor, affected); break;
                    case "pin": PinSocialPost(req, viewer, actor); break;
                    case "unpin": ExecuteContent("DELETE FROM tw_pins WHERE account_id=$p0 AND post_id=$p1", viewer, req.Id); break;
                    case "repost": RepostSocial(req, viewer, actor); break;
                    case "draft_save" or "schedule_save": SaveSocialWork(req, viewer, actor, images); break;
                    case "work_delete": ExecuteContent("DELETE FROM tw_work WHERE account_id=$p0 AND id=$p1", viewer, req.Id); break;
                    case "work_publish": PublishSocialWorkManually(req, identity, actor, images); break;
                    case "style_save": SaveSocialStyle(req, viewer); break;
                    case "follow" or "unfollow" or "approve" or "decline" or "remove_follower":
                        UpdateSocialConnection(req, viewer, actor, affected);
                        break;
                    case "post": PublishSocialPost(req, viewer, actor, images); break;
                    case "editor_set": SetSocialEditor(req, identity, actor); break;
                    case "editor_post": PublishSocialEditorialPost(req, identity, actor, images); break;
                    case "comment": AddSocialComment(req, viewer, actor, affected); break;
                    case "delete_comment": DeleteSocialComment(req, viewer, actor, affected); break;
                    case "react": ReactSocial(req, viewer, actor, affected); break;
                    case "mark_read": MarkSocialRead(req, viewer, actor, affected); break;
                    default: throw SiteRequest.Invalid();
                }

                return true;
            });
        }

        notify.UnionWith(affected);
        return new { ok = true };
    }

    private void RequireVisiblePost(long post, long viewer)
    {
        if (!CanViewPost(post, viewer))
            throw new ArgumentException("not_found");
    }

    private void RequireTwinkerAccount(long target)
    {
        if (Number("SELECT 1 FROM accounts WHERE id=$p0 AND site=12", target) == 0)
            throw new ArgumentException("not_found");
    }

    private void AuditSocial(SiteActor actor, string action, long account, long item, string target) =>
        Audit(actor.Uid, action, Twinker, account, item, $"{target} / {actor.Name} / {actor.Character}");

    private void PublishSocialPost(SiteRequest req, long viewer, SiteActor actor, TwinkerImages images)
    {
        if (images.Posts.Length > 4 || images.Posts.Length != (req.Photos?.Length ?? 0))
            throw SiteRequest.Invalid();

        var text = SocialText(req.Text, SocialLimits(viewer).Text, images.Posts.Length > 0);
        var id = Number("""
            INSERT INTO posts(site,account_id,actor_uid,actor_name,character,body,created)
            VALUES(12,$p0,$p1,$p2,$p3,$p4,$p5) RETURNING id
            """, viewer, actor.Uid, actor.Name, actor.Character, text, Now);
        for (var slot = 0; slot < images.Posts.Length; slot++)
        {
            var photo = SavePhoto(images.Posts[slot]);
            ExecuteContent("INSERT INTO tw_post_photos(post_id,slot,media_id) VALUES($p0,$p1,$p2)", id, slot, photo);
        }

        AuditSocial(actor, req.Action == "editor_post" ? "editor_post" : "post", viewer, id, "post");
    }

    private void PinSocialPost(SiteRequest req, long viewer, SiteActor actor)
    {
        if (req.Id != 0 && Number("""
            SELECT 1 FROM posts WHERE id=$p0 AND account_id=$p1 AND site=12 AND hidden=0 AND deleted=0
            """, req.Id, viewer) == 0)
            throw new ArgumentException("not_found");

        if (req.Id > 0 && !CanViewPost(req.Id, viewer))
            throw new ArgumentException("not_found");
        var changed = req.Id == 0
            ? ExecuteContent("DELETE FROM tw_pins WHERE account_id=$p0", viewer)
            : PinSocialPost(req.Id, viewer);
        // Legacy readers stored a single pin. Clear it so a removed pin stays removed after restart.
        ExecuteContent("UPDATE tw_profiles SET pinned=0 WHERE account_id=$p0", viewer);
        if (changed > 0)
            AuditSocial(actor, "pin", viewer, req.Id, "post");
    }
}
