using System;
using System.Linq;
using Content.Server.Database;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class ExchangeEconomyV2Tests
{
    [Test]
    public void DenominationUpgradePreservesCashInventoryAndMarkedValueAndRunsOnlyOnce()
    {
        var old = new ExchangeMarket();
        foreach (var asset in ExchangeMarket.Assets)
        {
            old.Pools[asset.Id] = new() { Cash = 100000, Tokens = 9900000 };
            old.Pools[asset.Id].History.Add(new(1000, asset.Anchor * 100, 1000));
        }
        var legacyPrice = (20000m * 10000 + 100000) * 1000 / 9900000;
        Assert.That(old.UpgradeDenomination(), Is.True);
        Assert.That(old.Spot("goida") * 100, Is.EqualTo(legacyPrice).Within(.00001m));
        Assert.That(old.Pools["goida"].Cash, Is.EqualTo(100000));
        Assert.That(old.Pools["goida"].Tokens, Is.EqualTo(9900000));
        Assert.That(old.Pools["goida"].History.Single().Price, Is.EqualTo(200));
        Assert.That(old.UpgradeDenomination(), Is.False);
        Assert.That(1000m / ExchangeMarket.UnitsPerCoin * old.Spot("goida"), Is.EqualTo(legacyPrice).Within(.00001m));
    }

    [Test]
    public void ASharedFactionProducesFiftyPerMeasuredHourWithoutOfflineCatchup()
    {
        var state = new CryptoProduction();
        state.Sample(200, 200, 0);
        var total = 0;
        for (var minute = 1; minute <= 60; minute++)
        {
            state.Sample(200, 200, minute * 60000L);
            if (minute % 10 != 0) continue;
            var count = state.Quote(long.MaxValue, 100, 600000);
            Assert.That(state.Spend(count, 100), Is.True);
            total += count;
        }
        Assert.That(total, Is.EqualTo(50));
        Assert.That(state.Produced, Is.EqualTo(50));
        Assert.That(state.Burned, Is.EqualTo(5000));
        state.Sample(200, 200, 86400000);
        Assert.That(state.Available, Is.LessThan(1));
    }

    [Test]
    public void SustainedGrowthUnlocksFurtherLevelsButAnOfflineIntervalCannotHoldAPrice()
    {
        var state = new CryptoProduction();
        for (var minute = 0; minute <= 90; minute++) state.Sample(400, 200, minute * 60000L);
        Assert.That(state.HourlyRate, Is.EqualTo(200));
        for (var minute = 91; minute <= 120; minute++) state.Sample(400, 200, minute * 60000L);
        Assert.That(state.HourlyRate, Is.EqualTo(200));
        var paused = new CryptoProduction();
        paused.Sample(400, 200, 0);
        paused.Sample(400, 200, 86400000);
        Assert.That(paused.Level, Is.Zero);
    }

    [Test]
    public void RepeatingOutpostPurchasesMoveRealCashAndConsumeTheirOwnBoundedBudget()
    {
        var market = ExchangeMarket.Create(0);
        var state = new ExchangeOutpostDemand();
        var epoch = Guid.NewGuid();
        var total = 0L;
        for (var minute = 0; minute <= 120; minute++)
            total += state.Sample(market, epoch, minute * 60000L, 50, 2000).Sum(p => p.Cost);
        Assert.That(total, Is.GreaterThan(100000));
        Assert.That(total, Is.LessThanOrEqualTo(200000));
        Assert.That(state.Spent, Is.EqualTo(total));
        Assert.That(market.Pools.Values.Sum(p => p.Cash + p.FeesBurned), Is.EqualTo(total));
        Assert.That(state.Consumed.Values.Sum(), Is.GreaterThan(0));
        Assert.That(state.Available + state.Spent + state.Expired, Is.EqualTo(state.Allocated).Within(.00000001m));
        var reserve = state.Available;
        state.Sample(market, epoch, 7260000, 0, 2000);
        Assert.That(state.Available, Is.EqualTo(reserve), "An empty outpost pauses demand without confiscating its reserve.");
        var allocated = state.Allocated;
        state.Sample(market, Guid.NewGuid(), 86400000, 50, 2000);
        Assert.That(state.Allocated, Is.EqualTo(allocated));
        Assert.That(state.Spent, Is.EqualTo(total));
        Assert.That(state.Sample(market, epoch, 86400000, 50, 2000), Is.Empty);
    }
}
