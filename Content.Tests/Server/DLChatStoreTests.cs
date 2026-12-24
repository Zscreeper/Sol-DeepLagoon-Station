#nullable enable
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class DLChatStoreTests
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

    private static SiteActor Player(string name) => new(Guid.NewGuid().ToString(), name, "Private character");
    private static Task<SiteIdentity> Register(LagoonSitesStore store, SiteActor actor) =>
        store.Authenticate(15, "register", actor.Name, "password-for-test", "", actor);

    private static SiteRequest Cmd(string action, long id = 0, long other = 0) => new(action, 1, 15, id, ReplyId: other);

    private static JsonElement Act(LagoonSitesStore store, SiteRequest req, SiteIdentity login, SiteActor actor,
        DLChatChanges? changes = null) =>
        JsonSerializer.SerializeToElement(store.DLChat(req, login, actor, [], changes ?? new DLChatChanges()));

    private static long Id(JsonElement response) => response.GetProperty("id").GetInt64();
    private static void Fails(string code, TestDelegate act) =>
        Assert.That(Assert.Throws<ArgumentException>(act)!.Message, Is.EqualTo(code));

    [Test]
    public async Task PrivateDirectBlocksWritingBothWaysAndStillAllowsHistoryAndReadReceipts()
    {
        using var store = new LagoonSitesStore(":memory:");
        var sender = Player("Sender");
        var receiver = Player("Receiver");
        var stranger = Player("Stranger");
        var first = await Register(store, sender);
        var second = await Register(store, receiver);
        var third = await Register(store, stranger);

        await store.Run(() =>
        {
            var chat = Id(Act(store, Cmd("direct", second.Id), first, sender));
            Assert.That(Id(Act(store, Cmd("direct", first.Id), second, receiver)), Is.EqualTo(chat));
            var changes = new DLChatChanges();
            var req = Cmd("send", chat) with { Text = "Private message", Nonce = "attempt-1" };
            var message = Id(Act(store, req, first, sender, changes));
            Assert.That(Id(Act(store, req, first, sender)), Is.EqualTo(message));
            Assert.That(changes.Chat, Is.EqualTo(chat));
            Assert.That(changes.Message, Is.EqualTo(message));
            Assert.That(changes.Accounts, Is.EquivalentTo(new[] { first.Id, second.Id }));
            Assert.That(store.DLChatUnread(second.Id), Is.EqualTo(1));
            Assert.That(store.DLChatPreview(second.Id, chat, message), Is.Not.Null);
            Assert.That(store.DLChatPreview(third.Id, chat, message), Is.Null);
            Fails("not_found", () => Act(store, Cmd("chat", chat), third, stranger));
            var search = Act(store, Cmd("search") with { Kind = "messages", Query = "Private" }, third, stranger);
            Assert.That(search.GetProperty("rows").GetArrayLength(), Is.Zero);
            Assert.That(search.GetProperty("next").GetInt64(), Is.Zero);

            Act(store, Cmd("read", chat, message), second, receiver);
            Assert.That(store.DLChatUnread(second.Id), Is.Zero);
            Assert.That(store.DLChatPreview(second.Id, chat, message), Is.Null);
            Assert.That(Act(store, Cmd("chat", chat), first, sender).GetProperty("rows")[0]
                .GetProperty("read").GetBoolean(), Is.True);

            Act(store, Cmd("block", first.Id) with { Enabled = true }, second, receiver);
            Fails("blocked", () => Act(store, Cmd("send", chat) with { Text = "No" }, first, sender));
            Fails("blocked", () => Act(store, Cmd("send", chat) with { Text = "No" }, second, receiver));
            Fails("blocked", () => Act(store, Cmd("edit", message) with { Text = "No" }, first, sender));
            Fails("blocked", () => Act(store, Cmd("react", message) with { Reaction = "👍" }, second, receiver));
            Assert.That(Act(store, Cmd("chat", chat), second, receiver).GetProperty("rows").GetArrayLength(), Is.EqualTo(1));
            return true;
        });
    }

    [Test]
    public async Task ClosedGroupCutsHistoryAtEachJoinAndRevokesAccessOnBan()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Player("GroupOwner");
        var member = Player("Member");
        var first = await Register(store, owner);
        var second = await Register(store, member);
        await store.Run(() =>
        {
            var chat = Id(Act(store, Cmd("group") with { Title = "Closed" }, first, owner));
            Act(store, Cmd("send", chat) with { Text = "Before first invite" }, first, owner);
            Fails("not_found", () => Act(store, Cmd("chat", chat), second, member));
            var invite = Id(Act(store, Cmd("invite", chat, second.Id), first, owner));
            Act(store, Cmd("accept", invite), second, member);
            var firstVisible = Id(Act(store, Cmd("send", chat) with { Text = "First membership" }, first, owner));
            Assert.That(Id(Act(store, Cmd("chat", chat), second, member).GetProperty("rows")[0]), Is.EqualTo(firstVisible));
            Act(store, Cmd("leave", chat), second, member);
            Fails("not_found", () => Act(store, Cmd("chat", chat), second, member));

            var token = Act(store, Cmd("link", chat), first, owner).GetProperty("token").GetString()!;
            var token2 = Act(store, Cmd("link", chat), first, owner).GetProperty("token").GetString()!;
            Act(store, Cmd("unlink", chat) with { Token = token }, first, owner);
            Fails("not_found", () => Act(store, Cmd("join") with { Token = token }, second, member));
            Act(store, Cmd("join") with { Token = token2 }, second, member);
            Assert.That(Act(store, Cmd("chat", chat), second, member).GetProperty("rows").GetArrayLength(), Is.Zero);
            var changes = new DLChatChanges();
            Act(store, Cmd("ban", chat, second.Id), first, owner, changes);
            Assert.That(changes.Invalidate, Is.True);
            Assert.That(changes.Accounts, Does.Contain(second.Id));
            Fails("blocked", () => Act(store, Cmd("join") with { Token = token2 }, second, member));
            Fails("not_found", () => Act(store, Cmd("chat", chat), second, member));
            return true;
        });
    }

    [Test]
    public async Task ChannelPostsHideAuthorAndForwardCopiesSurviveSourceDeletion()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Player("ChannelOwner");
        var member = Player("Subscriber");
        var first = await Register(store, owner);
        var second = await Register(store, member);
        await store.Run(() =>
        {
            var chat = Id(Act(store, Cmd("channel") with { Title = "Radio", Enabled = true }, first, owner));
            var post = Id(Act(store, Cmd("send", chat) with { Text = "Public update" }, first, owner));
            Act(store, Cmd("join", chat), second, member);
            var published = Act(store, Cmd("chat", chat), second, member).GetProperty("rows")[0];
            Assert.That(published.GetProperty("account_id").GetInt64(), Is.Zero);
            Assert.That(published.GetProperty("name").GetString(), Is.EqualTo("Radio"));
            Assert.That(published.GetRawText(), Does.Not.Contain(first.Login).And.Not.Contain(owner.Uid));
            Fails("forbidden", () => Act(store, Cmd("send", chat) with { Text = "Not a publisher" }, second, member));
            Act(store, Cmd("send", chat, post) with { Text = "Comment", Kind = "comment" }, second, member);
            Assert.That(Act(store, Cmd("comments", chat, post), second, member).GetProperty("rows").GetArrayLength(),
                Is.EqualTo(1));

            var saved = Id(Act(store, Cmd("favorite"), second, member));
            var copy = Id(Act(store, Cmd("forward", saved, post), second, member));
            Act(store, Cmd("delete", post) with { Enabled = true }, first, owner);
            Fails("not_found", () => Act(store, Cmd("comments", chat, post), second, member));
            var retained = Act(store, Cmd("chat", saved), second, member).GetProperty("rows")[0];
            Assert.That(Id(retained), Is.EqualTo(copy));
            Assert.That(retained.GetProperty("forward_name").GetString(), Is.EqualTo("Radio"));
            Assert.That(retained.GetProperty("text").GetString(), Is.EqualTo("Public update"));
            Assert.That(retained.GetProperty("reply_id").GetInt64(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task RateLimitCountsTheActualPlayerAcrossLoginsAndSuccessfulOperationsOnly()
    {
        using var store = new LagoonSitesStore(":memory:") { ChatLimits = new DLChatLimits(Messages: 1) };
        var person = Player("OnePlayer");
        var alias = person with { Name = "AnotherLogin" };
        var first = await Register(store, person);
        var second = await Register(store, alias);
        await store.Run(() =>
        {
            var chat = Id(Act(store, Cmd("direct", second.Id), first, person));
            Fails("invalid_request", () => Act(store, Cmd("send", chat), first, person));
            Act(store, Cmd("send", chat) with { Text = "Accepted" }, first, person);
            Fails("rate_limited", () => Act(store, Cmd("send", chat) with { Text = "Same player" }, second, alias));
            return true;
        });
    }

    [Test]
    public async Task ConfigurableGroupAndInviteLimitsAndTransferredOwnershipSurviveReopen()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dlchat-membership-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var database = Path.Combine(folder, "lagoon.sqlite");
        try
        {
            var originalOwner = Player("OriginalOwner");
            var newOwner = Player("NewOwner");
            var outsider = Player("Outsider");
            SiteIdentity first;
            SiteIdentity second;
            SiteIdentity third;
            long chat;
            using (var original = new LagoonSitesStore(database) { ChatLimits = new DLChatLimits(Group: 2, Invites: 1) })
            {
                first = await Register(original, originalOwner);
                second = await Register(original, newOwner);
                third = await Register(original, outsider);
                chat = await original.Run(() =>
                {
                    var group = Id(Act(original, Cmd("group") with { Title = "Limited group" }, first, originalOwner));
                    var invite = Id(Act(original, Cmd("invite", group, second.Id), first, originalOwner));
                    Fails("rate_limited", () => Act(original, Cmd("invite", group, third.Id), first, originalOwner));
                    Act(original, Cmd("accept", invite), second, newOwner);
                    Act(original, Cmd("send", group) with { Text = "Protected history" }, first, originalOwner);
                    Fails("transfer_required", () => Act(original, Cmd("leave", group), first, originalOwner));
                    Act(original, Cmd("transfer", group, second.Id), first, originalOwner);
                    return group;
                });
            }

            using var reopened = new LagoonSitesStore(database) { ChatLimits = new DLChatLimits(Group: 2, Invites: 1) };
            await reopened.Run(() =>
            {
                var room = Act(reopened, Cmd("chat", chat), second, newOwner).GetProperty("chat");
                Assert.That(room.GetProperty("owner_id").GetInt64(), Is.EqualTo(second.Id));
                Fails("forbidden", () => Act(reopened, Cmd("invite", chat, third.Id), first, originalOwner));
                var invite = Id(Act(reopened, Cmd("invite", chat, third.Id), second, newOwner));
                Fails("chat_full", () => Act(reopened, Cmd("accept", invite), third, outsider));
                Act(reopened, Cmd("kick", chat, first.Id), second, newOwner);
                Fails("not_found", () => Act(reopened, Cmd("chat", chat), first, originalOwner));
                Assert.That(Act(reopened, Cmd("search") with { Kind = "messages", Query = "Protected" }, first, originalOwner)
                    .GetProperty("rows").GetArrayLength(), Is.Zero);
                Act(reopened, Cmd("accept", invite), third, outsider);
                Assert.That(Act(reopened, Cmd("chat", chat), third, outsider).GetProperty("rows").GetArrayLength(), Is.Zero);
                return true;
            });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
