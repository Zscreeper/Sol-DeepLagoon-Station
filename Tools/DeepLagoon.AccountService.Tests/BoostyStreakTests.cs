using System.Text.Json;
using Content.Server.Database;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;

namespace DeepLagoon.AccountService.Tests;

public sealed partial class AccountServiceTests
{
    [Test]
    public async Task BoostyStreakAwardsRenewalsAndOnlyTheUpgradeDifference()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        async Task<long> Pay(int month, int tier, int previous = 0, int gap = 0)
        {
            var date = start.AddMonths(month - 1).AddDays(gap);
            var paid = previous == 0 ? date : date.AddDays(10);
            await using var db = _settings.OpenDatabase();
            return (await AccountEconomyOperations.ConfirmPayment(db, _user, _other, $"period-{month}-{tier}",
                tier, "Test", paid, false, paid, paidUntil: date.AddMonths(1), previousTier: previous)).Awarded;
        }
        Assert.That(await Pay(1, 2), Is.EqualTo(100));
        Assert.That(await Pay(2, 2), Is.EqualTo(110));
        Assert.That(await Pay(2, 3, 2), Is.EqualTo(165));
        Assert.That(await Pay(2, 3, 2), Is.Zero);
        var date = start.AddMonths(1).AddDays(11);
        var second = await Economy(_user, at: date);
        Assert.That(second.Balance, Is.EqualTo(375));
        var display = JsonSerializer.SerializeToElement(LagoonShopCatalog.Benefits(second.State, date));
        Assert.That(display.GetProperty("streak").GetInt32(), Is.EqualTo(2));
        Assert.That(display.GetProperty("currentBonus").GetInt32(), Is.EqualTo(10));
        Assert.That(display.GetProperty("nextBonus").GetInt32(), Is.EqualTo(20));
        Assert.That(await Pay(3, 3), Is.EqualTo(300));
        Assert.That(await Pay(4, 4), Is.EqualTo(1400));
        Assert.That(await Pay(5, 2), Is.EqualTo(140));
        Assert.That(await Pay(5, 4, 2), Is.EqualTo(1260));
        var expired = await Economy(_user, at: start.AddMonths(5).AddMinutes(5));
        Assert.That(JsonSerializer.SerializeToElement(LagoonShopCatalog.Benefits(expired.State, start.AddMonths(5).AddMinutes(5)))
            .GetProperty("nextBonus").GetInt32(), Is.Zero);
        Assert.That(await Pay(6, 3, gap: 1), Is.EqualTo(250));
        var restarted = await Economy(_user, at: start.AddMonths(5).AddDays(2));
        Assert.That(restarted.State.BoostySeries!.Months, Is.EqualTo(1));
        Assert.That(restarted.State.SupportDurationTicks, Is.GreaterThanOrEqualTo(expired.State.SupportDurationTicks));
    }

    [Test]
    public async Task BoostyStreakPrepaidMonthsGiveOneGiftAndAdvanceByCalendar()
    {
        var start = new DateTime(2026, 1, 31, 12, 0, 0, DateTimeKind.Utc);
        var end = start.AddMonths(3);
        await using (var db = _settings.OpenDatabase())
        {
            var paid = await AccountEconomyOperations.ConfirmPayment(db, _user, _other, "three-months", 2,
                "Test", start, false, start, paidUntil: end);
            Assert.That((paid.BoostyMonth, paid.Awarded), Is.EqualTo((1, 100L)));
        }
        var upgradeDate = start.AddMonths(1);
        var snapshot = await Economy(_user, at: upgradeDate);
        var display = JsonSerializer.SerializeToElement(LagoonShopCatalog.Benefits(snapshot.State, upgradeDate));
        Assert.That(display.GetProperty("currentBonus").GetInt32(), Is.EqualTo(10));
        Assert.That(display.GetProperty("nextBonus").GetInt32(), Is.EqualTo(40));
        await using (var db = _settings.OpenDatabase())
        {
            var upgrade = await AccountEconomyOperations.ConfirmPayment(db, _user, _other, "prepaid-upgrade", 3,
                "Test", upgradeDate, false, upgradeDate, paidUntil: end, previousTier: 2);
            Assert.That((upgrade.BoostyMonth, upgrade.Awarded), Is.EqualTo((2, 165L)));
        }
        await using var renew = _settings.OpenDatabase();
        var result = await AccountEconomyOperations.ConfirmPayment(renew, _user, _other, "after-prepayment", 3,
            "Test", end, false, end);
        Assert.That((result.BoostyMonth, result.Awarded, result.Balance), Is.EqualTo((4, 350L, 615L)));
    }

    [Test]
    public async Task BoostyStreakReconstructsOldConfirmedPeriodsWithoutPayingAgain()
    {
        var start = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = _settings.OpenDatabase())
        {
            db.LagoonEconomyRecords.Add(new LagoonEconomyRecord { Id = "account:" + _user.ToString("N"), UserId = _user,
                Data = """{"PassTier":2,"SupportDurationTicks":777}""" });
            foreach (var m in new[] { -1, 0, 1 })
                db.LagoonEconomyRecords.Add(new LagoonEconomyRecord { Id = $"payment:legacy-{m}", UserId = _user,
                    Data = JsonSerializer.Serialize(new LagoonPayment(_user, "Test", 1, start.AddMonths(m), m == -1,
                        m == -1 ? null : start.AddMonths(m + 1))) });
            await db.SaveChangesAsync();
        }
        var snapshot = await Economy(_user, at: start.AddMonths(1).AddDays(3));
        Assert.That(snapshot.State.BoostySeries!.Months, Is.EqualTo(2));
        Assert.That(snapshot.Balance, Is.Zero);
        await using var renewed = _settings.OpenDatabase();
        var result = await AccountEconomyOperations.ConfirmPayment(renewed, _user, _other, "new-paid", 2, "Test",
            start.AddMonths(2), false, start.AddMonths(2));
        Assert.That(result.Awarded, Is.EqualTo(120));
    }
}
