using System.Numerics;
using Content.Client._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class CameraCaptionTests
{
    [Test]
    public void MovementZoomAndDroppedSourcesAreFrameLocal()
    {
        var captions = new CameraCaptions();
        captions.Add(new NetEntity(7), 100, "Это снова я.", false, _ => 8);
        captions.Project(99, 1, _ => new Vector2(220, 180));
        Assert.That(captions.Visible, Is.Empty);
        captions.Project(100, 1, _ => new Vector2(220, 180));
        var snapshot = captions.Snapshot();
        var box = captions.Visible[0].Box;
        Assert.That(box.Center.X, Is.EqualTo(220));
        captions.Project(300, 2, _ => new Vector2(360, 180));
        Assert.That(captions.Visible[0].Box.Center.X, Is.EqualTo(360));
        Assert.That(captions.Visible[0].Box.Bottom, Is.LessThan(box.Bottom));
        Assert.That(snapshot[0].ToString(), Does.Contain("\"x\":165,"));
        captions.Project(500, 1, _ => null);
        Assert.That(captions.Visible, Is.Empty);
        captions.Project(550, 1, _ => new Vector2(-1, 150));
        Assert.That(captions.Visible, Is.Empty);
        captions.Project(580, 1, _ => new Vector2(10, 170));
        Assert.That(captions.Visible.Count, Is.EqualTo(1));
        captions.Project(2600, 1, _ => new Vector2(100, 170));
        Assert.That(captions.Active, Is.False);
        Assert.That(captions.Visible, Is.Empty);
    }

    [Test]
    public void LatestWordsTakePriorityEvenWhenSpeakersOverlap()
    {
        var captions = new CameraCaptions();
        for (var i = 1; i <= 30; i++)
            captions.Add(new NetEntity(i % 2 + 1), i, i.ToString(), i == 30, _ => 8);
        captions.Project(100, 1, _ => new Vector2(160, 200));
        Assert.That(captions.Visible[0].Lines[0], Is.EqualTo("30"));
        Assert.That(captions.Visible[0].Emote, Is.True);
        Assert.That(captions.Visible.Count, Is.GreaterThan(1));
        for (var i = 1; i < captions.Visible.Count; i++)
            Assert.That(captions.Visible[i].Box.Bottom, Is.LessThan(captions.Visible[i - 1].Box.Top));
        captions.Project(300, 1, _ => new Vector2(638, 10));
        Assert.That(captions.Visible.Count, Is.EqualTo(1));
        Assert.That(captions.Visible[0].Box.Right, Is.LessThan(640));
        captions.Clear();
        Assert.That(captions.Snapshot(), Is.Empty);
    }
}
