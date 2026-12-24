using Content.Shared.Cargo;
using Content.Shared.Cargo.Prototypes;

namespace Content.Shared._DeepLagoon.Voyages;

public sealed record VoyageOrderStory(string Id, int PricePercent, string Category);

/// <summary>One stable story and base price across the terminal, manifest and voyage board.</summary>
public static class VoyageOrderStories
{
    private static readonly string[] CookingStories = ["food-community", "food-shift", "food-evacuation"];
    private static readonly Dictionary<string, VoyageOrderStory> Catalog = new()
    {
        ["sword-garland"] = new("sword-garland", 50, "security"),
        ["sword-combat"] = new("sword-combat", 150, "security"),
        ["mech-loader"] = new("mech-loader", 100, "industrial"),
        ["mech-peace"] = new("mech-peace", 150, "security"),
        ["armor-reception"] = new("armor-reception", 50, "security"),
        ["armor-return"] = new("armor-return", 150, "security"),
        ["medical-training"] = new("medical-training", 50, "medical"),
        ["medical-reserve"] = new("medical-reserve", 100, "medical"),
        ["medical-emergency"] = new("medical-emergency", 150, "medical"),
        ["engineering-hobby"] = new("engineering-hobby", 50, "industrial"),
        ["engineering-service"] = new("engineering-service", 100, "industrial"),
        ["engineering-outage"] = new("engineering-outage", 150, "industrial"),
        ["gas-training"] = new("gas-training", 50, "gases"),
        ["gas-reserve"] = new("gas-reserve", 100, "gases"),
        ["gas-leak"] = new("gas-leak", 150, "gases"),
        ["robotics-club"] = new("robotics-club", 50, "robotics"),
        ["robotics-service"] = new("robotics-service", 100, "robotics"),
        ["robotics-rescue"] = new("robotics-rescue", 150, "robotics"),
        ["materials-decoration"] = new("materials-decoration", 50, "materials"),
        ["materials-workshop"] = new("materials-workshop", 100, "materials"),
        ["materials-breach"] = new("materials-breach", 150, "materials"),
        ["food-community"] = new("food-community", 50, "food"),
        ["food-shift"] = new("food-shift", 100, "food"),
        ["food-evacuation"] = new("food-evacuation", 150, "food")
    };

    static VoyageOrderStories()
    {
        foreach (var category in new[] { "food", "medical", "industrial", "security", "materials", "research" })
            for (var i = 1; i <= 6; i++)
            {
                var id = "port-" + category + "-" + i;
                Catalog[id] = new(id, 100, category);
            }
    }

    public static VoyageOrderStory? Select(CargoBountyPrototype prototype, Guid instance)
    {
        var stories = prototype.Stories;
        if (stories.Length == 0 && prototype.Description.ToString() == "cc-food-bounty-desc-generic") stories = CookingStories;
        if (instance == Guid.Empty || prototype.RewardProto.Id != "SpaceCash") return null;
        var category = VoyageOrderPolicy.Category(prototype) switch
        {
            "science" => "research", "engineering" or "robotics" or "gases" => "industrial",
            "agriculture" => "food", var value => value
        };
        var extra = prototype.Stories.Length != 1 && Catalog.ContainsKey("port-" + category + "-1") ? 6 : 0;
        if (stories.Length + extra == 0) return null;
        var index = VoyageCustomers.StableHash("story:" + instance.ToString("N")) % (uint)(stories.Length + extra);
        return index < stories.Length ? Catalog.GetValueOrDefault(stories[index]) : Catalog["port-" + category + "-" + (index - stories.Length + 1)];
    }

    public static int Reward(CargoBountyPrototype prototype, int fundedReward, Guid instance)
        => fundedReward >= 0 ? fundedReward : VoyageOrderPolicy.Price(prototype, ScaleBaseReward(prototype, instance, prototype.Reward));

    /// <summary>Apply the story before reserving a meal budget, never to an existing reservation.</summary>
    public static long ScaleBaseReward(CargoBountyPrototype prototype, Guid instance, long baseReward)
        => baseReward > 0 && Select(prototype, instance) is { } story
            ? (long)Math.Clamp((decimal)baseReward * story.PricePercent / 100, 1, long.MaxValue) : baseReward;

    public static int Reward(CargoBountyData data, CargoBountyPrototype prototype)
        => Math.Max(data.VoyageReward, Reward(prototype, data.FundedReward, data.Instance));
}
