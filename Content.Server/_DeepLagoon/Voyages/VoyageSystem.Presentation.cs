using Content.Shared.Cargo.Prototypes;
using Content.Shared._NF.Bank.Components;
using Content.Shared._DeepLagoon.Voyages;

namespace Content.Server._DeepLagoon.Voyages;

public sealed partial class VoyageSystem
{
    private (string Title, string Summary, string Description, string Category) OrderPresentation(
        CargoBountyPrototype prototype, SectorBankAccount payer, string buyer, string system, string orderId, Guid instance)
    {
        if (VoyageOrderStories.Select(prototype, instance) is { } story)
        {
            var prefix = "dl-voyage-story-" + story.Id;
            return (Loc.GetString(prefix + "-title"), Loc.GetString(prefix + "-summary"), Loc.GetString(prefix + "-description"),
                Loc.GetString("dl-voyage-order-" + story.Category + "-category"));
        }
        var descriptionId = prototype.Description.ToString();
        var food = prototype.FoodProcurement || descriptionId == "cc-food-bounty-desc-generic";
        var demand = food ? "food" : VoyageOrderPolicy.Category(prototype);
        var category = demand is "food" or "medical" or "industrial" or "security" ? demand : "supplies";
        var description = descriptionId.Length > 0 && Loc.TryGetString(descriptionId, out var translated) ? translated?.Trim() ?? "" : "";
        var generic = description.Length == 0 || descriptionId is "cc-food-bounty-desc-generic" or "mmc-bounty-desc-generic"
            or "ussp-bounty-desc-generic" or "pirate-bounty-description-generic";
        var title = Loc.GetString("dl-voyage-order-" + category + "-title");
        string summary;
        if (generic)
        {
            // A stable variant for this order, independent of polling and process restarts.
            var hash = 17u;
            foreach (var character in orderId) hash = unchecked(hash * 31 + character);
            var variant = hash % 3 + 1;
            var prefix = "dl-voyage-order-" + category + "-" + variant;
            summary = Loc.GetString(prefix + "-summary", ("buyer", buyer), ("system", system));
            description = Loc.GetString(prefix + "-description", ("buyer", buyer), ("system", system));
        }
        else
        {
            // Preserve authored requirements; the card only abbreviates their presentation.
            summary = description;
            if (summary.Length > 180)
            {
                var end = summary.LastIndexOf(' ', 179);
                summary = summary[..(end > 0 ? end : 180)].TrimEnd() + "…";
            }
        }
        var label = Loc.TryGetString("dl-voyage-order-" + demand + "-category", out var demandLabel)
            ? demandLabel! : Loc.GetString("dl-voyage-order-" + category + "-category");
        return (title, summary, description, label);
    }
}
