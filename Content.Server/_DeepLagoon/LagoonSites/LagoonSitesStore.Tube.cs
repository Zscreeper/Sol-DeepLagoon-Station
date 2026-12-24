using System.Linq;
using System.Text;
using System.Threading;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed record TubeAssets(byte[]? Video = null, int DurationMs = 0, byte[]? Avatar = null, byte[]? Cover = null);

public sealed partial class LagoonSitesStore
{
    private long _tubeGeneration;
    public long TubeGeneration => Interlocked.Read(ref _tubeGeneration);

    private string? TubeString(string sql, params object[] args)
    {
        using var cmd = ContentCommand(sql, args);
        return cmd.ExecuteScalar() as string;
    }

    public bool TubeBlocked(SiteIdentity identity, string actorUid) =>
        identity.Site != DeepTube || !IsCurrent(identity) || PublicationBlocked(identity, actorUid);

    public bool TubeCanWatch(long id, bool live, bool moderate) => Number("""
        SELECT 1 FROM tube_videos v
        WHERE v.id=$p0 AND v.live=$p1 AND v.rotated=0 AND
            ((v.live=1 AND v.ended=0) OR (v.live=0 AND v.asset IS NOT NULL))
            AND ($p2 OR (v.hidden=0 AND v.deleted=0))
        """, id, live, moderate) == 1;

    public int TubeDuration(long id) => TubeCanWatch(id, false, false)
        ? (int) Number("SELECT duration FROM tube_videos WHERE id=$p0", id)
        : 0;

    // Record one event per playback, never one per media block or live segment.
    public bool AuditTubePreview(string moderator, long id, bool live)
    {
        Audit(moderator, "media_preview", DeepTube, TubeVideoAccount(id), id, live ? "live" : "video");
        return true;
    }

    public void TubeView(long id, string actorUid)
    {
        if (string.IsNullOrEmpty(actorUid) || !TubeCanWatch(id, false, false) ||
            TubeString("SELECT actor_uid FROM tube_videos WHERE id=$p0", id) == actorUid)
            return;
        InContentTransaction(() =>
        {
            var unique = ExecuteContent("INSERT OR IGNORE INTO tube_viewers(video_id,uid) VALUES($p0,$p1)", id, actorUid);
            var now = Now;
            if (unique != 0)
                ExecuteContent("""
                    INSERT INTO plus_tube_daily(video,day,views) VALUES($p0,$p1,1)
                    ON CONFLICT(video,day) DO UPDATE SET views=views+1
                    """, id, now / 86400);
            return ExecuteContent("UPDATE tube_videos SET views=views+$p0,last_view=$p1 WHERE id=$p2", unique, now, id);
        });
    }

    public void EndTube(long id, string reason) => InContentTransaction(() =>
    {
        var changed = ExecuteContent("""
            UPDATE tube_videos SET ended=$p0,ended_reason=$p1 WHERE id=$p2 AND live=1 AND ended=0
            """, Now, reason, id);
        if (changed == 1)
            Audit("system", "stop", DeepTube, TubeVideoAccount(id), id, reason);
        return changed;
    });

    private long TubeVideoAccount(long id) => Number("""
        SELECT c.account_id FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id WHERE v.id=$p0
        """, id);

