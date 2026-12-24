using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Client._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonSitesContentTests
{
    private static readonly SiteActor Owner = new(Guid.NewGuid().ToString(), "owner", "Владелец");
    private static readonly SiteActor Guest = new(Guid.NewGuid().ToString(), "guest", "Оператор");
    private static readonly SiteActor Reporter = new(Guid.NewGuid().ToString(), "reader", "Читатель");

    [OneTimeSetUp]
    public void InitializeSqlite()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static Task<SiteIdentity> Register(LagoonSitesStore store, SiteActor owner) =>
        store.Authenticate(12, "register", owner.Name, Guid.NewGuid().ToString(), "", owner);

    private static JsonElement Rows(object result) => JsonSerializer.SerializeToElement(result).GetProperty("rows");

    private static SiteRequest Cmd(string action, long id = 0, string text = "проверка") =>
        new(action, 1, 12, id, Text: text);

    [Test]
    public async Task PostingIdentityAndModeratorTargetsAreIndependent()
    {
        using var store = new LagoonSitesStore(":memory:");
        var account = await Register(store, Owner);
        var alternate = await Register(store, Guest);

        await store.Run(() =>
        {
            var id = store.Publish(Cmd("post"), account, Guest);
            var view = Rows(store.Moderate(Cmd("posts"), "admin", false))[0];
            Assert.That(view.GetProperty("owner_uid").GetString(), Is.EqualTo(Owner.Uid));
            Assert.That(view.GetProperty("actor_uid").GetString(), Is.EqualTo(Guest.Uid));
            var publicRow = JsonSerializer.SerializeToElement(store.Feed(null, Reporter.Uid, 0))[0];
            Assert.That(publicRow.TryGetProperty("actor_uid", out _), Is.False);
            Assert.That(publicRow.GetProperty("own").GetBoolean(), Is.False);
            Assert.Throws<ArgumentException>(() => store.Publish(Cmd("delete", id), alternate, Guest));
            Assert.Throws<ArgumentException>(() => store.Publish(Cmd("edit", id), account, Guest));
            Assert.Throws<ArgumentException>(() => store.Moderate(Cmd("hide", id, " "), "admin", false));
            store.Moderate(Cmd("hide", id), "admin", false);
            Assert.That(store.Feed(null, Guest.Uid, 0), Is.Empty);
            store.Moderate(Cmd("restore", id), "admin", false);
            Assert.That(store.Feed(null, Guest.Uid, 0), Has.Count.EqualTo(1));

            store.Moderate(Cmd("ban", id) with { Target = "player", Minutes = 10 }, "admin", false);
            Assert.Throws<ArgumentException>(() => store.Publish(Cmd("post"), alternate, Guest));
            Assert.Throws<ArgumentException>(() => store.Publish(Cmd("post"), account, Guest));
            Assert.DoesNotThrow(() => store.Publish(Cmd("post"), account, Owner));
            var ban = Rows(store.Moderate(Cmd("bans"), "admin", false))[0];
            Assert.That(ban.GetProperty("subject").GetString(), Is.EqualTo(Guest.Uid));
            Assert.That(ban.GetProperty("expires").GetInt64() - ban.GetProperty("created").GetInt64(), Is.EqualTo(600));
            store.Moderate(Cmd("unban", ban.GetProperty("id").GetInt64()), "control", true);
            store.Moderate(Cmd("ban", id) with { Target = "account" }, "control", true);
            Assert.DoesNotThrow(() => store.Publish(Cmd("post"), alternate, Guest));
            Assert.Throws<ArgumentException>(() => store.Publish(Cmd("post"), account, Owner));
            Assert.That(Rows(store.Moderate(Cmd("bans"), "admin", false))[0].GetProperty("expires").GetInt64(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task DeletionHidesImmediatelyButOpenReportPinsEvidence()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = await Register(store, Owner);
        var reader = await Register(store, Reporter);
        await store.Run(() =>
        {
            var id = store.Publish(Cmd("post"), author, Owner);
            Assert.Throws<ArgumentException>(() => store.Publish(Cmd("report", id, " "), reader, Reporter));
            store.Publish(Cmd("report", id), reader, Reporter);
            Assert.Throws<ArgumentException>(() => store.Publish(Cmd("report", id), author, Reporter));
            store.Publish(Cmd("delete", id), author, Owner);
            Assert.Throws<ArgumentException>(() => store.Moderate(Cmd("restore", id), "mod", false));
            Assert.That(store.Feed(null, "", 0), Is.Empty);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var later = now + 91 * 86400;
            store.PruneContent(later);
            Assert.That(Rows(store.Moderate(Cmd("journal"), "mod", false)).GetArrayLength(), Is.Zero);
            var open = Rows(store.Moderate(Cmd("reports"), "mod", false))[0];
            Assert.That(open.GetProperty("post_text").GetString(), Is.EqualTo("проверка"));
            store.Moderate(Cmd("resolve", open.GetProperty("id").GetInt64()), "mod", false);
            store.PruneContent(now + 89 * 86400);
            Assert.That(Rows(store.Moderate(Cmd("posts"), "mod", false)).GetArrayLength(), Is.EqualTo(1));
            store.PruneContent(later);
            Assert.That(Rows(store.Moderate(Cmd("reports"), "mod", false)).GetArrayLength(), Is.Zero);
            Assert.That(Rows(store.Moderate(Cmd("posts"), "mod", false)).GetArrayLength(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task CursorUnicodeAndCrossSlotStorage()
    {
        var temp = Directory.CreateTempSubdirectory("LagoonSiteTests-");
        try
        {
            var path = Path.Combine(temp.FullName, "one", "lagoon-sites.db");
            using (var store = new LagoonSitesStore(path))
            {
                var identity = await Register(store, Owner);
                await store.Run(() =>
                {
                    var limit = string.Concat(Enumerable.Repeat("🐟", 500));
                    store.Publish(Cmd("post", text: limit), identity, Owner);
                    Assert.Throws<ArgumentException>(() => store.Publish(Cmd("post", text: limit + "я"), identity, Owner));
                    for (var n = 0; n < 20; n++)
                        store.Publish(Cmd("post", text: "№" + n), identity, Owner);
                    var rows = JsonSerializer.SerializeToElement(store.Feed(null, Owner.Uid, 0));
                    Assert.That(rows.GetArrayLength(), Is.EqualTo(20));
                    Assert.That(rows[0].GetProperty("text").GetString(), Is.EqualTo("№19"));
                    var next = store.Feed(null, Owner.Uid, rows[19].GetProperty("id").GetInt64());
                    Assert.That(next, Has.Count.EqualTo(1));
                    store.IssueReset(identity.Id, "control");
                    Assert.Throws<ArgumentException>(() => store.Publish(Cmd("post"), identity, Owner));
                    return true;
                });
            }

            using var reopened = new LagoonSitesStore(path);
            using var isolated = new LagoonSitesStore(Path.Combine(temp.FullName, "two", "lagoon-sites.db"));
            Assert.That(await reopened.Run(() => reopened.Feed(null, "", 0).Count), Is.EqualTo(20));
            Assert.That(await isolated.Run(() => isolated.Feed(null, "", 0).Count), Is.Zero);
            Assert.That(await isolated.Run(() => Rows(isolated.Journal(0, "", 0)).GetArrayLength()), Is.Zero);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Test]
    public async Task ControlOnlyOperationsAreNotExposedToAdminOrPlayer()
    {
        var req = SiteRequest.Parse("""{"action":"page","request":1,"site":12}""");
        Assert.That(req.Text, Is.Empty);
        Assert.Throws<JsonException>(() => SiteRequest.Parse("""{"action":"login","request":1,"site":12,"password":"x"}"""));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse("""{"action":"posts","request":1,"site":12,"actor_name":"mod"}"""));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse("""{"action":"posts","site":12}""", true));
        using var store = new LagoonSitesStore(":memory:");
        var editor = SiteRequest.Parse(
            """{"action":"grant_editor","uid":"8fb4c501-f52e-43b3-a189-20481bfdbeee","text":"назначение","actor_name":"operator"}""", true);
        await store.Run(() =>
        {
            foreach (var action in new[] { "reset", "accounts", "grant_editor", "remove_editor", "editors" })
                Assert.Throws<ArgumentException>(() => store.Moderate(editor with { Action = action, Site = 12 }, "admin", false));

            store.Moderate(editor, "control", true);
            var list = editor with { Action = "editors" };
            Assert.That(Rows(store.Moderate(list, "control", true)).GetArrayLength(), Is.EqualTo(1));
            store.Moderate(editor with { Action = "remove_editor" }, "control", true);
            Assert.That(Rows(store.Moderate(list, "control", true)).GetArrayLength(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task ReconnectCannotRedeemAnInterruptedRegistrationOrReset()
    {
        using var store = new LagoonSitesStore(":memory:");
        var password = Guid.NewGuid().ToString();
        Assert.ThrowsAsync<ArgumentException>(() =>
            store.Authenticate(12, "register", "delayed", password, "", Owner, () => false));
        var account = await store.Authenticate(12, "register", "delayed", password, "", Owner);
        var code = await store.Run(() => store.IssueReset(account.Id, "control"));
        Assert.ThrowsAsync<ArgumentException>(() =>
            store.Authenticate(12, "reset", "delayed", password, code, Owner, () => false));
        var reset = await store.Authenticate(12, "reset", "delayed", password, code, Owner);
        Assert.That(reset.Revision, Is.GreaterThan(account.Revision));
    }

    [Test]
    public async Task SignInUsesALimitedTransferAndMasksUnicodeEdits()
    {
        using var stream = new MemoryStream();
        await CameraMediaProtocol.WriteBlock(stream, 42, 4, new byte[2048], default);
        stream.Position = 0;
        var block = await DigitalCameraSystem.ReadCredentialBlock(stream);
        Assert.That(block?.Id, Is.EqualTo(42));
        Assert.That(block?.Offset, Is.EqualTo(4));
        Assert.That(block?.Data.Length, Is.EqualTo(2048));
        stream.WriteByte(1);
        stream.Position = 0;
        Assert.ThrowsAsync<InvalidDataException>(() => DigitalCameraSystem.ReadCredentialBlock(stream));
        var paste = LagoonLoginWindow.EditSecret("", "о🐟к", 4, 0);
        Assert.That(paste, Is.EqualTo(("о🐟к", 3, 3)));
        Assert.That(LagoonLoginWindow.EditSecret(paste.Value, "••", 1, 0).Value, Is.EqualTo("ок"));
        Assert.That(LagoonLoginWindow.EditSecret(paste.Value, "•ёж•", 3, 1).Value, Is.EqualTo("оёжк"));
        Assert.That(LagoonLoginWindow.EditSecret(paste.Value, "🐟", 2, 3), Is.EqualTo(("🐟", 1, 1)));
    }

    [Test]
    public void ShowingAndHidingPasswordPreservesUnicodeSelection()
    {
        const string secret = "а🐟б🐟";
        Assert.That(LagoonLoginWindow.DisplaySecret(secret, true, 3, 1), Is.EqualTo((secret, 4, 1)));
        Assert.That(LagoonLoginWindow.DisplaySecret(secret, false, 4, 1), Is.EqualTo(("••••", 3, 1)));
        Assert.That(LagoonLoginWindow.DisplaySecret(secret, true, 1, 4), Is.EqualTo((secret, 1, 6)));
        Assert.That(LagoonLoginWindow.DisplaySecret(secret, false, 1, 6), Is.EqualTo(("••••", 1, 4)));
        Assert.That(LagoonLoginWindow.DisplaySecret("", false, 0, 0), Is.EqualTo(("", 0, 0)));
    }

    [Test]
    public void CredentialsRequireHttpsAndTheDocumentCannotReadSubmissions()
    {
        Assert.That(DigitalCameraSystem.IsSecureSiteEndpoint("https://example.test/m"), Is.True);
        foreach (var uri in new[] { "http://localhost", "https://user@example.test", "https://example.test?url=a", "file:///data", "" })
            Assert.That(DigitalCameraSystem.IsSecureSiteEndpoint(uri), Is.False);
        var bridge = new CameraBridge();
        const string route = "web-site.YQ";
        var url = CameraBridge.Root + route;
        Assert.That(bridge.Enqueue(route), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, url), Is.False);
        bridge.InterceptUpload(url);
        Assert.That(bridge.Next(), Is.EqualTo(route));
        bridge.InterceptUpload(CameraBridge.Root + "web-site." + new string('A', LagoonSiteProtocol.MaxEncodedRequest + 1));
        Assert.That(bridge.Next(), Is.Null);
    }
}
