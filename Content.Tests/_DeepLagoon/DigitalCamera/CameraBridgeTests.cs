using System;
using System.IO;
using System.Numerics;
using Content.Client._DeepLagoon.DigitalCamera;
using Content.Shared.Input;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class CameraBridgeTests
{
    [TestCase("cancel-no-frame", CameraClientFailure.NoFrame)]
    [TestCase("cancel-too-large", CameraClientFailure.VideoTooLarge)]
    [TestCase("cancel-overloaded", CameraClientFailure.EncoderOverloaded)]
    [TestCase("cancel-bridge", CameraClientFailure.BridgeTransfer)]
    [TestCase("cancel-arbitrary", CameraClientFailure.Unspecified)]
    public void OnlyKnownCodecErrorsAreReported(string command, CameraClientFailure expected)
        => Assert.That(CameraBridge.FailureCode(command), Is.EqualTo(expected));

    [Test]
    public void TwinkerPhotoIsOneShotAndSeparateFromPlayback()
    {
        var bridge = new CameraBridge();
        var url = CameraBridge.Root + "site-image?id=12";
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, url), Is.True);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, "https://example.invalid", url), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", true, false, CameraBridge.Origin, url), Is.False);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "twinker.js"), Is.True);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "twinker.css"), Is.True);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "appearance.js"), Is.True);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "appearance.css"), Is.True);
        bridge.SetPlayback(12, [99]);
        bridge.SetSitePhoto(12, [42]);
        Assert.That(bridge.TakeSitePhoto(11), Is.Null);
        Assert.That(bridge.TakeSitePhoto(12), Is.EqualTo(new byte[] { 42 }));
        Assert.That(bridge.TakeSitePhoto(12), Is.Null);
        Assert.That(bridge.TakePlayback(12), Is.EqualTo(new byte[] { 99 }));
        bridge.SetSitePhoto(13, [1]);
        bridge.Close();
        Assert.That(bridge.TakeSitePhoto(13), Is.Null);
    }

    [Test]
    public void GuestDocumentsUseOneShotDataOnlyAndCannotNavigateOrAliasPhotos()
    {
        var bridge = new CameraBridge();
        var url = CameraBridge.Root + "guest-data?id=9";
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, url), Is.True);
        Assert.That(CameraBridge.IsLocalRequest("GET", true, false, CameraBridge.Origin, url), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, "https://example.invalid", url), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, true, CameraBridge.Origin, url), Is.False);
        Assert.That(CameraBridge.IsStatic(url), Is.False);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "guest-worker.js"), Is.True);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "guest-worker.js?x"), Is.False);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "guest-runtime.js"), Is.True);
        bridge.SetSitePhoto(9, [60, 62], true);
        Assert.That(bridge.TakeSitePhoto(9), Is.Null);
        Assert.That(bridge.TakeSitePhoto(10, true), Is.Null);
        Assert.That(bridge.TakeSitePhoto(9, true), Is.EqualTo(new byte[] { 60, 62 }));
        Assert.That(bridge.TakeSitePhoto(9, true), Is.Null);
        bridge.SetSitePhoto(9, [1]);
        Assert.That(bridge.TakeSitePhoto(9, true), Is.Null);
        bridge.Close();
        Assert.That(bridge.TakeSitePhoto(9), Is.Null);
    }

    [Test]
    public void StreamTitleUsesTheSameUnicodeLimitAsTheEditor()
    {
        var title = string.Concat(System.Linq.Enumerable.Repeat("📷", 64));
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(title))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.That(DigitalCameraBoundUserInterface.ReadTitle(encoded), Is.EqualTo(title));
        Assert.That(DigitalCameraLimits.IsValidTitle(title + "x"), Is.False);
        Assert.That(DigitalCameraLimits.IsValidTitle("line\nbreak"), Is.False);
        Assert.That(DigitalCameraLimits.IsValidTitle("\udc00"), Is.False);
        Assert.That(DigitalCameraBoundUserInterface.ReadTitle("%%"), Is.Null);
        var bridge = new CameraBridge();
        Assert.That(bridge.Enqueue("title-" + encoded + ".0.42"), Is.True);
        Assert.That(bridge.Enqueue("view-" + encoded + ".0.42"), Is.False);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "camera-editor.js"), Is.True);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "camera-editor.css"), Is.True);
    }

    [TestCase(BoundKeyState.Down)]
    [TestCase(BoundKeyState.Up)]
    public void ViewfinderLeavesHigherPriorityMouseBindingsForUiClick(BoundKeyState state)
    {
        GUIBoundKeyEventArgs Mouse(BoundKeyFunction function) =>
            new(function, state, default, true, new Vector2(100, 100), new Vector2(100, 100));

        var storage = Mouse(ContentKeyFunctions.MoveStoredItem);
        Assert.That(CameraViewfinder.TryHandleClick(storage), Is.False);
        Assert.That(storage.Handled, Is.False);

        var click = Mouse(EngineKeyFunctions.UIClick);
        Assert.That(CameraViewfinder.TryHandleClick(click), Is.True);
        Assert.That(click.Handled, Is.True);

        var use = Mouse(EngineKeyFunctions.Use);
        Assert.That(CameraViewfinder.TryHandleClick(use), Is.False);
        Assert.That(use.Handled, Is.False);
    }

    [Test]
    public void AimIsBoundedAndFollowsViewRotation()
    {
        Assert.That(CameraCaptureSystem.TargetOffset(Vector2.Zero, 1f), Is.EqualTo(Vector2.Zero));
        Assert.That(CameraCaptureSystem.TargetOffset(new Vector2(0.5f, 0), 0), Is.EqualTo(new Vector2(1.5f, 0)));
        var diagonal = CameraCaptureSystem.TargetOffset(new Vector2(8, 8), 0);
        Assert.That(diagonal.Length(), Is.EqualTo(3).Within(0.0001f));
        var rotated = CameraCaptureSystem.TargetOffset(Vector2.UnitX, MathF.PI / 2);
        Assert.That(rotated.X, Is.Zero.Within(0.0001f));
        Assert.That(rotated.Y, Is.EqualTo(-3).Within(0.0001f));
    }

    [Test]
    public void CaptureEncodesTheSameBmpDirectlyIntoTheRentedBuffer()
    {
        using var image = new Image<Rgba32>(CameraCaptureViewport.Width, CameraCaptureViewport.Height);
        image[0, 0] = new Rgba32(200, 150, 100, 50);
        image[CameraCaptureViewport.Width - 1, CameraCaptureViewport.Height - 1] = new Rgba32(50, 100, 150, 200);
        using var original = new MemoryStream();
        image.SaveAsBmp(original);
        var expected = original.ToArray();
        var rented = new byte[expected.Length];
        Array.Fill(rented, (byte) 0xFF);

        var actual = CameraCaptureViewport.EncodeFrame(image, size =>
        {
            Assert.That(size, Is.EqualTo(expected.Length));
            return rented;
        });

        Assert.That(actual, Is.SameAs(rented));
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void FullMinuteRecyclesFramesOnlyAfterReadCompletion()
    {
        var frames = new CameraFrameBuffers();
        var buffers = new System.Collections.Generic.HashSet<byte[]>();
        byte[]? pending = null;
        for (var i = 1; i <= 900; i++)
        {
            var bytes = frames.Rent(691254);
            Assert.That(bytes, Is.Not.SameAs(pending));
            buffers.Add(bytes);
            frames.Publish(i, bytes);
            pending = frames.Read(i, i - 1);
            Assert.That(pending, Is.SameAs(bytes));
            Assert.That(frames.Read(i, 0), Is.Null);
        }
        Assert.That(buffers.Count, Is.EqualTo(2));
        frames.Clear();
        Assert.That(frames.Read(900, 0), Is.Null);
    }

    [Test]
    public void LateReaderCannotLoseItsBufferToEviction()
    {
        var frames = new CameraFrameBuffers();
        frames.Publish(1, [1]);
        var held = frames.Read(1, 0);
        for (var i = 2; i < 20; i++)
        {
            var buffer = frames.Rent(1);
            buffer[0] = 2;
            frames.Publish(i, buffer);
        }
        Assert.That(held, Is.EqualTo(new byte[] { 1 }));
        Assert.That(frames.Read(2, 0), Is.Null);
        Assert.That(frames.Read(19, 1), Is.EqualTo(new byte[] { 2 }));
    }

    [Test]
    public void OnlyLocalCameraDocumentCanRequestCameraData()
    {
        const string frame = CameraBridge.Root + "frame.bmp?t=12";
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, frame), Is.True);
        Assert.That(CameraBridge.IsLocalRequest("GET", true, false, null, CameraBridge.Document), Is.True);
        Assert.That(CameraBridge.IsLocalRequest("POST", false, false, CameraBridge.Origin, frame), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, true, CameraBridge.Origin, frame), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", true, false, CameraBridge.Origin, frame), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, "res://deeplagoon", frame), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, "https://example.org"), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, frame + "#1"), Is.False);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "../Web/external.js"), Is.False);
        Assert.That(CameraBridge.IsStatic(CameraBridge.Root + "camera-codec.js"), Is.True);
    }

    [Test]
    public void CaptureIsBoundedSequentialAndSingleUse()
    {
        var bridge = new CameraBridge();
        const int length = CameraBridge.ChunkBytes;
        var block = new byte[length];
        block[0] = 255;
        block[^1] = 253;
        var first = $"9.0.{length + 2}." + Convert.ToBase64String(block).Replace('/', '_');
        Assert.That(bridge.Append(first), Is.False);
        bridge.Expect(9, false);
        Assert.That(bridge.Append($"9.0.{DigitalCameraLimits.MaxPhotoBytes + 1}.AA=="), Is.False);
        Assert.That(bridge.Append("9.0.2.!!!"), Is.False);
        Assert.That(bridge.Append("8.0.2.AQI="), Is.False);
        Assert.That(bridge.Append("9.1.2.AQ=="), Is.False);
        Assert.That(bridge.Append(first), Is.True);
        Assert.That(bridge.Append(first), Is.False);
        Assert.That(bridge.Take(9), Is.Null);
        Assert.That(bridge.Append($"9.{length}.{length + 1}.AQ=="), Is.False);
        Assert.That(bridge.Append($"9.{length}.{length + 2}.AQI="), Is.True);
        Assert.That(bridge.Take(10), Is.Null);
        var bytes = bridge.Take(9);
        Assert.That(bytes, Has.Length.EqualTo(length + 2));
        Assert.That(bytes![length - 1], Is.EqualTo(253));
        Assert.That(bytes[length + 1], Is.EqualTo(2));
        Assert.That(bridge.Take(9), Is.Null);
        Assert.That(bridge.Append(first), Is.False);
    }

    [Test]
    public void CancelledUploadNavigationReturnsOnlyAReceipt()
    {
        var bridge = new CameraBridge();
        bridge.Expect(17, false);
        bridge.InterceptUpload("https://example.org/Camera/put?17.0.2.AQI=");
        Assert.That(bridge.Next(), Is.Null);
        bridge.InterceptUpload(CameraBridge.Upload + "17.0.2.AQI=");
        Assert.That(bridge.Next(), Is.EqualTo("ack.17.0.1"));
        Assert.That(bridge.Take(17), Is.EqualTo(new byte[] { 1, 2 }));
    }

    [Test]
    public void NewCaptureOrWindowCloseRevokesOldData()
    {
        var bridge = new CameraBridge();
        bridge.Expect(2, false);
        Assert.That(bridge.Append("2.0.2.AQI="), Is.True);
        bridge.Expect(3, false);
        Assert.That(bridge.Take(2), Is.Null);
        bridge.SetPlayback(55, [42]);
        Assert.That(bridge.TakePlayback(54), Is.Null);
        Assert.That(bridge.TakePlayback(55), Is.EqualTo(new byte[] { 42 }));
        Assert.That(bridge.TakePlayback(55), Is.Null);
        for (var i = 0; i < 12; i++)
            Assert.That(bridge.Enqueue("ready.0.1"), Is.True);
        Assert.That(bridge.Enqueue("ready.0.1"), Is.False);
        bridge.SetPlayback(56, [43]);
        bridge.Close();
        Assert.That(bridge.Next(), Is.Null);
        Assert.That(bridge.Enqueue("ready.0.1"), Is.False);
        Assert.That(bridge.Append("3.0.2.AQI="), Is.False);
        Assert.That(bridge.TakePlayback(56), Is.Null);
    }
}
