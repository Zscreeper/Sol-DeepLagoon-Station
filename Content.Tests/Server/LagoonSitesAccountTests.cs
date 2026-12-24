using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonSitesAccountTests
{
    private const string OriginalPassword = "  lagoon password  ";
    private const string NewPassword = "another lagoon password";
    private static readonly SiteActor Creator = new("creator-uid", "Создатель", "Первый персонаж");
    private static readonly SiteActor Other = new("other-uid", "Второй игрок", "Другой персонаж");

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
    public async Task LoginNamespaceIsPerSiteAndCreatorDiffersFromActualPlayer()
    {
        using var store = new LagoonSitesStore(":memory:");
        var first = await store.Authenticate(12, "register", "Lagoon.User", OriginalPassword, "", Creator);
        var second = await store.Authenticate(13, "register", "lagoon.user", NewPassword, "", Creator);
        Assert.That(second.Id, Is.Not.EqualTo(first.Id));
        await Error("login_taken", () => store.Authenticate(12, "register", "LAGOON.USER", NewPassword, "", Other));
        await Error("invalid_credentials", () => store.Authenticate(13, "login", "lagoon.user", OriginalPassword, "", Other));
        await Error("invalid_credentials", () => store.Authenticate(12, "login", "lagoon.user", OriginalPassword.Trim(), "", Other));

        var login = await store.Authenticate(12, "login", "lAgOoN.uSeR", OriginalPassword, "", Other);
        Assert.That(login, Is.EqualTo(first));
        var found = Rows(await store.Run(() => store.FindAccounts(12, "СОЗДАТЕЛЬ", 0))).EnumerateArray().Single();
        Assert.That(found.GetProperty("owner_uid").GetString(), Is.EqualTo(Creator.Uid));
        Assert.That(found.GetProperty("login").GetString(), Is.EqualTo("Lagoon.User"));
        var journal = Rows(await store.Run(() => store.Journal(12, "ВТОРОЙ ИГРОК", 0))).EnumerateArray()
            .Single(row => row.GetProperty("action").GetString() == "login");
        Assert.That(journal.GetProperty("actor").GetString(), Is.EqualTo(Other.Uid));
        Assert.That(journal.GetProperty("action").GetString(), Is.EqualTo("login"));
        Assert.That(journal.GetProperty("account_id").GetInt64(), Is.EqualTo(first.Id));
        Assert.That(journal.GetRawText(), Does.Not.Contain(OriginalPassword));
    }

    [Test]
    public async Task IssuingResetImmediatelyRevokesCredentialsAndOnlyCreatorCanRedeemOnce()
    {
        using var store = new LagoonSitesStore(":memory:");
        var target = await store.Authenticate(12, "register", "dolphin", OriginalPassword, "", Creator);
        var unrelated = await store.Authenticate(13, "register", "dolphin", OriginalPassword, "", Creator);
        var firstCode = await store.Run(() => store.IssueReset(target.Id, "moderator-uid"));
        Assert.That(await store.Run(() => store.IsCurrent(target)), Is.False);
        Assert.That(await store.Run(() => store.IsCurrent(unrelated)), Is.True);
        await Error("invalid_credentials", () => store.Authenticate(12, "login", "dolphin", OriginalPassword, "", Creator));
        await Error("invalid_reset", () => store.Authenticate(12, "reset", "dolphin", NewPassword, firstCode, Other));

        var secondCode = await store.Run(() => store.IssueReset(target.Id, "moderator-uid"));
        await Error("invalid_reset", () => store.Authenticate(12, "reset", "DOLPHIN", NewPassword, firstCode, Creator));
        var redemptions = await Task.WhenAll(Redeem(), Redeem());
        var reset = redemptions.OfType<SiteIdentity>().Single();
        Assert.That(reset.Revision, Is.GreaterThan(target.Revision));
        Assert.That(await store.Run(() => store.IsCurrent(reset)), Is.True);
        Assert.That(await store.Run(() => store.IsCurrent(target)), Is.False);
        Assert.That(await store.Authenticate(12, "login", "dolphin", NewPassword, "", Other), Is.EqualTo(reset));
        var history = Rows(await store.Run(() => store.Journal(12, "DOLPHIN", 0))).GetRawText();
        Assert.That(history, Does.Not.Contain(firstCode).And.Not.Contain(secondCode));

        async Task<SiteIdentity?> Redeem()
        {
            var deadline = Environment.TickCount64 + 5000;
            while (true)
            {
                try
                {
                    return await store.Authenticate(12, "reset", "dolphin", NewPassword, secondCode, Creator);
                }
                catch (ArgumentException error) when (error.Message == "busy" && Environment.TickCount64 < deadline)
                {
                    await Task.Delay(25);
                }
                catch (ArgumentException error) when (error.Message == "invalid_reset")
                {
                    return null;
                }
            }
        }
    }

    [Test]
    public async Task RejectedAuthenticationAuditsActorAndOutcomeWithoutRecordingSuppliedCredentials()
    {
        using var store = new LagoonSitesStore(":memory:");
        const string enteredLogin = "UserTypedSecret";
        const string enteredPassword = "UserTypedPassword";
        const string enteredCode = "ffffffffffffffffffffffffffffffff";
        await Error("invalid_credentials", () => store.Authenticate(12, "login", enteredLogin, enteredPassword, "", Other));
        await Error("invalid_reset", () => store.Authenticate(13, "reset", enteredLogin, enteredPassword, enteredCode, Other));

        var rows = Rows(await store.Run(() => store.Journal(0, Other.Uid, 0)));
        var raw = rows.GetRawText();
        Assert.That(raw, Does.Not.Contain(enteredLogin).And.Not.Contain(enteredPassword).And.Not.Contain(enteredCode));
        var entries = rows.EnumerateArray().ToArray();
        Assert.That(entries.Select(row => row.GetProperty("action").GetString()), Is.EqualTo(new[] { "reset_failed", "login_failed" }));
        Assert.That(entries.Select(row => row.GetProperty("account_id").GetInt64()), Is.All.Zero);
        Assert.That(raw, Does.Contain("invalid_credentials").And.Contain("invalid_reset"));
    }

    [Test]
    public async Task ReopeningDatabaseKeepsAccountsAndRejectsAnExpiredResetCode()
    {
        var path = Path.Combine(Path.GetTempPath(), "lagoon-sites-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            SiteIdentity durable;
            SiteIdentity reset;
            string code;
            using (var original = new LagoonSitesStore(path))
            {
                durable = await original.Authenticate(12, "register", "durable", OriginalPassword, "", Creator);
                reset = await original.Authenticate(13, "register", "expired", OriginalPassword, "", Creator);
                code = await original.Run(() => original.IssueReset(reset.Id, "moderator-uid"));
            }

            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                db.Open();
                using var inspect = db.CreateCommand();
                inspect.CommandText = "SELECT length(reset_digest), reset_expires, password_hash FROM accounts WHERE id = $id";
                inspect.Parameters.AddWithValue("$id", reset.Id);
                using (var row = inspect.ExecuteReader())
                {
                    Assert.That(row.Read(), Is.True);
                    Assert.That(row.GetInt32(0), Is.EqualTo(32));
                    Assert.That(row.GetInt64(1), Is.GreaterThan(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 14 * 60));
                    Assert.That(row.IsDBNull(2), Is.True);
                }
                inspect.CommandText = "UPDATE accounts SET reset_expires = 1 WHERE id = $id";
                inspect.ExecuteNonQuery();
            }

            using var reopened = new LagoonSitesStore(path);
            Assert.That(await reopened.Authenticate(12, "login", "durable", OriginalPassword, "", Other), Is.EqualTo(durable));
            Assert.That(await reopened.Run(() => reopened.IsCurrent(reset)), Is.False);
            await Error("invalid_reset", () => reopened.Authenticate(13, "reset", "expired", NewPassword, code, Creator));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + "-wal");
            File.Delete(path + "-shm");
        }
    }

    [Test]
    public async Task JournalPaginatesAndPrunesWithoutReusingCursors()
    {
        using var store = new LagoonSitesStore(":memory:");
        var identity = await store.Authenticate(12, "register", "narwhal", OriginalPassword, "", Creator);
        await store.Run(() =>
        {
            for (var index = 0; index < 21; index++)
                store.Event(Other.Uid, "remembered", identity);
            return true;
        });

        var firstPage = Rows(await store.Run(() => store.Journal(12, "narwhal", 0))).EnumerateArray().ToArray();
        Assert.That(firstPage, Has.Length.EqualTo(20));
        var lastId = firstPage[^1].GetProperty("id").GetInt64();
        var secondPage = Rows(await store.Run(() => store.Journal(12, "narwhal", lastId))).EnumerateArray().ToArray();
        Assert.That(secondPage, Has.Length.EqualTo(2));
        Assert.That(secondPage[0].GetProperty("id").GetInt64(), Is.LessThan(lastId));
        await store.Run(() =>
        {
            store.PruneAudit(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);
            store.Event(Other.Uid, "logout", identity);
            return true;
        });
        var remaining = Rows(await store.Run(() => store.Journal(0, "", 0))).EnumerateArray().Single();
        Assert.That(remaining.GetProperty("id").GetInt64(), Is.GreaterThan(firstPage[0].GetProperty("id").GetInt64()));
        Assert.That(remaining.GetProperty("action").GetString(), Is.EqualTo("logout"));
    }

    [Test]
    public async Task ThrottlingOnePlayerDoesNotBlockAnotherPlayerOfTheSameSiteAccount()
    {
        using var store = new LagoonSitesStore(":memory:");
        var identity = await store.Authenticate(12, "register", "whale", OriginalPassword, "", Creator);
        for (var index = 0; index < 8; index++)
            await Error("invalid_credentials", () => store.Authenticate(12, "login", "whale", "wrong password", "", Other));

        await Error("rate_limited", () => store.Authenticate(12, "login", "WHALE", OriginalPassword, "", Other));
        Assert.That(await store.Authenticate(12, "login", "whale", OriginalPassword, "", Creator), Is.EqualTo(identity));
    }

    private static JsonElement Rows(object response) => JsonSerializer.SerializeToElement(response).GetProperty("rows");

    private static async Task Error(string expected, Func<Task<SiteIdentity>> operation)
    {
        try
        {
            await operation();
            Assert.Fail($"Expected {expected}");
        }
        catch (ArgumentException error)
        {
            Assert.That(error.Message, Is.EqualTo(expected));
        }
    }
}
