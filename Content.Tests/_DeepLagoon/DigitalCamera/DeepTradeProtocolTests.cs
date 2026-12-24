using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Database;
using NUnit.Framework;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class DeepTradeProtocolTests
{
    [TestCase("login", "\"address\":\"ABC123\"")]
    [TestCase("first", "\"address\":\"abc123\"")]
    [TestCase("transfer", "\"asset\":\"ideas\",\"units\":1,\"address\":\"ABC123\"")]
    [TestCase("buy", "\"asset\":\"goida\",\"units\":1000000")]
    [TestCase("history", "\"kind\":\"transferOut\",\"offset\":25")]
    [TestCase("market", "\"asset\":\"contrib\",\"period\":168,\"units\":10,\"material\":\"Copper\"")]
    [TestCase("confirm", "\"token\":\"123456789012345678901234567890ab\"")]
    [TestCase("chart_save", "\"slot\":1,\"title\":\"Portfolio\",\"asset\":\"ideas\",\"units\":7,\"period\":24")]
    [TestCase("chart_delete", "\"slot\":1")]
    [TestCase("trade_report", "\"period\":30")]
    public void AllowsOnlyTheExpectedTradeFields(string action, string body)
    {
        var request = SiteRequest.Parse("{\"site\":17,\"request\":1,\"action\":\"" + action + "\"," + body + "}");
        Assert.That(request.Action, Is.EqualTo(action));
        if (request.Address.Length > 0)
            Assert.That(request.Address, Is.EqualTo("ABC123"));
    }

    [TestCase("login", "\"address\":\"ABC123\",\"password\":\"fake\"")]
    [TestCase("login", "\"address\":\"ABC123\",\"text\":\"fake\"")]
    [TestCase("wallet", "\"uid\":\"other\"")]
    [TestCase("wallet", "\"address\":\"ABC123\"")]
    [TestCase("history", "\"address\":\"ABC123\"")]
    [TestCase("confirm", "\"token\":\"123456789012345678901234567890ab\",\"units\":1")]
    [TestCase("buy", "\"asset\":\"contrib\",\"units\":1000001")]
    [TestCase("deposit", "\"asset\":\"unknown\"")]
    [TestCase("market", "\"asset\":\"ideas\",\"units\":10,\"period\":3")]
    [TestCase("history", "\"from\":123,\"to\":1")]
    [TestCase("moderate", "\"id\":1")]
    [TestCase("trade_report", "\"period\":30,\"address\":\"ABC123\"")]
    [TestCase("trade_report", "\"period\":30,\"uid\":\"someone\"")]
    [TestCase("trade_report", "\"period\":31")]
    [TestCase("chart_save", "\"slot\":9,\"title\":\"Too many\",\"asset\":\"ideas\",\"period\":24")]
    public void RejectsSecretAccountAndSettlementOverrides(string action, string body)
    {
        Assert.Catch(() => SiteRequest.Parse("{\"site\":17,\"request\":1,\"action\":\"" + action + "\"," + body + "}"));
    }

    [Test]
    public void NoControlOrSocialAccountBackdoor()
    {
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(
            """{"site":17,"request":7,"action":"wallet","actor_name":"admin"}""", true));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(
            """{"site":15,"request":7,"action":"login","address":"ABC123"}"""));
    }

    [Test]
    public async Task OneReadPerMarketBurstAndOneFullChartPerResponse()
    {
        const long now = 1770000000000;
        var cache = new DeepTradeTicker();
        var market = ExchangeMarket.Create(now);
        var wait = new TaskCompletionSource<ExchangeMarket>();
        var requests = 0;
        Task<ExchangeMarket> Read() { requests++; return wait.Task; }
        foreach (var pool in market.Pools.Values)
            pool.History = Enumerable.Range(1, 2000).Select(i =>
                new ExchangeCandle(now - (2000 - i) * 60000L, i / 2.5m, i)).ToList();
        var burst = Enumerable.Range(0, 64).Select(_ => cache.Get(TimeSpan.Zero, Read)).ToArray();
        Assert.That(requests, Is.EqualTo(1));
        wait.SetResult(market);
        var results = await Task.WhenAll(burst);
        var cmd = new SiteRequest("market", 1, 17, Asset: "ideas", Units: 100, Period: 168);
        var view = results[0].View(cmd, null, false, now);
        var root = JsonSerializer.SerializeToElement(view);
        Assert.That(root.GetProperty("wallet").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(root.GetProperty("quote").GetProperty("buyCost").GetInt64(), Is.EqualTo(market.Quote("ideas", 100).BuyCost));
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var history = asset.GetProperty("history");
            if (asset.GetProperty("id").GetString() != "ideas")
                Assert.That(history.GetArrayLength(), Is.EqualTo(2));
            else
            {
                Assert.That(history.GetArrayLength(), Is.InRange(2, 120));
                Assert.That(history.EnumerateArray().Sum(p => p[2].GetInt64()), Is.EqualTo(2001000));
            }
        }
        var bytes = Encoding.UTF8.GetByteCount(root.GetRawText());
        Assert.That(bytes, Is.LessThan(12000));
        var sw = Stopwatch.StartNew();
        var total = 0;
        for (var i = 0; i < 640; i++)
            total += JsonSerializer.SerializeToUtf8Bytes(results[i % 64].View(cmd, null, false, now)).Length;
        sw.Stop();
        TestContext.Out.WriteLine($"64 readers, 10 cycles, 2000 candles per currency: {total} bytes, {bytes} per view, {sw.Elapsed.TotalMilliseconds:F2} ms rendering+JSON.");
        await cache.Get(TimeSpan.FromSeconds(1), Read);
        Assert.That(requests, Is.EqualTo(1));
        cache.Invalidate();
        await cache.Get(TimeSpan.FromSeconds(1), Read);
        await cache.Get(TimeSpan.FromSeconds(5), Read);
        Assert.That(requests, Is.EqualTo(3));
    }
}