    public byte[] TubeMedia(string target, long id, bool moderate)
    {
        if (id <= 0)
            throw new ArgumentException("not_found");
        string? key = target switch
        {
            "video" when TubeCanWatch(id, false, moderate) =>
                TubeString("SELECT asset FROM tube_videos WHERE id=$p0", id),
            "thumb" => TubeString("""
                SELECT v.thumbnail FROM tube_videos v WHERE v.id=$p0
                    AND v.rotated=0 AND ($p1 OR (v.hidden=0 AND v.deleted=0 AND (v.live=0 OR v.ended=0)))
                """, id, moderate),
            "avatar" => TubeString("SELECT avatar FROM tube_channels WHERE account_id=$p0 AND ($p1 OR hidden=0)", id, moderate),
            "banner" => TubeString("SELECT cover FROM tube_channels WHERE account_id=$p0 AND ($p1 OR hidden=0)", id, moderate),
            "vthumb" when moderate => TubeString("SELECT thumbnail FROM tube_video_versions WHERE id=$p0", id),
            "vavatar" when moderate => TubeString("SELECT avatar FROM tube_channel_versions WHERE id=$p0", id),
            "vbanner" when moderate => TubeString("SELECT cover FROM tube_channel_versions WHERE id=$p0", id),
            _ => null
        };
        if (key == null)
            throw new ArgumentException("not_found");
        var data = ReadTubeAsset(key, target == "video");
        return target == "video" ? data : VisiblePhoto(data, moderate);
    }

    public object Tube(SiteRequest req, SiteIdentity? identity, SiteActor actor, TubeAssets assets, HashSet<long> notify)
    {
        if (req.Site != DeepTube)
            throw SiteRequest.Invalid();
        if (identity != null && (identity.Site != DeepTube || !IsCurrent(identity)))
            throw new ArgumentException("forbidden");
        var account = identity?.Id ?? 0;
        switch (req.Action)
        {
            case "page":
                return TubePage(req, account, actor.Uid);
            case "channel":
                var channelId = req.Id == 0 ? account : req.Id;
                var channel = TubeChannel(channelId, account, false);
                return new { channel, rows = TubeVideos("c.account_id=$p4", req.Before, account, actor.Uid, channelId) };
            case "watch":
                var videos = TubeVideos("v.id=$p4", 0, account, actor.Uid, req.Id);
                if (videos.Count != 1)
                    throw new ArgumentException("not_found");
                return new { video = videos[0], rows = TubeComments(req.Id, req.Before, account, actor.Uid) };
        }

        if (identity == null)
            throw new ArgumentException("forbidden");
        if (req.Action is "channel_save" or "publish" or "edit" or "start" or "comment" or "react" &&
            TubeBlocked(identity, actor.Uid))
            throw new ArgumentException("blocked");
        return req.Action switch
        {
            "channel_save" => SaveTubeChannel(req, identity, actor, assets),
            "publish" or "start" or "edit" => SaveTubeVideo(req, identity, actor, assets, notify),
            "delete" => DeleteTubeVideo(req, identity, actor),
            "follow" or "unfollow" => FollowTube(req, identity, actor, notify),
            "comment" => AddTubeComment(req, identity, actor, notify),
            "delete_comment" => DeleteTubeComment(req, identity, actor),
            "react" => ReactTube(req, identity, actor, notify),
            "report" => ReportTube(req, identity, actor),
            "notifications" => ReadTubeNotifications(req, account),
            "mark_read" => MarkTubeNotifications(identity, actor),
            _ => throw SiteRequest.Invalid()
        };
    }

    private long EnsureTubeChannel(SiteIdentity identity, SiteActor actor)
    {
        var id = Number("SELECT id FROM tube_channels WHERE account_id=$p0", identity.Id);
        if (id != 0)
            return id;
        ExecuteContent("""
            INSERT INTO tube_channels(account_id,actor_uid,actor_name,character,name,description,created)
            VALUES($p0,$p1,$p2,$p3,$p4,'',$p5)
            """, identity.Id, actor.Uid, actor.Name, actor.Character, identity.Login, Now);
        id = Number("SELECT last_insert_rowid()");
        VersionTubeChannel(id);
        return id;
    }

    private long EnsureTubeChannel(long account)
    {
        var id = Number("SELECT id FROM tube_channels WHERE account_id=$p0", account);
        if (id != 0)
            return id;
        if (ExecuteContent("""
                INSERT INTO tube_channels(account_id,actor_uid,actor_name,character,name,description,created)
                SELECT id,owner_uid,owner_name,owner_character,login,'',created FROM accounts WHERE id=$p0 AND site=13
                """, account) != 1)
            throw new ArgumentException("not_found");
        id = Number("SELECT last_insert_rowid()");
        VersionTubeChannel(id);
        return id;
    }

