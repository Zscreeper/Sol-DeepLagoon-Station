using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private static readonly string[] ReservedPages = ["search","help","twinker","news","breddit","deeptube","deeptrade","dlchat","tetris","sites","control","admin","drive","pages"];
    private static readonly string[] PageInks =
        ["#71e7d8","#f3bd72","#a4baff","#f588ab","#95df77","#fef4bd","#70d4ee","#ffc2a3","#ffc0ec","#e2c9ff","#fbcf81","#87e6bf","#c5caff"];
    private static readonly string[] PageBackdrops =
        ["#10232e","#322415","#101833","#281d32","#132e29","#282522","#102c36","#3a242c","#311d37","#2c2440","#342b20","#15332b","#202547"];
    private static readonly string[] OrganizationColors =
        ["#3699b8","#d06dfa","#6cdadb","#fbd174","#8572ea","#f78e81","#b38592","#56e2aa","#80aeff","#fdac67","#afd6e4","#fb685b"];
    private const string PageBrandMarker = "<!-- lagoon-organization -->";
    private const string PageThemeMarker = "/* lagoon-organization-theme */";
    private sealed record PageBrand(string Name,string Text,int Color,int Rank,int Layout,string Ink,string Paper,int ColorRank);
    private sealed record PageAlias(long Site,string Name,string Slug);
    private readonly HashSet<long> _updatedPageGuestSites = [];
    private readonly Dictionary<long,string> _openedPageAliases = [];

    private const string LivePageAliases = """
        FROM plus_pages p JOIN guest_sites s ON p.site=s.id
        JOIN plus_assets a ON a.uid=p.owner AND a.sku='domain' AND a.target='' AND a.qty>0 AND a.until>$p0
        JOIN plus_access x ON x.uid=p.owner AND x.tier=4 AND x.until>$p0
        WHERE p.alias<>'' AND s.hidden=0 AND s.live_version>0
        """;

    internal void TickPageAliases(long now)
    {
        if(_openedPageAliases.Count==0)
            return;
        var active=ContentRows($"SELECT s.id,p.alias,p.slug {LivePageAliases}",
            r=>new PageAlias(r.GetInt64(0),r.GetString(1),r.GetString(2)),now)
            .Cast<PageAlias>().ToDictionary(target=>target.Site,target=>target.Name);
        foreach(var (site,alias) in _openedPageAliases.ToArray())
        {
            if(active.GetValueOrDefault(site)==alias)
                continue;
            _openedPageAliases.Remove(site);
            MarkPageGuestUpdate(site);
        }
    }

    internal long[] TakePageGuestUpdates()
    {
        var updates=_updatedPageGuestSites.ToArray();
        _updatedPageGuestSites.Clear();
        return updates;
    }

    private void MarkPageGuestUpdate(long site)
    {
        _updatedPageGuestSites.Add(site);
        Interlocked.Increment(ref _guestGeneration);
    }

    private void MarkClubPageUpdates(long club)
    {
        foreach(var site in ContentRows("""
                    SELECT p.site FROM plus_pages p JOIN guest_sites s ON s.id=p.site
                    WHERE p.club=$p0 AND s.live_version>0 AND s.hidden=0
                    """,r=>r.GetInt64(0),club).Cast<long>())
            MarkPageGuestUpdate(site);
    }

    private void InitPageBrands() => ExecuteContent("""
        CREATE TABLE IF NOT EXISTS plus_page_brands(
            site INTEGER NOT NULL, version INTEGER NOT NULL, club INTEGER NOT NULL, layout INTEGER NOT NULL,
            ink TEXT NOT NULL, paper TEXT NOT NULL, color_rank INTEGER NOT NULL,
            PRIMARY KEY(site,version), FOREIGN KEY(site,version) REFERENCES guest_site_versions(site_id,version) ON DELETE CASCADE
        ) WITHOUT ROWID;
        """);

    private static int PageLayoutCount(int tier, int rank) => rank >= 3 ? PageInks.Length : tier >= 3 ? 11 : 2;
    private static bool CanDesignPage(int tier, int rank) => tier >= 3 || rank >= 4;
    private long EffectivePageClub(long club,string owner) =>
        club > 0 && IsOrgMember(club,owner,true) && OrgLevel(club) >= 3 ? club : 0;

    private GuestDocument DecorateOrganizationPage(GuestDocument document)
    {
        var brands=ContentRows("""
            SELECT c.name,c.brand,c.color,c.rank,b.layout,b.ink,b.paper,b.color_rank FROM plus_page_brands b
            JOIN plus_pages p ON p.site=b.site AND p.club=b.club
            JOIN plus_clubs c ON c.id=b.club AND c.rank>=3
            JOIN plus_members m ON m.club=c.id AND m.uid=p.owner AND m.role>=2
            WHERE b.site=$p0 AND b.version=$p1
            """, r=>new PageBrand(r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetString(5),r.GetString(6),r.GetInt32(7)),
            document.Id,document.Version);
        var brand=brands.Cast<PageBrand>().SingleOrDefault();
        if(brand==null)
            return document;

        var ink=OrganizationColors[Math.Clamp(brand.Color,0,OrganizationColors.Length-1)];
        var style=brand.Rank>=4
            ? "display:grid;grid-template-columns:repeat(2,1fr);align-items:center;gap:8px;"
            : "";
        var banner=new StringBuilder("<header style=\"border-style:solid;border-width:2px;border-radius:10px;padding:8px;margin:8px;")
            .Append(style).Append("border-color:").Append(ink).Append("\"><strong>")
            .Append(WebUtility.HtmlEncode(brand.Name)).Append("</strong>");
        if(brand.Text.Length>0)
            banner.Append("<p>").Append(WebUtility.HtmlEncode(brand.Text)).Append("</p>");
        var html=Encoding.UTF8.GetString(document.Bytes)
            .Replace(PageBrandMarker,banner.Append("</header>").ToString(),StringComparison.Ordinal);
        if(brand.Layout>=0 && brand.Layout<PageInks.Length)
            html=html.Replace(PageThemeMarker,PageTheme(brand.Layout,brand.Rank>=brand.ColorRank?brand.Ink:"",brand.Rank>=brand.ColorRank?brand.Paper:""),
                StringComparison.Ordinal);
        return document with {Bytes=Encoding.UTF8.GetBytes(html)};
    }

    // Only the server can produce markup and handlers. The editor supplies escaped text and validated colours.
    private static bool ValidPageColor(string color) => color.Length==7 && color[0]=='#' && color.Skip(1).All(char.IsAsciiHexDigit);
    private static string PageTheme(int style,string ink,string paper)
    {
        var accent=ValidPageColor(ink)?ink:PageInks[style];
        var background=ValidPageColor(paper)?paper:PageBackdrops[style];
        var rgb=Convert.ToInt32(background[1..],16);
        var foreground=((rgb>>16)*299+((rgb>>8)&255)*587+(rgb&255)*114)>150000?"#12222d":"#edf6f5";
        var face=style switch{1 or 5 or 7 or 9=>"serif",3 or 6=>"monospace",_=>"sans-serif"};
        var align=style is 0 or 4 or 8 or 9?"center":"left";
        return new StringBuilder("main{background-color:").Append(background).Append(";color:").Append(foreground)
            .Append(";font-family:").Append(face).Append(";padding:20px;font-size:16px;text-align:").Append(align)
            .Append("}h1{color:").Append(accent).Append(";font-size:").Append(style==4?"42px":"30px")
            .Append("}h2{color:").Append(accent).Append(";font-size:20px}a{color:").Append(accent)
            .Append('}').ToString();
    }

    private static byte[] RenderTemplate(string title,string body,int style,string ink,string paper,bool branded)
    {
        var heading=WebUtility.HtmlEncode(title);
        var html=new StringBuilder("<!doctype html><html><head><title>").Append(heading).Append("</title><style>")
            .Append(PageTheme(style,ink,paper));
        if(branded)html.Append(PageThemeMarker);
        html.Append("p{margin:8px}button{padding:8px;margin:4px}nav{display:flex;flex-wrap:wrap}</style></head><body><main>");
        if(branded)html.Append(PageBrandMarker);
        html.Append("<h1>").Append(heading).Append("</h1>");
        var pages=body.Split("\n---\n");
        if(pages.Length>1)
        {
            html.Append("<nav>");
            for(var i=0;i<pages.Length;i++)
            {
                var headingLine=pages[i].Split('\n',2)[0];
                var label=headingLine.StartsWith("# ",StringComparison.Ordinal)
                    ? string.Concat(headingLine[2..].EnumerateRunes().Take(32))
                    : (i+1).ToString();
                html.Append("<button id=\"nav").Append(i).Append("\">").Append(WebUtility.HtmlEncode(label)).Append("</button>");
            }
            html.Append("</nav>");
        }
        for(var i=0;i<pages.Length;i++)
        {
            html.Append("<section id=\"page").Append(i).Append("\" style=\"display:").Append(i==0?"block":"none").Append("\">");
            foreach(var line in pages[i].Split('\n'))
            {
                var h=line.StartsWith("# ",StringComparison.Ordinal);
                var value=h?line[2..]:line;
                if(value.StartsWith("@",StringComparison.Ordinal) &&
                   (IsGuestSlug(value[1..]) || value.EndsWith(".dl",StringComparison.Ordinal) && IsGuestSlug(value[1..^3])))
                {
                    var link=value.EndsWith(".dl",StringComparison.Ordinal)?value[1..]:value[1..]+".sites.dl";
                    html.Append("<a href=\"").Append(link).Append("\">").Append(link).Append("</a>");
                }
                else html.Append(h?"<h2>":"<p>").Append(WebUtility.HtmlEncode(value)).Append(h?"</h2>":"</p>");
            }
            html.Append("</section>");
        }
        html.Append("</main>");
        // Only a bounded integer is interpolated into this fixed navigation handler.
        if (pages.Length>1)
            html.Append("<script>const count=").Append(pages.Length)
                .Append(";for(let i=0;i<count;i++)document.getElementById('nav'+i).addEventListener('click',()=>{")
                .Append("for(let j=0;j<count;j++)document.getElementById('page'+j).setAttribute('style','display:'+(i===j?'block':'none'))})</script>");
        return Encoding.UTF8.GetBytes(html.Append("</body></html>").ToString());
    }

    private object BuildPage(SiteActor actor,SiteRequest cmd,int tier)
    {
        var uid=actor.Uid;
        if(cmd.Action=="page_read")
        {
            var alias=cmd.Address.Trim().ToLowerInvariant();
            if(!IsGuestSlug(alias)||ReservedPages.Contains(alias)) throw SiteRequest.Invalid();
            var result=ContentRows($"SELECT s.id,p.alias,p.slug {LivePageAliases} AND p.alias=$p1",
                r=>new PageAlias(r.GetInt64(0),r.GetString(1),r.GetString(2)),Now,alias).Cast<PageAlias>().SingleOrDefault();
            if(result!=null)_openedPageAliases[result.Site]=result.Name;
            return new {ok=result!=null,slug=result?.Slug};
        }

        return InContentTransaction<object>(()=>
        {
            var id=cmd.Id;
            if(id==0 && cmd.Action=="page_save")
            {
                var slug=cmd.Address.Trim().ToLowerInvariant();
                var max=PremiumLimit("page_sites",tier,0,0,1,3,10)+(OwnsPlus(uid,"slot")?1:0);
                if (tier<2 || !IsGuestSlug(slug) || ReservedPages.Contains(slug) ||
                    Number("SELECT count(*) FROM plus_pages WHERE owner=$p0",uid)>=max ||
                    cmd.Category>0 && EffectivePageClub(cmd.Category,uid)==0)
                    throw new ArgumentException("forbidden");
                if(Number("SELECT 1 FROM guest_sites WHERE slug=$p0",slug)!=0) throw new ArgumentException("conflict");
                var site=Number("INSERT INTO guest_sites(slug) VALUES($p0) RETURNING id",slug);
                id=Number("INSERT INTO plus_pages(owner,slug,title,body,club,site,edited) VALUES($p0,$p1,'','',$p2,$p3,$p4) RETURNING id",
                    uid,slug,cmd.Category,site,Now);
            }
            var owner=PlusString("SELECT owner FROM plus_pages WHERE id=$p0",id)??throw new ArgumentException("not_found");
            var mine=owner==uid;
            var ownerTier=UserTier(owner);
            var team=Number("SELECT club FROM plus_pages WHERE id=$p0",id);
            var club=EffectivePageClub(team,owner);
            var rank=OrgLevel(club);
            if(!mine && !(ownerTier>=2 && IsOrgMember(club,uid,true)) && !(ownerTier==4 &&
                Number("SELECT 1 FROM plus_collaborators WHERE page=$p0 AND uid=$p1",id,uid)>0))
                throw new ArgumentException("forbidden");
            var siteId=Number("SELECT site FROM plus_pages WHERE id=$p0",id);
            var revision=Number("SELECT rev FROM plus_pages WHERE id=$p0",id);
            var ink=PlusString("SELECT ink FROM plus_page_design WHERE page=$p0",id)??"";
            var paper=PlusString("SELECT paper FROM plus_page_design WHERE page=$p0",id)??"";
            var live=Number("SELECT live_version FROM guest_sites WHERE id=$p0",siteId);
            var blocked=Number("SELECT hidden FROM guest_sites WHERE id=$p0",siteId)>0;
            var layoutCount=PageLayoutCount(ownerTier,rank);
            var sectionCount=PremiumLimit("page_count",ownerTier,0,0,1,5,20);
            var custom=CanDesignPage(ownerTier,rank);
            var domain=ownerTier==4 && OwnsPlus(owner,"domain");
            if(cmd.Action=="page_open")
            {
                var listed=live==0 || Number("SELECT listed FROM guest_site_versions WHERE site_id=$p0 AND version=$p1",siteId,live)>0;
                List<object> editors=mine?ContentRows("""
                    SELECT DISTINCT a.login FROM plus_collaborators e JOIN accounts a ON a.owner_uid=e.uid
                    WHERE e.page=$p0 AND a.site=15 AND a.password_hash IS NOT NULL ORDER BY a.login
                    """,r=>r.GetString(0),id):[];
                return ContentRows("SELECT id,rev,slug,title,body,layout,published,alias FROM plus_pages WHERE id=$p0",
                    r=>new {ok=true,ink,paper,ownerTier,mine,team,rank,layoutCount,sectionCount,custom,domain,listed,editors,
                            editable=ownerTier>=2&&!blocked,id=r.GetInt64(0),rev=r.GetInt64(1),slug=r.GetString(2),title=r.GetString(3),
                            text=r.GetString(4),layout=r.GetInt32(5),published=live,alias=r.GetString(7)},id).Single();
            }
            if(revision!=cmd.Version) throw new ArgumentException("conflict");
            if(blocked) throw new ArgumentException("blocked");
            if((cmd.Action is "page_save" or "page_release") && ownerTier<2)
                throw new ArgumentException("forbidden");
            switch(cmd.Action)
            {
                case "page_save":
                    var body=cmd.Text.Replace("\r\n","\n");
                    if (cmd.Title.Trim().Length is <1 or >80 || cmd.Slot<0 || cmd.Slot>=layoutCount ||
                        body.Length is 0 or >8000 || body.Split("\n---\n").Length>sectionCount ||
                        body.Any(c=>char.IsControl(c)&&c is not ('\n' or '\t'))) throw SiteRequest.Invalid();
                    if (body.Count(c=>c=='\n')>190 || cmd.Query!="" && !ValidPageColor(cmd.Query) ||
                        cmd.Target!="" && !ValidPageColor(cmd.Target) || !custom && (cmd.Query!="" || cmd.Target!=""))
                        throw SiteRequest.Invalid();
                    ExecuteContent("INSERT OR REPLACE INTO plus_page_design VALUES($p0,$p1,$p2)",id,cmd.Query,cmd.Target);
                    ExecuteContent("UPDATE plus_pages SET layout=$p1,title=$p2,body=$p3,edited=$p4,rev=rev+1 WHERE id=$p0",
                        id,cmd.Slot,cmd.Title.Trim(),body,Now);
                    break;
                case "page_team" when mine:
                    if(cmd.Category>0 && (ownerTier<2 || EffectivePageClub(cmd.Category,owner)==0))
                        throw new ArgumentException("forbidden");
                    if(ExecuteContent("UPDATE plus_pages SET club=$p1,rev=rev+1 WHERE id=$p0 AND club<>$p1",id,cmd.Category)>0 && live>0)
                        MarkPageGuestUpdate(siteId);
                    break;
                case "page_member" when mine && (ownerTier==4 || !cmd.Enabled):
                    var target=Recipient(cmd.Target);
                    if(target==owner) throw SiteRequest.Invalid();
                    if(cmd.Enabled) ExecuteContent("INSERT OR IGNORE INTO plus_collaborators VALUES($p0,$p1)",id,target);
                    else ExecuteContent("DELETE FROM plus_collaborators WHERE page=$p0 AND uid=$p1",id,target);
                    break;
                case "page_link" when mine && (domain || cmd.Address==""):
                    var alias=cmd.Address.Trim().ToLowerInvariant();
                    if(alias=="")
                    {
                        ExecuteContent("UPDATE plus_pages SET alias='' WHERE id=$p0",id);
                        TickPageAliases(Now);
                        break;
                    }
                    if (!IsGuestSlug(alias)||ReservedPages.Contains(alias)) throw SiteRequest.Invalid();
                    ExecuteContent("""
                        UPDATE plus_pages SET alias='' WHERE owner=$p0 OR (alias=$p1 AND (
                            NOT EXISTS (SELECT 1 FROM plus_assets a WHERE a.uid=plus_pages.owner AND a.sku='domain'
                                AND a.target='' AND a.qty>0 AND a.until>$p2) OR
                            NOT EXISTS (SELECT 1 FROM plus_access a WHERE a.uid=plus_pages.owner AND a.tier=4 AND a.until>$p2)))
                        """,uid,alias,Now);
                    if (ExecuteContent("UPDATE OR IGNORE plus_pages SET alias=$p1 WHERE id=$p0",id,alias)!=1)
                        throw new ArgumentException("conflict");
                    TickPageAliases(Now);
                    break;
                case "page_release":
                case "page_remove" when mine:
                    if(live>0) ExecuteContent("UPDATE guest_site_versions SET retired=$p2 WHERE site_id=$p0 AND version=$p1",siteId,live,Now);
                    var next=0L;
                    if(cmd.Action=="page_release")
                    {
                        var title=PlusString("SELECT title FROM plus_pages WHERE id=$p0",id)!;
                        var text=PlusString("SELECT body FROM plus_pages WHERE id=$p0",id)!;
                        var layout=(int)Number("SELECT layout FROM plus_pages WHERE id=$p0",id);
                        var allowed=PremiumLimit("page_sites",ownerTier,0,0,1,3,10)+(OwnsPlus(owner,"slot")?1:0);
                        if(Number("SELECT count(*) FROM plus_pages WHERE owner=$p0 AND id<=$p1",owner,id)>allowed ||
                            text.Split("\n---\n").Length>sectionCount || layout<0 || layout>=layoutCount ||
                            !custom && (ink!="" || paper!=""))
                            throw new ArgumentException("limit");
                        var baseLayout=layout<PageLayoutCount(ownerTier,0)?layout:0;
                        var html=RenderTemplate(title,text,baseLayout,ownerTier>=3?ink:"",ownerTier>=3?paper:"",club>0);
                        if(GuestUsedBytes()+html.Length>MediaLimit(GuestVersionsLimit))throw new ArgumentException("guest_quota");
                        next=Number("UPDATE guest_sites SET last_version=last_version+1 WHERE id=$p0 RETURNING last_version",siteId);
                        ExecuteContent("INSERT INTO guest_site_versions(site_id,version,title,description,tags,html,listed,created) VALUES($p0,$p1,$p2,$p3,'Pages',$p4,$p5,$p6)",
                            siteId,next,title,string.Concat(text.EnumerateRunes().Take(160)),html,cmd.Enabled,Now);
                        if(club>0)
                        {
                            var extraLayout=baseLayout!=layout || ownerTier<3&&(ink!=""||paper!="");
                            ExecuteContent("INSERT INTO plus_page_brands VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)",
                                siteId,next,club,extraLayout?layout:-1,ink,paper,ownerTier>=3?3:4);
                        }
                    }
                    ExecuteContent("UPDATE guest_sites SET live_version=$p1 WHERE id=$p0",siteId,next);
                    ExecuteContent("UPDATE plus_pages SET published=$p1,rev=rev+1 WHERE id=$p0",id,next);
                    GuestJournal(siteId,next>0?next:live,cmd.Action,uid);
                    if(next==0)_openedPageAliases.Remove(siteId);
                    MarkPageGuestUpdate(siteId);
                    break;
                default:throw new ArgumentException("forbidden");
            }
            Audit(uid,cmd.Action,20,0,id,"");
            return new {ok=true,id,site=siteId,rev=Number("SELECT rev FROM plus_pages WHERE id=$p0",id)};
        });
    }
}
