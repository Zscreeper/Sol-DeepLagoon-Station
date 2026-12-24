using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.DigitalCamera;
using Moq;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class CameraMediaTests
{
    [Test]
    public void VideoSaveFailureRecordsProgressAndOnlyTheFirstCause()
    {
        var clock = new Mock<IGameTiming>();
        var now = TimeSpan.Zero;
        clock.SetupGet(t => t.RealTime).Returns(() => now);
        var lines = new List<string>();
        var trace = new VideoSaveTrace(clock.Object, lines.Add, 37, "operator", new EntityUid(11),
            new EntityUid(22), new EntityUid(33));
        now = TimeSpan.FromSeconds(60);
        trace.BeginUpload(60000);
        now += TimeSpan.FromSeconds(1);
        trace.Received(65536, 200000);
        now += TimeSpan.FromSeconds(20);
        trace.Fail("idle_timeout");
        trace.ClientFailed(CameraClientFailure.WriteFailed);
        trace.Fail("upload_failed");
        var line = lines.Single();
        foreach (var field in new[] { "player=operator", "actor=11", "camera=22", "tripod=33", "operation=37",
                     "stage=transfer", "source=server", "reason=idle_timeout", "duration_ms=60000", "elapsed_ms=81000",
                     "upload_ms=21000", "idle_ms=20000", "received_bytes=65536", "expected_bytes=200000" })
            Assert.That(line, Does.Contain(field));
    }

    [TestCase(CameraClientFailure.NoFrame, "NoFrame")]
    [TestCase((CameraClientFailure) 255, "Unspecified")]
    public void VideoClientErrorIsAttributedAndBounded(CameraClientFailure code, string expected)
    {
        var lines = new List<string>();
        var trace = new VideoSaveTrace(Mock.Of<IGameTiming>(), lines.Add, 38, "operator", new EntityUid(11), new EntityUid(22));
        trace.ClientFailed(code);
        Assert.That(lines.Single(), Does.Contain($"stage=recording source=client reason={expected} "));
        Assert.That(lines.Single(), Does.Contain("tripod=none"));
    }

    [TestCase(false, 512 * 1024)]
    [TestCase(true, 8 * 1024 * 1024)]
    public void MediaLengthIsBoundedByFormat(bool video, int limit)
    {
        Assert.That(CameraMediaLimits.IsValidLength(video, limit), Is.True);
        Assert.That(CameraMediaLimits.IsValidLength(video, limit + 1), Is.False);
        Assert.That(CameraMediaLimits.IsValidLength(video, 0), Is.False);
    }

    [Test]
    public async Task WireBlockChecksLengthAndOffsets()
    {
        using var stream = new MemoryStream();
        const int id = 33;
        const int offset = CameraMediaProtocol.BlockBytes;
        var data = new byte[CameraMediaProtocol.BlockBytes];
        data[^1] = 45;
        await CameraMediaProtocol.WriteBlock(stream, id, offset, data, CancellationToken.None);
        stream.Position = 0;
        var block = await CameraMediaProtocol.ReadBlock(stream);
        Assert.That(block?.Id, Is.EqualTo(id));
        Assert.That(block?.Offset, Is.EqualTo(offset));
        Assert.That(block!.Value.Data.Span[^1], Is.EqualTo(45));
        Assert.That(CameraMediaProtocol.BlockLength(offset + 17, offset), Is.EqualTo(17));
        Assert.That(CameraMediaProtocol.BlockLength(offset + 17, offset - 1), Is.Zero);
        Assert.That(CameraMediaProtocol.BlockLength(offset + 17, -1), Is.Zero);
        stream.WriteByte(0);
        stream.Position = 0;
        Assert.ThrowsAsync<InvalidDataException>(async () => { await CameraMediaProtocol.ReadBlock(stream); });
    }

    [Test]
    public async Task TubeUploadDrainsAnOldGenerationAndCannotPublishIt()
    {
        using var stream = new MemoryStream();
        var payload = new byte[TubeSourceProtocol.MaxSegmentBytes];
        payload[^1] = 45;
        await CameraMediaProtocol.WriteBlock(stream, 7, payload.Length, payload, CancellationToken.None);

        stream.Position = 0;
        Assert.That(await DigitalCameraSystem.ReadTubeSegment(stream, 8), Is.Null);
        Assert.That(stream.Position, Is.EqualTo(stream.Length));

        stream.Position = 0;
        Assert.That(await DigitalCameraSystem.ReadTubeSegment(stream, 7), Is.EqualTo(payload));
    }

    [Test]
    public async Task TubeUploadRejectsOversizeAndTrailingBytes()
    {
        using var stream = new MemoryStream();
        await CameraMediaProtocol.WriteBlock(stream, 7, TubeSourceProtocol.MaxSegmentBytes + 1,
            ReadOnlyMemory<byte>.Empty, CancellationToken.None);
        stream.Position = 0;
        Assert.ThrowsAsync<InvalidDataException>(async () => { await DigitalCameraSystem.ReadTubeSegment(stream, 7); });

        stream.SetLength(0);
        await CameraMediaProtocol.WriteBlock(stream, 7, 1, new byte[] { 1, 2 }, CancellationToken.None);
        stream.Position = 0;
        Assert.ThrowsAsync<InvalidDataException>(async () => { await DigitalCameraSystem.ReadTubeSegment(stream, 7); });
    }

    [Test]
    public void PhotoUsesExactDimensionsAndDropsMetadata()
    {
        using var photo = new Image<Rgba32>(CameraMediaLimits.Width, CameraMediaLimits.Height);
        photo.Metadata.ExifProfile = new ExifProfile();
        photo.Metadata.ExifProfile.SetValue(ExifTag.Artist, "camera-test-privacy");
        using var imageBytes = new MemoryStream();
        photo.SaveAsJpeg(imageBytes);
        Assert.That(CameraMediaValidation.TryValidate(false, 0, imageBytes.ToArray(), out var clean), Is.True);
        using var result = Image.Load(clean!);
        Assert.That(result.Width, Is.EqualTo(CameraMediaLimits.Width));
        Assert.That(result.Height, Is.EqualTo(CameraMediaLimits.Height));
        Assert.That(result.Metadata.ExifProfile, Is.Null);

        using var wrong = new Image<Rgba32>(CameraMediaLimits.Width + 1, CameraMediaLimits.Height);
        imageBytes.SetLength(0);
        wrong.SaveAsJpeg(imageBytes);
        Assert.That(CameraMediaValidation.TryValidate(false, 0, imageBytes.ToArray(), out _), Is.False);

        imageBytes.SetLength(0);
        photo.SaveAsPng(imageBytes);
        Assert.That(CameraMediaValidation.TryValidate(false, 0, imageBytes.ToArray(), out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(false, 0, [0xff, 0xd8, 0xff], out _), Is.False);
    }

    [Test]
    public void WebmRequiresVideoAudioAndBoundedTimestamps()
    {
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, Webm(), out _), Is.True);
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, Webm(unknownSizes: true), out _), Is.True);
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, Webm(codec: "V_VP9"), out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, Webm(audio: false), out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, Webm(timestamp: 9000), out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(true, 60_000, Webm(timestamp: 59_980), out _), Is.True);
        Assert.That(CameraMediaValidation.TryValidate(true, 60_000, Webm(timestamp: 59_981), out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, Webm(wrongWidth: true), out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, Webm()[..^1], out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(true, 1000, [0x1a, 0x45, 0xdf, 0xa3], out _), Is.False);
    }

    [Test]
    public void SignedWebViewRecorderOutput()
    {
        var path = Environment.GetEnvironmentVariable("DEEPLAGOON_CAMERA_WEBM_FIXTURE");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            Assert.Ignore("Set DEEPLAGOON_CAMERA_WEBM_FIXTURE to the local official-camera-sample.webm.");

        Assert.That(CameraMediaValidation.TryValidate(true, DigitalCameraLimits.MaxDurationMs, File.ReadAllBytes(path!), out _), Is.True);
    }

    public static byte[] Webm(
        bool unknownSizes = false,
        string codec = "V_VP8",
        bool audio = true,
        ushort timestamp = 0,
        bool wrongWidth = false)
    {
        var header = Element([0x1a, 0x45, 0xdf, 0xa3], Element([0x42, 0x82], "webm"u8.ToArray()));
        var segment = new byte[] { 0x18, 0x53, 0x80, 0x67 };
        var cluster = new byte[] { 0x1f, 0x43, 0xb6, 0x75 };
        var videoTrack = Element([0xae],
            Element([0xd7], [1]),
            Element([0x83], [1]),
            Element([0x86], Encoding.ASCII.GetBytes(codec)),
            Element([0xe0], Element([0xb0], [2, 128]), Element([0xba], [1, 104])));
        var opusHead = "OpusHead"u8.ToArray().Concat(new byte[] { 1, 1, 0, 0, 0x80, 0xbb, 0, 0, 0, 0, 0 }).ToArray();
        var audioTrack = Element([0xae],
            Element([0xd7], [2]),
            Element([0x83], [2]),
            Element([0x86], "A_OPUS"u8.ToArray()),
            Element([0x63, 0xa2], opusHead),
            Element([0xe1], Element([0xb5], [0x47, 0x3b, 0x80, 0])));
        var contents = new[]
        {
            Element([0x15, 0x49, 0xa9, 0x66]),
            Element([0x16, 0x54, 0xae, 0x6b], videoTrack, audio ? audioTrack : []),
            ElementWithSize(cluster, unknownSizes,
                Element([0xe7], [(byte) (timestamp >> 8), (byte) timestamp]),
                Element([0xa3], [0x81, 0, 0, 0x80, 0x30, 0, 0, 0x9d, 1, 0x2a, (byte) (wrongWidth ? 129 : 128), 2, 104, 1, 0]),
                Element([0xa3], [0x82, 0, 0, 0x80, 0xf8, 0xff])),
        };
        return header.Concat(ElementWithSize(segment, unknownSizes, contents)).ToArray();
    }

    private static byte[] Element(byte[] id, params byte[][] payload) => ElementWithSize(id, false, payload);

    private static byte[] ElementWithSize(byte[] id, bool unknown, params byte[][] payload)
    {
        var length = payload.Sum(bytes => bytes.Length);
        var size = unknown
            ? new byte[] { 0xff }
            : length < 127 ? new[] { (byte) (0x80 | length) } : new[] { (byte) (0x40 | (length >> 8)), (byte) length };
        return id.Concat(size).Concat(payload.SelectMany(bytes => bytes)).ToArray();
    }
}
