using System.Text.Json;
using Content.Server.Database;
using Content.Shared.Database;
using NUnit.Framework;

namespace DeepLagoon.AccountService.Tests;

[TestFixture]
public sealed class LagoonShopCatalogTests
{
    [Test]
    public void StoresQuoteTheRemainingLcPeriodIndependentlyOfExternalSupport()
    {
        var state = new LagoonEconomyState
        {
            ExternalTier = 4,
            PassTier = 2,
            PassTicks = TimeSpan.FromDays(15).Ticks + 1,
        };
        var levels = JsonSerializer.SerializeToElement(LagoonShopCatalog.For(state)).EnumerateArray().ToArray();
        int[] Values(string key) => levels.Select(row => row.GetProperty(key).GetInt32()).ToArray();
        Assert.That(Values("id"), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        Assert.That(Values("price"), Is.EqualTo(new[] { 25, 600, 1500, 6000 }));
        Assert.That(Values("quote"), Is.EqualTo(new[] { 25, 600, 451, 2701 }));
        Assert.That(Values("gift"), Is.EqualTo(new[] { 0, 100, 250, 1000 }));
        Assert.That(Values("rate"), Is.EqualTo(new[] { 2, 4, 5, 6 }));
        Assert.That(Values("loadout"), Is.EqualTo(new[] { 0, 6, 9, 12 }));
        Assert.That(Values("activePortraits"), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        Assert.That(Values("libraryPortraits"), Is.EqualTo(new[] { 1, 2, 5, 10 }));
        Assert.That(Values("discount"), Is.EqualTo(new[] { 0, 5, 10, 15 }));
        Assert.That(state.PassTier, Is.EqualTo(2));
    }

    [Test]
    public void UpgradeRoundsUpOnlyOnceAndRenewalStillCostsOnePeriod()
    {
        var duration = LagoonEconomyRules.PassDuration.Ticks;
        foreach (var ticks in new[] { 1, duration / 2, duration, duration + 1, duration * 90, long.MaxValue })
        {
            var exact = Math.Ceiling(5975m * ticks / duration);
            Assert.That(LagoonEconomyRules.PassQuote(4, 1, ticks), Is.EqualTo((long) exact));
            Assert.That(LagoonEconomyRules.PassQuote(4, 4, ticks), Is.EqualTo(6000));
        }

        Assert.That(LagoonEconomyRules.PassQuote(4, 1, 0), Is.EqualTo(6000));
        Assert.That(LagoonEconomyRules.PassQuote(4, 0, 0), Is.EqualTo(6000));
        Assert.That(LagoonEconomyRules.DecorPrice(101, 4), Is.EqualTo(86));
    }
}
