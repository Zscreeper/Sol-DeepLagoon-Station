using Content.Server.Atmos.EntitySystems;
using Content.Server.Cargo.Components;
using Content.Server.Storage.Components;
using Content.Shared.Armor;
using Content.Shared.Atmos.Components;
using Content.Shared.Containers;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Power.Components;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Prototypes;
using static Content.Shared.Storage.EntitySpawnCollection;

namespace Content.Server.Cargo.Systems;

public sealed partial class PricingSystem
{
    public double GetPrototypePrice(EntProtoId id) => GetSpawnedPrototypePrice(id, new PrototypeAppraisal());
    /// <summary>
    /// Expected value of unopened packages. Never initializes entities or runs their map-init side effects.
    /// Memoization is local to this appraisal, so prototype reloads and expedition restrictions cannot leave stale prices.
    /// </summary>
    internal double GetSpawnItemsPrice(EntityUid source, List<EntitySpawnEntry> items)
    {
        var loot = EntityManager.System<Content.Server._DeepLagoon.Salvage.ExpeditionLootSystem>();
        return GetSpawnEntriesPrice(items, new PrototypeAppraisal(), id => loot.ResolvePrototype(source, id));
    }

    private sealed class PrototypeAppraisal
    {
        public readonly Dictionary<EntProtoId, double> Prices = new();
        public readonly HashSet<EntProtoId> Visiting = new();
    }

    private double GetSpawnEntriesPrice(List<EntitySpawnEntry> items, PrototypeAppraisal appraisal,
        Func<EntProtoId, EntProtoId>? resolve = null)
    {
        var ungrouped = CollectOrGroups(items, out var groups);
        var price = 0.0;
        foreach (var entry in ungrouped)
            price += GetEntryPrice(entry, entry.SpawnProbability);

        foreach (var group in groups)
        {
            if (group.CumulativeProbability <= 0)
                continue;
            foreach (var entry in group.Entries)
                price += GetEntryPrice(entry, entry.SpawnProbability / group.CumulativeProbability);
        }
        return price;

        double GetEntryPrice(EntitySpawnEntry entry, double probability)
        {
            if (entry.PrototypeId is not { } id || probability <= 0)
                return 0;
            return GetSpawnedPrototypePrice(resolve?.Invoke(id) ?? id, appraisal)
                   * probability * entry.GetAmount(getAverage: true);
        }
    }

    private double GetSpawnedPrototypePrice(EntProtoId id, PrototypeAppraisal appraisal)
    {
        if (appraisal.Prices.TryGetValue(id, out var cached))
            return cached;
        if (!appraisal.Visiting.Add(id))
            throw new InvalidOperationException($"Recursive package contents in {id}");
        try
        {
            var prototype = _prototypeManager.Index(id);
            double price;
            if (prototype.TryComp<SpawnItemsOnUseComponent>(out var package, Factory))
                price = GetSpawnEntriesPrice(package.Items, appraisal);
            else
            {
                price = GetEstimatedPrice(prototype);
                if (prototype.TryComp<BatteryComponent>(out var battery, Factory))
                    price += battery.CurrentCharge * battery.PricePerJoule;
                if (prototype.TryComp<ArmorComponent>(out var armor, Factory))
                {
                    foreach (var (type, coefficient) in armor.Modifiers.Coefficients)
                        price += armor.PriceMultiplier * _prototypeManager.Index<DamageTypePrototype>(type).ArmorPriceCoefficient * 100 * (1 - coefficient);
                    foreach (var (type, reduction) in armor.Modifiers.FlatReduction)
                        price += armor.PriceMultiplier * _prototypeManager.Index<DamageTypePrototype>(type).ArmorPriceFlat * reduction;
                }
                if (prototype.TryComp<GasTankComponent>(out var tank, Factory))
                    price += EntityManager.System<AtmosphereSystem>().GetPrice(tank.Air);
                if (prototype.TryComp<BallisticAmmoProviderComponent>(out var ammo, Factory)
                    && ammo.Proto is { } ammoId && !ammo.InfiniteUnspawned
                    && !prototype.TryComp<CraftedPriceComponent>(out _, Factory))
                {
                    // This provider fills its unspawned count to capacity on map initialization.
                    price += GetEstimatedPrice(_prototypeManager.Index(ammoId)) * ammo.Capacity;
                }

                price = LimitPrice(price);
                if (prototype.TryComp<StorageFillComponent>(out var storage, Factory))
                    price += GetSpawnEntriesPrice(storage.Contents, appraisal);
                if (prototype.TryComp<ContainerFillComponent>(out var containers, Factory))
                {
                    foreach (var contents in containers.Containers.Values)
                    foreach (var content in contents)
                        price += GetSpawnedPrototypePrice(content, appraisal);
                }
                if (prototype.TryComp<ItemSlotsComponent>(out var slots, Factory))
                {
                    foreach (var slot in slots.Slots.Values)
                    {
                        if (slot.StartingItem is { } content)
                            price += GetSpawnedPrototypePrice(content, appraisal);
                    }
                }
            }
            price = prototype.TryComp<SpawnItemsOnUseComponent>(out _, Factory) ? LimitPrice(price) : price;
            appraisal.Prices.Add(id, price);
            return price;

            double LimitPrice(double value)
            {
                if (!prototype.TryComp<CraftedPriceComponent>(out var crafted, Factory))
                    return value;
                var count = prototype.TryComp<StackComponent>(out var stack, Factory) ? stack.Count : 1;
                return Math.Min(value, crafted.UnitLimit * count);
            }
        }
        finally
        {
            appraisal.Visiting.Remove(id);
        }
    }
}
