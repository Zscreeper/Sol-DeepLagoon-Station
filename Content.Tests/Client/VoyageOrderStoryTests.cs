using System;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Prototypes;
using Content.Shared._DeepLagoon.Voyages;
using NUnit.Framework;

namespace Content.Tests.Client;

[TestFixture]
public sealed class VoyageOrderStoryTests
{
    [Test]
    public void ExistingCookingOrdersReceiveAllFoodStoriesWithoutReplacingOtherAuthoredOrders()
    {
        var proto = new CargoBountyPrototype { Reward = 2500, Description = "cc-food-bounty-desc-generic" };
        var stories = new System.Collections.Generic.HashSet<string>();
        for (var i = 1; i <= 128; i++)
        {
            var instance = Guid.Parse(i.ToString("x32"));
            stories.Add(VoyageOrderStories.Select(proto, instance)!.Id);
            Assert.That(VoyageOrderStories.Reward(proto, 4500, instance), Is.EqualTo(4500));
        }
        Assert.That(stories, Is.SupersetOf(new[] { "food-community", "food-shift", "food-evacuation" }));
        Assert.That(stories.Count, Is.EqualTo(9));
        proto.Description = "authored-order";
        Assert.That(VoyageOrderStories.Select(proto, Guid.NewGuid())!.Category, Is.EqualTo("industrial"));
        Assert.That(VoyageOrderStories.Reward(proto, -1, Guid.NewGuid()), Is.EqualTo(22500));
    }
    [TestCase("sword-garland", 17500)]
    [TestCase("sword-combat", 52500)]
    [TestCase("mech-loader", 35000)]
    [TestCase("mech-peace", 52500)]
    [TestCase("armor-reception", 17500)]
    [TestCase("armor-return", 52500)]
    [TestCase("medical-training", 17500)]
    [TestCase("medical-reserve", 35000)]
    [TestCase("medical-emergency", 52500)]
    [TestCase("engineering-hobby", 17500)]
    [TestCase("engineering-service", 35000)]
    [TestCase("engineering-outage", 52500)]
    [TestCase("gas-training", 17500)]
    [TestCase("gas-reserve", 35000)]
    [TestCase("gas-leak", 52500)]
    [TestCase("robotics-club", 17500)]
    [TestCase("robotics-service", 35000)]
    [TestCase("robotics-rescue", 52500)]
    [TestCase("materials-decoration", 17500)]
    [TestCase("materials-workshop", 35000)]
    [TestCase("materials-breach", 52500)]
    [TestCase("food-community", 17500)]
    [TestCase("food-shift", 35000)]
    [TestCase("food-evacuation", 52500)]
    public void StoryPricePrecedesNegotiationAndReservedRewardsAreNotMultipliedAgain(string story, int expected)
    {
        var proto = new CargoBountyPrototype { Reward = 35000, Stories = [story] };
        var instance = Guid.NewGuid();
        expected += 20000;
        Assert.That(VoyageOrderStories.Reward(proto, -1, instance), Is.EqualTo(expected));
        Assert.That(VoyageOrderStories.Reward(proto, expected, instance), Is.EqualTo(expected));
        var discounted = VoyageNegotiation.Reply(new(), VoyageReply.Discount, expected, 0, 0);
        Assert.That(discounted.Deal.Price, Is.EqualTo(expected * 9 / 10));
        Assert.That(VoyageOrderStories.Reward(proto, discounted.Deal.Price, instance), Is.EqualTo(discounted.Deal.Price));
    }

    [Test]
    public void InstanceRetainsItsStoryInHistoryAndBothSwordStoriesOccur()
    {
        var proto = new CargoBountyPrototype { Reward = 35000, Stories = ["sword-garland", "sword-combat"] };
        var stories = new System.Collections.Generic.HashSet<string>();
        for (var i = 0; i < 128; i++)
        {
            var data = new CargoBountyData { Id = "test-" + i };
            var history = new CargoBountyHistoryData(data, CargoBountyHistoryData.BountyResult.Completed, TimeSpan.Zero, null);
            var story = VoyageOrderStories.Select(proto, data.Instance)!;
            Assert.That(VoyageOrderStories.Select(proto, history.Instance), Is.EqualTo(story));
            stories.Add(story.Id);
        }
        Assert.That(stories, Is.SupersetOf(new[] { "sword-garland", "sword-combat" }));
        proto.FoodProcurement = true;
        proto.Stories = ["food-community"];
        Assert.That(VoyageOrderStories.ScaleBaseReward(proto, Guid.NewGuid(), 6000), Is.EqualTo(3000));
        Assert.That(VoyageOrderStories.Reward(proto, 3000, Guid.NewGuid()), Is.EqualTo(3000), "A meal reservation must not receive the story multiplier a second time.");
        Assert.That(VoyageOrderStories.ScaleBaseReward(proto, Guid.NewGuid(), 0), Is.Zero, "Disabling meal payments cannot mint a minimum reward.");
    }
}
