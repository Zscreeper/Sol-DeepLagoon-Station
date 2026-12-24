using System.Threading;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object ReportTube(SiteRequest req, SiteIdentity identity, SiteActor actor)
    {
        var reason = req.Body();
        return InContentTransaction(() =>
        {
            long video = 0;
            long version = req.ReplyId;
            var snapshot = "";
            switch (req.Target)
            {
                case "video":
                    video = req.Id;
                    if (!TubeCanWatch(video, false, false) && !TubeCanWatch(video, true, false))
                        throw new ArgumentException("not_found");
                    if (version == 0)
                        version = Number("SELECT version FROM tube_videos WHERE id=$p0", video);
                    if (Number("SELECT 1 FROM tube_video_versions WHERE id=$p0 AND video_id=$p1", version, video) != 1)
                        throw new ArgumentException("not_found");
                    break;
                case "channel":
                    var channel = EnsureTubeChannel(req.Id);
                    if (Number("SELECT hidden FROM tube_channels WHERE id=$p0", channel) != 0)
                        throw new ArgumentException("not_found");
                    if (version == 0)
                        version = Number("SELECT version FROM tube_channels WHERE id=$p0", channel);
                    if (Number("SELECT 1 FROM tube_channel_versions WHERE id=$p0 AND channel_id=$p1", version, channel) != 1)
                        throw new ArgumentException("not_found");
                    break;
                case "comment":
                    video = Number("SELECT video_id FROM tube_chat WHERE id=$p0 AND hidden=0 AND deleted=0", req.Id);
                    if (!TubeCanWatch(video, false, false) && !TubeCanWatch(video, true, false))
                        throw new ArgumentException("not_found");
                    version = 0;
                    snapshot = TubeString("SELECT body FROM tube_chat WHERE id=$p0", req.Id) ?? "";
                    break;
                default:
                    throw SiteRequest.Invalid();
            }
            RequireChange(ExecuteContent("INSERT OR IGNORE INTO tube_reported(kind,item_id,uid) VALUES($p0,$p1,$p2)",
                req.Target, req.Id, actor.Uid));
            ExecuteContent("""
                INSERT INTO tube_reports(kind,item_id,video_id,account_id,uid,actor_name,reason,created,version,snapshot)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9)
                """, req.Target, req.Id, video == 0 ? DBNull.Value : (object) video,
                identity.Id, actor.Uid, actor.Name, reason, Now, version, snapshot);
            Audit(actor.Uid, "report", DeepTube, identity.Id, req.Id, req.Target);
            return new { ok = true };
        });
    }

    public object ModerateTube(SiteRequest req, string moderator)
    {
        if (req.Site != DeepTube)
            throw SiteRequest.Invalid();
        var cursor = Cursor(req.Before);
        switch (req.Action)
        {
            case "videos":
            case "streams":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT v.id,a.login,v.actor_uid,v.actor_name,v.character,v.created,v.description,v.hidden,
                            v.deleted>0,v.title,v.thumbnail IS NOT NULL,v.live,v.version,v.rotated>0,v.asset IS NOT NULL
                        FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id JOIN accounts a ON c.account_id=a.id
                        WHERE v.id<$p0 AND v.live=$p1 AND (v.live=0 OR v.ended=0)
                        ORDER BY v.id DESC LIMIT 20
                        """, r => new
                    {
                        id = r.GetInt64(0), login = r.GetString(1), actor_uid = r.GetString(2), actor_name = r.GetString(3),
                        character = r.GetString(4), created = r.GetInt64(5), text = r.GetString(6), hidden = r.GetBoolean(7),
                        deleted = r.GetBoolean(8), title = r.GetString(9), thumb = r.GetBoolean(10), live = r.GetBoolean(11),
                        version = r.GetInt64(12), rotated = r.GetBoolean(13), available = r.GetBoolean(14) || r.GetBoolean(11)
                    }, cursor, req.Action == "streams")
                };
            case "channels":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT a.id,a.login,coalesce(c.actor_uid,a.owner_uid),coalesce(c.actor_name,a.owner_name),
                            coalesce(c.character,a.owner_character),coalesce(c.created,a.created),
                            coalesce(c.description,''),coalesce(c.hidden,0),coalesce(c.name,a.login),
                            c.avatar IS NOT NULL,c.cover IS NOT NULL,coalesce(c.version,0)
                        FROM accounts a LEFT JOIN tube_channels c ON c.account_id=a.id
                        WHERE a.site=13 AND a.id<$p0 ORDER BY a.id DESC LIMIT 20
                        """, r => new
                    {
                        id = r.GetInt64(0), login = r.GetString(1), actor_uid = r.GetString(2), actor_name = r.GetString(3),
                        character = r.GetString(4), created = r.GetInt64(5), text = r.GetString(6), hidden = r.GetBoolean(7),
                        deleted = false, title = r.GetString(8), avatar = r.GetBoolean(9), banner = r.GetBoolean(10),
                        version = r.GetInt64(11)
                    }, cursor)
                };
            case "comments":
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT m.id,a.login,m.actor_uid,m.actor_name,m.character,m.created,m.body,m.hidden,m.deleted>0,
                            m.video_id,v.live
                        FROM tube_chat m JOIN accounts a ON a.id=m.account_id JOIN tube_videos v ON v.id=m.video_id
                        WHERE m.id<$p0 ORDER BY m.id DESC LIMIT 20
                        """, r => new
                    {
                        id = r.GetInt64(0), login = r.GetString(1), actor_uid = r.GetString(2), actor_name = r.GetString(3),
                        character = r.GetString(4), created = r.GetInt64(5), text = r.GetString(6), hidden = r.GetBoolean(7),
                        deleted = r.GetBoolean(8), video_id = r.GetInt64(9), live = r.GetBoolean(10)
                    }, cursor)
                };
            case "cases":
                return TubeCases(cursor);
            case "bans":
                var now = Now;
                return new
                {
                    ok = true,
                    rows = ContentRows("""
                        SELECT b.id,b.target,b.label,b.reason,b.created,b.expires,b.lifted,s.kind,s.item_id
                        FROM publication_bans b JOIN tube_ban_sources s ON s.ban_id=b.id
                        WHERE b.site=13 AND b.id<$p0 ORDER BY b.id DESC LIMIT 20
                        """, r => new
                    {
                        id = r.GetInt64(0), site = DeepTube, target = r.GetString(1), subject = r.GetString(2),
                        text = r.GetString(3), created = r.GetInt64(4), expires = r.GetInt64(5),
                        active = !r.GetBoolean(6) && (r.GetInt64(5) == 0 || r.GetInt64(5) > now),
                        kind = r.GetString(7), item_id = r.GetInt64(8)
                    }, cursor)
                };
            case "hide" or "restore" or "resolve_case" or "ban" or "unban" or "stop":
                List<TubeRotation> rotations = [];
                if (req.Action == "restore" && req.Kind == "video" && Number("""
                        SELECT 1 FROM tube_videos WHERE id=$p0 AND hidden=1 AND deleted=0 AND rotated=0 AND live=0
                        """, req.Id) == 1)
                {
                    req.Body();
                    rotations = PlanTubeRoom(0, false, req.Id, req.Id);
                }
                var result = InContentTransaction(() =>
                {
                    var decision = ApplyTubeDecision(req, moderator);
                    ApplyTubeRotations(rotations);
                    return decision;
                });
                InvalidateTubeRotations(rotations);
                if (rotations.Count != 0)
                    RetryTubeDeletes();
                if (req.Action == "hide" && req.Kind is "video" or "channel" || req.Action == "stop")
                    Interlocked.Increment(ref _tubeGeneration);
                return result;
            default:
                throw SiteRequest.Invalid();
        }
    }

    private object TubeCases(long cursor) => new
    {
        ok = true,
        rows = ContentRows("""
            SELECT r.id,r.kind,r.item_id,r.version,coalesce(item.login,''),coalesce(v.description,c.description,r.snapshot),
                coalesce(v.title,c.name,''),v.thumbnail IS NOT NULL,c.avatar IS NOT NULL,c.cover IS NOT NULL,
                r.reason,r.resolved>0,r.resolution,r.created,reporter.login,r.uid,r.actor_name,coalesce(r.video_id,0),
                coalesce(video.live,0), video.asset IS NOT NULL OR (video.live=1 AND video.ended=0)
            FROM tube_reports r JOIN accounts reporter ON reporter.id=r.account_id
            LEFT JOIN tube_video_versions v ON r.kind='video' AND v.id=r.version
            LEFT JOIN tube_channel_versions c ON r.kind='channel' AND c.id=r.version
            LEFT JOIN tube_videos video ON r.video_id=video.id
            LEFT JOIN tube_channels vc ON vc.id=video.channel_id
            LEFT JOIN tube_chat m ON r.kind='comment' AND m.id=r.item_id
            LEFT JOIN accounts item ON item.id=CASE r.kind
                WHEN 'channel' THEN r.item_id WHEN 'comment' THEN m.account_id ELSE vc.account_id END
            WHERE r.id<$p0 ORDER BY r.id DESC LIMIT 20
            """, r => new
        {
            id = r.GetInt64(0), kind = r.GetString(1), item_id = r.GetInt64(2), version = r.GetInt64(3),
            item_login = r.GetString(4), item_text = r.GetString(5), item_title = r.GetString(6),
            thumb = r.GetBoolean(7), avatar = r.GetBoolean(8), banner = r.GetBoolean(9), text = r.GetString(10),
            resolved = r.GetBoolean(11), resolution = r.GetString(12), created = r.GetInt64(13), login = r.GetString(14),
            actor_uid = r.GetString(15), actor_name = r.GetString(16), video_id = r.GetInt64(17),
            live = r.GetBoolean(18), available = !r.IsDBNull(19) && r.GetBoolean(19)
        }, cursor)
    };

    private object ApplyTubeDecision(SiteRequest req, string moderator)
    {
        if (req.Id <= 0)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        var now = Now;
        var account = 0L;
        switch (req.Action)
        {
            case "hide" or "restore":
                var hide = req.Action == "hide";
                switch (req.Kind)
                {
                    case "video":
                        RequireChange(ExecuteContent("""
                            UPDATE tube_videos SET hidden=$p0 WHERE id=$p1 AND hidden!=$p0 AND rotated=0
                                AND live=0 AND (NOT $p0 OR deleted=0)
                            """, hide, req.Id));
                        break;
                    case "comment":
                        RequireChange(ExecuteContent("""
                            UPDATE tube_chat SET hidden=$p0 WHERE id=$p1 AND hidden!=$p0 AND (NOT $p0 OR deleted=0)
                            """, hide, req.Id));
                        break;
                    case "channel":
                        var channel = EnsureTubeChannel(req.Id);
                        RequireChange(ExecuteContent("UPDATE tube_channels SET hidden=$p0 WHERE id=$p1 AND hidden!=$p0",
                            hide, channel));
                        break;
                    default:
                        throw SiteRequest.Invalid();
                }
                break;
            case "resolve_case":
                RequireChange(ExecuteContent("""
                    UPDATE tube_reports SET resolved=$p0,resolution=$p1 WHERE id=$p2 AND resolved=0
                    """, now, reason, req.Id));
                ExecuteContent("""
                    UPDATE tube_videos SET protected_until=max(protected_until,$p0)
                    WHERE id=(SELECT video_id FROM tube_reports WHERE id=$p1)
                    """, now + TubeRetention, req.Id);
                break;
            case "stop":
                RequireChange(ExecuteContent("""
                    UPDATE tube_videos SET ended=$p0,ended_reason=$p1 WHERE id=$p2 AND live=1 AND ended=0
                    """, now, reason, req.Id));
                break;
            case "unban":
                RequireChange(ExecuteContent("""
                    UPDATE publication_bans SET lifted=$p0 WHERE site=13 AND id=$p1 AND lifted=0
                        AND (expires=0 OR expires>$p0)
                    """, now, req.Id));
                break;
            case "ban":
                account = BanTube(req, now, reason);
                break;
            default:
                throw SiteRequest.Invalid();
        }
        Audit(moderator, req.Action, DeepTube, account, req.Id, $"{req.Kind} / {reason}");
        return new { ok = true };
    }

    private long BanTube(SiteRequest req, long now, string reason)
    {
        if (req.Target is not ("account" or "player"))
            throw SiteRequest.Invalid();
        var query = req.Kind switch
        {
            "video" => """
                SELECT a.id,a.login,v.actor_uid,v.actor_name FROM tube_videos v
                JOIN tube_channels c ON c.id=v.channel_id JOIN accounts a ON a.id=c.account_id WHERE v.id=$p0
                """,
            "comment" => """
                SELECT a.id,a.login,m.actor_uid,m.actor_name FROM tube_chat m JOIN accounts a ON a.id=m.account_id
                WHERE m.id=$p0
                """,
            "channel" => """
                SELECT a.id,a.login,coalesce(c.actor_uid,a.owner_uid),coalesce(c.actor_name,a.owner_name)
                FROM accounts a LEFT JOIN tube_channels c ON c.account_id=a.id WHERE a.id=$p0 AND a.site=13
                """,
            _ => throw SiteRequest.Invalid()
        };
        var source = ContentRows(query, r => (r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3)), req.Id);
        if (source.Count != 1)
            throw new ArgumentException("not_found");
        var (account, login, uid, name) = ((long, string, string, string)) source[0];
        var subject = req.Target == "account" ? account.ToString() : uid;
        var label = req.Target == "account" ? login : name;
        RequireChange(ExecuteContent("""
            INSERT INTO publication_bans(site,post_id,target,subject,label,reason,created,expires)
            SELECT 13,$p0,$p1,$p2,$p3,$p4,$p5,$p6 WHERE NOT EXISTS (
                SELECT 1 FROM publication_bans WHERE site=13 AND target=$p1 AND subject=$p2 AND lifted=0
                    AND (expires=0 OR expires>$p5))
            """, req.Id, req.Target, subject, label, reason, now, req.Minutes == 0 ? 0 : now + 60L * req.Minutes));
        ExecuteContent("INSERT INTO tube_ban_sources(ban_id,kind,item_id) VALUES(last_insert_rowid(),$p0,$p1)",
            req.Kind, req.Id);
        return account;
    }
}
