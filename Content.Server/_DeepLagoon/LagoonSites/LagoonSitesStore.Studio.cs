using System.Globalization;
using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitStudio()
    {
        ExecuteContent("""
        CREATE TABLE IF NOT EXISTS plus_lists(id INTEGER PRIMARY KEY AUTOINCREMENT, account INTEGER NOT NULL REFERENCES accounts(id),
            title TEXT NOT NULL, UNIQUE(account,title));
        CREATE TABLE IF NOT EXISTS plus_tracks(list INTEGER NOT NULL REFERENCES plus_lists(id) ON DELETE CASCADE,
            video INTEGER NOT NULL REFERENCES tube_videos(id) ON DELETE CASCADE, at INTEGER NOT NULL, PRIMARY KEY(list,video));
        CREATE TABLE IF NOT EXISTS plus_scenes(account INTEGER NOT NULL REFERENCES accounts(id),slot INTEGER NOT NULL,
            name TEXT NOT NULL,logo TEXT NOT NULL,caption TEXT NOT NULL,ticker TEXT NOT NULL,kind TEXT NOT NULL,
            color INTEGER NOT NULL,transition TEXT NOT NULL,layout TEXT NOT NULL DEFAULT '',
            placement TEXT NOT NULL DEFAULT '',avatar_logo INTEGER NOT NULL DEFAULT 0,PRIMARY KEY(account,slot));
        CREATE TABLE IF NOT EXISTS plus_studio(account INTEGER PRIMARY KEY REFERENCES accounts(id),
            active INTEGER NOT NULL DEFAULT 0,style INTEGER NOT NULL DEFAULT 0,
            team INTEGER NOT NULL DEFAULT 0,changed INTEGER NOT NULL DEFAULT 0,countdown INTEGER NOT NULL DEFAULT 0,
            channel_theme TEXT NOT NULL DEFAULT '',secondary INTEGER NOT NULL DEFAULT 0,motion INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE IF NOT EXISTS plus_polls(id INTEGER PRIMARY KEY AUTOINCREMENT,video INTEGER NOT NULL
            REFERENCES tube_videos(id) ON DELETE CASCADE,question TEXT NOT NULL,created INTEGER NOT NULL,ended INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX IF NOT EXISTS plus_poll_video ON plus_polls(video,id);
        CREATE TABLE IF NOT EXISTS plus_answers(poll INTEGER NOT NULL REFERENCES plus_polls(id) ON DELETE CASCADE,
            account INTEGER NOT NULL REFERENCES accounts(id),vote INTEGER NOT NULL,PRIMARY KEY(poll,account));
        CREATE TABLE IF NOT EXISTS plus_viewing(video INTEGER NOT NULL,uid TEXT NOT NULL,seen INTEGER NOT NULL,PRIMARY KEY(video,uid));
        CREATE INDEX IF NOT EXISTS plus_view_expiry ON plus_viewing(seen);
        CREATE TABLE IF NOT EXISTS plus_tube_daily (
            video INTEGER NOT NULL REFERENCES tube_videos(id) ON DELETE CASCADE,
            day INTEGER NOT NULL, views INTEGER NOT NULL, PRIMARY KEY(video,day)
        ) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS plus_tube_daily_retention ON plus_tube_daily(day);
        CREATE TABLE IF NOT EXISTS plus_tube_tracking (id INTEGER PRIMARY KEY, started INTEGER NOT NULL);
        INSERT OR IGNORE INTO plus_tube_tracking VALUES(1,CAST(strftime('%s','now') AS INTEGER));
        """);
        if (Number("SELECT COUNT(*) FROM pragma_table_info('plus_scenes') WHERE name='layout'") == 0)
            ExecuteContent("ALTER TABLE plus_scenes ADD COLUMN layout TEXT NOT NULL DEFAULT ''");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('plus_scenes') WHERE name='placement'") == 0)
            ExecuteContent("ALTER TABLE plus_scenes ADD COLUMN placement TEXT NOT NULL DEFAULT ''");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('plus_scenes') WHERE name='avatar_logo'") == 0)
            ExecuteContent("ALTER TABLE plus_scenes ADD COLUMN avatar_logo INTEGER NOT NULL DEFAULT 0");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('plus_studio') WHERE name='channel_theme'") == 0)
            ExecuteContent("ALTER TABLE plus_studio ADD COLUMN channel_theme TEXT NOT NULL DEFAULT ''");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('plus_studio') WHERE name='secondary'") == 0)
            ExecuteContent("ALTER TABLE plus_studio ADD COLUMN secondary INTEGER NOT NULL DEFAULT 0");
        if (Number("SELECT COUNT(*) FROM pragma_table_info('plus_studio') WHERE name='motion'") == 0)
            ExecuteContent("ALTER TABLE plus_studio ADD COLUMN motion INTEGER NOT NULL DEFAULT 1");
    }

    private static bool ValidScenePlacement(string placement)
    {
        if (placement.Length is < 11 or > 29)
            return false;
        var points = placement.Split(',');
        return points.Length == 6 && points.All(point =>
            int.TryParse(point, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 1000);
    }

    private sealed record StudioChannelStyle(long color, string theme, int secondary, bool motion);

    private int SceneLimit(int level,long team)
    {
        var standard = PremiumLimit("tube.scenes",level,1,1,2,5,10);
        return Math.Min(32, standard + (level==4 && team!=0 && OrgLevel(team)>=5 ? 2 : 0));
    }

    private object Studio(SiteActor actor,SiteRequest cmd,SiteIdentity? identity)
    {
        if(cmd.Action=="tube_view") return StudioView(actor,cmd.Id);
        if(identity==null||identity.Site!=DeepTube||!IsCurrent(identity))throw new ArgumentException("forbidden");
        var self=identity.Id;
        var id=cmd.Category==0?self:cmd.Category;
        var level=OwnerTier(id);
        var team=Number("SELECT team FROM plus_studio WHERE account=$p0",id);
        if(id!=self && (level!=4 || team==0 || !IsOrgMember(team,actor.Uid,true))) throw new ArgumentException("forbidden");
        var sceneLimit=SceneLimit(level,team);
        if (cmd.Action == "tube_audience")
        {
            if (level < 3)
                throw new ArgumentException("forbidden");
            return StudioAudience(id, cmd.Period);
        }
        if(cmd.Action!="tube_studio")
        {
            if (TubeBlocked(identity,actor.Uid) || id!=self && PublicationBlocked(identity with { Id=id },actor.Uid))
                throw new ArgumentException("blocked");
            InContentTransaction(()=>
            {
                ExecuteContent("INSERT OR IGNORE INTO plus_studio(account) VALUES($p0)",id);
                switch(cmd.Action)
                {
                    case "tube_style" when level>=1 && cmd.Slot<12:
                        SaveStudioChannelStyle(id, level, cmd);
                        break;
                    case "tube_team" when level==4 && self==id:
                        if(cmd.Id!=0 && !IsOrgMember(cmd.Id,actor.Uid,true))throw new ArgumentException("forbidden");
                        ExecuteContent("UPDATE plus_studio SET team=$p1 WHERE account=$p0",id,cmd.Id);
                        break;
                    case "tube_playlist" when id==self:
                        if(cmd.Id>0)
                        {
                            ExecuteContent("DELETE FROM plus_lists WHERE account=$p0 AND id=$p1",id,cmd.Id);
                            break;
                        }
                        if(cmd.Title.Trim().Length is <1 or >60)throw SiteRequest.Invalid();
                        if(Number("SELECT count(*) FROM plus_lists WHERE account=$p0",id)>=PremiumLimit("tube.playlists",level,3,5,15,30,100))
                            throw new ArgumentException("limit");
                        ExecuteContent("INSERT OR IGNORE INTO plus_lists(account,title) VALUES($p0,$p1)",id,cmd.Title.Trim());
                        break;
                    case "tube_item" when id==self:
                        if(Number("SELECT account FROM plus_lists WHERE id=$p0",cmd.Before)!=self)throw new ArgumentException("forbidden");
                        if(!cmd.Enabled)ExecuteContent("DELETE FROM plus_tracks WHERE list=$p0 AND video=$p1",cmd.Before,cmd.Id);
                        else
                        {
                            if(!TubeCanWatch(cmd.Id,false,false))throw new ArgumentException("not_found");
                            if(Number("SELECT count(*) FROM plus_tracks WHERE list=$p0",cmd.Before)>=100)throw new ArgumentException("limit");
                            ExecuteContent("INSERT OR IGNORE INTO plus_tracks VALUES($p0,$p1,$p2)",cmd.Before,cmd.Id,Now);
                        }
                        break;
                    case "tube_scene" when level>=2 && cmd.Slot<sceneLimit:
                        SaveStudioScene(id, level, cmd);
                        break;
                    case "tube_air" when level>=2 && cmd.Slot<sceneLimit && cmd.Minutes is >=0 and <=60:
                        if(Number("SELECT 1 FROM plus_scenes WHERE account=$p0 AND slot=$p1",id,cmd.Slot)!=1)
                            throw new ArgumentException("not_ready");
                        ExecuteContent("UPDATE plus_studio SET active=$p1,changed=$p2,countdown=$p3 WHERE account=$p0",
                            id,cmd.Slot,Now,cmd.Minutes==0?0L:Now+cmd.Minutes*60L);
                        break;
                    case "tube_poll" when level>=2:
                        if(TubeVideoAccount(cmd.Id)!=id||!TubeCanWatch(cmd.Id,true,false))
                            throw new ArgumentException("forbidden");
                        ExecuteContent("UPDATE plus_polls SET ended=$p1 WHERE video=$p0 AND ended=0",cmd.Id,Now);
                        if(cmd.Title.Trim().Length>0)
                            ExecuteContent("INSERT INTO plus_polls(video,question,created) VALUES($p0,$p1,$p2)",cmd.Id,cmd.Title.Trim(),Now);
                        break;
                    case "tube_vote" when self==id:
                        if(!TubeCanWatch(cmd.Id,true,false)||OwnerTier(TubeVideoAccount(cmd.Id))<2||Number("SELECT video FROM plus_polls WHERE id=$p0 AND ended=0",cmd.Before)!=cmd.Id)
                            throw new ArgumentException("not_found");
                        ExecuteContent("INSERT OR REPLACE INTO plus_answers VALUES($p0,$p1,$p2)",cmd.Before,self,cmd.Enabled);
                        break;
                    default:throw new ArgumentException("forbidden");
                }
                Audit(actor.Uid,cmd.Action,DeepTube,id,cmd.Id,"");
                return true;
            });
        }
        if(cmd.Action=="tube_vote")return StudioView(actor,cmd.Id);
        var live=Number("SELECT max(v.id) FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id WHERE c.account_id=$p0 AND live=1 AND ended=0 AND v.hidden=0 AND v.deleted=0 HAVING count(*)>0",id);
        var lists=ContentRows("SELECT id,title FROM plus_lists WHERE account=$p0 ORDER BY id DESC LIMIT 100",
            r=>new {id=r.GetInt64(0),title=r.GetString(1)},self);
        var scenes=ContentRows("""
            SELECT slot,name,logo,caption,ticker,kind,color,transition,layout,placement,avatar_logo
            FROM plus_scenes WHERE account=$p0 AND slot<$p1 ORDER BY slot
            """,
            r=>new {slot=r.GetInt32(0),name=r.GetString(1),logo=r.GetString(2),caption=r.GetString(3),ticker=r.GetString(4),
                kind=r.GetString(5),color=r.GetInt32(6),transition=r.GetString(7),
                layout=level>=3 || r.GetString(8)!="custom" ? r.GetString(8) : "",
                placement=level>=3 ? r.GetString(9) : "",avatar_logo=level>=2 && r.GetBoolean(10)},id,sceneLimit);
        var style = (StudioChannelStyle?) ContentRows("SELECT style,channel_theme,secondary,motion FROM plus_studio WHERE account=$p0",
            r => new StudioChannelStyle(r.GetInt64(0), level >= 2 && (level >= 3 || r.GetString(1) != "marquee") ? r.GetString(1) : "",
                level >= 3 ? r.GetInt32(2) : 0, level >= 3 && r.GetBoolean(3)), id).SingleOrDefault();
        var avatar = Number("SELECT 1 FROM tube_channels WHERE account_id=$p0 AND hidden=0 AND avatar IS NOT NULL", id) > 0;
        return new {
            ok=true,level,sceneLimit,scenes,lists,team,live,id,self,
            active=Number("SELECT active FROM plus_studio WHERE account=$p0",id),
            style = style?.color ?? 0, design = style, avatar,
            viewers=Number("SELECT count(*) FROM plus_viewing WHERE video=$p0 AND seen>$p1",live,Now-15),
            channels=ContentRows("""
                SELECT a.id,a.login FROM plus_studio s JOIN accounts a ON a.id=s.account JOIN plus_members m ON s.team=m.club
                JOIN plus_access x ON x.uid=a.owner_uid AND x.until>$p1 AND x.tier=4 WHERE m.uid=$p0 AND m.role>=2 LIMIT 30
                """,r=>new {id=r.GetInt64(0),name=r.GetString(1)},actor.Uid,Now),
            teams=MyOrganizations(actor.Uid).Where(x=>IsOrgMember(x.Id,actor.Uid,true)).Select(x=>new {id=x.Id,name=x.Name}).ToArray(),
            tracks=ContentRows("""
                SELECT v.id,v.title FROM plus_tracks t JOIN plus_lists l ON l.id=t.list JOIN tube_videos v ON v.id=t.video
                WHERE l.account=$p0 AND l.id=$p1 AND v.hidden=0 AND v.deleted=0 AND v.rotated=0 AND v.live=0 AND v.asset IS NOT NULL
                ORDER BY t.at DESC,t.video DESC LIMIT 100
                """,r=>new {id=r.GetInt64(0),title=r.GetString(1)},self,cmd.Before),
            stats=level<2?null:ContentRows("""
                SELECT v.title,v.views,v.id,
                    CASE WHEN $p1>2 THEN (SELECT count(*) FROM tube_votes WHERE video_id=v.id AND vote=1) ELSE -1 END,
                    CASE WHEN $p1>2 THEN (SELECT count(*) FROM tube_chat WHERE video_id=v.id AND deleted=0 AND hidden=0) ELSE -1 END,
                    CASE WHEN $p1>2 THEN (SELECT count(*) FROM tube_votes WHERE video_id=v.id AND vote=-1) ELSE -1 END
                FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id WHERE c.account_id=$p0 AND v.live=0
                AND v.deleted=0 AND v.rotated=0 AND v.hidden=0 ORDER BY v.id DESC LIMIT 24
                """, r => new { title=r.GetString(0), views=r.GetInt64(1), id=r.GetInt64(2),
                    likes=r.GetInt64(3), comments=r.GetInt64(4), dislikes=r.GetInt64(5) }, id, level)
        };
    }

    private void SaveStudioChannelStyle(long account, int tier, SiteRequest req)
    {
        if (req.Slot is < 0 or > 11 || req.Target is not ("" or "design") ||
            req.Kind is not ("" or "frame" or "signal" or "marquee") || req.Offset is < 0 or > 11 ||
            req.Target == "" && (req.Kind != "" || req.Offset != 0 || req.Enabled))
            throw SiteRequest.Invalid();
        if (req.Target == "")
        {
            ExecuteContent("UPDATE plus_studio SET style=$p1 WHERE account=$p0", account, req.Slot);
            return;
        }
        if (tier < 2 || tier < 3 && (req.Offset != 0 || req.Enabled || req.Kind == "marquee"))
            throw new ArgumentException("forbidden");
        ExecuteContent("""
            UPDATE plus_studio SET style=$p1,
                channel_theme=CASE WHEN $p3<3 AND channel_theme='marquee' AND $p2='' THEN channel_theme ELSE $p2 END,
                secondary=CASE WHEN $p3>=3 THEN $p4 ELSE secondary END,
                motion=CASE WHEN $p3>=3 THEN $p5 ELSE motion END WHERE account=$p0
            """, account, req.Slot, req.Kind, tier, req.Offset, req.Enabled);
    }

    private void SaveStudioScene(long account, int tier, SiteRequest req)
    {
        var title = req.Title.Trim();
        if (title.Length is < 1 or > 44 || req.Display.Length > 32 || req.Text.Length > 90 || req.Bio.Length > 160 ||
            req.Text.Any(char.IsControl) || req.Bio.Any(char.IsControl) || req.Display.Any(char.IsControl) ||
            req.Kind is not ("live" or "soon" or "break" or "ad") || req.Offset is < 0 or > 11 ||
            req.Target is not ("cut" or "fade" or "slide") || req.Address is not ("" or "bulletin" or "interview" or "custom") ||
            (req.Address == "custom" ? !ValidScenePlacement(req.Query) : req.Query != ""))
            throw SiteRequest.Invalid();
        if (req.Address == "custom" && tier < 3)
            throw new ArgumentException("forbidden");
        ExecuteContent("""
            INSERT INTO plus_scenes(account,slot,name,logo,caption,ticker,kind,color,transition,layout,placement,avatar_logo)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10,$p11)
            ON CONFLICT(account,slot) DO UPDATE SET name=excluded.name,logo=excluded.logo,caption=excluded.caption,
                ticker=excluded.ticker,kind=excluded.kind,color=excluded.color,transition=excluded.transition,avatar_logo=excluded.avatar_logo,
                layout=CASE WHEN $p12<3 AND plus_scenes.layout='custom' AND excluded.layout='' THEN plus_scenes.layout ELSE excluded.layout END,
                placement=CASE WHEN $p12<3 AND plus_scenes.layout='custom' AND excluded.layout='' THEN plus_scenes.placement ELSE excluded.placement END
            """, account, req.Slot, title, req.Display, req.Text, req.Bio, req.Kind, req.Offset, req.Target,
            req.Address, req.Query, req.Enabled, tier);
    }

    // Only confirmed first views contribute. No individual viewing history is exposed
    // to the channel or its editors. Old totals predate this daily breakdown.
    private object StudioAudience(long account, int period)
    {
        if (period is not (7 or 30 or 90))
            throw SiteRequest.Invalid();
        var today = Now / 86400;
        var started = Number("SELECT started FROM plus_tube_tracking WHERE id=1");
        var first = Math.Max(today - period + 1, started / 86400);
        var channel = Number("SELECT id FROM tube_channels WHERE account_id=$p0", account);
        const string visible = """
            FROM tube_videos v JOIN plus_tube_daily d ON d.video=v.id
            WHERE v.channel_id=$p0 AND v.live=0 AND v.deleted=0 AND v.rotated=0 AND v.hidden=0
                AND v.asset IS NOT NULL AND d.day BETWEEN $p1 AND $p2
            """;
        return new
        {
            ok = true, today, first, started,
            subscribers = Number("SELECT count(*) FROM tube_subscriptions WHERE channel_id=$p0", channel),
            days = ContentRows($"SELECT d.day,sum(d.views) {visible} GROUP BY d.day ORDER BY d.day",
                r => new { day = r.GetInt64(0), views = r.GetInt64(1) }, channel, first, today),
            leaders = ContentRows($"""
                SELECT v.id,v.title,sum(d.views) AS hits {visible}
                GROUP BY v.id ORDER BY hits DESC,v.id DESC LIMIT 8
                """, r => new { id = r.GetInt64(0), title = r.GetString(1), views = r.GetInt64(2) },
                channel, first, today)
        };
    }

    private object StudioView(SiteActor actor,long video)
    {
        var live=TubeCanWatch(video,true,false);
        if(!live&&!TubeCanWatch(video,false,false))throw new ArgumentException("not_found");
        var account=TubeVideoAccount(video);
        if(live)ExecuteContent("INSERT OR REPLACE INTO plus_viewing VALUES($p0,$p1,$p2)",video,actor.Uid,Now);
        var tier=OwnerTier(account);
        var hidden=Number("SELECT hidden FROM tube_channels WHERE account_id=$p0",account)>0;
        var team=tier==4 ? Number("SELECT team FROM plus_studio WHERE account=$p0",account) : 0;
        var poll=!live||hidden||tier<2?null:ContentRows("""
            SELECT id,question,(SELECT count(*) FROM plus_answers WHERE poll=p.id AND vote=1),
            (SELECT count(*) FROM plus_answers WHERE poll=p.id AND vote=0)
            FROM plus_polls p WHERE video=$p0 AND ended=0 ORDER BY id DESC LIMIT 1
            """,r=>new {id=r.GetInt64(0),title=r.GetString(1),yes=r.GetInt32(2),no=r.GetInt32(3)},video).FirstOrDefault();
        var scene=tier<2||hidden?null:ContentRows("""
            SELECT s.logo,s.caption,s.ticker,s.kind,s.color,s.transition,x.countdown,x.changed,s.layout,s.placement,
                CASE WHEN s.avatar_logo=1 THEN COALESCE((SELECT c.version FROM tube_channels c
                    WHERE c.account_id=x.account AND c.hidden=0 AND c.avatar IS NOT NULL),0) ELSE 0 END
            FROM plus_studio x
            JOIN plus_scenes s ON x.account=s.account AND x.active=s.slot WHERE x.account=$p0 AND s.slot<$p1
            """,r=>new {logo=r.GetString(0),caption=live?r.GetString(1):"",ticker=live?r.GetString(2):"",kind=live?r.GetString(3):"live",
                color=r.GetInt32(4),transition=r.GetString(5),countdown=live?Math.Max(0,r.GetInt64(6)-Now):0,revision=r.GetInt64(7),
                layout=tier>=3 || r.GetString(8)!="custom" ? r.GetString(8) : "",placement=tier>=3 ? r.GetString(9) : "",
                logo_channel=r.GetInt64(10)>0?account:0, logo_version=r.GetInt64(10)},
                account,SceneLimit(tier,team)).FirstOrDefault();
        return new {ok=true,scene,poll};
    }
}
