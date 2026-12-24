using System;
using Content.Shared._DeepLagoon.Voyages;
using NUnit.Framework;

namespace Content.Tests.Client;

[TestFixture]
public sealed class VoyageNegotiationTests
{
    [TestCase(-100, 0)]
    [TestCase(0, .5)]
    [TestCase(100, 1)]
    [TestCase(-999, 0)]
    [TestCase(999, 1)]
    public void ReputationDeterminesTheChance(int reputation, double expected)
        => Assert.That(VoyageNegotiation.Chance(reputation), Is.EqualTo(expected));

    [Test]
    public void FailedHaggleCannotBeRerolledButCanBeAcceptedOrDiscounted()
    {
        var (failed, reputation) = VoyageNegotiation.Reply(new(), VoyageReply.Haggle, 10000, 0, .5);
        Assert.That(failed.Tried, Is.True);
        Assert.That(failed.Accepted, Is.False);
        Assert.That(failed.Price, Is.EqualTo(10000));
        Assert.That(reputation, Is.EqualTo(-5));
        var repeated = VoyageNegotiation.Reply(failed, VoyageReply.Haggle, 10000, reputation, 0);
        Assert.That(repeated, Is.EqualTo((failed, -5)));
        var accepted = VoyageNegotiation.Reply(failed, VoyageReply.Accept, 10000, reputation, 0);
        Assert.That(accepted.Deal.Price, Is.EqualTo(10000));
        Assert.That(accepted.Deal.Accepted, Is.True);
        Assert.That(accepted.Deal.Outcome, Is.EqualTo("accept-after-no"));
        var discounted = VoyageNegotiation.Reply(failed, VoyageReply.Discount, 10000, reputation, 0);
        Assert.That(discounted.Deal.Price, Is.EqualTo(9000));
        Assert.That(discounted.Deal.Outcome, Is.EqualTo("discount-after-no"));
        Assert.That(discounted.Reputation, Is.EqualTo(-5), "Promising a discount must not award reputation before delivery.");
        Assert.That(VoyageNegotiation.Reply(discounted.Deal, VoyageReply.Discount, 10000, -5, 0), Is.EqualTo(discounted));
    }

    [Test]
    public void SuccessfulHaggleLocksThePriceAndTheLowestReputationCannotWin()
    {
        var success = VoyageNegotiation.Reply(new(), VoyageReply.Haggle, 10000, 0, .4999);
        Assert.That(success.Deal.Price, Is.EqualTo(11000));
        Assert.That(success.Deal.Accepted, Is.True);
        Assert.That(success.Reputation, Is.Zero);
        Assert.That(VoyageNegotiation.Reply(success.Deal, VoyageReply.Haggle, 10000, 0, 0), Is.EqualTo(success));
        var failed = VoyageNegotiation.Reply(new(), VoyageReply.Haggle, 10000, -100, 0);
        Assert.That(failed.Deal.Accepted, Is.False);
        Assert.That(failed.Reputation, Is.EqualTo(-100));
    }

    [TestCase("Human/male/default|eyes=round", "Human/male/default|eyes=round|emotion=bored")]
    [TestCase("Moth/female/default|hair=ponytail|emotion=irritated", "Moth/female/default|hair=ponytail|emotion=bored")]
    public void TalkingOnlyChangesTheExpression(string original, string expected)
        => Assert.That(VoyageCustomers.WithEmotion(original, "bored"), Is.EqualTo(expected));
}
