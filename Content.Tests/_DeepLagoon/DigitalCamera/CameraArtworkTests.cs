using System;
using System.IO;
using Content.Server._DeepLagoon.Art;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.Art;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class CameraArtworkTests
{
    [TestCase(640, 360)]
    [TestCase(768, 768)]
    [TestCase(240, 512)]
    public void EditorAcceptsLosslessInputAndEncodesAtTheRequestedDimensions(int width, int height)
    {
        using var source = new Image<Rgba32>(width, height, new Rgba32(22, 68, 153));
        using var output = new MemoryStream();
        source.SaveAsPng(output);
        var pixels = output.ToArray();
        Assert.That(CameraMediaValidation.TryValidate(false, 0, pixels, out _, artworkSize: width == 768), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(false, 0, pixels, out var saved,
            reserveArtworkMetadata: width == 768, editedSize: true), Is.True);
        Assert.That(saved, Is.Not.Null);
        using var image = Image.Load<Rgba32>(saved!);
        Assert.That(image.Width, Is.EqualTo(width));
        Assert.That(image.Height, Is.EqualTo(height));
        Assert.That(image[width / 2, height / 2].B, Is.InRange((byte) 149, (byte) 157));
    }

    [Test]
    public void ScanRendersTheSavedPaintingAtNativeSizeAndTheEditorStripsClientSuppliedCredits()
    {
        var saved = ArtDocument.Bake(
            $$"""{"version":1,"title":"Blue","layers":[{"png":"{{ArtTestsFixturePng.Create()}}"}]}""");
        var credit = new ArtworkCredit(Guid.NewGuid(), saved.Hash, saved.Title, "Artist");
        var jpeg = DigitalCameraSystem.EncodeArtwork(saved.Json, credit);
        Assert.That(jpeg, Is.Not.Null);
        Assert.That(jpeg!.Length, Is.LessThanOrEqualTo(DigitalCameraLimits.MaxPhotoBytes));
        using var scan = Image.Load<Rgba32>(jpeg);
        Assert.That(scan.Width, Is.EqualTo(ArtLimits.Resolution));
        Assert.That(scan.Height, Is.EqualTo(ArtLimits.Resolution));
        Assert.That(scan[2, 2].B, Is.InRange((byte) 118, (byte) 138));
        Assert.That(ArtworkCredits.Read(jpeg), Is.EqualTo(new[] { credit }));

        Assert.That(CameraMediaValidation.TryValidate(false, 0, jpeg, out _), Is.False);
        Assert.That(CameraMediaValidation.TryValidate(false, 0, jpeg, out var clean,
            artworkSize: true, reserveArtworkMetadata: true), Is.True);
        Assert.That(ArtworkCredits.Read(clean!), Is.Empty);
        var montage = ArtworkCredits.Combine(clean!, [jpeg], montage: true);
        Assert.That(ArtworkCredits.Read(montage), Is.EqualTo(new[] { credit with { Montage = true } }));
    }

    [Test]
    public void ScanRejectsEmptyAndMismatchedRevisions()
    {
        var empty = ArtDocument.Bake(ArtLimits.EmptyDocument);
        var credit = new ArtworkCredit(Guid.NewGuid(), empty.Hash, empty.Title, "Artist");
        Assert.That(DigitalCameraSystem.EncodeArtwork(empty.Json, credit), Is.Null);
        var saved = ArtDocument.Bake(
            $$"""{"version":1,"title":"Blue","layers":[{"png":"{{ArtTestsFixturePng.Create()}}"}]}""");
        Assert.That(DigitalCameraSystem.EncodeArtwork(saved.Json, credit), Is.Null);
    }
}
