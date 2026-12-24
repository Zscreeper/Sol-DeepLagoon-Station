using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class DLChatLoadTests
{
    private const int ChannelMembers = 1000;
    private const int GroupMembers = 200;
    private const int ActiveReaders = 64;
    private const int Bursts = 4;
    private const long Channel = 1;
    private const long Group = 2;
    private static readonly JsonSerializerOptions WireJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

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
    public async Task FilledCommunitiesWithConcurrentReaders()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dlchat-load-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "lagoon.sqlite");
        try
        {
            using (var initializer = new LagoonSitesStore(path))
                await initializer.Run(() => true);
            SeedDatabase(path);
            using var store = new LagoonSitesStore(path);
            await store.Run(() => store.DLChatUnread(3));
            var samples = new List<Sample>();
            for (var burst = 0; burst < Bursts; burst++)
            {
                var channelPost = await Send(store, Channel, Account(1), burst);
                var groupPost = await Send(store, Group, Account(2), burst);
                samples.Add(channelPost.Measurement);
                samples.Add(groupPost.Measurement);
                Assert.That(channelPost.Recipients, Is.EqualTo(ChannelMembers));
                Assert.That(groupPost.Recipients, Is.EqualTo(GroupMembers));

                // Submit a fan-out wave without waiting between readers. All store work
                // still runs on the production serial SQLite worker.
                var readerOperations = Enumerable.Range(3, ActiveReaders)
                    .Select(id => ReadWave(store, Account(id), channelPost.Id, groupPost.Id));
                foreach (var reader in await Task.WhenAll(readerOperations))
                    samples.AddRange(reader);
            }

            Assert.That(samples.Count(s => s.Operation == "unread"), Is.EqualTo(ActiveReaders * Bursts));
            Assert.That(samples.Count(s => s.Operation == "chat"), Is.EqualTo(ActiveReaders * Bursts));
            TestContext.Out.WriteLine(
                $"fixture: channel={ChannelMembers}, group={GroupMembers}, readers={ActiveReaders}, bursts={Bursts}, history=512+256");
            TestContext.Out.WriteLine(
                "service_ms: inside store.Run callback; elapsed_ms: enqueue through completion, before JSON serialization; " +
                "json_bytes: reply payload only, without transport wrapper");
            TestContext.Out.WriteLine(
                "Cold fixture/schema setup is excluded. Includes real SQLite on a temporary local database, " +
                "excluding game ticks, network, media decoding and concurrent gameplay.");
            foreach (var group in samples.GroupBy(sample => sample.Operation).OrderBy(group => group.Key))
            {
                var values = group.ToArray();
                var storage = values.Select(value => value.ServiceMs).Order().ToArray();
                var elapsed = values.Select(value => value.ElapsedMs).Order().ToArray();
                var bytes = values.Select(value => value.JsonBytes).Order().ToArray();
                TestContext.Out.WriteLine(FormattableString.Invariant(
                    $"{group.Key,-7} n={values.Length,4} service_ms avg={storage.Average():F3} p95={P95(storage):F3} max={storage[^1]:F3} elapsed_ms avg={elapsed.Average():F3} p95={P95(elapsed):F3} max={elapsed[^1]:F3} json_bytes avg={bytes.Average():F0} max={bytes[^1]}"));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static double P95(double[] sorted) => sorted[(int) Math.Ceiling(sorted.Length * 0.95) - 1];

    private static SiteIdentity Account(int id) => new(15, id, $"load{id}", 1);
    private static SiteActor Actor(SiteIdentity account) =>
        new(new Guid((int) account.Id, 0, 0, new byte[8]).ToString(), account.Login, "Load fixture");

    private sealed record Sample(string Operation, double ServiceMs, double ElapsedMs, int JsonBytes);

    private static async Task<(T Value, Sample Measurement)> Measure<T>(LagoonSitesStore store, string operation,
        Func<T> work)
    {
        var enqueued = Stopwatch.GetTimestamp();
        var (value, service) = await store.Run(() =>
        {
            var started = Stopwatch.GetTimestamp();
            var result = work();
            return (result, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        });
        var elapsed = Stopwatch.GetElapsedTime(enqueued).TotalMilliseconds;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, WireJson).Length;
        return (value, new Sample(operation, service, elapsed, bytes));
    }

    private static async Task<(long Id, int Recipients, Sample Measurement)> Send(LagoonSitesStore store, long chat,
        SiteIdentity author, int burst)
    {
        var changes = new DLChatChanges();
        var (response, sample) = await Measure(store, "send", () => store.DLChat(
            new SiteRequest("send", 1, 15, chat, Text: $"Проверка уведомлений, серия {burst + 1}.",
                Nonce: $"benchmark-{chat}-{burst}"), author, Actor(author), [], changes));
        var id = JsonSerializer.SerializeToElement(response).GetProperty("id").GetInt64();
        Assert.That(changes.Message, Is.EqualTo(id));
        return (id, changes.Accounts.Count, sample);
    }

    private static async Task<Sample[]> ReadWave(LagoonSitesStore store, SiteIdentity reader, long channelPost,
        long groupPost)
    {
        var actor = Actor(reader);
        var group = reader.Id % 2 == 0;
        var chat = group ? Group : Channel;
        var message = group ? groupPost : channelPost;
        var unread = await Measure(store, "unread", () => store.DLChatUnread(reader.Id));
        var preview = await Measure(store, "preview", () => store.DLChatPreview(reader.Id, chat, message));
        var inbox = await Measure(store, "inbox", () => store.DLChat(new SiteRequest("inbox", 1, 15), reader, actor,
            [], new DLChatChanges()));
        var thread = await Measure(store, "chat", () => store.DLChat(new SiteRequest("chat", 1, 15, chat), reader,
            actor, [], new DLChatChanges()));
        Assert.That(unread.Value, Is.GreaterThanOrEqualTo(2));
        Assert.That(preview.Value, Is.Not.Null);
        Assert.That(JsonSerializer.SerializeToElement(inbox.Value).GetProperty("rows").GetArrayLength(), Is.EqualTo(2));
        Assert.That(JsonSerializer.SerializeToElement(thread.Value).GetProperty("rows").GetArrayLength(), Is.EqualTo(20));
        return [unread.Measurement, preview.Measurement, inbox.Measurement, thread.Measurement];
    }

    private static void SeedDatabase(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            ForeignKeys = true,
        }.ToString());
        connection.Open();
        using var fixture = connection.CreateCommand();
        fixture.CommandText = $"""
            BEGIN IMMEDIATE;
            WITH RECURSIVE seq(id) AS (SELECT 1 UNION ALL SELECT id+1 FROM seq WHERE id<{ChannelMembers})
            INSERT INTO accounts(id,site,login,login_key,owner_uid,owner_name,owner_character,created,
                password_hash,password_salt,password_iterations)
            SELECT id,15,'load'||id,'LOAD'||id,'fixture-'||id,'Player '||id,'Load fixture',1,x'01',x'02',1 FROM seq;
            INSERT INTO dl_chats(id,kind,title,bio,public,owner_id,created,activity,last_message) VALUES
                ({Channel},'channel','Информация станции','Load benchmark',1,1,1,1,512),
                ({Group},'group','Обсуждения станции','Load benchmark',1,2,1,2,768);
            UPDATE dl_order SET current=2 WHERE id=1;
            INSERT INTO dl_members(chat_id,account_id,joined,read_id) SELECT {Channel},id,1,512 FROM accounts;
            INSERT INTO dl_members(chat_id,account_id,joined,read_id)
                SELECT {Group},id,1,768 FROM accounts WHERE id<={GroupMembers};
            WITH RECURSIVE messages(id) AS (SELECT 1 UNION ALL SELECT id+1 FROM messages WHERE id<768)
            INSERT INTO dl_messages(id,chat_id,account_id,actor_uid,actor_name,character,body,created)
            SELECT id,CASE WHEN id<=512 THEN {Channel} ELSE {Group} END,
                CASE WHEN id<=512 THEN 1 ELSE 2+id%({GroupMembers}-2) END,
                'fixture','Player','Load fixture',
                'Запись журнала №'||id||'. Станция работает в обычном режиме. Station operating normally.',1
            FROM messages;
            COMMIT;
            """;
        fixture.ExecuteNonQuery();
    }
}
