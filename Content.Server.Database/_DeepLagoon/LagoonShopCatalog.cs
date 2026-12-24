using System;
using System.Linq;
using Content.Shared.Database;

namespace Content.Server.Database;

/// <summary>Both shop transports use this projection. No private identity or payment data is included.</summary>
public static class LagoonShopCatalog
{
    private static readonly string[] Seasons = ["Глубины Европы", "Неоновый Гонконг", "Полярная станция",
        "Золотой век", "Орбита", "Коралл", "Сумерки", "Мята", "Лазурь", "Рассвет", "Льды", "Янтарь"];
    private static readonly (int Month, string Item)[] Milestones =
    [
        (1, "Коллекционные обои"), (2, "Рамка профиля Twinker"), (3, "Тема Lagoon OS"),
        (6, "Корпус ноутбука"), (9, "Анимированная рамка Twinker"), (12, "Коллекция интерьера"),
        (18, "Оформление камеры"), (24, "Персональная коллекция")
    ];

    public static int TermPrice(int tier, int months)
    {
        var discount = months switch { 1 => 0, 3 => 5, 6 => 10, 12 => 15, _ => throw new ArgumentException("Недоступный срок.") };
        return (LagoonEconomyRules.PassPrice(tier) * months * (100 - discount) + 99) / 100;
    }

    public static object Benefits(LagoonEconomyState state, DateTime now)
    {
        var streak = state.BoostySeries?.MonthAt(now) ?? 0;
        var moscow = now.AddHours(3);
        var day = (int)(moscow.Ticks / TimeSpan.TicksPerDay);
        var usage = state.Benefits.Where(kv => kv.Key > day - 30 && kv.Key <= day).Select(kv => kv.Value).ToArray();
        var days = state.SupportDurationTicks / TimeSpan.TicksPerDay;
        var next = Milestones.FirstOrDefault(m => m.Month * 30 > days);
        return new
        {
            streak, currentBonus = LagoonEconomyRules.RenewalPercent(streak),
            nextBonus = LagoonEconomyRules.RenewalPercent(state.BoostySeries?.RenewalMonth(now) ?? 1),
            days, season = Seasons[moscow.Month - 1], seasonId = moscow.Month - 1,
            nextReward = next.Item ?? "", remaining = Math.Max(0L, next.Month * 30L - days),
            milestones = Milestones.Select(m => new { month = m.Month, item = m.Item }).ToArray(),
            earned = usage.Sum(b => b.Earned), bonus = usage.Sum(b => b.BonusTicks) / TimeSpan.TicksPerHour,
            saved = usage.Sum(b => b.DecorSaved),
            rows = new[]
            {
                new { title = "Lagoon OS · акцентные цвета", free = "2", spark = "10", impulse = "20", shine = "24", nova = "24" },
                new { title = "Lagoon OS · свои значки", free = "—", spark = "—", impulse = "—", shine = "Да", nova = "Да" },
                new { title = "DLChat · звуки уведомлений", free = "1", spark = "3", impulse = "6", shine = "6", nova = "6" },
                new { title = "Twinker · закрепления", free = "1", spark = "2", impulse = "3", shine = "5", nova = "10" },
                new { title = "Twinker · черновики", free = "3", spark = "5", impulse = "15", shine = "30", nova = "100" },
                new { title = "Twinker · продвижения за 30 дней", free = "—", spark = "1", impulse = "5", shine = "15", nova = "40" },
                new { title = "Twinker · имя", free = "Обычное", spark = "Цвет", impulse = "Цвет", shine = "Градиент", nova = "Градиент" },
                new { title = "Twinker · оформление профиля", free = "Базовое", spark = "Цвет", impulse = "Рамки", shine = "Темы и анимация", nova = "Темы и анимация" },
                new { title = "Twinker · аналитика", free = "—", spark = "—", impulse = "Базовая", shine = "Полная", nova = "Полная" },
                new { title = "Twinker · редакторы", free = "—", spark = "—", impulse = "—", shine = "—", nova = "Да" },
                new { title = "DeepTube · оформление канала", free = "Базовое", spark = "Цвет", impulse = "Расширенное", shine = "Полное", nova = "Полное" },
                new { title = "DeepTube · логотип на видео", free = "—", spark = "—", impulse = "Да", shine = "Да", nova = "Да" },
                new { title = "DeepTube · аналитика", free = "—", spark = "—", impulse = "Базовая", shine = "Полная", nova = "Полная" },
                new { title = "DeepTube · оформление эфира", free = "Базовое", spark = "Базовое", impulse = "Шаблоны", shine = "Свободное", nova = "Свободное" },
                new { title = "DLChat · статус и реакции", free = "—", spark = "Да", impulse = "Да", shine = "Да", nova = "Да" },
                new { title = "DLChat · личные фоны и баннеры", free = "—", spark = "—", impulse = "Да", shine = "Да", nova = "Да" },
                new { title = "DLChat · анимированный аватар", free = "—", spark = "—", impulse = "—", shine = "Да", nova = "Да" },
                new { title = "DLChat · отложенные сообщения", free = "—", spark = "—", impulse = "5", shine = "20", nova = "50" },
                new { title = "Breddit · оформление и подборки", free = "—", spark = "Да", impulse = "Да", shine = "Да", nova = "Да" },
                new { title = "DeepTrade · схемы графиков", free = "—", spark = "2", impulse = "3", shine = "5", nova = "8" },
                new { title = "DeepTrade · сравнение графиков", free = "—", spark = "—", impulse = "Да", shine = "Да", nova = "Да" },
                new { title = "DeepTrade · уведомления о цене", free = "—", spark = "—", impulse = "—", shine = "Да", nova = "Да" },
                new { title = "DeepTrade · отчёты по кошельку", free = "—", spark = "—", impulse = "—", shine = "—", nova = "Да" },
                new { title = "Lagoon Search и аркада · темы", free = "—", spark = "Да", impulse = "Да", shine = "Да", nova = "Да" },
                new { title = "Pages · страниц на сайт", free = "—", spark = "—", impulse = "1", shine = "5", nova = "20" },
                new { title = "Pages · свой дизайн", free = "—", spark = "—", impulse = "—", shine = "Да", nova = "Да" },
                new { title = "Pages · совместная работа", free = "—", spark = "—", impulse = "—", shine = "—", nova = "Да" },
                new { title = "Редактор · проекты со слоями", free = "—", spark = "—", impulse = "—", shine = "Да", nova = "Да" },
                new { title = "Коллекция месяца", free = "Обои", spark = "+ тема", impulse = "+ камера", shine = "+ ноутбук", nova = "+ интерьер" },
            },
            terms = Enumerable.Range(1, 4).SelectMany(t => new[] { 1, 3, 6, 12 }.Select(length =>
                new { tier = t, months = length, price = TermPrice(t, length) })).ToArray(),
        };
    }

    public static object[] For(LagoonEconomyState state) => Enumerable.Range(1, 4).Select(id => new
    {
        id,
        name = LagoonEconomyRules.Name(id),
        price = LagoonEconomyRules.PassPrice(id),
        quote = LagoonEconomyRules.PassQuote(id, state.PassTier, state.PassTicks),
        rate = LagoonEconomyRules.HourlyRate(id),
        gift = LagoonEconomyRules.PaidGift(id),
        discount = LagoonEconomyRules.DecorDiscount(id),
        loadout = LagoonEconomyRules.LoadoutBonus(id),
        activePortraits = LagoonEconomyRules.ActivePortraits(id),
        libraryPortraits = LagoonEconomyRules.LibraryPortraits(id),
    }).ToArray();
}
