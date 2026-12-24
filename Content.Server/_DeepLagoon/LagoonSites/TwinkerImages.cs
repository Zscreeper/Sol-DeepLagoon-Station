using System.IO;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.PdaMessenger;
using Robust.Shared.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Content.Server._DeepLagoon.LagoonSites;

[CVarDefs]
public sealed class TwinkerCVars
{
    public static readonly CVarDef<int> PhotoQuotaMiB =
        CVarDef.Create("lagoon_sites.twinker_photo_mib", 20 * 1024, CVar.SERVERONLY);
}

public sealed record TwinkerImages(TwinkerPhoto[] Posts, TwinkerPhoto? Avatar, TwinkerPhoto? Cover)
{
    public static readonly TwinkerImages Empty = new([], null, null);
}

/// <summary>Only validated stills from the current computer and its paired camera reach this codec.</summary>
public sealed class TwinkerPhoto
{
    public readonly byte[] Original;
    public readonly byte[] Thumbnail;
    private static readonly DecoderOptions Options = new() { MaxFrames = 1, SkipMetadata = true };

    private TwinkerPhoto(byte[] original, byte[] thumbnail)
    {
        Original = original;
        Thumbnail = thumbnail;
    }

    private static byte[] Encode(Image image, int quality)
    {
        using var buffer = new MemoryStream();
        image.Save(buffer, new JpegEncoder { Quality = quality, SkipMetadata = true });
        if (buffer.Length > DigitalCameraLimits.MaxPhotoBytes)
            throw new ArgumentException("invalid_photo");
        return buffer.ToArray();
    }

    // A fixed APP15 marker keeps imported photos smooth after storage and forwarding.
    // Only the normalized JPEG is tagged, never the uploader's metadata.
    private static byte[] EncodeExternal(Image image, int quality)
    {
        var jpeg = Encode(image, quality);
        ReadOnlySpan<byte> marker = [0xff, 0xef, 0, 8, .. "DLEXT1"u8];
        if (jpeg.Length > DigitalCameraLimits.MaxPhotoBytes - marker.Length)
            throw new ArgumentException("invalid_photo");
        var tagged = new byte[jpeg.Length + marker.Length];
        jpeg.AsSpan(0, 2).CopyTo(tagged);
        marker.CopyTo(tagged.AsSpan(2));
        jpeg.AsSpan(2).CopyTo(tagged.AsSpan(2 + marker.Length));
        return tagged;
    }

    // Normalize external attachments on a bounded worker. Decoder metadata,
    // extra frames and container data must never reach another player.
    internal static TwinkerPhoto PrepareExternal(byte[] source)
    {
        if (source.Length is 0 or > PdaMessengerLimits.ImageBytes)
            throw new ArgumentException("invalid_photo");
        try
        {
            var options = new DecoderOptions { MaxFrames = 2, SkipMetadata = true };
            if (Image.DetectFormat(source).DefaultMimeType is not ("image/jpeg" or "image/png"))
                throw new ArgumentException("invalid_photo");
            var info = Image.Identify(options, source);
            if (info.Width is <= 0 or > PdaMessengerLimits.ImageDimension ||
                info.Height is <= 0 or > PdaMessengerLimits.ImageDimension)
                throw new ArgumentException("invalid_photo");
            using var image = Image.Load<Rgba32>(options, source);
            if (image.Frames.Count != 1)
                throw new ArgumentException("invalid_photo");
            if (Math.Max(image.Width, image.Height) > 720)
                image.Mutate(op => op.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(720, 720) }));
            var bytes = EncodeExternal(image, 83);
            if (Math.Max(image.Width, image.Height) > 240)
                image.Mutate(op => op.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(240, 240) }));
            return new TwinkerPhoto(bytes, EncodeExternal(image, 75));
        }
        catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException or IOException
                                   or NotSupportedException or ArgumentException or OverflowException)
        {
            throw new ArgumentException("invalid_photo");
        }
    }

    // x and y describe the fraction of the available travel, not the
    // coordinates of a centre that could put the crop outside the image.
    public static TwinkerPhoto Prepare(byte[] source, string kind = "post", int x = 500, int y = 500, int zoom = 100)
    {
        if (source.Length is 0 or > DigitalCameraLimits.MaxPhotoBytes ||
            kind is not ("post" or "avatar" or "cover") || x is < 0 or > 1000 || y is < 0 or > 1000 ||
            zoom is < 100 or > 400)
            throw new ArgumentException("invalid_photo");

        try
        {
            if (Image.DetectFormat(source) is not JpegFormat)
                throw new ArgumentException("invalid_photo");
            var info = Image.Identify(Options, source);
            if ((info.Width != CameraMediaLimits.Width || info.Height != CameraMediaLimits.Height) &&
                (info.Width != Content.Shared._DeepLagoon.Art.ArtLimits.Resolution || info.Height != info.Width))
                throw new ArgumentException("invalid_photo");

            using var image = Image.Load<Rgba32>(Options, source);
            // Capture and editing already strip metadata and normalize the JPEG.
            // Retain the exact source for ordinary posts so copies hash alike.
            var bytes = source;
            if (kind != "post")
            {
                var avatar = kind == "avatar";
                var width = (avatar ? image.Height : image.Width) * 100 / zoom;
                var height = avatar ? width : image.Width * 200 * 100 / (640 * zoom);
                var rect = new Rectangle((image.Width - width) * x / 1000, (image.Height - height) * y / 1000, width, height);
                image.Mutate(op => op.Crop(rect).Resize(avatar ? 128 : 640, avatar ? 128 : 200));
                bytes = ArtworkCredits.Combine(Encode(image, 89), [source]);
            }

            image.Mutate(op => op.Resize(kind == "avatar" ? 56 : 240, 0));
            return new TwinkerPhoto(bytes, ArtworkCredits.Combine(Encode(image, 75), [source]));
        }
        catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException or IOException or NotSupportedException)
        {
            throw new ArgumentException("invalid_photo");
        }
    }
}
