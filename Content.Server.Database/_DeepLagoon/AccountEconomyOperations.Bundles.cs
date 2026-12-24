using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

public static partial class AccountEconomyOperations
{
    private static LagoonBenefitDay BenefitDay(LagoonEconomyState state, DateTime now)
    {
        var day = (int)(now.AddHours(3).Ticks / TimeSpan.TicksPerDay);
        if (!state.Benefits.TryGetValue(day, out var value))
        {
            foreach (var old in state.Benefits.Keys.Where(d => d <= day - 30).ToArray())
                state.Benefits.Remove(old);
            state.Benefits.Add(day, value = new LagoonBenefitDay());
        }
        return value;
    }

    // One transaction for both accounts. Referral codes only provide an address,
    // with no referral binding, game rewards, or external payment attached.
    private static async Task<LagoonEconomySnapshot> PurchaseBundle(ServerDbContext db, Guid buyer,
        LagoonEconomyPurchase purchase, DateTime now, CancellationToken cancel, Action? beforeCommit)
    {
        var fields = purchase.Product.Split(':');
        if (fields.Length != 4 || !int.TryParse(fields[0], out var tier) || tier is < 1 or > 4 ||
            !int.TryParse(fields[1], out var months) || months is not (1 or 3 or 6 or 12) ||
            !int.TryParse(fields[2], out var price) || purchase.Price != 0 ||
            price != LagoonShopCatalog.TermPrice(tier, months))
            throw new ArgumentException("Обновите стоимость и срок доступа.");

        var code = fields[3];
        var gift = code != "self";
        if (!gift && months == 1 || gift && (code.Length != 20 || code.Any(c => !char.IsAsciiHexDigitUpper(c))))
            throw new ArgumentException("Проверьте код получателя.");

        await using var tx = await db.Database.BeginTransactionAsync(cancel);
        var recipient = buyer;
        if (gift)
        {
            var address = await db.LagoonEconomyRecords.AsNoTracking().SingleOrDefaultAsync(r => r.Id == "refcode:" + code, cancel);
            if (address == null || address.UserId == buyer)
                throw new ArgumentException("Проверьте код получателя.");
            recipient = address.UserId;
        }

        // Match the lock order of onboarding and referral rewards.
        var buyerFirst = buyer.CompareTo(recipient) < 0;
        await AccountCurrencyOperations.LockAccount(db, buyerFirst ? buyer : recipient, cancel);
        if (gift)
            await AccountCurrencyOperations.LockAccount(db, buyerFirst ? recipient : buyer, cancel);

        var payer = await Load(db, buyer, now, cancel);
        if (!await Receipt(db, buyer, purchase.Key, new { purchase.Kind, purchase.Product, recipient }, cancel))
            return new(payer.Wallet.LagoonCoins, payer.State);
        var target = gift ? await Load(db, recipient, now, cancel) : payer;
        if (gift && target.State.ReferralCode != code)
            throw new InvalidOperationException("Проверьте код получателя.");
        await AdvanceExternalPass(db, buyer, payer.State, purchase.ExternalTier, now, cancel);
        if (gift)
            await AdvanceExternalPass(db, recipient, target.State, 0, now, cancel);
        if (target.State.PassTier != 0 && target.State.PassTier != tier)
            throw new InvalidOperationException("При активном LC-доступе можно продлить только тот же уровень.");
        target.State.PassTicks = checked(target.State.PassTicks + months * LagoonEconomyRules.PassDuration.Ticks);
        target.State.PassTier = tier;
        Credit(db, payer.Wallet, "spend:" + purchase.Key, -price,
            gift ? $"pass-gift:{tier}:{months}" : $"pass:{tier}", now, buyer);
        Save(payer.Record, payer.State);
        if (gift)
        {
            Save(target.Record, target.State);
            Credit(db, target.Wallet, "received:" + purchase.Key, 0, $"pass-received:{tier}:{months}", now);
        }
        await db.SaveChangesAsync(cancel);
        beforeCommit?.Invoke();
        await tx.CommitAsync(cancel);
        return new(payer.Wallet.LagoonCoins, payer.State, -price, true);
    }
}
