using System;
using Content.Client._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class LagoonArcadeProtocolTests
{
    [TestCase("left")]
    [TestCase("leftup")]
    [TestCase("right")]
    [TestCase("rightup")]
    [TestCase("down")]
    [TestCase("downup")]
    [TestCase("rotate")]
    [TestCase("drop")]
    [TestCase("pause")]
    [TestCase("resume")]
    [TestCase("close")]
    public void InputIsBoundToCurrentRound(string action)
    {
        foreach (var round in new[] { 1, int.MaxValue })
        {
            var command = $"web-arcade.{round}.{action}";
            Assert.That(new CameraBridge().Enqueue(command), Is.True);
            Assert.That(LagoonBrowserCommands.TryReadArcade(command, out var input), Is.True);
            Assert.That(input.Round, Is.EqualTo(round));
            Assert.That(input.Action, Is.EqualTo(action));
        }
        Assert.That(new LagoonArcadeInput(0, action).IsValid, Is.EqualTo(action == "close"));
        Assert.That(new LagoonArcadeInput(-1, action).IsValid, Is.False);
    }

    [TestCase("web-arcade.0.resume")]
    [TestCase("web-arcade.01.left")]
    [TestCase("web-arcade.2.pause.")]
    [TestCase("web-arcade.-1.rotate")]
    [TestCase("web-arcade.1.start")]
    [TestCase("web-arcade.1.score")]
    [TestCase("web-arcade.1.left?score=123")]
    [TestCase("web-arcade.2147483648.close")]
    public void RejectsUnknownInput(string command) =>
        Assert.That(new CameraBridge().Enqueue(command), Is.False);

    [TestCase("""{"site":18,"request":3,"action":"submit","id":9,"text":"Pilot","units":920}""")]
    [TestCase("""{"site":18,"request":3,"action":"submit","id":9,"text":"Pilot","score":920}""")]
    [TestCase("""{"site":18,"request":3,"action":"submit","id":9,"text":"Pilot","uid":"someone"}""")]
    [TestCase("""{"site":18,"request":3,"action":"start","actor_name":"admin"}""")]
    [TestCase("""{"site":18,"request":3,"action":"board","before":1}""")]
    [TestCase("""{"site":18,"request":3,"action":"submit","id":0,"text":"Pilot"}""")]
    [TestCase("""{"site":18,"request":3,"action":"hide","id":2,"text":"reason","minutes":1}""")]
    [TestCase("""{"site":18,"request":3,"action":"ban","id":1,"minutes":-1,"text":"reason"}""")]
    public void RejectsClientChosenIdentityScoreAndBadActions(string json) =>
        Assert.Catch(() => SiteRequest.Parse(json));

    [Test]
    public void SeparatesControlFromPlayers()
    {
        Assert.That(new CameraBridge().Enqueue("web-arcade.0.close"), Is.True);
        Assert.That(SiteRequest.Parse("""{"site":18,"request":4,"action":"submit","id":9,"text":"Pilot"}""").Id, Is.EqualTo(9));
        Assert.That(SiteRequest.Parse("""{"site":18,"actor_name":"control","action":"scores"}""", true).Site, Is.EqualTo(18));
        Assert.Catch(() => SiteRequest.Parse("""{"site":18,"actor_name":"control","action":"start"}""", true));
        Assert.Catch(() => SiteRequest.Parse("""{"site":18,"action":"scores"}""", true));
    }
}
