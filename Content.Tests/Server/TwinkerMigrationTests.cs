using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class TwinkerMigrationTests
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

    [Test]
    public async Task LegacyPostsSurviveSocialUpgradeAndConcurrentReadsStayBounded()
    {
        var temp = Directory.CreateTempSubdirectory("TwinkerTests-");
        try
        {
            var database = Path.Combine(temp.FullName, "lagoon-sites.db");
            using (var sql = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
            {
                sql.Open();
                using var command = sql.CreateCommand();
                // Pre-social schema with real primary keys, plain text posts and no Twinker tables.
                command.CommandText = """
                    CREATE TABLE accounts(
                        id INTEGER PRIMARY KEY AUTOINCREMENT,site INTEGER NOT NULL,login TEXT NOT NULL,login_key TEXT NOT NULL,
                        owner_uid TEXT NOT NULL,owner_name TEXT NOT NULL,owner_character TEXT NOT NULL,created INTEGER NOT NULL,
                        revision INTEGER NOT NULL DEFAULT 1,password_hash BLOB,password_salt BLOB,password_iterations INTEGER NOT NULL,
                        reset_digest BLOB,reset_expires INTEGER,UNIQUE(site,login_key));
                    CREATE TABLE posts(
                        id INTEGER PRIMARY KEY AUTOINCREMENT,site INTEGER NOT NULL,account_id INTEGER NOT NULL REFERENCES accounts(id),
                        actor_uid TEXT NOT NULL,actor_name TEXT NOT NULL,character TEXT NOT NULL,body TEXT NOT NULL,created INTEGER NOT NULL,
                        hidden INTEGER NOT NULL DEFAULT 0,deleted INTEGER NOT NULL DEFAULT 0);
                    WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<1000)
                    INSERT INTO accounts(site,login,login_key,owner_uid,owner_name,owner_character,created,password_iterations)
                    SELECT 12,'pilot'||i,'PILOT'||i,'private-id-'||i,'private-name','private-character',i,600000 FROM n;
                    WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<20000)
                    INSERT INTO posts(site,account_id,actor_uid,actor_name,character,body,created)
                    SELECT 12,1+(i-1)%1000,'private-id','private-name','private-character','запись '||i,i FROM n;
                    UPDATE posts SET hidden=1 WHERE id=20000;
                    UPDATE posts SET deleted=1 WHERE id=19999;
                    """;
                command.ExecuteNonQuery();
            }
            var actor = new SiteActor("reader", "reader", "reader");
            var user = new SiteRequest("profile", 1, 12, Id: 1);
            using (var store = new LagoonSitesStore(database))
            {
                JsonElement Read(SiteRequest req)
                {
                    var model = store.Social(req, null, actor, TwinkerImages.Empty, new HashSet<long>());
                    var json = JsonSerializer.SerializeToElement(model);
                    Assert.That(json.GetRawText(), Does.Not.Contain("private-"));
                    return json;
                }

                var profile = await store.Run(() => Read(user));
                Assert.That(profile.GetProperty("profile").GetProperty("login").GetString(), Is.EqualTo("pilot1"));
                Assert.That(profile.GetProperty("rows").GetArrayLength(), Is.EqualTo(20));
                var page = new SiteRequest("page", 2, 12);
                var elapsed = Stopwatch.StartNew();
                var loads = Enumerable.Range(0, 100).Select(_ => store.Run(() =>
                {
                    var model = store.Social(page, null, actor, TwinkerImages.Empty, new HashSet<long>());
                    return JsonSerializer.SerializeToUtf8Bytes(model);
                })).ToArray();
                var results = await Task.WhenAll(loads);
                elapsed.Stop();
                TestContext.Out.WriteLine($"100 queued reads, 1,000 accounts and 20,000 legacy posts: {elapsed.Elapsed.TotalMilliseconds:F1} ms total, largest JSON: {results.Max(x => x.Length)} bytes");
                foreach (var bytes in results)
                {
                    using var response = JsonDocument.Parse(bytes);
                    var rows = response.RootElement.GetProperty("rows");
                    Assert.That(rows.GetArrayLength(), Is.EqualTo(20));
                    Assert.That(rows[0].GetProperty("id").GetInt64(), Is.EqualTo(19998));
                    Assert.That(Encoding.UTF8.GetString(bytes), Does.Not.Contain("private-"));
                }
                var users = await store.Run(() => Read(page with { Action = "search", Query = "@pilot1000" }));
                Assert.That(users.GetProperty("rows")[0].GetProperty("id").GetInt64(), Is.EqualTo(1000));
            }

            using var reopened = new LagoonSitesStore(database);
            Assert.That(await reopened.Run(() => reopened.CanViewPost(19998, 0)), Is.True);
            Assert.That(await reopened.Run(() => reopened.CanViewPost(19999, 0)), Is.False);
            Assert.That(await reopened.Run(() => reopened.UsedPhotoBytes()), Is.Zero);
        }
        finally
        {
            temp.Delete(true);
        }
    }
}
