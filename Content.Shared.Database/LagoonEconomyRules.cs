namespace Content.Shared.Database;

public static class LagoonEconomyRules
{
    public const int BaseHourlyRate = 2;
    public const int FactionHourlyBonus = 2;
    private const int MaximumSupporterHourlyRate = 6;
    public const int MaximumHourlyRate = MaximumSupporterHourlyRate + FactionHourlyBonus;
    public const int PassDays = 30;
    public const int DailyReward = 3;
    public const int ReadyReward = 5;
    public const int ObjectiveReward = 2;
    public static readonly TimeSpan DailyActivity = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan ReadyActivity = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan PassDuration = TimeSpan.FromDays(PassDays);
    public static int ProductTier(int gameTier, bool spark, bool discordBooster = false) => Math.Max(discordBooster ? 2 : 0, gameTier > 0 ? Math.Clamp(gameTier, 1, 3) + 1 : spark ? 1 : 0);
    public static int GameTier(int productTier) => Math.Clamp(productTier - 1, 0, 3);
    public static int HourlyRate(int productTier) => productTier switch { 2 => 4, 3 => 5, 4 => MaximumSupporterHourlyRate, _ => BaseHourlyRate };
    public static int PassPrice(int productTier) => productTier switch { 1 => 25, 2 => 600, 3 => 1500, 4 => 6000, _ => throw new ArgumentOutOfRangeException(nameof(productTier)) };
    public static long PassQuote(int productTier, int passTier, long remainingTicks)
    {
        var price = PassPrice(productTier);
        if (passTier <= 0 || remainingTicks <= 0 || productTier <= passTier)
            return price;

        // Round the remaining time up to a whole coin, without multiplying a
        // potentially multi-period tick count by the full price difference.
        var difference = price - PassPrice(passTier);
        var duration = PassDuration.Ticks;
        return checked(remainingTicks / duration * difference +
            (remainingTicks % duration * difference + duration - 1) / duration);
    }

    public static int LoadoutBonus(int productTier) => 3 * (productTier >= 2 ? Math.Clamp(productTier, 2, 4) : 0);
    public static int ActivePortraits(int productTier) => Math.Clamp(productTier, 1, 4);
    public static int LibraryPortraits(int productTier) => productTier >= 4 ? 10 : productTier == 3 ? 5 : ActivePortraits(productTier);

    public static int RenewalPercent(int month) => month switch { <= 1 => 0, 2 => 10, 3 => 20, _ => 40 };

    public static int PaidAward(int tier, int previousTier, int month)
    {
        var difference = PaidGift(tier) - (previousTier == 0 ? 0 : PaidGift(previousTier));
        return difference * (100 + RenewalPercent(month)) / 100;
    }

    public static int PaidGift(int productTier) => productTier switch { 1 => 0, 2 => 100, 3 => 250, 4 => 1000, _ => throw new ArgumentOutOfRangeException(nameof(productTier)) };
    public static int DecorDiscount(int productTier) => productTier switch { 2 => 5, 3 => 10, 4 => 15, _ => 0 };
    public static long DecorPrice(long price, int productTier) => checked((price * (100 - DecorDiscount(productTier)) + 99) / 100);
    public static string Name(int productTier) => productTier switch { 1 => "Искра", 2 => "Импульс", 3 => "Сияние", 4 => "Сверхновая", _ => "Без подписки" };
    public static string MoscowDay(DateTime utc) => utc.ToUniversalTime().AddHours(3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
