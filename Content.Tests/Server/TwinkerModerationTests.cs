#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class TwinkerModerationTests
{
    private static SiteActor Actor(string name) => new(Guid.NewGuid().ToString(), name, name);

    [OneTimeSetUp]
    public void InitializeSqlite()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static Task<SiteIdentity> Register(LagoonSitesStore store, SiteActor actor, string? login = null) =>
        store.Authenticate(12, "register", login ?? actor.Name, Guid.NewGuid().ToString(), "", actor);

    private static SiteRequest Cmd(string action, long id = 0, string text = "проверка") =>
        new(action, 1, 12, id, Text: text);

    private static JsonElement Rows(LagoonSitesStore store, string action, bool control = false) =>
        JsonSerializer.SerializeToElement(store.Moderate(Cmd(action), "moderator", control)).GetProperty("rows");

    private static long Id(JsonElement row) => row.GetProperty("id").GetInt64();

    private static void Social(LagoonSitesStore store, SiteRequest req, SiteIdentity identity, SiteActor actor) =>
        store.Social(req, identity, actor, TwinkerImages.Empty, new HashSet<long>());

    [Test]
    public async Task PrivateProfileAndThreadAreAvailableToModeratorsAndBansUseActualAuthors()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Actor("owner");
        var guest = Actor("guest");
        var outsider = Actor("outsider");
        var account = await Register(store, owner);
        var other = await Register(store, outsider);
        await store.Run(() =>
        {
            Social(store, Cmd("profile_save") with { Display = "Закрытый профиль", Bio = "Приватное описание" }, account, guest);
            Social(store, Cmd("privacy") with { Enabled = true }, account, owner);
            var post = store.Publish(Cmd("post"), account, owner);
            Social(store, Cmd("comment", post), account, guest);

            Assert.That(store.CanViewProfile(account.Id, other.Id), Is.False);
            Assert.That(store.CanViewPost(post, other.Id), Is.False);
            Assert.That(Rows(store, "posts")[0].GetProperty("private").GetBoolean(), Is.True);
            var version = Rows(store, "profiles", control: true)[0];
            var comment = Rows(store, "comments")[0];
            Assert.That(version.GetProperty("bio").GetString(), Is.EqualTo("Приватное описание"));
            Assert.That(version.GetProperty("actor_uid").GetString(), Is.EqualTo(guest.Uid));
            Assert.That(comment.GetProperty("post_id").GetInt64(), Is.EqualTo(post));
            Assert.Throws<ArgumentException>(() => store.ReportCase(Cmd("report_comment", Id(comment)), other, outsider));
            store.ReportCase(Cmd("report_profile", Id(version)), other, outsider);
            Assert.That(Rows(store, "cases")[0].GetProperty("item_text").GetString(), Is.EqualTo("Приватное описание"));

            store.Moderate(Cmd("hide_profile", Id(version)), "moderator", false);
            store.Moderate(Cmd("hide_comment", Id(comment)), "operator", true);
            Assert.That(Rows(store, "profiles")[0].GetProperty("hidden").GetBoolean(), Is.True);
            Assert.That(Rows(store, "comments")[0].GetProperty("hidden").GetBoolean(), Is.True);
            store.Moderate(Cmd("restore_profile", Id(version)), "moderator", false);
            store.Moderate(Cmd("restore_comment", Id(comment)), "operator", true);
            Assert.That(Rows(store, "profiles")[0].GetProperty("hidden").GetBoolean(), Is.False);
            Assert.That(Rows(store, "comments")[0].GetProperty("hidden").GetBoolean(), Is.False);

            store.Moderate(Cmd("ban_comment", Id(comment)) with { Target = "player" }, "moderator", false);
            Assert.That(store.PublicationBlocked(other, guest.Uid), Is.True);
            Assert.That(store.PublicationBlocked(account, owner.Uid), Is.False);
            var ban = Rows(store, "bans")[0];
            Assert.That(ban.GetProperty("kind").GetString(), Is.EqualTo("comment"));
            Assert.That(ban.GetProperty("subject").GetString(), Is.EqualTo(guest.Uid));
            store.Moderate(Cmd("ban_profile", Id(version)) with { Target = "account" }, "operator", true);
            Assert.That(Rows(store, "bans")[0].GetProperty("kind").GetString(), Is.EqualTo("profile"));
            Assert.That(store.PublicationBlocked(account, owner.Uid), Is.True);
            Assert.That(store.PublicationBlocked(other, outsider.Uid), Is.False);
            return true;
        });
    }

    [Test]
    public async Task PendingAndRecentlyResolvedCasesPreserveDeletedCommentsAndRetiredVersions()
    {
        using var store = new LagoonSitesStore(":memory:");
        var owner = Actor("owner");
        var reporter = Actor("reader");
        var account = await Register(store, owner);
        var reader = await Register(store, reporter);
        var alternate = await Register(store, reporter, "alternate");
        await store.Run(() =>
        {
            Social(store, Cmd("profile_save") with { Display = "Первая версия" }, account, owner);
            var version = Id(Rows(store, "profiles")[0]);
            var post = store.Publish(Cmd("post"), account, owner);
            Social(store, Cmd("comment", post), account, owner);
            var comment = Id(Rows(store, "comments")[0]);

            store.ReportCase(Cmd("report_comment", comment), reader, reporter);
            store.ReportCase(Cmd("report_profile", version), reader, reporter);
            Assert.That(Assert.Throws<ArgumentException>(() =>
                store.ReportCase(Cmd("report_comment", comment), alternate, reporter))!.Message, Is.EqualTo("already_done"));
            Social(store, Cmd("profile_save") with { Display = "Вторая версия" }, account, owner);
            Assert.That(Assert.Throws<ArgumentException>(() =>
                store.ReportCase(Cmd("report_profile", version), reader, reporter))!.Message, Is.EqualTo("not_found"));
            Social(store, Cmd("delete_comment", comment), account, owner);
            store.Publish(Cmd("delete", post), account, owner);

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var afterRetention = now + 91 * 86400;
            store.PruneContent(afterRetention);
            var cases = Rows(store, "cases");
            Assert.That(cases.GetArrayLength(), Is.EqualTo(2));
            Assert.That(cases[0].GetProperty("display").GetString(), Is.EqualTo("Первая версия"));
            Assert.That(cases[1].GetProperty("item_text").GetString(), Is.EqualTo("проверка"));
            Assert.That(Rows(store, "posts").GetArrayLength(), Is.EqualTo(1));
            store.Moderate(Cmd("resolve_case", Id(cases[0])), "moderator", false);
            store.Moderate(Cmd("resolve_case", Id(cases[1])), "operator", true);
            store.PruneContent(now + 89 * 86400);
            Assert.That(Rows(store, "cases").GetArrayLength(), Is.EqualTo(2));
            Assert.That(Rows(store, "profiles").GetArrayLength(), Is.EqualTo(2));
            Assert.That(Rows(store, "comments").GetArrayLength(), Is.EqualTo(1));
            store.PruneContent(afterRetention);
            Assert.That(Rows(store, "cases").GetArrayLength(), Is.Zero);
            Assert.That(Rows(store, "profiles").GetArrayLength(), Is.EqualTo(1));
            Assert.That(Rows(store, "comments").GetArrayLength(), Is.Zero);
            Assert.That(Rows(store, "posts").GetArrayLength(), Is.Zero);
            return true;
        });
    }
}
