using System;
using System.IO;
using System.Linq;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class DeepTubeProtocolTests
{
    [TestCase(640, 360)]
    [TestCase(768, 768)]
    public void VideoCoverPreservesCameraFramesAndArtworkCredits(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        var credit = new ArtworkCredit(Guid.NewGuid(), new string('A', 64), "Sky", "Artist");
        var source = ArtworkCredits.Attach(stream.ToArray(), [credit]);
        var cover = DigitalCameraSystem.PrepareTubeCover(source);
        Assert.That(Image.Identify(cover).Size, Is.EqualTo(new Size(640, 360)));
        Assert.That(ArtworkCredits.Read(cover), Is.EqualTo(new[] { credit }));
        Assert.That(CameraMediaLimits.IsValidLength(false, cover.Length), Is.True);
        if (width == 640)
            Assert.That(cover, Is.EqualTo(source));
    }

    [TestCase(1, 0.5)]
    [TestCase(5101, 2550.5)]
    [TestCase(20000, 10000)]
    [TestCase(60000, 10000)]
    public void CountOnlyAfterThreshold(int length, double expected) =>
        Assert.That(DigitalCameraSystem.DeepTubeViewDelay(length).TotalMilliseconds, Is.EqualTo(expected));

    [Test]
    public void PublishedFrameOnlyBelongsToTubeEditor()
    {
        const string publish = """{"site":13,"action":"publish","request":1,"file":4,"title":"Video","cover":-2}""";
        Assert.That(SiteRequest.Parse(publish).Cover, Is.EqualTo(-2));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(publish.Replace("13", "12")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(publish.Replace("publish", "channel_save")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(publish.Replace("-2", "-3")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(publish.Replace("\"file\":4", "\"file\":-1")));
    }

    [Test]
    public void LimitBurstAndShareBandwidthWithSlowOrIdleReaders()
    {
        var budget = new DeepTubeBudget();
        var bytes = new int[DeepTubeBudget.Viewers];
        const int block = CameraMediaProtocol.BlockBytes;
        Assert.That(budget.TrySpend(1, 0), Is.False);
        for (var tick = 1; tick <= 60; tick++)
        {
            var start = budget.Begin(TimeSpan.FromSeconds(tick / 30d), 80, bytes.Length);
            var burst = 0;
            for (var i = 0; i < bytes.Length; i++)
            {
                var idx = (i + start) % bytes.Length;
                if (idx == 0 && tick % 25 != 0 || !budget.TrySpend(block, idx))
                    continue;
                bytes[idx] += block;
                burst += block;
            }
            Assert.That(burst, Is.LessThanOrEqualTo(DeepTubeBudget.MaxBurst));
        }
        Assert.That(bytes.Skip(1).Min(), Is.GreaterThanOrEqualTo(4 * block));
        Assert.That(bytes.Skip(1).Max() - bytes.Skip(1).Min(), Is.LessThanOrEqualTo(block));
        Assert.That(bytes.Sum(), Is.LessThanOrEqualTo(20_000_000));
        budget.Begin(TimeSpan.FromMinutes(1), 80, bytes.Length);
        Assert.That(budget.TrySpend(block + 1, 0), Is.False);
        for (var i = 0; i < DeepTubeBudget.MaxBurst / block; i++)
            Assert.That(budget.TrySpend(block, i), Is.True);
        Assert.That(budget.TrySpend(1, 0), Is.False);
        budget.Begin(TimeSpan.FromMinutes(2), 0, bytes.Length);
        Assert.That(budget.TrySpend(1, 0), Is.False);
        budget.Begin(TimeSpan.FromMinutes(3), 80, bytes.Length, catchingUp: true);
        Assert.That(budget.TrySpend(1, 0), Is.False);
        budget.Begin(TimeSpan.FromMinutes(3) + TimeSpan.FromMilliseconds(7), 80, bytes.Length);
        Assert.That(budget.TrySpend(block, 0), Is.True);
        Assert.That(budget.TrySpend(block, 1), Is.False);
    }

    [Test]
    public void AcceptIndependentEncoderSegmentsAndRejectTruncation()
    {
        var path = Environment.GetEnvironmentVariable("DEEPLAGOON_TUBE_SEGMENT");
        if (string.IsNullOrEmpty(path))
            Assert.Ignore("Set DEEPLAGOON_TUBE_SEGMENT to a 2-second WebM from the camera WebCodecs encoder.");
        var file = File.ReadAllBytes(path!);
        Assert.That(CameraMediaWebm.HasTubeProfile(file), Is.True);
        Assert.That(CameraMediaWebm.HasTubeProfile(file.AsSpan(0, file.Length - 1)), Is.False);
        file[0] = 0;
        Assert.That(CameraMediaWebm.HasTubeProfile(file), Is.False);
        Assert.That(CameraMediaWebm.HasTubeProfile(new byte[TubeSourceProtocol.MaxSegmentBytes + 1]), Is.False);
    }
}
