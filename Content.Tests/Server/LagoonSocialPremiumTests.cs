#nullable enable annotations

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Database;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonSocialPremiumTests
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

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static SiteActor Player(string login) => new(Guid.NewGuid().ToString(), login, login);
    private static Task<SiteIdentity> Register(LagoonSitesStore store, int site, SiteActor player) =>
        store.Authenticate(site, "register", player.Name, "test-password-fixture", "", player);
    private static SiteRequest Tw(string action, long id = 0) => new(action, 1, 12, id);
    private static SiteRequest Chat(string action, long id = 0) => new(action, 1, 15, id);
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static long Id(JsonElement element) => element.GetProperty("id").GetInt64();
    private static JsonElement Social(LagoonSitesStore store, SiteRequest req, SiteIdentity? login, SiteActor actor) =>
        Json(store.Social(req, login, actor, TwinkerImages.Empty, []));
    private static JsonElement Message(LagoonSitesStore store, SiteRequest req, SiteIdentity login, SiteActor actor) =>
        Json(store.DLChat(req, login, actor, [], new DLChatChanges()));
    private static JsonElement Rows(JsonElement element) => element.GetProperty("rows");
    private static void Fails(string code, TestDelegate act) =>
        Assert.That(Assert.Throws<ArgumentException>(act)?.Message, Is.EqualTo(code));

    private static TwinkerPhoto CameraPhoto()
    {
        using var bitmap = new Image<Rgba32>(CameraMediaLimits.Width, CameraMediaLimits.Height, new Rgba32(100, 170, 230));
        using var encoded = new MemoryStream();
        bitmap.SaveAsJpeg(encoded);
        return TwinkerPhoto.Prepare(encoded.ToArray());
    }

    [Test]
    public async Task TwinkerEditorPublishesUnderPublicProfileWithTheirOwnAuditIdentity()
    {
        using var store = new LagoonSitesStore(":memory:");
        var host = Player("NewsDesk");
        var editor = Player("DeskEditor");
        var other = Player("Outsider");
        var profile = await Register(store, 12, host);
        var signedEditor = await Register(store, 12, editor);
        await store.Run(() =>
        {
            var grant = SiteRequest.Parse("""{"site":12,"request":1,"action":"editor_set","display":"@DESKEDITOR","enabled":true}""");
            var post = Tw("editor_post", profile.Id) with { Text = "Flight departed on time" };
            Fails("forbidden", () => Social(store, grant, profile, host));
            store.UpdateAccess(host.Uid, 4, Now + 3600, 0);
            Fails("forbidden", () => Social(store, grant, profile, other));
            Social(store, grant, profile, host);
            Assert.That(Id(Rows(Social(store, Tw("editors"), profile, host))[0]), Is.EqualTo(signedEditor.Id));
            Assert.That(Id(Rows(Social(store, Tw("editor_profiles"), signedEditor, editor))[0]), Is.EqualTo(profile.Id));
            Fails("forbidden", () => Social(store, post, signedEditor, other));
            Social(store, post, signedEditor, editor);
            var published = Rows(Social(store, Tw("page"), signedEditor, editor)).EnumerateArray().Single();
            Assert.That(Id(published.GetProperty("author")), Is.EqualTo(profile.Id));
            Assert.That(published.GetProperty("own").GetBoolean(), Is.False);
            var audit = Rows(Json(store.Journal(12, "", 0))).EnumerateArray().Single(row => row.GetProperty("action").GetString() == "editor_post");
            Assert.That(audit.GetProperty("actor").GetString(), Is.EqualTo(editor.Uid));
            Fails("not_found", () => Social(store, Tw("delete", Id(published)), signedEditor, editor));
            Fails("forbidden", () => Social(store, Tw("analytics", Id(published)), signedEditor, editor));

            Social(store, Tw("privacy") with { Enabled = true }, profile, host);
            Assert.That(Rows(Social(store, Tw("editor_profiles"), signedEditor, editor)).GetArrayLength(), Is.Zero);
            Fails("forbidden", () => Social(store, post, signedEditor, editor));
            Fails("not_found", () => Social(store, Tw("thread", Id(published)), signedEditor, editor));
            Social(store, Tw("privacy"), profile, host);
            store.UpdateAccess(host.Uid, 3, Now + 3600, 0);
            Fails("forbidden", () => Social(store, post, signedEditor, editor));
            Social(store, grant with { Enabled = false }, profile, host);
            store.UpdateAccess(host.Uid, 4, Now + 3600, 0);
            Fails("forbidden", () => Social(store, post, signedEditor, editor));
            Fails("invalid_request", () => SiteRequest.Parse("""{"site":12,"request":1,"action":"editor_set","display":"@DeskEditor","id":10,"enabled":true}"""));
            return true;
        });
    }

    [Test]
    public async Task DLChatShowsStatusAndAnimatedAvatarWhileKeepingBackgroundPrivate()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Player("ColorPilot");
        var visitor = Player("RoomPeer");
        var profile = await Register(store, 15, owner);
        var peer = await Register(store, 15, visitor);
        var photo = CameraPhoto();
        await store.Run(() =>
        {
            store.UpdateAccess(owner.Uid, 2, Now + 3600, 0);
            store.DLChat(Chat("profile_save") with { Display = "Flight Desk" }, profile, owner, [photo], new DLChatChanges());
            var chat = Id(Message(store, Chat("direct", profile.Id), peer, visitor));
            var updates = new DLChatChanges();
            var banner = SiteRequest.Parse("""{"site":15,"request":1,"action":"chat_style","target":"amber","kind":"waves","display":"On duty","material":"orbit"}""");
            store.DLChat(banner, profile, owner, [photo], updates);
            Assert.That(updates.Accounts, Does.Contain(peer.Id));
            Assert.That(store.DLChatImage(Chat("image", profile.Id) with { Target = "banner" }, peer), Is.Not.Empty);
            store.DLChat(Chat("chat_background"), profile, owner, [photo], updates);
            Assert.That(store.DLChatImage(Chat("image", profile.Id) with { Target = "background" }, profile), Is.Not.Empty);
            Fails("not_found", () => store.DLChatImage(Chat("image", profile.Id) with { Target = "background" }, peer));
            Assert.That(Message(store, Chat("profile", profile.Id), peer, visitor).GetProperty("profile").GetProperty("style")
                .GetProperty("banner_theme").GetString(), Is.EqualTo("orbit"));
            Fails("forbidden", () => Message(store, banner with { Enabled = true }, profile, owner));
            store.UpdateAccess(owner.Uid, 3, Now + 3600, 0);
            Message(store, banner with { Enabled = true, Target = "aurora" }, profile, owner);

            var publicStyle = Message(store, Chat("profile", profile.Id), peer, visitor).GetProperty("profile").GetProperty("style");
            Assert.That(publicStyle.GetProperty("status").GetString(), Is.EqualTo("On duty"));
            Assert.That(publicStyle.GetProperty("animate").GetBoolean(), Is.True);
            Assert.That(publicStyle.GetProperty("background").GetString(), Is.Empty);
            Assert.That(publicStyle.GetProperty("background_photo").GetBoolean(), Is.False);
            var privateStyle = Message(store, Chat("inbox"), profile, owner).GetProperty("profile").GetProperty("style");
            Assert.That(privateStyle.GetProperty("background").GetString(), Is.EqualTo("waves"));
            Assert.That(privateStyle.GetProperty("background_photo").GetBoolean(), Is.True);

            Message(store, Chat("send", chat) with { Text = "Standing by" }, profile, owner);
            var visible = Message(store, Chat("chat", chat), peer, visitor);
            Assert.That(visible.GetProperty("chat").GetProperty("status").GetString(), Is.EqualTo("On duty"));
            Assert.That(visible.GetProperty("chat").GetProperty("avatar_animated").GetBoolean(), Is.True);
            Assert.That(visible.GetProperty("chat").GetProperty("name_color").GetString(), Is.EqualTo("aurora"));
            Assert.That(Rows(visible)[0].GetProperty("avatar_animated").GetBoolean(), Is.True);
            Assert.That(Rows(visible)[0].GetProperty("name_color").GetString(), Is.EqualTo("aurora"));

            store.UpdateAccess(owner.Uid, 2, Now + 3600, 0);
            var downgraded = Message(store, Chat("chat", chat), peer, visitor).GetProperty("chat");
            Assert.That(downgraded.GetProperty("avatar_animated").GetBoolean(), Is.False);
            Assert.That(downgraded.GetProperty("status").GetString(), Is.EqualTo("On duty"));
            Assert.That(downgraded.GetProperty("name_color").GetString(), Is.Empty);
            Message(store, Chat("block", profile.Id) with { Enabled = true }, peer, visitor);
            Assert.That(Message(store, Chat("chat", chat), peer, visitor).GetProperty("chat").GetProperty("status").GetString(), Is.Empty);
            return true;
        });
    }

    [Test]
    public async Task RepostsAndPublicSearchFollowCurrentSourceVisibility()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = Player("Author");
        var reader = Player("Reader");
        var signed = await Register(store, 12, author);
        var follower = await Register(store, 12, reader);
        await store.Run(() =>
        {
            Social(store, Tw("post") with { Text = "Night freighter" }, signed, author);
            var original = Id(Rows(Social(store, Tw("page"), null, reader))[0]);
            Social(store, Tw("repost", original) with { Text = "Confirmed freighter" }, follower, reader);
            var repost = Id(Rows(Social(store, Tw("page"), null, reader))[0]);
            var search = new SiteRequest("search", 1, 16, Target: "web", Query: "freighter");
            Assert.That(Rows(Json(store.News(search, reader))).GetArrayLength(), Is.EqualTo(2));
            Social(store, Tw("follow", signed.Id), follower, reader);
            Social(store, Tw("privacy") with { Enabled = true }, signed, author);
            Assert.That(store.CanViewPost(original, follower.Id), Is.True);
            Assert.That(store.CanViewPost(repost, follower.Id), Is.False);
            Assert.That(Rows(Json(store.News(search, reader))).GetArrayLength(), Is.Zero);
            Fails("not_found", () => Social(store, Tw("repost", original), follower, reader));
            Social(store, Tw("privacy"), signed, author);
            Social(store, Tw("delete", original), signed, author);
            Assert.That(store.CanViewPost(repost, 0), Is.False);
            return true;
        });
    }

    [Test]
    public async Task TwinkerNameColorAndProfileThemeFollowPublicAppearanceAndOwnerTier()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = Player("PaletteAuthor");
        var visitor = Player("PaletteVisitor");
        var login = await Register(store, 12, author);
        await store.Run(() =>
        {
            store.UpdateAccess(author.Uid, 1, Now + 3600, 0);
            Social(store, Tw("style_save") with { Target = "lagoon" }, login, author);
            Fails("forbidden", () => Social(store, Tw("style_save") with { Display = "#446688" }, login, author));
            Social(store, Tw("post") with { Text = "Flight palette" }, login, author);
            var post = Rows(Social(store, Tw("page"), null, visitor))[0];
            Assert.That(post.GetProperty("author").GetProperty("name_color").GetString(), Is.EqualTo("lagoon"));
            store.UpdateAccess(author.Uid, 3, Now + 3600, 0);
            Social(store, Tw("style_save") with { Target = "aurora", Display = "#446688", Enabled = true }, login, author);
            var profile = Social(store, Tw("profile", login.Id), null, visitor).GetProperty("profile");
            Assert.That(profile.GetProperty("name_color").GetString(), Is.EqualTo("aurora"));
            Assert.That(profile.GetProperty("style").GetProperty("theme_color").GetString(), Is.EqualTo("#446688"));
            Assert.That(profile.GetProperty("style").GetProperty("animate").GetBoolean(), Is.True);
            Social(store, Tw("privacy") with { Enabled = true }, login, author);
            profile = Social(store, Tw("profile", login.Id), null, visitor).GetProperty("profile");
            Assert.That(profile.GetProperty("name_color").GetString(), Is.Empty);
            Assert.That(profile.GetProperty("style").ValueKind, Is.EqualTo(JsonValueKind.Null));
            return true;
        });
    }

    [Test]
    public async Task TwinkerUsesCreatorsLimitsAndDeliversScheduledPostsOnce()
    {
        using var store = new LagoonSitesStore(":memory:");
        var creator = Player("Creator");
        var operatorPlayer = Player("Operator");
        var reader = Player("Reader");
        var signIn = await Register(store, 12, creator);
        await store.Run(() =>
        {
            var longText = string.Concat(Enumerable.Repeat("🔹", 750));
            store.UpdateAccess(operatorPlayer.Uid, 4, Now + 3600, 0);
            Fails("invalid_request", () => Social(store, Tw("post") with { Text = longText }, signIn, operatorPlayer));
            for (var i = 0; i < 3; i++)
                Social(store, Tw("draft_save") with { Text = $"Draft {i}" }, signIn, creator);
            Fails("limit", () => Social(store, Tw("draft_save") with { Text = "Draft 4" }, signIn, creator));

            store.UpdateAccess(creator.Uid, 2, Now + 3600, 0);
            var due = Now + 90;
            Social(store, Tw("schedule_save") with { Text = longText, After = due }, signIn, operatorPlayer);
            Assert.That(Rows(Social(store, Tw("page"), null, creator)).GetArrayLength(), Is.Zero);
            store.TickSocial(due - 1);
            Assert.That(Rows(Social(store, Tw("page"), null, creator)).GetArrayLength(), Is.Zero);
            store.TickSocial(due);
            store.TickSocial(due + 1);
            var post = Id(Rows(Social(store, Tw("page"), null, creator)).EnumerateArray().Single());
            Assert.That(Social(store, Tw("thread", post), null, operatorPlayer).GetProperty("post").GetProperty("text").GetString(),
                Is.EqualTo(longText));
            Social(store, Tw("thread", post), null, reader);
            Social(store, Tw("thread", post), null, reader);
            Assert.That(Social(store, Tw("analytics", post), signIn, creator).GetProperty("views").GetInt64(), Is.EqualTo(1));
            return true;
        });
    }

    [Test]
    public async Task TwinkerCountsUniqueReachAndOpensForTheAuthor()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = Player("ReachAuthor");
        var visitor = Player("ReachVisitor");
        var follower = Player("ReachFollower");
        var stranger = Player("ReachStranger");
        var owner = await Register(store, 12, author);
        var signedFollower = await Register(store, 12, follower);
        await store.Run(() =>
        {
            store.UpdateAccess(author.Uid, 4, Now + 3600, 0);
            store.UpdateAccess(follower.Uid, 4, Now + 3600, 0);
            Social(store, Tw("post") with { Text = "Flight board" }, owner, author);
            var post = Id(Rows(Social(store, Tw("page"), null, visitor))[0]);
            store.RecordTwinkerCardReach([post, long.MaxValue], 0, visitor.Uid);
            store.RecordTwinkerCardReach([post], 0, visitor.Uid);
            store.RecordTwinkerCardReach([post], 0, author.Uid);
            Social(store, Tw("thread", post), null, author);

            var first = Social(store, Tw("analytics", post), owner, author);
            Assert.That(first.GetProperty("reach").GetInt64(), Is.EqualTo(1));
            Assert.That(first.GetProperty("views").GetInt64(), Is.Zero);
            Social(store, Tw("thread", post), null, visitor);
            Social(store, Tw("thread", post), null, visitor);
            Social(store, Tw("follow", owner.Id), signedFollower, follower);
            Social(store, Tw("privacy") with { Enabled = true }, owner, author);
            store.RecordTwinkerCardReach([post], 0, stranger.Uid);
            store.RecordTwinkerCardReach([post], signedFollower.Id, follower.Uid);
            Fails("not_found", () => Social(store, Tw("thread", post), null, stranger));
            Fails("not_found", () => Social(store, Tw("analytics", post), signedFollower, follower));

            var analytics = Social(store, Tw("analytics", post), owner, author);
            Assert.That(analytics.GetProperty("reach").GetInt64(), Is.EqualTo(2));
            Assert.That(analytics.GetProperty("views").GetInt64(), Is.EqualTo(1));
            Assert.That(analytics.GetProperty("audience").GetProperty("feed").GetInt64(), Is.EqualTo(2));
            Assert.That(analytics.GetProperty("audience").GetProperty("feed_and_opened").GetInt64(), Is.EqualTo(1));
            store.UpdateAccess(author.Uid, 2, Now + 3600, 0);
            var basic = Social(store, Tw("analytics", post), owner, author);
            Assert.That(basic.GetProperty("reach").GetInt64(), Is.EqualTo(2));
            Assert.That(basic.EnumerateObject().Select(field => field.Name),
                Is.EquivalentTo(new[] { "reach", "views", "comments", "reactions", "reposts" }));
            return true;
        });
    }

    [Test]
    public void TwinkerReachRequiresABoundedBatchOfDistinctPostIds()
    {
        var request = SiteRequest.Parse("""{"site":12,"request":1,"action":"reach","posts":[12,34]}""");
        Assert.That(request.Posts, Is.EqualTo(new long[] { 12, 34 }));
        Fails("invalid_request", () => SiteRequest.Parse("""{"site":12,"request":1,"action":"reach","posts":[12,12]}"""));
        Fails("invalid_request", () => SiteRequest.Parse("""{"site":12,"request":1,"action":"reach","posts":[]}"""));
        Fails("invalid_request", () => SiteRequest.Parse("""{"site":12,"request":1,"action":"reach","posts":[0]}"""));
        Fails("invalid_request", () => SiteRequest.Parse("""{"site":12,"request":1,"action":"reach","posts":[12],"id":12}"""));
        Fails("invalid_request", () => SiteRequest.Parse("""{"site":12,"request":1,"action":"page","posts":[12]}"""));
        Fails("invalid_request", () => SiteRequest.Parse("""{"site":14,"request":1,"action":"reach","posts":[12]}"""));
        var oversized = JsonSerializer.Serialize(new { site = 12, request = 1, action = "reach", posts = Enumerable.Range(1, 17) });
        Fails("invalid_request", () => SiteRequest.Parse(oversized));
    }

    [Test]
    public async Task PromotionNonceIsScopedAndAdvertisingDoesNotEnterFollowingFeed()
    {
        using var store = new LagoonSitesStore(":memory:");
        var creator = Player("Promoter");
        var other = Player("Other");
        var publisher = await Register(store, 12, creator);
        var reader = await Register(store, 12, other);
        await store.Run(() =>
        {
            for (var i = 0; i < 18; i++)
                Social(store, Tw("post") with { Text = $"Bunk {i}" }, publisher, creator);
            var post = Id(Rows(Social(store, Tw("page"), reader, other))[0]);
            var purchase = Tw("promote", post) with { Nonce = Guid.NewGuid().ToString("N") };
            Fails("promotion_quote", () => store.PrepareSocialPromotion(purchase, publisher, creator));
            Assert.That(store.PrepareSocialPromotion(purchase with { Enabled = true }, publisher, creator),
                Is.EqualTo(new LagoonSitesStore.PromotionPlan(purchase.Nonce, "promote", true, false)));
            Fails("invalid_request", () => store.PrepareSocialPromotion(purchase with { Enabled = true }, publisher, other));
            store.FinishSocialPromotion(purchase.Nonce, creator.Uid, paid: true);
            Assert.That(store.PrepareSocialPromotion(purchase, publisher, creator),
                Is.EqualTo(new LagoonSitesStore.PromotionPlan(purchase.Nonce, "promote", true, true)));
            var all = Rows(Social(store, Tw("page") with { Target = "all" }, reader, other));
            var adIndexes = all.EnumerateArray().Select((entry, index) => (entry, index))
                .Where(pair => pair.entry.GetProperty("promoted").GetBoolean()).Select(pair => pair.index);
            Assert.That(adIndexes, Is.EqualTo(new[] { 8, 17 }));
            var banner = purchase with { Kind = "banner", Nonce = Guid.NewGuid().ToString("N"), Enabled = true };
            Fails("invalid_request", () => store.PrepareSocialPromotion(banner with { Nonce = purchase.Nonce }, publisher, creator));
            Assert.That(store.PrepareSocialPromotion(banner, publisher, creator).Sku, Is.EqualTo("banner"));
            var retry = store.PrepareSocialPromotion(banner with { Nonce = Guid.NewGuid().ToString("N") }, publisher, creator);
            Assert.That(retry.Nonce, Is.EqualTo(banner.Nonce));
            store.FinishSocialPromotion(banner.Nonce, creator.Uid, paid: true);
            Assert.That(Id(Social(store, Tw("page") with { Target = "all" }, reader, other).GetProperty("banner")), Is.EqualTo(post));
            Social(store, Tw("follow", publisher.Id), reader, other);
            var following = Rows(Social(store, Tw("page") with { Target = "following" }, reader, other));
            Assert.That(following.GetArrayLength(), Is.EqualTo(18));
            Assert.That(following.EnumerateArray().All(row => !row.GetProperty("promoted").GetBoolean()), Is.True);
            Assert.That(Social(store, Tw("page") with { Target = "following" }, reader, other).GetProperty("banner").ValueKind,
                Is.EqualTo(JsonValueKind.Null));
            return true;
        });
    }

    [Test]
    public async Task ScheduledDirectMessageRechecksBlocksAndFoldersArePrivate()
    {
        using var store = new LagoonSitesStore(":memory:");
        var alpha = Player("Alpha");
        var bravo = Player("Bravo");
        var owner = await Register(store, 15, alpha);
        var peer = await Register(store, 15, bravo);
        await store.Run(() =>
        {
            var direct = Id(Message(store, Chat("direct", peer.Id), owner, alpha));
            var folder = Id(Message(store, Chat("folder_save") with { Title = "Flight crew" }, owner, alpha));
            Message(store, Chat("folder_chat", folder) with { ReplyId = direct, Enabled = true }, owner, alpha);
            Assert.That(Id(Rows(Message(store, Chat("inbox", folder), owner, alpha))[0]), Is.EqualTo(direct));
            Fails("not_found", () => Message(store, Chat("inbox", folder), peer, bravo));

            var when = Now + 60;
            var scheduled = Chat("schedule_save", direct) with { After = when, Text = "Docking in progress" };
            Fails("limit", () => Message(store, scheduled, owner, alpha));
            store.UpdateAccess(alpha.Uid, 2, Now + 3600, 0);
            Message(store, scheduled, owner, alpha);
            Assert.That(store.TickSocial(when).Single().Accounts, Does.Contain(peer.Id));
            Assert.That(Rows(Message(store, Chat("chat", direct), peer, bravo))[0].GetProperty("text").GetString(),
                Is.EqualTo("Docking in progress"));
            Message(store, scheduled with { After = when + 60 }, owner, alpha);
            Message(store, Chat("block", owner.Id) with { Enabled = true }, peer, bravo);
            Assert.That(store.TickSocial(when + 60), Is.Empty);
            Assert.That(Rows(Message(store, Chat("scheduled", direct), owner, alpha))[0].GetProperty("failed").GetBoolean(), Is.True);
            return true;
        });
    }

    [Test]
    public async Task HoldingSomeoneElsesSessionDoesNotGrantTheirBusinessToolsToAnotherProfile()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Player("Company");
        var customer = Player("Customer");
        var worker = Player("Worker");
        var business = await Register(store, 15, owner);
        var guest = await Register(store, 15, customer);
        var staff = await Register(store, 15, worker);
        await store.Run(() =>
        {
            store.UpdateAccess(owner.Uid, 2, Now + 3600, 0);
            Fails("forbidden", () => Message(store, Chat("business_save") with { Text = "Too early" }, business, owner));
            store.UpdateAccess(owner.Uid, 3, Now + 3600, 0);
            Message(store, Chat("business_save") with { Bio = "Port authority", Display = "Welcome", Text = "Back tomorrow", Material = "Dock inspections",
                Kind = "shift", ReplyId = 127, After = 60, Minutes = 120 }, business, owner);
            var card = Message(store, Chat("business", business.Id), guest, customer).GetProperty("card");
            Assert.That(card.GetProperty("shift").GetProperty("weekdays").GetInt32(), Is.EqualTo(127));
            Assert.That(card.GetProperty("catalog").GetString(), Is.EqualTo("Dock inspections"));
            Assert.That(card.GetProperty("auto_text").GetString(), Is.Empty);
            Fails("forbidden", () => Message(store, Chat("business_save") with { Text = "Fake" }, guest, owner));
            var direct = Id(Message(store, Chat("direct", business.Id), guest, customer));
            Message(store, Chat("send", direct) with { Text = "Hello" }, guest, customer);
            var rows = Rows(Message(store, Chat("chat", direct), guest, customer));
            Assert.That(rows.EnumerateArray().Select(row => row.GetProperty("text").GetString()), Is.EqualTo(new[] { "Hello", "Welcome" }));
            Message(store, Chat("queue_open", business.Id) with { Title = "Dock inspection" }, guest, customer);
            var request = Id(Message(store, Chat("business"), business, owner).GetProperty("queue")[0]);
            Fails("not_found", () => Message(store, Chat("queue_state", business.Id) with { ReplyId = request, Target = "active" }, guest, customer));
            Message(store, Chat("queue_state") with { ReplyId = request, Target = "active" }, business, owner);
            Message(store, Chat("queue_label") with { ReplyId = request, Title = "Priority" }, business, owner);
            Assert.That(Message(store, Chat("business"), business, owner).GetProperty("queue")[0]
                .GetProperty("tag").GetString(), Is.EqualTo("Priority"));
            Assert.That(Message(store, Chat("business", business.Id), guest, customer).GetProperty("queue")[0]
                .GetProperty("status").GetString(), Is.EqualTo("active"));
            Assert.That(Message(store, Chat("business", business.Id), guest, customer).GetProperty("queue")[0]
                .GetProperty("tag").GetString(), Is.Empty);
            Fails("not_found", () => Message(store, Chat("staff_accept", business.Id) with { Enabled = true }, staff, worker));
            Message(store, Chat("staff_set") with { ReplyId = staff.Id, Enabled = true }, business, owner);
            Message(store, Chat("template_save") with { Title = "Reply", Text = "Proceed to the docks" }, business, owner);
            Assert.That(Message(store, Chat("business", business.Id), staff, worker).GetProperty("templates").GetArrayLength(), Is.Zero);
            Message(store, Chat("staff_accept", business.Id) with { Enabled = true }, staff, worker);
            var workplace = Message(store, Chat("business", business.Id), staff, worker);
            Assert.That(workplace.GetProperty("templates").GetArrayLength(), Is.EqualTo(1));
            Assert.That(workplace.GetProperty("queue")[0].GetProperty("can_operate").GetBoolean(), Is.False);
            Assert.That(workplace.GetProperty("can_open").GetBoolean(), Is.False);
            Message(store, Chat("queue_state") with { ReplyId = request, Target = "open" }, business, owner);
            Message(store, Chat("queue_state", business.Id) with { ReplyId = request, Target = "active" }, staff, worker);
            Message(store, Chat("staff_accept", business.Id), staff, worker);
            Assert.That(Message(store, Chat("business"), business, owner).GetProperty("queue")[0]
                .GetProperty("status").GetString(), Is.EqualTo("open"));
            return true;
        });
    }

    [Test]
    public async Task LoyaltyFrameRemainsAfterPlanExpires()
    {
        using var store = new LagoonSitesStore(":memory:");
        var veteran = Player("Veteran");
        var profile = await Register(store, 12, veteran);
        await store.Run(() =>
        {
            store.UpdateAccess(veteran.Uid, 0, Now - 10, 60 * 86400);
            Social(store, Tw("style_save") with { Kind = "service" }, profile, veteran);
            Fails("forbidden", () => Social(store, Tw("style_save") with { Kind = "servicefx" }, profile, veteran));
            store.UpdateAccess(veteran.Uid, 0, Now - 10, 270 * 86400);
            Social(store, Tw("style_save") with { Kind = "servicefx" }, profile, veteran);
            var style = Social(store, Tw("profile", profile.Id), null, Player("Visitor")).GetProperty("profile").GetProperty("style");
            Assert.That(style.GetProperty("frame").GetString(), Is.EqualTo("servicefx"));
            return true;
        });
    }

    [Test]
    public async Task NewsPreferencesArePerReaderAndRespectArticleModeration()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = Player("Reporter");
        var reader = Player("Reader");
        await store.Run(() =>
        {
            static SiteRequest News(string action, long id = 0) => new(action, 1, 16, id);
            JsonElement Read(SiteRequest req, SiteActor actor) => Json(store.News(req, actor));
            store.Moderate(News("grant_editor") with { Uid = author.Uid, Text = "Test editor" }, "moderator", true);
            var category = Id(Read(News("category") with { Title = "Colony" }, author));
            var article = Read(News("save") with { Category = category, Title = "Port reopened", Bio = "Port access is restored",
                Text = "The cargo ship can now leave the station" }, author);
            var id = Id(article);
            Read(News("publish", id) with { Version = article.GetProperty("version").GetInt64() }, author);
            Read(News("follow_category", category) with { Enabled = true }, reader);
            Read(News("bookmark", id) with { Enabled = true }, reader);
            Assert.That(Id(Rows(Read(News("personal"), reader))[0]), Is.EqualTo(id));
            Assert.That(Rows(Read(News("bookmarks"), author)).GetArrayLength(), Is.Zero);
            Assert.That(Read(News("article", id), reader).GetProperty("article").GetProperty("bookmarked").GetBoolean(), Is.True);
            store.Moderate(News("news_hide", id) with { Text = "Visibility test" }, "moderator", false);
            Assert.That(Rows(Read(News("personal"), reader)).GetArrayLength(), Is.Zero);
            Assert.That(Rows(Read(News("bookmarks"), reader)).GetArrayLength(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task BredditCollectionAndRepliesFollowModeratorVisibility()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = Player("BoardAuthor");
        var replier = Player("BoardReader");
        var account = await Register(store, 14, author);
        var other = await Register(store, 14, replier);
        await store.Run(() =>
        {
            static SiteRequest Board(string action, long id = 0) => new(action, 1, 14, id);
            JsonElement Read(SiteRequest req, SiteIdentity? login, SiteActor actor) => Json(store.Breddit(req, login, actor, []));
            store.UpdateAccess(author.Uid, 1, Now + 3600, 0);
            var thread = Id(Read(Board("create") with { Board = "tech", Title = "Relay maintenance", Text = "Relay 12", Signed = true }, account, author));
            Read(Board("collect", thread) with { Enabled = true }, account, author);
            Read(Board("collection_save") with { Title = "Diagnostics" }, account, author);
            var collection = Id(Read(Board("collection"), account, author).GetProperty("collections")[0]);
            Read(Board("collect", thread) with { Enabled = true, ReplyId = collection }, account, author);
            Assert.That(Id(Rows(Read(Board("board") with { Board = "tech", Target = "unanswered" }, account, author))[0]), Is.EqualTo(thread));
            Fails("not_found", () => Read(Board("collection", collection), other, replier));
            Fails("not_found", () => Read(Board("collect", thread) with { ReplyId = collection }, other, replier));
            var reply = Id(Read(Board("reply", thread) with { Text = "Maintenance confirmed" }, null, replier));
            Assert.That(Id(Rows(Read(Board("collection"), account, author))[0]), Is.EqualTo(thread));
            Assert.That(Id(Rows(Read(Board("collection", collection), account, author))[0]), Is.EqualTo(thread));
            Assert.That(Rows(Read(Board("board") with { Board = "tech", Target = "unanswered" }, account, author)).GetArrayLength(), Is.Zero);
            Assert.That(Id(Rows(Read(Board("board") with { Board = "tech", Target = "signed" }, account, author))[0]), Is.EqualTo(thread));
            Assert.That(Id(Rows(Read(Board("replies"), account, author))[0]), Is.EqualTo(reply));
            Read(Board("replies_read"), account, author);
            Assert.That(Rows(Read(Board("replies"), account, author))[0].GetProperty("unread").GetBoolean(), Is.False);
            store.Moderate(Board("br_hide", reply) with { Text = "Hidden test reply" }, "moderator", false);
            Assert.That(Rows(Read(Board("replies"), account, author)).GetArrayLength(), Is.Zero);
            store.UpdateAccess(author.Uid, 0, Now + 3600, 0);
            Assert.That(Id(Rows(Read(Board("collection", collection), account, author))[0]), Is.EqualTo(thread));
            Read(Board("collect", thread) with { ReplyId = collection }, account, author);
            Assert.That(Rows(Read(Board("collection", collection), account, author)).GetArrayLength(), Is.Zero);
            Assert.That(Id(Rows(Read(Board("collection"), account, author))[0]), Is.EqualTo(thread));
            return true;
        });
    }

    [Test]
    public async Task BredditBoardAppearanceRequiresModerationAndPreservesAnonymousPosts()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = Player("AnonymousPoster");
        var account = await Register(store, 14, author);
        await store.Run(() =>
        {
            var style = new SiteRequest("br_board_style", 1, 14, Board: "tech", Target: "orbit", Kind: "lagoon",
                Title: "Ремонт ретрансляторов", Bio: "Relay maintenance", Text: "Approved by moderation");
            Fails("invalid_request", () => store.Breddit(style, account, author, []));
            Fails("invalid_request", () => store.Moderate(style with { Target = "url(bad)" }, "moderator", false));
            store.Moderate(style, "moderator", false);
            var thread = Id(Json(store.Breddit(new SiteRequest("create", 1, 14, Board: "tech", Title: "Schedule", Text: "Night shift"), account, author, [])));
            var publicThread = Json(store.Breddit(new SiteRequest("thread", 1, 14, thread), null, Player("Reader"), []));
            var board = publicThread.GetProperty("boards").EnumerateArray().Single(item => item.GetProperty("id").GetString() == "tech");
            Assert.That(board.GetProperty("banner_en").GetString(), Is.EqualTo("Relay maintenance"));
            Assert.That(board.GetProperty("accent").GetString(), Is.EqualTo("lagoon"));
            Assert.That(board.GetProperty("theme").GetString(), Is.EqualTo("orbit"));
            Assert.That(publicThread.GetProperty("root").GetProperty("login").GetString(), Is.Empty);
            Assert.That(publicThread.GetRawText(), Does.Not.Contain(author.Uid));
            return true;
        });
    }

    [Test]
    public async Task TradeChartSettingsArePlayerScopedAndKeepTierRestrictions()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Player("ChartOwner");
        await store.Run(() =>
        {
            var request = SiteRequest.Parse("""
                {"site":17,"request":1,"action":"chart_prefs","asset":"goida","material":"Steel","period":168,"kind":"ocean","units":7}
                """);
            Fails("forbidden", () => store.ChangeTradeTools(request, owner.Uid, "Steel"));
            store.UpdateAccess(owner.Uid, 1, Now + 3600, 0);
            Fails("forbidden", () => store.ChangeTradeTools(request, owner.Uid, "Steel"));
            store.UpdateAccess(owner.Uid, 2, Now + 3600, 0);
            store.ChangeTradeTools(request, owner.Uid, "Steel");
            var settings = Json(store.ReadTradeTools(owner.Uid).chart_settings!);
            Assert.That(settings.GetProperty("asset").GetString(), Is.EqualTo("goida"));
            Assert.That(settings.GetProperty("period").GetInt32(), Is.EqualTo(168));
            Assert.That(settings.GetProperty("colors").GetString(), Is.EqualTo("ocean"));
            Assert.That(settings.GetProperty("indicators").GetInt32(), Is.EqualTo(7));
            Assert.That(store.ReadTradeTools(Player("OtherTrader").Uid).chart_settings, Is.Null);
            store.UpdateAccess(owner.Uid, 1, Now + 3600, 0);
            Assert.That(Json(store.ReadTradeTools(owner.Uid).chart_settings!).GetProperty("indicators").GetInt32(), Is.EqualTo(3));
            return true;
        });
    }

    [Test]
    public void TradePortfolioHistoryUsesPastHoldingsAndRecordedPrices()
    {
        const long hour = 3_600_000;
        const long checkpoint = 30 * 24 * hour;
        var now = checkpoint + hour / 2;
        const long unit = ExchangeMarket.UnitsPerCoin;
        var history = new System.Collections.Generic.List<DeepTradeHistoryRow>
        {
            new(checkpoint + hour / 4, "sell", "contrib", -5 * unit, 100, 1, 7 * unit, "Pilot", "", "", "bank"),
            new(checkpoint - hour / 4, "deposit", "contrib", 12 * unit, 0, 0, 12 * unit, "Pilot", "", "", ""),
        };
        var balances = new System.Collections.Generic.Dictionary<string, long> { ["contrib"] = 7 * unit };
        decimal? Price(string asset, long at) => at == long.MaxValue ? 3m : at >= checkpoint ? 2m : null;
        var points = DeepTradeStatistics.PortfolioValues(history, balances, now, indexing: false, truncated: false, Price);
        Assert.That(points.Single(point => point.at == checkpoint).value, Is.EqualTo(24m));
        Assert.That(points[^1].value, Is.EqualTo(21m));
        Assert.That(DeepTradeStatistics.PortfolioValues(history, balances, now, indexing: true, truncated: false, Price)
            .Select(point => point.at), Is.EqualTo(new[] { now }));
        balances["contrib"] = 8 * unit;
        Assert.That(DeepTradeStatistics.PortfolioValues(history, balances, now, indexing: false, truncated: false, Price)
            .Single().value, Is.EqualTo(24m));
    }

    [Test]
    public async Task TradeAlertsAreScopedAndTriggerAtTheRecordedThreshold()
    {
        using var store = new LagoonSitesStore(":memory:");
        var one = Player("TraderOne");
        var two = Player("TraderTwo");
        await store.Run(() =>
        {
            store.UpdateAccess(one.Uid, 3, Now + 3600, 0);
            var watch = SiteRequest.Parse("""{"site":17,"request":1,"action":"watch","asset":"contrib","enabled":true}""");
            store.ChangeTradeTools(watch, one.Uid, watch.Asset);
            var alert = SiteRequest.Parse("""{"site":17,"request":1,"action":"alert_save","asset":"contrib","kind":"above","from":1000}""");
            store.ChangeTradeTools(alert, one.Uid, alert.Asset);
            Assert.That(store.ReadTradeTools(one.Uid).watchlist, Is.EqualTo(new[] { "contrib" }));
            Assert.That(store.ReadTradeTools(two.Uid).price_alerts, Is.Empty);
            store.MatchTradeAlerts(new() { ["contrib"] = 999 }, 100);
            Assert.That(Json(store.ReadTradeTools(one.Uid).price_alerts)[0].GetProperty("reached").GetInt64(), Is.Zero);
            store.MatchTradeAlerts(new() { ["contrib"] = 1000 }, 101);
            store.MatchTradeAlerts(new() { ["contrib"] = 2000 }, 102);
            Assert.That(Json(store.ReadTradeTools(one.Uid).price_alerts)[0].GetProperty("reached").GetInt64(), Is.EqualTo(101));
            Assert.That(store.PendingTradeAlerts(), Is.Empty);
            return true;
        });
    }

    [Test]
    public async Task OrganizationNeedsAnEditorAndRevokesSharedReactionsOnUnlinkAndRankLoss()
    {
        using var store = new LagoonSitesStore(":memory:");
        var boss = Player("ClubEditor");
        var crew = Player("CrewMember");
        var owner = await Register(store, 15, boss);
        var member = await Register(store, 15, crew);
        var image = CameraPhoto();
        await store.Run(() =>
        {
            store.UpdateAccess(boss.Uid, 4, Now + 30 * 86400, 0);
            store.Workshop(boss, 1, new SiteRequest("org_create", 1, 20, Title: "Harbor crew"));
            var club = store.MyOrganizations(boss.Uid).Single().Id;
            SiteRequest Support(int amount) => new("org_boost", 1, 20, club, Slot: amount);
            store.Workshop(boss, 1, Support(5));
            Assert.That(store.OrgLevel(club), Is.EqualTo(2));
            var emoji = new SiteRequest("org_emoji", 1, 20, club, Title: "🐬", Enabled: true);
            Fails("forbidden", () => store.Workshop(crew, 1, emoji));
            Fails("invalid_request", () => store.Workshop(boss, 1, emoji with { Title = "text" }));
            store.Workshop(boss, 1, emoji);
            var group = Id(Message(store, Chat("group") with { Title = "Flight Crew", Enabled = true }, owner, boss));
            Message(store, Chat("join", group), member, crew);
            Fails("forbidden", () => Message(store, Chat("group_link", group) with { ReplyId = club }, member, crew));
            Message(store, Chat("group_link", group) with { ReplyId = club }, owner, boss);
            Fails("forbidden", () => Message(store, Chat("org_chat_style", group) with { Enabled = true }, owner, boss));
            store.DLChat(Chat("org_chat_style", group) with { Target = "amber" }, owner, boss, [image], new DLChatChanges());
            var view = Message(store, Chat("chat", group), member, crew).GetProperty("organization");
            Assert.That(view.GetProperty("style").GetProperty("color").GetString(), Is.EqualTo("amber"));
            Assert.That(view.GetProperty("emoji")[0].GetString(), Is.EqualTo("🐬"));
            Assert.That(store.DLChatImage(Chat("image", group) with { Target = "orgbanner" }, member), Is.Not.Empty);
            store.DLChat(Chat("org_sticker_add", group) with { Title = "Dolphin" }, owner, boss, [image], new DLChatChanges());
            var sticker = Id(Rows(Message(store, Chat("org_stickers", group), member, crew))[0]);
            Assert.That(store.DLChatImage(Chat("image", sticker) with { Target = "orgsticker" }, member), Is.Not.Empty);
            var sentSticker = Id(Message(store, Chat("org_sticker_send", group) with { File = (int) sticker }, member, crew));
            var message = Id(Message(store, Chat("send", group) with { Text = "Flight underway" }, owner, boss));
            var react = Chat("react", message) with { Reaction = "🎉" };
            Message(store, react, member, crew);
            var customReaction = react with { Reaction = "🐬" };
            Message(store, customReaction, member, crew);
            JsonElement MessageReactions() => Rows(Message(store, Chat("chat", group), member, crew))
                .EnumerateArray().Single(row => Id(row) == message).GetProperty("reactions");
            Assert.That(MessageReactions()[0].GetProperty("reaction").GetString(), Is.EqualTo("🐬"));
            Message(store, Chat("group_link", group), owner, boss);
            Fails("invalid_reaction", () => Message(store, react, member, crew));
            Fails("invalid_reaction", () => Message(store, customReaction, member, crew));
            Assert.That(MessageReactions().GetArrayLength(), Is.Zero);
            Fails("not_found", () => store.DLChatImage(Chat("image", group) with { Target = "orgbanner" }, member));
            Fails("not_found", () => store.DLChatImage(Chat("image", sticker) with { Target = "orgsticker" }, member));
            Assert.That(store.DLChatImage(Chat("image", sentSticker) with { Target = "message" }, owner), Is.Not.Empty);
            Message(store, Chat("group_link", group) with { ReplyId = club }, owner, boss);
            Assert.That(Message(store, Chat("chat", group), member, crew).GetProperty("organization").GetProperty("rank").GetInt32(), Is.EqualTo(2));
            store.Workshop(boss, 1, Support(0));
            var afterGrace = Now + 8 * 86400;
            store.TickClubs(afterGrace);
            Assert.That(store.TickSocial(afterGrace).Single().Invalidate, Is.True);
            Fails("invalid_reaction", () => Message(store, react, member, crew));
            Assert.That(MessageReactions().GetArrayLength(), Is.Zero);
            Assert.That(Message(store, Chat("chat", group), member, crew).GetProperty("organization").GetProperty("style").ValueKind, Is.EqualTo(JsonValueKind.Null));
            return true;
        });
    }
}
