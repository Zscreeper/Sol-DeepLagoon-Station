using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitWorkshop()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS plus_access(uid TEXT PRIMARY KEY, tier INTEGER NOT NULL, until INTEGER NOT NULL, tenure INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS plus_orders(uid TEXT NOT NULL,nonce TEXT NOT NULL,sku TEXT NOT NULL,
                target TEXT NOT NULL,price INTEGER NOT NULL,at INTEGER NOT NULL,PRIMARY KEY(uid,nonce),UNIQUE(uid,sku,target));
            CREATE INDEX IF NOT EXISTS plus_orders_at ON plus_orders(at);
            CREATE TABLE IF NOT EXISTS plus_receipts(uid TEXT NOT NULL,nonce TEXT NOT NULL,sku TEXT NOT NULL,target TEXT NOT NULL,at INTEGER NOT NULL, PRIMARY KEY(uid,nonce));
            CREATE TABLE IF NOT EXISTS plus_assets(uid TEXT NOT NULL,sku TEXT NOT NULL,target TEXT NOT NULL,until INTEGER NOT NULL,
                qty INTEGER NOT NULL DEFAULT 1,PRIMARY KEY(uid,sku,target));
            CREATE TABLE IF NOT EXISTS plus_looks(uid TEXT NOT NULL,profile INTEGER NOT NULL,kind TEXT NOT NULL,style TEXT NOT NULL,
                PRIMARY KEY(uid,profile,kind));
            CREATE TABLE IF NOT EXISTS plus_themes(uid TEXT NOT NULL,profile INTEGER NOT NULL,slot INTEGER NOT NULL,
                title TEXT NOT NULL, color TEXT NOT NULL,mode TEXT NOT NULL, PRIMARY KEY(uid,profile,slot));
            CREATE TABLE IF NOT EXISTS plus_icons(uid TEXT NOT NULL,profile INTEGER NOT NULL,application TEXT NOT NULL,
                pixels TEXT NOT NULL, PRIMARY KEY(uid,profile,application));
            CREATE TABLE IF NOT EXISTS plus_clubs(id INTEGER PRIMARY KEY AUTOINCREMENT,owner TEXT NOT NULL UNIQUE,
                name TEXT NOT NULL UNIQUE, brand TEXT NOT NULL DEFAULT '', color INTEGER NOT NULL DEFAULT 0,
                rank INTEGER NOT NULL DEFAULT 0,grace INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS plus_members(club INTEGER NOT NULL REFERENCES plus_clubs(id),uid TEXT NOT NULL,
                alias TEXT NOT NULL,role INTEGER NOT NULL DEFAULT 0,PRIMARY KEY(club,uid));
            CREATE INDEX IF NOT EXISTS plus_members_uid ON plus_members(uid,club);
            CREATE TABLE IF NOT EXISTS plus_support(uid TEXT NOT NULL,club INTEGER NOT NULL REFERENCES plus_clubs(id),
                amount INTEGER NOT NULL,PRIMARY KEY(uid,club));
            CREATE INDEX IF NOT EXISTS plus_support_club ON plus_support(club);
            CREATE TABLE IF NOT EXISTS plus_emoji(club INTEGER NOT NULL REFERENCES plus_clubs(id),
                emoji TEXT NOT NULL,PRIMARY KEY(club,emoji)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS plus_gifts(uid TEXT PRIMARY KEY,recipient TEXT NOT NULL,until INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS plus_pages(id INTEGER PRIMARY KEY AUTOINCREMENT,owner TEXT NOT NULL,
                slug TEXT NOT NULL UNIQUE,club INTEGER NOT NULL DEFAULT 0,rev INTEGER NOT NULL DEFAULT 0,
                layout INTEGER NOT NULL DEFAULT 0,title TEXT NOT NULL,body TEXT NOT NULL,site INTEGER NOT NULL DEFAULT 0,
                published INTEGER NOT NULL DEFAULT 0,edited INTEGER NOT NULL,alias TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS plus_page_design(page INTEGER PRIMARY KEY REFERENCES plus_pages(id) ON DELETE CASCADE,
                ink TEXT NOT NULL, paper TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS plus_pages_owner ON plus_pages(owner);
            CREATE INDEX IF NOT EXISTS plus_pages_club ON plus_pages(club);
            CREATE UNIQUE INDEX IF NOT EXISTS plus_short ON plus_pages(alias) WHERE alias<>'';
            CREATE TABLE IF NOT EXISTS plus_collaborators(page INTEGER NOT NULL REFERENCES plus_pages(id) ON DELETE CASCADE,
                uid TEXT NOT NULL,PRIMARY KEY(page,uid));
            """);
        InitPageBrands();
        InitStudio();
    }

    private const long MonthSeconds = 30L * 86400;
    private static readonly int[] Milestones = [1,2,3,6,9,12,18,24];
    private static readonly string[] Styles = ["abyss","neon","polar","gold","orbit","coral","dusk","mint","azure","dawn","ice","ember"];
    private sealed record WorkshopOrganization(long id,string name,string brand,int color,int level,long grace,int role,int boost,bool official);
    private string? PlusString(string sql, params object[] args)
    {
        using var cmd = ContentCommand(sql,args);
        return cmd.ExecuteScalar() as string;
    }

    private string Recipient(string login)
    {
        var key = login.Trim().TrimStart('@').ToUpperInvariant();
        return PlusString("SELECT owner_uid FROM accounts WHERE site=15 AND login_key=$p0 AND password_hash IS NOT NULL",key)
               ?? throw new ArgumentException("account_not_found");
    }

    internal static bool ValidProduct(string sku,string target)
    {
        if (sku is "photo" or "poster" or "slot" or "domain") return target == "";
        return sku is "wallpaper" or "theme" or "camera" or "laptop" or "interior" or "archive" &&
               Styles.Contains(target);
    }

    private bool OwnsPlus(string uid,string sku,string target = "") =>
        Number("SELECT qty FROM plus_assets WHERE uid=$p0 AND sku=$p1 AND target=$p2 AND (until=0 OR until>$p3)",uid,sku,target,Now)>0;

    private void AwardPlus(string uid,string sku,string target,long duration)
    {
        ExecuteContent("""
            INSERT INTO plus_assets VALUES($p0,$p1,$p2,$p3,1)
            ON CONFLICT(uid,sku,target) DO UPDATE SET until=CASE WHEN $p4>0 THEN max($p5,until)+$p4 ELSE 0 END,
            qty=CASE WHEN $p1 IN ('photo','poster') THEN qty+1 ELSE 1 END
            """,uid,sku,target,duration>0?Now+duration:0L,duration,Now);
    }

    internal readonly record struct ShopOrder(string User, string Nonce, string Sku, string Target, int Price, long At);
    internal bool ReserveOrder(string uid, SiteRequest cmd)
    {
        if (!Guid.TryParseExact(cmd.Nonce, "N", out var key) || key == Guid.Empty ||
            !ValidProduct(cmd.Kind,cmd.Target) || cmd.Units != Plans.Price(cmd.Kind))
            throw SiteRequest.Invalid();
        var nonce = key.ToString("N");
        if (Number("SELECT 1 FROM plus_receipts WHERE uid=$p0 AND nonce=$p1",uid,nonce)!=0)
        {
            if (Number("SELECT 1 FROM plus_receipts WHERE uid=$p0 AND nonce=$p1 AND sku=$p2 AND target=$p3",
                    uid,nonce,cmd.Kind,cmd.Target)==0) throw new ArgumentException("conflict");
            return false;
        }
        if (cmd.Kind=="domain" && UserTier(uid)<4 || cmd.Kind=="slot" && UserTier(uid)<2)
            throw new ArgumentException("forbidden");
        if (cmd.Target.Length>0 && OwnsPlus(uid,cmd.Kind,cmd.Target)) throw new ArgumentException("already_done");
        if (ExecuteContent("INSERT OR IGNORE INTO plus_orders VALUES($p0,$p1,$p2,$p3,$p4,$p5)",
                uid,nonce,cmd.Kind,cmd.Target,cmd.Units,Now)==0 &&
            Number("SELECT 1 FROM plus_orders WHERE uid=$p0 AND nonce=$p1 AND sku=$p2 AND target=$p3 AND price=$p4",
                uid,nonce,cmd.Kind,cmd.Target,cmd.Units)==0)
            throw new ArgumentException("busy");
        return true;
    }

    internal ShopOrder[] UnfinishedOrders(long before) =>
        ContentRows("SELECT uid,nonce,sku,target,price,at FROM plus_orders WHERE at<=$p0 ORDER BY at LIMIT 12",
            r=>new ShopOrder(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt32(4),r.GetInt64(5)),before)
            .Cast<ShopOrder>().ToArray();

    internal void CancelOrder(string uid,string nonce) =>
        ExecuteContent("DELETE FROM plus_orders WHERE uid=$p0 AND nonce=$p1",uid,nonce.ToLowerInvariant());

    internal void RecoverOrder(ShopOrder order)
    {
        InContentTransaction(()=>
        {
            if(Number("SELECT 1 FROM plus_orders WHERE uid=$p0 AND nonce=$p1 AND sku=$p2 AND target=$p3 AND price=$p4",
                order.User,order.Nonce,order.Sku,order.Target,order.Price)==0)return false;
            if(GrantPurchase(order.User,order.Nonce,order.Sku,order.Target))
                Audit(order.User,"buy_"+order.Sku,20,0,0,"recovered");
            return true;
        });
    }

    private bool GrantPurchase(string uid,string nonce,string sku,string target)
    {
        CancelOrder(uid,nonce);
        if(ExecuteContent("INSERT OR IGNORE INTO plus_receipts VALUES($p0,$p1,$p2,$p3,$p4)",uid,nonce,sku,target,Now)==0)
            return false;
        AwardPlus(uid,sku,target,sku is "domain" or "slot" ? MonthSeconds : 0L);
        return true;
    }

    internal object Workshop(SiteActor actor,int profile,SiteRequest cmd,SiteIdentity? tube=null)
    {
        var uid=actor.Uid;
        if (profile<=0 || string.IsNullOrEmpty(uid)) throw new ArgumentException("forbidden");
        var tier=UserTier(uid);
        if (cmd.Action.StartsWith("tube_",StringComparison.Ordinal))
            return Studio(actor,cmd,tube);
        if (cmd.Action.StartsWith("page_",StringComparison.Ordinal))
            return BuildPage(actor,cmd,tier);
        if (cmd.Action == "org_members")
        {
            if (!IsOrgMember(cmd.Id,uid)) throw new ArgumentException("forbidden");
            return new {ok=true,rows=ContentRows("SELECT alias,role FROM plus_members WHERE club=$p0 ORDER BY role DESC,alias LIMIT 200",
                r=>new {name=r.GetString(0),role=r.GetInt32(1)},cmd.Id)};
        }
        if (cmd.Action!="home")
        {
            InContentTransaction(() =>
            {
                switch (cmd.Action)
                {
                    case "buy":
                        if (!Guid.TryParseExact(cmd.Nonce,"N",out var token) || token==Guid.Empty ||
                            !ValidProduct(cmd.Kind,cmd.Target) || cmd.Units!=Plans.Price(cmd.Kind)) throw SiteRequest.Invalid();
                        if (!GrantPurchase(uid,token.ToString("N"),cmd.Kind,cmd.Target)) return true;
                        break;
                    case "site_design":
                        if (tier < 1)
                            throw new ArgumentException("forbidden");
                        if (cmd.Kind is not ("rank" or "arcade" or "tone" or "search" or "notice") || cmd.Slot < 0 ||
                            cmd.Slot > (cmd.Kind == "notice" && tier >= 2 ? 6 : 3))
                            throw SiteRequest.Invalid();
                        // Leaderboard entries belong to an account. Local preferences belong to a character.
                        ExecuteContent("INSERT OR REPLACE INTO plus_looks VALUES($p0,$p1,$p2,$p3)",
                            uid,cmd.Kind == "rank" ? 0 : profile,cmd.Kind,cmd.Slot.ToString());
                        break;
                    case "browser_theme":
                        if(cmd.Slot>=BrowserSlots(tier)) throw new ArgumentException("forbidden");
                        if(!cmd.Enabled)
                        {
                            ExecuteContent("DELETE FROM plus_themes WHERE uid=$p0 AND profile=$p1 AND slot=$p2",uid,profile,cmd.Slot);
                            break;
                        }
                        if(cmd.Title.Trim().Length is <1 or >32 || !ValidPageColor(cmd.Target) ||
                            cmd.Kind is not ("dark" or "light" or "auto"))throw SiteRequest.Invalid();
                        ExecuteContent("INSERT OR REPLACE INTO plus_themes VALUES($p0,$p1,$p2,$p3,$p4,$p5)",
                            uid,profile,cmd.Slot,cmd.Title.Trim(),cmd.Target,cmd.Kind);
                        break;
                    case "app_icon":
                        if(tier<3)throw new ArgumentException("forbidden");
                        if(cmd.Kind is not ("drive" or "workshop" or "widgets" or "gallery" or "camera" or "system" or "deeptube"
                            or "notes" or "calculator" or "appearance" or "browser" or "studio" or "network"))throw SiteRequest.Invalid();
                        if(!cmd.Enabled)
                            ExecuteContent("DELETE FROM plus_icons WHERE uid=$p0 AND profile=$p1 AND application=$p2",uid,profile,cmd.Kind);
                        else
                        {
                            if(cmd.Text.Length!=144 || !cmd.Text.Contains('1') || cmd.Text.Any(x=>x is not ('0' or '1')))
                                throw SiteRequest.Invalid();
                            ExecuteContent("INSERT OR REPLACE INTO plus_icons VALUES($p0,$p1,$p2,$p3)",uid,profile,cmd.Kind,cmd.Text);
                        }
                        break;
                    case "style":
                        if (cmd.Kind is not ("camera" or "laptop" or "theme" or "wallpaper" or "interior" or "shuttle" or "pda"))
                            throw SiteRequest.Invalid();
                        if (cmd.Target!="" && (!Styles.Contains(cmd.Target) || !CanWear(uid,cmd.Kind,cmd.Target)))
                            throw new ArgumentException("forbidden");
                        ExecuteContent("INSERT OR REPLACE INTO plus_looks VALUES($p0,$p1,$p2,$p3)",uid,profile,cmd.Kind,cmd.Target);
                        break;
                    case "gift":
                        if (tier<4 || Number("SELECT until FROM plus_gifts WHERE uid=$p0",uid)>Now)
                            throw new ArgumentException("forbidden");
                        var target=Recipient(cmd.Target);
                        if(target==uid) throw SiteRequest.Invalid();
                        ExecuteContent("INSERT OR REPLACE INTO plus_gifts VALUES($p0,$p1,$p2)",uid,target,Now+7*86400);
                        break;
                    case "collect":
                        var date=DateTime.UtcNow.AddHours(3);
                        var theme=Styles[date.Month-1];
                        if (cmd.Target!=theme) throw SiteRequest.Invalid();
                        AwardPlus(uid,"wallpaper",theme,0);
                        if (tier>=1) AwardPlus(uid,"theme",theme,0);
                        if (tier>=2) AwardPlus(uid,"camera",theme,0);
                        if (tier>=3) AwardPlus(uid,"laptop",theme,0);
                        if (tier>=4) AwardPlus(uid,"interior",theme,0);
                        break;
                    default: ModifyClub(actor,cmd,tier); break;
                }
                Audit(uid,cmd.Action=="buy" ? "buy_"+cmd.Kind : cmd.Action,20,0,cmd.Id,"");
                return true;
            });
        }
        return WorkshopHome(uid,profile);
    }

    internal int SelectedStyle(string uid,int profile,string sku)
    {
        var style=PlusString("SELECT style FROM plus_looks WHERE uid=$p0 AND profile=$p1 AND kind=$p2",uid,profile,sku);
        return !string.IsNullOrEmpty(style) && CanWear(uid,sku,style) ? Array.IndexOf(Styles,style) : -1;
    }

    private int BrowserSlots(int tier)=>Math.Min(40,PremiumLimit("browser.themes",tier,0,2,5,10,20));
    internal object DesktopCollection(string uid, int profile)
    {
        var tier=UserTier(uid);
        var slots=BrowserSlots(tier);
        return new
        {
            theme=SelectedStyle(uid,profile,"theme"),wallpaper=SelectedStyle(uid,profile,"wallpaper"),slots,
            designs = tier < 1 ? null : ContentRows("""
                SELECT kind,CAST(style AS INTEGER) FROM plus_looks WHERE uid=$p0 AND
                    (kind<>'notice' OR $p2>=2 OR CAST(style AS INTEGER)<=3) AND
                    ((profile=$p1 AND kind IN ('arcade','tone','search','notice')) OR (profile=0 AND kind='rank'))
                """,r=>new {kind=r.GetString(0),slot=r.GetInt32(1)},uid,profile,tier),
            themes=ContentRows("SELECT slot,title,color,mode FROM plus_themes WHERE uid=$p0 AND profile=$p1 AND slot<$p2 ORDER BY slot",
                r=>new {slot=r.GetInt32(0),title=r.GetString(1),color=r.GetString(2),mode=r.GetString(3)},uid,profile,slots),
            icons=ContentRows("SELECT application,pixels FROM plus_icons WHERE uid=$p0 AND profile=$p1 AND $p2>=3 ORDER BY application",
                r=>new {app=r.GetString(0),pixels=r.GetString(1)},uid,profile,tier)
        };
    }

    internal bool CanWear(string uid,string sku,string target)
    {
        if (!Styles.Contains(target)) return false;
        if (OwnsPlus(uid,sku,target)||OwnsPlus(uid,"archive",target)) return true;
        var months=Number("SELECT tenure FROM plus_access WHERE uid=$p0",uid)/MonthSeconds;
        var min=sku switch { "camera"=>18, "laptop"=>6, "interior"=>12, "theme"=>3, "wallpaper"=>1, _=>24 };
        return (months>=min && (target==Styles[Array.IndexOf(Milestones,min)] || months>=24))
            || sku is "pda" or "shuttle" && UserTier(uid)>=2
            || sku is "theme" or "wallpaper" && Number("SELECT 1 FROM plus_gifts WHERE recipient=$p0 AND until>$p1",uid,Now)!=0;
    }

    private object WorkshopHome(string uid,int profile)
    {
        var tier=UserTier(uid);
        var months=Number("SELECT tenure FROM plus_access WHERE uid=$p0",uid)/MonthSeconds;
        var allowance=PremiumLimit("club_boosts",tier,0,1,2,4,10);
        var now=Now;
        var teams=ContentRows("""
            SELECT c.id,c.name,c.brand,c.color,c.rank,c.grace,m.role,coalesce(s.amount,0),
                EXISTS(SELECT 1 FROM plus_access a WHERE a.uid=c.owner AND a.tier=4 AND a.until>$p1)
            FROM plus_members m JOIN plus_clubs c ON c.id=m.club
            LEFT JOIN plus_support s ON s.uid=m.uid AND s.club=m.club
            WHERE m.uid=$p0 ORDER BY m.role DESC,c.name LIMIT 80
            """,r=>new WorkshopOrganization(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetInt32(4),
                r.GetInt64(5),r.GetInt32(6),r.GetInt32(7),r.GetBoolean(8)),uid,now).Cast<WorkshopOrganization>().ToArray();
        return new {
            ok=true,level=tier,months,allowance,season=Styles[DateTime.UtcNow.AddHours(3).Month-1],
            allocated=Number("SELECT COALESCE(sum(amount),0) FROM plus_support WHERE uid=$p0",uid),
            pageLayouts=PageLayoutCount(tier,0),pageSections=PremiumLimit("page_count",tier,0,0,1,5,20),
            giftUntil=Number("SELECT until FROM plus_gifts WHERE uid=$p0",uid),
            gifted=Number("SELECT max(until) FROM plus_gifts WHERE recipient=$p0 AND until>$p1 HAVING count(*)>0",uid,Now),
            prices=LagoonPlans.Prices.Keys.ToDictionary(k=>k,Plans.Price),
            items=ContentRows("SELECT sku,target,until,qty FROM plus_assets WHERE uid=$p0 AND qty>0 AND (until=0 OR until>$p1) ORDER BY sku,target LIMIT 160",
                r=>new {kind=r.GetString(0),style=r.GetString(1),until=r.GetInt64(2),qty=r.GetInt64(3)},uid,Now),
            collection=DesktopCollection(uid,profile),
            looks=ContentRows("SELECT kind,style FROM plus_looks WHERE uid=$p0 AND profile=$p1 AND style<>'' AND kind NOT IN ('arcade','tone','search','notice','rank')",
                r=>new {kind=r.GetString(0),style=r.GetString(1)},uid,profile),
            teams,
            clubSupport=teams.Where(team=>team.role>0).Select(team=>new {club=team.id,total=CountClubSupport(team.id,now)}).ToArray(),
            emoji=ContentRows("""
                SELECT m.club,e.emoji FROM plus_members m JOIN plus_emoji e ON e.club=m.club
                JOIN plus_clubs c ON c.id=m.club WHERE m.uid=$p0 AND (m.role>=2 OR m.role=1 AND c.rank>=2)
                ORDER BY m.club,e.emoji LIMIT 960
                """,r=>new {club=r.GetInt64(0),emoji=r.GetString(1)},uid),
            pages=ContentRows("""
                SELECT p.id,p.title,p.slug,p.rev,s.live_version,p.owner=$p0,p.club,p.alias
                FROM plus_pages p JOIN guest_sites s ON s.id=p.site
                LEFT JOIN plus_access a ON a.uid=p.owner AND a.until>$p1
                WHERE p.owner=$p0 OR (a.tier=4 AND EXISTS(
                    SELECT 1 FROM plus_collaborators e WHERE e.page=p.id AND e.uid=$p0))
                OR (a.tier>=2 AND EXISTS(SELECT 1 FROM plus_members m JOIN plus_clubs c ON c.id=m.club AND c.rank>=3
                    JOIN plus_members owner ON owner.club=c.id AND owner.uid=p.owner AND owner.role>=2
                    WHERE m.club=p.club AND m.uid=$p0 AND m.role>=2))
                ORDER BY p.edited DESC LIMIT 40
                """,r=>new {id=r.GetInt64(0),title=r.GetString(1),slug=r.GetString(2),rev=r.GetInt64(3),published=r.GetInt64(4),
                    mine=r.GetBoolean(5),club=r.GetInt64(6),alias=r.GetString(7)},uid,Now)
        };
    }

    internal bool IsOrgMember(long orgId,string uid,bool editor=false) =>
        Number("SELECT role FROM plus_members WHERE club=$p0 AND uid=$p1",orgId,uid)>=(editor?2:1);
    internal int OrgLevel(long orgId) => (int) Number("SELECT rank FROM plus_clubs WHERE id=$p0",orgId);
    internal (long Id,string Name)[] MyOrganizations(string uid) =>
        ContentRows("SELECT c.id,c.name FROM plus_members m JOIN plus_clubs c ON c.id=m.club WHERE m.uid=$p0 AND m.role>0 ORDER BY c.name LIMIT 80",
            r=>(r.GetInt64(0),r.GetString(1)),uid).Cast<(long,string)>().ToArray();

    private List<object> OrganizationEmoji(long club) =>
        ContentRows("SELECT emoji FROM plus_emoji WHERE club=$p0 ORDER BY emoji LIMIT 12",r=>r.GetString(0),club);

    private static bool ValidOrganizationEmoji(string value)
    {
        if(value.Length is <1 or >12 || StringInfo.ParseCombiningCharacters(value).Length!=1)
            return false;
        var symbols=0;
        foreach(var rune in value.EnumerateRunes())
        {
            if(rune.Value is >=0x1F000 and <=0x1FAFF or >=0x2600 and <=0x27BF or 0x2B50 or 0x2B55)
                symbols++;
            else if(rune.Value is not (0x200D or 0xFE0F))
                return false;
        }
        return symbols>0;
    }

    private void ModifyClub(SiteActor actor,SiteRequest cmd,int tier)
    {
        var uid=actor.Uid;
        var id=cmd.Id;
        var role=Number("SELECT role FROM plus_members WHERE uid=$p0 AND club=$p1",uid,id);
        var official=Number("SELECT 1 FROM plus_clubs c JOIN plus_access p ON c.owner=p.uid WHERE c.id=$p0 AND p.tier=4 AND p.until>$p1",id,Now)>0;
        switch(cmd.Action)
        {
            case "org_create" when tier==4:
                var name=cmd.Title.Trim();
                if (name.Length is <2 or >48) throw SiteRequest.Invalid();
                id=Number("INSERT OR IGNORE INTO plus_clubs(owner,name) VALUES($p0,$p1) RETURNING id",uid,name);
                if (id==0) throw new ArgumentException("conflict");
                ExecuteContent("INSERT INTO plus_members VALUES($p0,$p1,$p2,3)",id,uid,actor.Character);
                break;
            case "org_invite" when role>=2 && official:
                if (Number("SELECT count(*) FROM plus_members WHERE club=$p0",id)>=200) throw new ArgumentException("chat_full");
                if (ExecuteContent("INSERT OR IGNORE INTO plus_members VALUES($p0,$p1,$p2,0)",id,Recipient(cmd.Target),cmd.Target)==0)
                    throw new ArgumentException("conflict");
                break;
            case "org_accept":
                if (ExecuteContent("UPDATE plus_members SET role=1 WHERE uid=$p0 AND club=$p1 AND role=0",uid,id)==0)
                    throw new ArgumentException("forbidden");
                break;
            case "org_design" when role>=2 && official && OrgLevel(id)>0:
                if(cmd.Slot<0 || cmd.Slot>=OrganizationColors.Length || cmd.Title.Length>80 || cmd.Title.Any(char.IsControl))
                    throw SiteRequest.Invalid();
                ExecuteContent("UPDATE plus_clubs SET brand=$p1,color=$p2 WHERE id=$p0",id,cmd.Title.Trim(),cmd.Slot);
                MarkClubPageUpdates(id);
                _changedDLChatOrganizationAssets.Add(id);
                break;
            case "org_emoji" when role>=2 && official && (OrgLevel(id)>=2 || !cmd.Enabled):
                var emoji=cmd.Title.Trim();
                if(!ValidOrganizationEmoji(emoji)) throw SiteRequest.Invalid();
                if(cmd.Enabled)
                {
                    if(Number("SELECT 1 FROM plus_emoji WHERE club=$p0 AND emoji=$p1",id,emoji)!=0) break;
                    if(Number("SELECT count(*) FROM plus_emoji WHERE club=$p0",id)>=12)
                        throw new ArgumentException("limit");
                    ExecuteContent("INSERT INTO plus_emoji VALUES($p0,$p1)",id,emoji);
                }
                else ExecuteContent("DELETE FROM plus_emoji WHERE club=$p0 AND emoji=$p1",id,emoji);
                _changedDLChatOrganizationAssets.Add(id);
                break;
            case "org_brand" when role==3 && official:
                if(ExecuteContent("UPDATE plus_members SET role=$p2 WHERE club=$p0 AND uid=$p1 AND role IN(1,2)",
                    id,Recipient(cmd.Target),cmd.Enabled?2:1)==0) throw new ArgumentException("not_found");
                MarkClubPageUpdates(id);
                break;
            case "org_leave" when role!=3:
            case "org_remove" when role==3:
                var target=cmd.Action=="org_leave"?uid:Recipient(cmd.Target);
                if (ExecuteContent("DELETE FROM plus_members WHERE club=$p0 AND uid=$p1 AND role<3",id,target)==0)
                    throw new ArgumentException("not_found");
                ExecuteContent("DELETE FROM plus_support WHERE club=$p0 AND uid=$p1",id,target);
                RecountAffectedClubs(id,target,Now);
                MarkClubPageUpdates(id);
                break;
            case "org_boost" when role>0:
                var pool=PremiumLimit("club_boosts",tier,0,1,2,4,10);
                var used=Number("SELECT coalesce(sum(amount),0) FROM plus_support WHERE uid=$p0 AND club<>$p1",uid,id);
                var previous=Number("SELECT amount FROM plus_support WHERE uid=$p0 AND club=$p1",uid,id);
                if(cmd.Slot<0 || cmd.Slot>previous && cmd.Slot+used>pool) throw new ArgumentException("forbidden");
                if(cmd.Slot==0) ExecuteContent("DELETE FROM plus_support WHERE uid=$p0 AND club=$p1",uid,id);
                else ExecuteContent("INSERT OR REPLACE INTO plus_support VALUES($p0,$p1,$p2)",uid,id,cmd.Slot);
                RecountAffectedClubs(id,uid,Now);
                break;
            default: throw new ArgumentException("forbidden");
        }
        InvalidateDriveAccess();
    }

    private void RecountAffectedClubs(long id,string uid,long now)
    {
        RecountClub(id,now);
        foreach(var club in ContentRows("SELECT club FROM plus_support WHERE uid=$p0 AND club>$p1",
                    r=>r.GetInt64(0),uid,id).Cast<long>())
            RecountClub(club,now);
    }

    private long CountClubSupport(long id,long now)
    {
        var total=0L;
        using (var q=ContentCommand("""
            SELECT a.tier,s.amount,coalesce((SELECT sum(prev.amount) FROM plus_support prev WHERE prev.uid=s.uid AND prev.club<s.club),0)
            FROM plus_support s JOIN plus_access a ON s.uid=a.uid WHERE s.club=$p0 AND s.amount>0 AND a.until>$p1
            """,id,now))
        using (var r=q.ExecuteReader())
            while (r.Read())
                total+=Math.Clamp(PremiumLimit("club_boosts",r.GetInt32(0),0,1,2,4,10)-r.GetInt64(2),0,r.GetInt64(1));
        return total;
    }

    private void RecountClub(long id,long now)
    {
        var total=CountClubSupport(id,now);
        var level=total switch {>=30=>5,>=20=>4,>=10=>3,>=5=>2,>=2=>1,_=>0};
        var old=OrgLevel(id);
        var grace=Number("SELECT grace FROM plus_clubs WHERE id=$p0",id);
        if(level<old && grace==0)
            ExecuteContent("UPDATE plus_clubs SET grace=$p1 WHERE id=$p0",id,now+7*86400);
        else if(level>=old || grace<=now)
        {
            if (level != old)
            {
                InvalidateDriveAccess();
                MarkClubPageUpdates(id);
            }
            ExecuteContent("UPDATE plus_clubs SET grace=0,rank=$p1 WHERE id=$p0 AND (grace<>0 OR rank<>$p1)",id,level);
        }
    }

    private long _nextClubRecount;
    internal void TickClubs(long now)
    {
        if (_nextClubRecount>now) return;
        _nextClubRecount=now+600;
        ExecuteContent("DELETE FROM plus_viewing WHERE seen<$p0",now-30);
        ExecuteContent("DELETE FROM plus_tube_daily WHERE day<$p0", now / 86400 - 89);
        ExecuteContent("DELETE FROM plus_answers WHERE poll IN (SELECT id FROM plus_polls WHERE created<$p0)",now-90*86400);
        ExecuteContent("DELETE FROM plus_polls WHERE created<$p0",now-90*86400);
        foreach(var id in ContentRows("SELECT id FROM plus_clubs",r=>r.GetInt64(0)).Cast<long>())
            RecountClub(id,now);
    }
}
