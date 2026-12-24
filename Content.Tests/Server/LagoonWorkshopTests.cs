#nullable enable
using System;
using System.IO;
using System.Reflection;
using Content.Server.Database;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonWorkshopTests
{
    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static SiteActor Person(string name) => new(Guid.NewGuid().ToString(), name, name);
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static JsonElement View(object value) => JsonSerializer.SerializeToElement(value);

    [TestCase(3, 1, 7, 5, 10, 0, 7)]
    [TestCase(1, 3, 7, 5, 10, 2, 10)]
    [TestCase(2, 2, 7, 5, 16, 0, 12)]
    [TestCase(0, 3, 0, 0, 7, 0, 7)]
    [TestCase(0, 0, 0, 0, 7, 0, 0)]
    public void TenureAccumulatesCoveredTimeOnce(int pass, int external, int days, int expiry, int elapsed, int remaining, int gained)
    {
        var start=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        var state=new LagoonEconomyState
        {
            PassAccountedAt=start, PassTier=pass, PassTicks=days*TimeSpan.TicksPerDay,
            ExternalTier=external, ExternalExpiresAt=expiry==0?null:start.AddDays(expiry),
            SupportDurationTicks=90*TimeSpan.TicksPerDay
        };
        var advance=typeof(AccountEconomyOperations).GetMethod("AdvancePass",BindingFlags.NonPublic|BindingFlags.Static)!;
        advance.Invoke(null,new object?[]{state,start.AddDays(elapsed),0,null});
        Assert.That(state.PassTicks,Is.EqualTo(remaining*TimeSpan.TicksPerDay));
        Assert.That(state.SupportDurationTicks,Is.EqualTo((90+gained)*TimeSpan.TicksPerDay));
    }

    [TestCase(true,16)]
    [TestCase(false,1)]
    public void ProfilesHaveIndependentReserves(bool small,int divisor)
    {
        const long gb=1_000_000_000L;
        var quota=LagoonPlans.Storage(300*gb,20L<<30,160*gb,70*gb,10*gb,small);
        Assert.That(quota.Drive,Is.EqualTo(70*gb/divisor));
        Assert.That(quota.Extra,Is.EqualTo(10*gb/divisor));
        Assert.That(quota.Reserve,Is.GreaterThanOrEqualTo(21*gb/divisor));
        Assert.Throws<InvalidDataException>(()=>LagoonPlans.Storage(195*gb,20L<<30,160*gb,70*gb,10*gb,small));
    }

    [Test]
    public void ProtocolRejectsImpersonationAndControlAndValidatesPlan()
    {
        const string input = """{"request":1,"site":20,"action":"home"}""";
        Assert.That(SiteRequest.Parse(input).Action, Is.EqualTo("home"));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(input, true));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(input[..^1] + ",\"uid\":\"someone\"}"));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(input.Replace("home","publish")));
        Assert.Throws<InvalidDataException>(() => new LagoonPlans("""{"domain":[0]}"""));
        Assert.Throws<InvalidDataException>(() => new LagoonPlans("""{"page_sites":[1,2]}"""));
        var plan = new LagoonPlans("""{"domain":[45],"page_sites":[0,0,1,2,6]}""");
        Assert.That(plan.Price("domain"), Is.EqualTo(45));
        Assert.That(plan.Limit("page_sites", 4, [0,0,0,0,0]), Is.EqualTo(6));
        using var store = new LagoonSitesStore(":memory:") {SmallStorage=true};
        Assert.That(store.MediaLimit(160_000_000_000L), Is.EqualTo(10_000_000_000L));
    }

    [Test]
    public async Task MultiPageNavigationCannotInjectScriptOrReserveBuiltinNames()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner=Person("publisher");
        await store.Run(()=>
        {
            store.UpdateAccess(owner.Uid,4,Now+60,0);
            JsonElement Do(SiteRequest req)=>View(store.Workshop(owner,1,req));
            var edit=new SiteRequest("page_save",Title:"Reef",Address:"reef",Text:"I\n---\n</script><script>unexpected()</script>",Query:"#3344fe",Target:"#ffffff");
            Assert.Throws<ArgumentException>(()=>Do(edit with {Target="url(bad)"}));
            var draft=Do(edit);
            var id=draft.GetProperty("id").GetInt64();
            var site=draft.GetProperty("site").GetInt64();
            Do(new SiteRequest("page_release",Id:id,Version:1,Enabled:true));
            var html=Encoding.UTF8.GetString(store.GuestOpen("reef",0,owner,1,false).Bytes);
            Assert.That(html,Does.Contain("nav1").And.Contain("display:none").And.Contain("#3344fe").And.Contain("#ffffff"));
            Assert.That(html,Does.Not.Contain("<script>unexpected()"));
            Assert.That(html.Split("<script>").Length,Is.EqualTo(2));
            Do(new SiteRequest("buy",Kind:"domain",Nonce:Guid.NewGuid().ToString("N"),Units:50));
            var link=new SiteRequest("page_link",Id:id,Version:2,Address:"search");
            Assert.Throws<ArgumentException>(()=>Do(link));
            Do(link with { Address="shore" });
            Assert.That(Do(new SiteRequest("page_read",Address:"shore")).GetProperty("slug").GetString(),Is.EqualTo("reef"));
            Do(link with { Address="" });
            Assert.That(Do(new SiteRequest("page_read",Address:"shore")).GetProperty("ok").GetBoolean(),Is.False);
            Do(link with { Address="shore" });
            Do(new SiteRequest("page_read",Address:"shore"));
            store.TakePageGuestUpdates();
            store.UpdateAccess(owner.Uid,1,Now+60,0);
            Assert.That(Do(new SiteRequest("page_read",Address:"shore")).GetProperty("ok").GetBoolean(),Is.False);
            store.TickPageAliases(Now);
            Assert.That(store.TakePageGuestUpdates(),Is.EqualTo(new[]{site}));
            return true;
        });
    }

    [Test]
    public async Task BrowserThemesAndGlyphsFollowCharacterAndCurrentAccess()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner=Person("designer");
        await store.Run(()=>
        {
            void Tier(int value)=>store.UpdateAccess(owner.Uid,value,Now+60,0);
            JsonElement Read(int id)=>View(store.DesktopCollection(owner.Uid,id));
            var theme=new SiteRequest("browser_theme",Slot:1,Kind:"auto",Enabled:true,Target:"#abcdef",Title:"Reef");
            var icon=new SiteRequest("app_icon",Kind:"drive",Enabled:true,Text:new string('1',144));
            Tier(1);
            store.Workshop(owner,1,theme);
            var notice = new SiteRequest("site_design", Kind: "notice", Slot: 2);
            store.Workshop(owner,1,notice);
            Assert.That(Read(1).GetProperty("designs")[0].GetProperty("slot").GetInt32(), Is.EqualTo(2));
            Assert.That(Read(2).GetProperty("designs").GetArrayLength(), Is.Zero);
            Assert.Throws<ArgumentException>(()=>store.Workshop(owner,1,notice with {Slot=4}));
            Tier(2);
            store.Workshop(owner,1,notice with {Slot=6});
            Assert.That(Read(1).GetProperty("designs")[0].GetProperty("slot").GetInt32(), Is.EqualTo(6));
            Tier(1);
            Assert.That(Read(1).GetProperty("designs").GetArrayLength(), Is.Zero);
            Assert.Throws<ArgumentException>(()=>store.Workshop(owner,1,theme with {Slot=2}));
            Assert.Throws<ArgumentException>(()=>store.Workshop(owner,1,theme with {Target="url(x)"}));
            Assert.Throws<ArgumentException>(()=>store.Workshop(owner,1,icon));
            Tier(3);
            Assert.Throws<ArgumentException>(()=>store.Workshop(owner,1,icon with {Text="<svg/>"}));
            store.Workshop(owner,1,icon);
            Assert.That(Read(2).GetProperty("icons").GetArrayLength(),Is.Zero);
            Assert.That(Read(2).GetProperty("themes").GetArrayLength(),Is.Zero);
            Tier(0);
            Assert.That(Read(1).GetProperty("icons").GetArrayLength(),Is.Zero);
            Assert.That(Read(1).GetProperty("themes").GetArrayLength(),Is.Zero);
            Tier(4);
            Assert.That(Read(1).GetProperty("themes")[0].GetProperty("title").GetString(),Is.EqualTo("Reef"));
            Assert.That(Read(1).GetProperty("icons")[0].GetProperty("pixels").GetString(),Is.EqualTo(icon.Text));
            foreach (var app in new[] {"studio", "network"})
            {
                store.Workshop(owner,1,icon with {Kind=app});
                Assert.That(Read(1).GetProperty("icons").GetArrayLength(), Is.EqualTo(2));
                store.Workshop(owner,1,icon with {Kind=app,Enabled=false});
            }
            store.Workshop(owner,1,icon with {Enabled=false});
            Assert.That(Read(1).GetProperty("icons").GetArrayLength(),Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task ExtraQuotaIsSharedCountsUtf8AndRollsBackOnFailure()
    {
        using var store = new LagoonSitesStore(":memory:") { ExtraCapacity=8 };
        var owner=Person("author");
        await store.Run(()=>{store.UpdateAccess(owner.Uid,4,Now+60,0);return true;});
        Task<object> Do(SiteRequest req) => store.Run(()=>store.Workshop(owner,1,req));
        var page=new SiteRequest("page_save",Title:"Test",Address:"reef",Text:"ЯЯ");
        var id=View(await Do(page)).GetProperty("id").GetInt64();
        Assert.That(Assert.ThrowsAsync<ArgumentException>(async()=>await Do(new SiteRequest("org_create",Title:"test")))!.Message, Is.EqualTo("extra_quota"));
        Assert.That(Assert.ThrowsAsync<ArgumentException>(async()=>await Do(page with {Id=id,Version=1,Text="ЯЯЯ"}))!.Message, Is.EqualTo("extra_quota"));
        var saved=View(await Do(new SiteRequest("page_open",Id:id)));
        Assert.That(saved.GetProperty("text").GetString(),Is.EqualTo("ЯЯ"));
        await Do(page with {Id=id,Version=1,Text="a"});
        await Do(new SiteRequest("org_create",Title:"org"));
    }

    [Test]
    public async Task BuilderEscapesContentAndCannotBypassSiteModeration()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner=Person("builder");
        var stranger=Person("reader");
        await store.Run(() =>
        {
            JsonElement Do(SiteRequest req) => View(store.Workshop(owner, 5, req));
            var edit = new SiteRequest("page_save",Title:"Reef",Address:"reef",Text:"<script>alert(1)</script>\n& <photo>");
            Assert.Throws<ArgumentException>(()=>Do(edit));
            store.UpdateAccess(owner.Uid,2,Now+60,0);
            Assert.Throws<ArgumentException>(()=>Do(edit with { Address="help" }));
            Assert.Throws<ArgumentException>(()=>Do(edit with { Text="1\n---\n2" }));
            var draft=Do(edit);
            var id=draft.GetProperty("id").GetInt64();
            var site=draft.GetProperty("site").GetInt64();
            Assert.That(store.GuestCurrent("reef"),Is.Zero);
            Assert.Throws<ArgumentException>(()=>store.Workshop(stranger, 5, new SiteRequest("page_open",Id:id)));
            Assert.Throws<ArgumentException>(()=>Do(edit with { Address="more" }));
            var publish = new SiteRequest("page_release", Id:id, Version:1, Enabled:true);
            Do(publish);
            Assert.Throws<ArgumentException>(()=>Do(publish));
            var bytes=store.GuestOpen("reef",0,stranger,1,false).Bytes;
            var html=Encoding.UTF8.GetString(bytes);
            Assert.That(html,Does.Contain("&lt;script&gt;").And.Not.Contain("<script>"));
            Assert.That(View(store.GuestSearch("Reef",0)).GetProperty("rows").GetArrayLength(),Is.EqualTo(1));
            store.GuestManage(new SiteRequest("hide",Site:19,Id:site,Version:1,Text:"review"),"moderator",false);
            Assert.That(store.GuestCurrent("reef"),Is.Zero);
            Assert.Throws<ArgumentException>(()=>Do(publish with { Version=2 }));
            Assert.Throws<ArgumentException>(()=>Do(edit with { Id=id, Version=2 }));
            Assert.That(View(store.GuestSearch("Reef",0)).GetProperty("rows").GetArrayLength(),Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task OrganizationPagesExposeSharedDraftsAndWithdrawTheBrandAfterGrace()
    {
        using var store=new LagoonSitesStore(":memory:");
        var chief=Person("reef-chief");
        var author=Person("reef-author");
        var visitor=Person("reef-visitor");
        await store.Authenticate(15,"register",author.Name,"reef-author-password","",author);
        await store.Run(()=>
        {
            JsonElement Do(SiteActor actor,SiteRequest request)=>View(store.Workshop(actor,1,request));
            const string address="guild";
            store.GuestManage(new SiteRequest("draft",Site:19,Title:"Other site",Address:"other",
                Text:Convert.ToBase64String(Encoding.UTF8.GetBytes("<p>Other site</p>"))),"operator",true);
            store.UpdateAccess(chief.Uid,4,Now+86400,0);
            store.UpdateAccess(author.Uid,2,Now+86400,0);
            var club=Do(chief,new SiteRequest("org_create",Title:"Reef <crew>")).GetProperty("teams")[0].GetProperty("id").GetInt64();
            Do(chief,new SiteRequest("org_invite",Id:club,Target:"@"+author.Name));
            Do(author,new SiteRequest("org_accept",Id:club));
            Do(chief,new SiteRequest("org_brand",Id:club,Target:author.Name,Enabled:true));
            Do(chief,new SiteRequest("org_boost",Id:club,Slot:10));
            Do(chief,new SiteRequest("org_design",Id:club,Title:"<b>Our guild</b>",Slot:4));

            var edit=new SiteRequest("page_save",Title:"Underwater",Address:address,Text:"# Timetable\nOpen",Slot:12);
            Assert.Throws<ArgumentException>(()=>Do(author,edit));
            var draft=Do(author,edit with {Category=club});
            var id=draft.GetProperty("id").GetInt64();
            var site=draft.GetProperty("site").GetInt64();
            Assert.That(site,Is.Not.EqualTo(id));
            var open=new SiteRequest("page_open",Id:id);
            Assert.That(Do(chief,open).GetProperty("layoutCount").GetInt32(),Is.EqualTo(13));
            Assert.Throws<ArgumentException>(()=>Do(visitor,open));
            Do(chief,edit with {Id=id,Version=1,Text="# Timetable\nOpen daily"});
            Do(chief,new SiteRequest("page_release",Id:id,Version:2,Enabled:false));
            string Html()=>Encoding.UTF8.GetString(store.GuestOpen(address,0,visitor,1,false).Bytes);
            Assert.That(Html(),Does.Contain("Reef &lt;crew&gt;").And.Contain("&lt;b&gt;Our guild&lt;/b&gt;").And.Contain("#c5caff"));
            Assert.That(store.TakePageGuestUpdates(),Is.EqualTo(new[]{site}));
            Assert.That(Do(author,open).GetProperty("listed").GetBoolean(),Is.False);

            Do(chief,new SiteRequest("org_boost",Id:club,Slot:0));
            Assert.That(Html(),Does.Contain("Reef &lt;crew&gt;"));
            store.TickClubs(Now+8*86400);
            Assert.That(Html(),Does.Contain("Open daily").And.Not.Contain("Reef &lt;crew&gt;").And.Not.Contain("#c5caff"));
            Assert.That(store.TakePageGuestUpdates(),Is.EqualTo(new[]{site}));
            Assert.Throws<ArgumentException>(()=>Do(chief,open));
            Assert.That(Do(chief,new SiteRequest("home")).GetProperty("pages").GetArrayLength(),Is.Zero);
            Do(author,new SiteRequest("page_team",Id:id,Version:3,Category:0));
            Assert.That(Do(author,open).GetProperty("team").GetInt64(),Is.Zero);
            Do(author,new SiteRequest("page_remove",Id:id,Version:4));
            Assert.That(store.TakePageGuestUpdates(),Is.EqualTo(new[]{site}));
            Assert.Throws<ArgumentException>(()=>store.GuestOpen(address,0,visitor,1,false));
            return true;
        });
    }

    [Test]
    public async Task NamedPageEditorCanPublishButCannotManageTheOwnerFeatures()
    {
        using var store=new LagoonSitesStore(":memory:");
        var owner=Person("page-owner");
        var editor=Person("page-editor");
        await store.Authenticate(15,"register",editor.Name,"page-editor-password","",editor);
        await store.Run(()=>
        {
            JsonElement Do(SiteActor actor,SiteRequest request)=>View(store.Workshop(actor,1,request));
            store.UpdateAccess(owner.Uid,4,Now+60,0);
            var edit=new SiteRequest("page_save",Title:"Workshop",Address:"work",Text:"Draft");
            var id=Do(owner,edit).GetProperty("id").GetInt64();
            var open=new SiteRequest("page_open",Id:id);
            Assert.Throws<ArgumentException>(()=>Do(editor,open));
            var grant=new SiteRequest("page_member",Id:id,Version:1,Target:"@"+editor.Name,Enabled:true);
            Do(owner,grant);
            Assert.That(Do(owner,open).GetProperty("editors")[0].GetString(),Is.EqualTo(editor.Name));
            Assert.That(Do(editor,open).GetProperty("mine").GetBoolean(),Is.False);
            var publish=new SiteRequest("page_release",Id:id,Version:1);
            Assert.Throws<ArgumentException>(()=>Do(editor,grant with {Enabled=false}));
            Assert.Throws<ArgumentException>(()=>Do(editor,new SiteRequest("page_team",Id:id,Version:1)));
            Do(editor,publish);
            Assert.That(store.GuestCurrent("work"),Is.GreaterThan(0));
            store.UpdateAccess(owner.Uid,3,Now+60,0);
            Assert.Throws<ArgumentException>(()=>Do(editor,open));
            Do(owner,grant with {Version=2,Enabled=false});
            store.UpdateAccess(owner.Uid,4,Now+60,0);
            Assert.Throws<ArgumentException>(()=>Do(editor,open));
            return true;
        });
    }

    [Test]
    public async Task ReconcileInterruptedPurchaseOnceEvenAfterPriceChange()
    {
        var root=Directory.CreateTempSubdirectory("lagoon-shop-");
        try
        {
            var path=Path.Combine(root.FullName,"site.db");
            var user=Person("test");
            var request=new SiteRequest("buy",Kind:"poster",Units:3,Nonce:Guid.NewGuid().ToString("N"));
            using(var initial=new LagoonSitesStore(path))
                await initial.Run(()=>
                {
                    Assert.That(initial.ReserveOrder(user.Uid,request), Is.True);
                    Assert.Throws<ArgumentException>(()=>initial.ReserveOrder(user.Uid,request with {Nonce=Guid.NewGuid().ToString("N")}));
                    return true;
                });
            using var store=new LagoonSitesStore(path){Plans=new LagoonPlans("""{"poster":[4]}""")};
            await store.Run(()=>
            {
                var orders=store.UnfinishedOrders(Now+1000);
                Assert.That(orders.Length,Is.EqualTo(1));
                Assert.That(orders[0].Price,Is.EqualTo(3));
                store.RecoverOrder(orders[0]);
                store.RecoverOrder(orders[0]);
                Assert.That(store.UnfinishedOrders(Now+1000),Is.Empty);
                var items=View(store.Workshop(user,1,new SiteRequest("home"))).GetProperty("items");
                Assert.That(items[0].GetProperty("qty").GetInt32(),Is.EqualTo(1));
                Assert.That(store.ReserveOrder(user.Uid,request with {Units=4}),Is.False);
                return true;
            });
        }
        finally {root.Delete(true);}
    }

    [Test]
    public async Task ConsumableIsIdempotentAndUnrelatedToTheSiteLogin()
    {
        using var store=new LagoonSitesStore(":memory:");
        var owner=Person("studio");
        var visitor=Person("visitor");
        var tube=await store.Authenticate(13,"register",owner.Name,Guid.NewGuid().ToString(),"",owner);
        await store.Run(()=>
        {
            var nonce=Guid.NewGuid().ToString("N");
            var req=new SiteRequest("buy",Kind:"photo",Units:1,Nonce:nonce);
            store.UpdateAccess(owner.Uid,4,Now+90,90*86400);
            JsonElement Do(SiteRequest cmd) => View(store.Workshop(visitor,10,cmd,tube));
            Assert.Throws<ArgumentException>(()=>Do(req with {Units=0}));
            Do(req);
            var retry=Do(req);
            Assert.That(retry.GetProperty("items")[0].GetProperty("qty").GetInt32(),Is.EqualTo(1));
            Assert.That(retry.GetProperty("level").GetInt32(),Is.Zero);
            Assert.That(View(store.Workshop(owner,10,new SiteRequest("home"))).GetProperty("items").GetArrayLength(),Is.Zero);
            var studio=Do(new SiteRequest("tube_studio"));
            Assert.That(studio.GetProperty("sceneLimit").GetInt32(),Is.EqualTo(10));
            Do(new SiteRequest("tube_scene",Title:"Scene",Kind:"live",Target:"fade",Slot:9));
            Do(new SiteRequest("tube_air",Slot:9));
            Do(new SiteRequest("tube_playlist",Title:"Stars"));
            store.UpdateAccess(owner.Uid,0,0,0);
            Assert.Throws<ArgumentException>(()=>Do(new SiteRequest("tube_air",Slot:9)));
            Assert.That(Do(new SiteRequest("tube_studio")).GetProperty("sceneLimit").GetInt32(),Is.EqualTo(1));
            var home=View(store.Workshop(owner,1,new SiteRequest("home")));
            Assert.That(home.GetProperty("months").GetInt32(),Is.EqualTo(3));
            Assert.That(Do(new SiteRequest("home")).ToString(),Does.Not.Contain(owner.Uid).And.Not.Contain(visitor.Uid));
            return true;
        });
    }

    [Test]
    public async Task MembershipAndGraceUseRealPlayers()
    {
        using var store=new LagoonSitesStore(":memory:");
        var owner=Person("boss");
        var member=Person("guest123");
        await store.Authenticate(15,"register",member.Name,Guid.NewGuid().ToString(),"",member);
        await store.Run(()=>
        {
            store.UpdateAccess(owner.Uid,4,Now+1800,0);
            store.UpdateAccess(member.Uid,1,Now+1800,0);
            var home=View(store.Workshop(owner,1,new SiteRequest("org_create",Title:"Local Test")));
            var id=home.GetProperty("teams")[0].GetProperty("id").GetInt64();
            store.Workshop(owner,1,new SiteRequest("org_invite",Id:id,Target:member.Name));
            Assert.That(store.IsOrgMember(id,member.Uid),Is.False);
            store.Workshop(member,1,new SiteRequest("org_accept",Id:id));
            Assert.That(store.IsOrgMember(id,member.Uid),Is.True);
            Assert.Throws<ArgumentException>(()=>store.Workshop(member,1,new SiteRequest("org_boost",Id:id,Slot:2)));
            store.Workshop(owner,1,new SiteRequest("org_boost",Id:id,Slot:10));
            Assert.That(store.OrgLevel(id),Is.EqualTo(3));
            store.Workshop(owner,1,new SiteRequest("org_remove",Id:id,Target:member.Name));
            Assert.That(store.IsOrgMember(id,member.Uid),Is.False);
            store.UpdateAccess(owner.Uid,0,0,0);
            store.TickClubs(Now+600);
            Assert.That(store.OrgLevel(id),Is.EqualTo(3));
            store.TickClubs(Now+8*86400);
            Assert.That(store.OrgLevel(id),Is.Zero);
            return true;
        });
    }
}
