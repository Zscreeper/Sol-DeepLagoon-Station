using System.Collections.Generic;
using Content.Shared.Cargo.Prototypes;
using Content.Shared._NF.Bank.Components;

namespace Content.Shared._DeepLagoon.Voyages;

/// <summary>Shared requirements and prices for sector orders, terminal labels and actual cargo checks.</summary>
public static class VoyageOrderPolicy
{
    public const int Reserve = 60;
    public const int RewardIncrease = 20000;

    public static bool Applies(CargoBountyPrototype prototype) => prototype.RewardProto.Id == "SpaceCash";

    public static IEnumerable<CargoBountyItemEntry> Entries(CargoBountyPrototype prototype)
    {
        foreach (var entry in prototype.Entries)
            yield return Applies(prototype) ? entry with { Amount = (int)Math.Min(int.MaxValue, (long)entry.Amount * 2) } : entry;
    }

    public static int Price(CargoBountyPrototype prototype, long storyReward)
    {
        if (!Applies(prototype) || storyReward <= 0) return (int)Math.Clamp(storyReward, 0, int.MaxValue);
        if (prototype.VoyageFixedReward > 0)
            return prototype.VoyageRareTechnology ? prototype.VoyageFixedReward : Math.Max(prototype.VoyageFixedReward, prototype.VoyageMinimumReward);
        return (int)Math.Clamp(Math.Max(storyReward + RewardIncrease, prototype.VoyageMinimumReward), 0, int.MaxValue);
    }

    /// <summary>Integer rounding must also preserve the floor after a voluntary ten-percent discount.</summary>
    public static int ProfitablePrice(int price, double palletValue, double expenses, bool beforeDiscount)
    {
        if (!double.IsFinite(palletValue) || !double.IsFinite(expenses) || palletValue < 0 || expenses < 0)
            throw new InvalidOperationException("Некорректная оценка груза или расходов рейса");
        var net = (decimal)Math.Ceiling(palletValue * 1.25) + (decimal)Math.Ceiling(expenses);
        var required = beforeDiscount ? decimal.Ceiling(net * 10 / 9) : net;
        if (required > int.MaxValue) throw new InvalidOperationException("Стоимость груза превышает допустимую оплату заказа");
        return Math.Max(price, (int)required);
    }

    public static bool InitiallyAvailable(VoyageDestination node) => node.Id != VoyageRouteModel.Home && node.InitiallyKnown;

    public static string Specialization(VoyageDestination node) => node.Id switch
    {
        "helios" => "food", "nereid" => "medical", "forge" => "engineering", "boreas" => "science",
        "centcomm" => "supplies", _ => node.MarketCategory
    };

    public static bool Accepts(VoyageDestination node, CargoBountyPrototype prototype)
    {
        if (!InitiallyAvailable(node)) return false;
        var category = Category(prototype) switch
        {
            "industrial" or "robotics" or "gases" => "engineering",
            "research" => "science", "agriculture" => "food", var value => value
        };
        return category != "illegal" && (Specialization(node) == "supplies" || Specialization(node) == category);
    }

    public static string Category(CargoBountyPrototype prototype)
    {
        if (prototype.VoyageCategory.Length > 0) return prototype.VoyageCategory;
        if (prototype.FoodProcurement || prototype.Description.ToString() == "cc-food-bounty-desc-generic") return "food";
        return prototype.VoyageAccount switch
        {
            SectorBankAccount.Medical => "medical",
            SectorBankAccount.Nfsd => "security",
            SectorBankAccount.BlackMarket => "illegal",
            _ => "industrial"
        };
    }

}
