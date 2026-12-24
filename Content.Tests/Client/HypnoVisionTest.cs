using System;
using System.IO;
using Content.Client._DeepLagoon.LustWish;
using Content.Shared._DeepLagoon.LustWish;
using Robust.Shared.GameObjects;
using Moq;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.ContentPack;

namespace Content.Tests.Client;

[TestFixture]
public sealed class HypnoVisionTest
{
    [Test]
    public void RemovalFadesTheVisibleFrameWithoutStartingAnotherPhrase()
    {
        var playback = new HypnoVisionPlayback();
        var wearer = new EntityUid(1);
        var vision = new HypnoVisionComponent { Active = true, Suggestion = "test", Hue = HypnoHue.Pink };
        playback.Update(wearer, vision, 3f);
        var anchor = playback.Anchor;
        playback.Update(wearer, null, 2.5f);
        Assert.That(playback.Strength, Is.EqualTo(0.5f).Within(0.001f));
        Assert.That(playback.TextAlpha, Is.EqualTo(0.5f).Within(0.001f));
        Assert.That(playback.Anchor, Is.EqualTo(anchor));
        Assert.That(playback.Hue, Is.EqualTo(HypnoHue.Pink));
        playback.Update(wearer, null, 2.5f);
        Assert.That(playback.Strength, Is.Zero);
        Assert.That(playback.Text, Is.Empty);
        playback.Update(wearer, vision, 59f);
        playback.Update(wearer, null, 3f);
        Assert.That(playback.TextAlpha, Is.Zero);
        playback.Update(wearer, new HypnoVisionComponent(), 1f);
        Assert.That(playback.Strength, Is.EqualTo(1f));
        Assert.That(playback.Text, Is.Empty);
        Assert.That(playback.Hue, Is.EqualTo(HypnoHue.Violet));
        playback.Update(new EntityUid(2), null, 0.1f);
        Assert.That(playback.Strength, Is.Zero);
    }

    [Test]
    public void PhraseMovesOnlyBetweenReminders()
    {
        var playback = new HypnoVisionPlayback();
        var vision = new HypnoVisionComponent { Active = true, Suggestion = "test" };
        var wearer = new EntityUid(1);
        playback.Update(wearer, vision, 1f);
        for (var i = 0; i < 7; i++)
        {
            var anchor = playback.Anchor;
            Assert.That(Math.Abs(anchor.Y - 0.5f), Is.GreaterThan(0.14f));
            playback.Update(wearer, vision, 4f);
            Assert.That(playback.Anchor, Is.EqualTo(anchor));
            playback.Update(wearer, vision, 56f);
            Assert.That(playback.Anchor, Is.Not.EqualTo(anchor));
        }
    }

    [TestCase(0f, 0f)]
    [TestCase(0.625f, 0.5f)]
    [TestCase(3f, 1f)]
    [TestCase(5.375f, 0.5f)]
    [TestCase(6f, 0f)]
    [TestCase(59.99f, 0f)]
    [TestCase(60.625f, 0.5f)]
    [TestCase(123f, 1f)]
    public void PhraseFadesForSixSecondsEachMinute(float time, float expected)
    {
        Assert.That(HypnoVisionOverlay.PhraseAlpha(time), Is.EqualTo(expected).Within(0.001f));
    }

    [TestCase("hypno_lens_dye")]
    [TestCase("hypno_vision")]
    public void HypnoShaderParses(string name)
    {
        var path = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
            $"../../Resources/Textures/_DeepLagoon/Shaders/{name}.swsl"));
        var parser = typeof(ShaderPrototype).Assembly.GetType("Robust.Client.Graphics.ShaderParser", true)!;
        var parse = parser.GetMethod("Parse", new[] { typeof(string), typeof(IResourceManager) })!;
        Assert.That(parse.Invoke(null, new object[] { File.ReadAllText(path), new Mock<IResourceManager>().Object }), Is.Not.Null);
    }
}