    private void VersionTubeChannel(long id)
    {
        ExecuteContent("UPDATE tube_channel_versions SET retired=$p0 WHERE id=(SELECT version FROM tube_channels WHERE id=$p1)",
            Now, id);
        ExecuteContent("""
            INSERT INTO tube_channel_versions(channel_id,name,description,avatar,cover)
            SELECT id,name,description,avatar,cover FROM tube_channels WHERE id=$p0
            """, id);
        ExecuteContent("UPDATE tube_channels SET version=last_insert_rowid() WHERE id=$p0", id);
    }

    private void VersionTubeVideo(long id)
    {
        ExecuteContent("UPDATE tube_video_versions SET retired=$p0 WHERE id=(SELECT version FROM tube_videos WHERE id=$p1)",
            Now, id);
        ExecuteContent("""
            INSERT INTO tube_video_versions(video_id,title,description,thumbnail)
            SELECT id,title,description,thumbnail FROM tube_videos WHERE id=$p0
            """, id);
        ExecuteContent("UPDATE tube_videos SET version=last_insert_rowid() WHERE id=$p0", id);
    }

    private object SaveTubeChannel(SiteRequest req, SiteIdentity identity, SiteActor actor, TubeAssets assets)
    {
        var name = TubeText(req.Display, 48, false);
        var bio = TubeText(req.Bio, 300, true);
        if (req.Cover < -1 || req.Avatar > 0 && !ValidTubeImage(assets.Avatar) || req.Cover > 0 && !ValidTubeImage(assets.Cover))
            throw new ArgumentException("invalid_photo");
        var selectedAvatar = req.Avatar > 0 ? assets.Avatar : null;
        var selectedCover = req.Cover > 0 ? assets.Cover : null;
        var bytes = (long) (selectedAvatar?.Length ?? 0) + (selectedCover?.Length ?? 0);
        List<TubeRotation> rotations = bytes > 0 ? PlanTubeRoom(bytes, false) : [];
        try
        {
            var avatar = StageTubeAsset(selectedAvatar);
            var cover = StageTubeAsset(selectedCover);
            var result = InContentTransaction(() =>
            {
                var id = EnsureTubeChannel(identity, actor);
                ExecuteContent("""
                    UPDATE tube_channels SET name=$p0,description=$p1,
                      avatar=CASE WHEN $p2=0 THEN avatar ELSE $p3 END,
                      cover=CASE WHEN $p4=0 THEN cover ELSE $p5 END,
                      actor_uid=$p7,actor_name=$p8,character=$p9 WHERE id=$p6
                    """, name, bio, req.Avatar, (object?) avatar ?? DBNull.Value,
                    req.Cover, (object?) cover ?? DBNull.Value, id, actor.Uid, actor.Name, actor.Character);
                VersionTubeChannel(id);
                KeepTubeAsset(avatar);
                KeepTubeAsset(cover);
                Audit(actor.Uid, req.Action, DeepTube, identity.Id, identity.Id, actor.Name);
                ApplyTubeRotations(rotations);
                return new { ok = true };
            });
            InvalidateTubeRotations(rotations);
            return result;
        }
        finally
        {
            RetryTubeDeletes();
        }
    }

