#nullable enable annotations

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class TwinkerSocialTests
{
    private static readonly SiteActor Alice = new("alice-ss14", "Alice SS14", "Алиса");
    private static readonly SiteActor Bob = new("bob-ss14", "Bob SS14", "Боб");
    private static readonly SiteActor Carol = new("carol-ss14", "Carol SS14", "Кэрол");
    private const string Password = "Fixture password only";

    [OneTimeSetUp]
    public void InitializeSqlite()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    [Test]
    public async Task NotificationFindsOldReplyWithoutOpeningOtherThreadsOrSkippingPages()
    {
        using var store = new LagoonSitesStore(":memory:");
        var alice = await Register(store, Alice, "alice");
        await store.Run(() =>
        {
            var other = Post(store, alice, Alice);
            Apply(store, alice, Alice, Request("comment", other) with { Text = "Different thread" });
            var post = Post(store, alice, Alice);
            for (var i = 0; i < 21; i++)
                Apply(store, alice, Alice, Request("comment", post) with { Text = $"Reply {i}" });

            var thread = Request("thread", post) with { ReplyId = 2 };
            var first = Apply(store, null, Bob, thread);
            Assert.That(RowList(first), Has.Length.EqualTo(20));
            Assert.That(first.GetProperty("focused").GetProperty("text").GetString(), Is.EqualTo("Reply 0"));
            var next = Apply(store, null, Bob, thread with { Before = RowList(first)[^1].GetProperty("id").GetInt64() });
            Assert.That(RowList(next).Single().GetProperty("id").GetInt64(), Is.EqualTo(2));
            Assert.That(Apply(store, null, Bob, thread with { ReplyId = 1 }).GetProperty("focused").ValueKind,
                Is.EqualTo(JsonValueKind.Null));
            store.Moderate(Request("hide_comment", 2) with { Text = "Moderation fixture" }, "moderator", false);
            Assert.That(Apply(store, null, Bob, thread).GetProperty("focused").ValueKind, Is.EqualTo(JsonValueKind.Null));
            return true;
        });
    }

    [Test]
    public async Task PrivateProfileSharesOnlyPublicCardUntilFollowApprovalAndRevokesOnRemoval()
    {
        using var store = new LagoonSitesStore(":memory:");
        var alice = await Register(store, Alice, "alice");
        var bob = await Register(store, Bob, "bob");

        await store.Run(() =>
        {
            Apply(store, alice, Alice, Request("profile_save") with { Display = "Я", Bio = "Private bio" });
            var post = Post(store, alice, Alice);
            Apply(store, alice, Alice, Request("pin", post));
            Apply(store, alice, Alice, Request("privacy") with { Enabled = true });
            var guest = Apply(store, null, Bob, Request("profile", alice.Id));
            var card = guest.GetProperty("profile");
            Assert.That(card.GetProperty("display").GetString(), Is.EqualTo("Я"));
            Assert.That(card.GetProperty("visible").GetBoolean(), Is.False);
            Assert.That(card.GetProperty("bio").GetString(), Is.Empty);
            Assert.That(card.GetProperty("pinned_id").GetInt64(), Is.Zero);
            Assert.That(card.GetProperty("followers").GetInt32(), Is.Zero);
            Assert.That(guest.GetProperty("pinned").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(guest.GetProperty("rows").GetArrayLength(), Is.Zero);
            Assert.That(RowList(Apply(store, null, Bob, Request("search") with { Query = "я" })).Single()
                .GetProperty("id").GetInt64(), Is.EqualTo(alice.Id));
            Assert.That(RowList(Apply(store, null, Bob, Request("search") with { Query = "@ALICE" })).Single()
                .GetProperty("id").GetInt64(), Is.EqualTo(alice.Id));
            Assert.That(RowList(Apply(store, null, Bob, Request("page"))), Is.Empty);
            Assert.That(store.CanViewPost(post, bob.Id), Is.False);
            Assert.Throws<ArgumentException>(() => Apply(store, bob, Bob, Request("thread", post)));
            Assert.Throws<ArgumentException>(() => Apply(store, bob, Bob, Request("reactors", post) with { Target = "post" }));

            var notified = new HashSet<long>();
            Apply(store, bob, Bob, Request("follow", alice.Id), notified);
            Apply(store, bob, Bob, Request("follow", alice.Id), notified);
            Assert.That(notified, Is.EquivalentTo(new[] { alice.Id }));
            Assert.That(store.Unread(alice.Id), Is.EqualTo(1));
            Assert.That(RowList(Apply(store, alice, Alice, Request("requests"))).Single().GetProperty("id").GetInt64(),
                Is.EqualTo(bob.Id));
            Apply(store, alice, Alice, Request("approve", bob.Id));
            Assert.That(store.CanViewPost(post, bob.Id), Is.True);
            Assert.That(Apply(store, bob, Bob, Request("profile", alice.Id)).GetProperty("pinned").GetProperty("id").GetInt64(),
                Is.EqualTo(post));
            Assert.That(RowList(Apply(store, bob, Bob, Request("page") with { Target = "following" })), Has.Length.EqualTo(1));

            notified.Clear();
            Apply(store, alice, Alice, Request("remove_follower", bob.Id), notified);
            Assert.That(notified, Does.Contain(bob.Id));
            Assert.That(store.CanViewPost(post, bob.Id), Is.False);
            Apply(store, bob, Bob, Request("follow", alice.Id));
            notified.Clear();
            Apply(store, alice, Alice, Request("privacy"), notified);
            Assert.That(notified, Does.Contain(bob.Id));
            Assert.That(RowList(Apply(store, bob, Bob, Request("page") with { Target = "following" })), Has.Length.EqualTo(1));
            var journal = JsonSerializer.Serialize(store.Journal(12, "", 0));
            Assert.That(journal, Does.Not.Contain("@ALICE"));
            return true;
        });
    }

    [Test]
    public async Task CommentsUsePostVisibilityAndDeletedParentsLeaveOnlyPlaceholders()
    {
        using var store = new LagoonSitesStore(":memory:");
        var alice = await Register(store, Alice, "alice");
        var bob = await Register(store, Bob, "bob");
        var carol = await Register(store, Carol, "carol");

        await store.Run(() =>
        {
            var post = Post(store, alice, Alice);
            var unrelated = Post(store, carol, Carol);
            Apply(store, bob, Bob, Request("privacy") with { Enabled = true });
            Apply(store, bob, Bob, Request("comment", post) with { Text = "Parent comment" });
            var parent = RowList(Apply(store, null, Carol, Request("thread", post))).Single();
            var parentId = parent.GetProperty("id").GetInt64();
            Assert.That(parent.GetProperty("author").GetProperty("private").GetBoolean(), Is.True);
            Assert.Throws<ArgumentException>(() => Apply(store, carol, Carol,
                Request("comment", unrelated) with { ReplyId = parentId, Text = "Wrong thread" }));
            Apply(store, carol, Carol, Request("comment", post) with { ReplyId = parentId, Text = "Child comment" });
            Assert.That(RowList(Apply(store, bob, Bob, Request("notifications"))).Single().GetProperty("kind").GetString(),
                Is.EqualTo("reply"));

            var affected = new HashSet<long>();
            Apply(store, bob, Bob, Request("delete_comment", parentId), affected);
            Assert.That(affected, Does.Contain(alice.Id));
            var rows = RowList(Apply(store, null, Carol, Request("thread", post)));
            Assert.That(rows, Has.Length.EqualTo(2));
            Assert.That(rows[0].GetProperty("reply_id").GetInt64(), Is.EqualTo(parentId));
            Assert.That(rows[0].GetProperty("reply_login").GetString(), Is.Empty);
            Assert.That(rows[1].GetProperty("author").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(rows[1].GetProperty("deleted").GetBoolean(), Is.True);
            Assert.That(rows[1].GetProperty("text").GetString(), Is.Empty);
            Assert.Throws<ArgumentException>(() => Apply(store, carol, Carol,
                Request("react", parentId) with { Target = "comment", Reaction = "heart" }));
            store.PruneContent(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 91 * 86400L);
            Assert.That(RowList(Apply(store, null, Bob, Request("thread", post))), Has.Length.EqualTo(2));
            var retained = RowList(JsonSerializer.SerializeToElement(store.Moderate(Request("comments"), "moderator", false)))
                .Single(row => row.GetProperty("id").GetInt64() == parentId);
            Assert.That(retained.GetProperty("text").GetString(), Is.Empty);
            Assert.That(retained.GetProperty("actor_uid").GetString(), Is.Empty);
            return true;
        });
    }

    [Test]
    public async Task SavingAProfileAfterModerationDoesNotRestoreHiddenImages()
    {
        using var store = new LagoonSitesStore(":memory:");
        using var input = new MemoryStream();
        using (var image = new Image<Rgba32>(CameraMediaLimits.Width, CameraMediaLimits.Height, new Rgba32(100, 40, 100)))
            image.SaveAsJpeg(input);
        var frames = input.ToArray();
        var appearance = new TwinkerImages([], TwinkerPhoto.Prepare(frames, "avatar"), TwinkerPhoto.Prepare(frames, "cover"));
        var alice = await Register(store, Alice, "alice");

        await store.Run(() =>
        {
            var save = Request("profile_save") with { Avatar = 1, Cover = 2, Display = "First appearance" };
            store.Social(save, alice, Alice, appearance, []);
            var original = Apply(store, alice, Alice, Request("profile")).GetProperty("profile");
            Assert.That(original.GetProperty("avatar").GetBoolean(), Is.True);
            Assert.That(original.GetProperty("cover").GetBoolean(), Is.True);
            var oldVersion = original.GetProperty("version").GetInt64();
            store.Moderate(Request("hide_profile", oldVersion) with { Text = "Moderation fixture" }, "moderator", false);

            var hidden = Apply(store, null, Bob, Request("profile", alice.Id)).GetProperty("profile");
            Assert.That(hidden.GetProperty("login").GetString(), Is.EqualTo("alice"));
            Assert.That(hidden.GetProperty("version").GetInt64(), Is.Zero);
            Assert.That(hidden.GetProperty("display").GetString(), Is.Empty);
            Apply(store, alice, Alice, Request("profile_save") with { Display = "Second appearance" });
            var replacement = Apply(store, null, Bob, Request("profile", alice.Id)).GetProperty("profile");
            var version = replacement.GetProperty("version").GetInt64();
            Assert.That(version, Is.GreaterThan(oldVersion));
            Assert.That(replacement.GetProperty("avatar").GetBoolean(), Is.False);
            Assert.That(replacement.GetProperty("cover").GetBoolean(), Is.False);
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Request("photo", version) with { Target = "avatar" }, null));
            return true;
        });
    }

    [Test]
    public async Task ReactionCountsAreIdempotentAndNotificationsAreGroupedReadAndSubjectToVisibility()
    {
        using var store = new LagoonSitesStore(":memory:");
        var alice = await Register(store, Alice, "alice");
        var bob = await Register(store, Bob, "bob");
        var carol = await Register(store, Carol, "carol");

        await store.Run(() =>
        {
            var post = Post(store, alice, Alice);
            var heart = Request("react", post) with { Target = "post", Reaction = "heart" };
            var affected = new HashSet<long>();
            Apply(store, alice, Alice, heart, affected);
            Assert.That(affected, Is.Empty);
            Apply(store, alice, Alice, heart with { Reaction = "" });
            Apply(store, bob, Bob, heart, affected);
            Apply(store, bob, Bob, heart, affected);
            Apply(store, carol, Carol, heart, affected);
            Apply(store, bob, Bob, heart with { Reaction = "fire" }, affected);
            Assert.That(affected, Is.EquivalentTo(new[] { alice.Id }));

            var notification = RowList(Apply(store, alice, Alice, Request("notifications"))).Single();
            Assert.That(notification.GetProperty("count").GetInt32(), Is.EqualTo(2));
            Assert.That(notification.GetProperty("author").GetProperty("id").GetInt64(), Is.EqualTo(carol.Id));
            Assert.That(store.Unread(alice.Id), Is.EqualTo(1));
            var reactions = Apply(store, null, Bob, Request("thread", post)).GetProperty("post").GetProperty("reactions");
            Assert.That(reactions.GetProperty("heart").GetInt32(), Is.EqualTo(1));
            Assert.That(reactions.GetProperty("fire").GetInt32(), Is.EqualTo(1));
            Assert.That(RowList(Apply(store, null, Bob, Request("reactors", post) with { Target = "post" })), Has.Length.EqualTo(2));

            Apply(store, alice, Alice, Request("mark_read", notification.GetProperty("id").GetInt64()));
            Assert.That(store.Unread(alice.Id), Is.Zero);
            store.Moderate(Request("hide", post) with { Text = "Moderation fixture" }, "moderator", false);
            Assert.That(RowList(Apply(store, alice, Alice, Request("notifications"))), Is.Empty);
            store.Moderate(Request("restore", post) with { Text = "Moderation fixture" }, "moderator", false);
            Assert.That(RowList(Apply(store, alice, Alice, Request("notifications"))).Single().GetProperty("read").GetBoolean(), Is.True);
            return true;
        });
    }

    [Test]
    public async Task PublicationBanAppliesToActualActorButAllowsPrivacyAndUnpinning()
    {
        using var store = new LagoonSitesStore(":memory:");
        var alice = await Register(store, Alice, "alice");
        var bob = await Register(store, Bob, "bob");

        await store.Run(() =>
        {
            var post = Post(store, alice, Bob);
            Apply(store, alice, Bob, Request("pin", post));
            store.Moderate(Request("ban", post) with { Target = "player", Text = "Moderation fixture" }, "moderator", false);
            Assert.Throws<ArgumentException>(() => Apply(store, bob, Bob, Request("comment", post) with { Text = "Blocked" }));
            Assert.Throws<ArgumentException>(() => Apply(store, alice, Bob, Request("react", post) with { Target = "post", Reaction = "heart" }));
            Assert.Throws<ArgumentException>(() => Apply(store, alice, Bob, Request("profile_save") with { Display = "Blocked" }));
            Assert.Throws<ArgumentException>(() => Apply(store, alice, Bob, Request("pin", post)));
            Apply(store, alice, Bob, Request("pin"));
            Apply(store, alice, Bob, Request("privacy") with { Enabled = true });
            Apply(store, alice, Alice, Request("comment", post) with { Text = "Allowed" });
            store.IssueReset(alice.Id, "moderator");
            Assert.Throws<ArgumentException>(() => Apply(store, alice, Alice, Request("privacy")));
            return true;
        });
    }

    private static Task<SiteIdentity> Register(LagoonSitesStore store, SiteActor actor, string login) =>
        store.Authenticate(12, "register", login, Password, "", actor);

    private static SiteRequest Request(string action, long id = 0) => new(action, 1, 12, id);

    private static JsonElement Apply(LagoonSitesStore store, SiteIdentity? account, SiteActor actor, SiteRequest req,
        HashSet<long>? notify = null) => JsonSerializer.SerializeToElement(store.Social(req, account, actor, TwinkerImages.Empty, notify ?? []));

    private static JsonElement[] RowList(JsonElement page) => page.GetProperty("rows").EnumerateArray().ToArray();

    private static long Post(LagoonSitesStore store, SiteIdentity author, SiteActor actor)
    {
        Apply(store, author, actor, Request("post") with { Text = "Fixture publication" });
        return RowList(Apply(store, author, actor, Request("page")))[0].GetProperty("id").GetInt64();
    }
}
