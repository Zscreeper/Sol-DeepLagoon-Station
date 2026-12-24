using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class BredditProtocolTests
{
    private static readonly JsonSerializerOptions Wire = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Test]
    public void UnicodeAndPhotoLimitsAreScopedToBredditPosts()
    {
        var text = string.Concat(Enumerable.Repeat("🐟", 2000));
        // The WebView uses JSON.stringify and TextEncoder. Its request contains
        // raw UTF-8 rather than the surrogate escapes emitted by System.Text.Json.
        var json = $$"""
            {"request":1,"site":14,"action":"reply","id":1,"text":"{{text}}","photos":[1,2,3,4],"spoiler":true,"sage":true,"signed":true}
            """;
        Assert.That(Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).Length,
            Is.LessThanOrEqualTo(LagoonSiteProtocol.MaxEncodedRequest));
        var request = SiteRequest.Parse(json);
        Assert.That(request.Text, Is.EqualTo(text));
        Assert.That(request.Sage && request.Signed && request.Spoiler, Is.True);
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(json.Replace(text, text + "я")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(json.Replace("[1,2,3,4]", "[1,2,3,4,5]")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(json.Replace("reply", "create")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(json.Replace("\"site\":14", "\"site\":12")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse("""{"site":14,"request":3,"action":"reply","uid":"forged"}"""));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse("""{"site":14,"request":4,"action":"report","signed":true}"""));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse("""{"site":14,"request":5,"action":"board","board":null}"""));
        Assert.Throws<JsonException>(() => SiteRequest.Parse("""{"site":14,"request":6,"action":"reply","login":"fake"}"""));
        Assert.That(SiteRequest.Parse("""{"site":14,"request":7,"action":"search","query":"Поиск"}""").Query,
            Is.EqualTo("Поиск"));
    }

    [Test]
    public async Task CrowdedThreadReadsAreBoundedAndIncremental()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
        using var store = new LagoonSitesStore(":memory:");
        var guest = new SiteActor(Guid.NewGuid().ToString(), "private-test-name", "private-test-character");
        var thread = await store.Run(() =>
        {
            var created = store.Breddit(new SiteRequest("create", Site: 14, Board: "b", Title: "Test", Text: "Root"),
                null, guest, []);
            var id = JsonSerializer.SerializeToElement(created).GetProperty("id").GetInt64();
            for (var i = 0; i < 320; i++)
                store.Breddit(new SiteRequest("reply", Site: 14, Id: id, Text: $">>{id}\n{i} " + new string('я', 1800)),
                    null, guest with { Uid = Guid.NewGuid().ToString() }, []);
            return id;
        });
        var read = new SiteRequest("thread", Site: 14, Id: thread);
        byte[] Snapshot(SiteRequest query) =>
            JsonSerializer.SerializeToUtf8Bytes(store.Breddit(query, null, guest, []), Wire);
        var first = await store.Run(() => Snapshot(read));
        var data = JsonSerializer.Deserialize<JsonElement>(first);
        var rows = data.GetProperty("rows");
        Assert.That(rows.GetArrayLength(), Is.InRange(2, 20));
        Assert.That(data.GetProperty("next").GetInt64(), Is.Positive);
        var last = rows[rows.GetArrayLength() - 1].GetProperty("id").GetInt64();
        Assert.That(Encoding.UTF8.GetString(first), Does.Not.Contain(guest.Uid).And.Not.Contain("private-test"));
        Assert.That(first.Length, Is.LessThan(64 * 1024));
        var timer = Stopwatch.StartNew();
        var reads = await Task.WhenAll(Enumerable.Range(0, 64)
            .Select(_ => store.Run(() => Snapshot(read with { After = last - 1 }))));
        timer.Stop();
        TestContext.Out.WriteLine($"320 replies, 64 queued delta reads with JSON serialization: {timer.Elapsed.TotalMilliseconds:F1} ms, " +
            $"first page {first.Length} bytes, last delta {reads[^1].Length} bytes");
        foreach (var response in reads)
        {
            var delta = JsonSerializer.Deserialize<JsonElement>(response).GetProperty("rows");
            Assert.That(delta.GetArrayLength(), Is.EqualTo(1));
            Assert.That(delta[0].GetProperty("id").GetInt64(), Is.EqualTo(last));
            Assert.That(response.Length, Is.LessThan(first.Length));
        }
    }
}