    private object SaveTubeVideo(SiteRequest req, SiteIdentity identity, SiteActor actor, TubeAssets assets, HashSet<long> notify)
    {
        var title = TubeText(req.Title, 64, false);
        var description = TubeText(req.Text, 1000, true);
        var edit = req.Action == "edit";
        var live = req.Action == "start";
        if (!edit && !live && (assets.Video == null || !CameraMediaLimits.IsValidLength(true, assets.Video.Length) ||
            assets.DurationMs <= 0 || assets.DurationMs > DigitalCameraLimits.MaxDurationMs))
            throw new ArgumentException("invalid_video");
        if ((req.Cover > 0 || req.Cover == -2) && !ValidTubeImage(assets.Cover))
            throw new ArgumentException("invalid_photo");
        if (edit && Number("""
                SELECT 1 FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id
                WHERE v.id=$p0 AND c.account_id=$p1 AND v.deleted=0 AND v.rotated=0 AND v.live=0
                """, req.Id, identity.Id) != 1)
            throw new ArgumentException("not_found");
        if (!edit && !live && Number("""
            SELECT count(*) FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id
            WHERE c.account_id=$p0 AND v.live=0 AND v.created>$p1
            """, identity.Id, Now - 86400) >= PremiumLimit("tube.uploads",OwnerTier(identity.Id),3,4,8,15,25))
            throw new ArgumentException("upload_limit");
        var selectedVideo = !edit && !live ? assets.Video : null;
        var selectedThumbnail = req.Cover > 0 || req.Cover == -2 ? assets.Cover : null;
        var bytes = (long) (selectedVideo?.Length ?? 0) + (selectedThumbnail?.Length ?? 0);
        List<TubeRotation> rotations = bytes > 0 || !edit && !live
            ? PlanTubeRoom(bytes, !edit && !live, req.Id) : [];
        try
        {
            var video = StageTubeAsset(selectedVideo);
            var thumb = StageTubeAsset(selectedThumbnail);
            var result = InContentTransaction(() =>
            {
                var channel = EnsureTubeChannel(identity, actor);
                var id = req.Id;
                if (edit)
                {
                    ExecuteContent("""
                        UPDATE tube_videos SET title=$p0,description=$p1,
                            thumbnail=CASE WHEN $p2=0 THEN thumbnail ELSE $p3 END WHERE id=$p4
                        """, title, description, req.Cover, (object?) thumb ?? DBNull.Value, id);
                }
                else
                {
                    ExecuteContent("""
                        INSERT INTO tube_videos(channel_id,actor_uid,actor_name,character,title,description,created,live,duration,asset,thumbnail)
                        VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10)
                        """, channel, actor.Uid, actor.Name, actor.Character, title, description, Now, live, assets.DurationMs,
                        (object?) video ?? DBNull.Value, (object?) thumb ?? DBNull.Value);
                    id = Number("SELECT last_insert_rowid()");
                    NotifyTubeFollowers(channel, live ? "live" : "video", id, notify);
                }
                VersionTubeVideo(id);
                KeepTubeAsset(video);
                KeepTubeAsset(thumb);
                Audit(actor.Uid, req.Action, DeepTube, identity.Id, id, actor.Name);
                ApplyTubeRotations(rotations);
                return new { ok = true, id };
            });
            InvalidateTubeRotations(rotations);
            return result;
        }
        finally
        {
            RetryTubeDeletes();
        }
    }

    private object DeleteTubeVideo(SiteRequest req, SiteIdentity identity, SiteActor actor)
    {
        var result = InContentTransaction(() =>
        {
            if (ExecuteContent("""
                    UPDATE tube_videos SET deleted=$p0 WHERE id=$p1 AND deleted=0 AND rotated=0 AND live=0
                        AND channel_id=(SELECT id FROM tube_channels WHERE account_id=$p2)
                    """, Now, req.Id, identity.Id) != 1)
                throw new ArgumentException("not_found");
            Audit(actor.Uid, "delete", DeepTube, identity.Id, req.Id, actor.Name);
            return new { ok = true };
        });
        Interlocked.Increment(ref _tubeGeneration);
        return result;
    }

    private static bool ValidTubeImage(byte[]? image) => image != null && CameraMediaLimits.IsValidLength(false, image.Length);

    private static string TubeText(string text, int limit, bool empty)
    {
        var result = text.Trim();
        if (!empty && result.Length == 0 || result.EnumerateRunes().Count() > limit ||
            result.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw SiteRequest.Invalid();
        return result;
    }
}
