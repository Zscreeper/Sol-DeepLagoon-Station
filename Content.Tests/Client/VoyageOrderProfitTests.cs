using System;
using System.Linq;
using Content.Shared._DeepLagoon.Voyages;
using NUnit.Framework;

namespace Content.Tests.Client;

[TestFixture]
public sealed class VoyageOrderProfitTests
{
    [TestCase("food")]
    [TestCase("medical")]
    [TestCase("industrial")]
    [TestCase("security")]
    [TestCase("materials")]
    [TestCase("research")]
    public void EverySpecializationHasSixStableNewStories(string category)
    {
        var proto = new Content.Shared.Cargo.Prototypes.CargoBountyPrototype { Reward = 10000, VoyageCategory = category };
        var stories = new System.Collections.Generic.HashSet<string>();
        for (var i = 1; i <= 256; i++)
        {
            var instance = Guid.Parse(i.ToString("x32"));
            var story = VoyageOrderStories.Select(proto, instance)!;
            Assert.That(VoyageOrderStories.Select(proto, instance), Is.EqualTo(story));
            stories.Add(story.Id);
        }
        Assert.That(stories, Has.Count.EqualTo(6));
    }

    [TestCase(0, 15000)]
    [TestCase(1, 15000)]
    [TestCase(12345.67, 25431)]
    [TestCase(200000, 90000)]
    public void FullCargoAndCrewCostAreCoveredEvenAfterDiscount(double value, double expenses)
    {
        var price = VoyageOrderPolicy.ProfitablePrice(20000, value, expenses, beforeDiscount: true);
        var discounted = VoyageNegotiation.Reply(new(), VoyageReply.Discount, price, 0, 0).Deal.Price;
        Assert.That(discounted - expenses, Is.GreaterThanOrEqualTo(Math.Ceiling(value * 1.25)));
        Assert.That(VoyageOrderPolicy.ProfitablePrice(price, value, expenses, true), Is.EqualTo(price));
    }

    [Test]
    public void ActualCargoCanRaiseFormerFixedMechPricesAndRejectUnrepresentableRewards()
    {
        Assert.That(VoyageOrderPolicy.ProfitablePrice(150000, 200000, 15000, false), Is.EqualTo(265000));
        Assert.Throws<InvalidOperationException>(() => VoyageOrderPolicy.ProfitablePrice(0, int.MaxValue, 0, false));
        Assert.Throws<InvalidOperationException>(() => VoyageOrderPolicy.ProfitablePrice(0, double.NaN, 0, false));
    }

    [Test]
    public void NewlySurveyedAndHomeNodesAreNeverEligible()
    {
        var map = new VoyageRouteModel();
        Assert.That(map.Systems.Count(VoyageOrderPolicy.InitiallyAvailable), Is.EqualTo(17));
        foreach (var node in map.Systems.Where(n => n.Id.StartsWith("sector-")))
            Assert.That(VoyageOrderPolicy.InitiallyAvailable(node with { Known = true }), Is.False);
        Assert.That(VoyageOrderPolicy.InitiallyAvailable(map.System(VoyageRouteModel.Home)), Is.False);
    }
}
