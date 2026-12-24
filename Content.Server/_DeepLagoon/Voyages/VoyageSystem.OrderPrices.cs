using System.Linq;
using Content.Server.Cargo.Systems;
using Content.Server.Research.Disk;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Stacks;
using Content.Shared.Tag;
using Content.Shared.Whitelist;
using Content.Shared._DeepLagoon.Voyages;
using Robust.Shared.Prototypes;

namespace Content.Server._DeepLagoon.Voyages;

public sealed partial class VoyageSystem
{
    private readonly Dictionary<string, double> _orderAppraisals = new();

    private int AdvertisedReward(CargoBountyData data, CargoBountyPrototype prototype)
    {
        var price = VoyageOrderStories.Reward(data, prototype);
        if (prototype.VoyageRareTechnology) return price;
        if (!_orderAppraisals.TryGetValue(prototype.ID, out var value))
        {
            var pricing = EntityManager.System<PricingSystem>();
            value = 0;
            foreach (var entry in VoyageOrderPolicy.Entries(prototype))
            {
                var unit = 0d;
                foreach (var entity in _prototypes.EnumeratePrototypes<EntityPrototype>())
                {
                    if (entity.Abstract || entry.RequiredPrototype is { } required && entity.ID != required.Id ||
                        !PrototypeMatches(entity, entry.Whitelist) || entry.Blacklist is { } blacklist && PrototypeMatches(entity, blacklist)) continue;
                    if (entry.RequiredStack is { } stackId && (!entity.TryGetComponent<StackComponent>(out var s) || s.StackTypeId != stackId)) continue;
                    if (entry.MinimumResearchPoints > 0 && (!entity.TryGetComponent<ResearchDiskComponent>(out var disk) || disk.Points < entry.MinimumResearchPoints || disk.UnlockAllTech)) continue;
                    var estimate = pricing.GetPrototypePrice(entity.ID);
                    if (entity.TryGetComponent<StackComponent>(out var stack)) estimate /= Math.Max(1, stack.Count);
                    if (double.IsFinite(estimate)) unit = Math.Max(unit, estimate);
                }
                value += unit * entry.Amount;
            }
            _orderAppraisals[prototype.ID] = value;
        }
        return VoyageOrderPolicy.ProfitablePrice(price, value, 15000, beforeDiscount: true);
    }

    private static bool PrototypeMatches(EntityPrototype prototype, EntityWhitelist whitelist)
    {
        if (whitelist.Components != null)
            foreach (var component in whitelist.Components)
            {
                var match = prototype.Components.ContainsKey(component);
                if (match && !whitelist.RequireAll) return true;
                if (!match && whitelist.RequireAll) return false;
            }
        if (whitelist.Sizes != null && prototype.TryGetComponent<Content.Shared.Item.ItemComponent>(out var item) &&
            whitelist.Sizes.Contains(item.Size)) return true;
        if (whitelist.Tags != null)
        {
            prototype.TryGetComponent<TagComponent>(out var tags);
            foreach (var tag in whitelist.Tags)
            {
                var match = tags != null && Enumerable.Contains(tags.Tags, tag);
                if (match && !whitelist.RequireAll) return true;
                if (!match && whitelist.RequireAll) return false;
            }
        }
        return whitelist.RequireAll;
    }

    private Order PriceActualCargo(EntityUid console, Order order, double expenses,
        IReadOnlyDictionary<EntityUid, int>? reserved = null)
    {
        if (!_cargo.PlanVoyageCargo(console, order.Prototype, out var plan, reserved))
            throw new InvalidOperationException("На продающих поддонах недостаточно подходящего груза");
        if (order.Prototype.VoyageRareTechnology) return order;
        var price = VoyageOrderPolicy.ProfitablePrice(order.View.Reward, _cargo.AppraiseVoyageCargo(console, plan), expenses, beforeDiscount: false);
        return order with { View = order.View with { Reward = price }, Expenses = expenses };
    }
}
