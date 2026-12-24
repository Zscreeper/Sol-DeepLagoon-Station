using System.IO;
using Content.Shared._DeepLagoon.Art;
using Content.Shared._DeepLagoon.DigitalCamera;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Server._DeepLagoon.DigitalCamera;

public static class CameraMediaValidation
{
    internal const int ArtworkMetadataReserve = 24 * 1024;

    /// <summary>
    /// Validates camera output outside the game tick. Photos are decoded and re-encoded
    /// to discard source metadata. Videos retain the original WebView encoder output.
    /// </summary>
    public static bool TryValidate(bool video, int durationMs, byte[] input, out byte[]? media, bool artworkSize = false, bool reserveArtworkMetadata = false, bool editedSize = false)
    {
        media = null;
        if (editedSize
            ? video || input.Length is <= 0 or > DigitalCameraLimits.MaxEditorBytes
            : !CameraMediaLimits.IsValidLength(video, input.Length))
            return false;

        if (video)
        {
            if (!CameraMediaWebm.HasCameraProfile(input, durationMs))
                return false;

            media = input;
            return true;
        }

        try
        {
            var format = Image.DetectFormat(input);
            if (editedSize ? format is not PngFormat : format is not JpegFormat)
                return false;

            var options = new DecoderOptions { MaxFrames = 1, SkipMetadata = true };
            var width = artworkSize ? ArtLimits.Resolution : CameraMediaLimits.Width;
            var height = artworkSize ? ArtLimits.Resolution : CameraMediaLimits.Height;
            var info = Image.Identify(options, input);
            if (editedSize
                ? info.Width is <= 0 or > DigitalCameraLimits.MaxEditorDimension ||
                    info.Height is <= 0 or > DigitalCameraLimits.MaxEditorDimension
                : info.Width != width || info.Height != height)
                return false;

            using var image = Image.Load<Rgba32>(options, input);
            if (image.Width != info.Width || image.Height != info.Height)
                return false;

            using var output = new MemoryStream();
            var limit = DigitalCameraLimits.MaxPhotoBytes - (reserveArtworkMetadata ? ArtworkMetadataReserve : 0);
            for (var quality = editedSize ? 100 : 90; quality >= 40; quality -= editedSize ? 5 : 10)
            {
                output.SetLength(0);
                image.Save(output, new JpegEncoder { Quality = quality, SkipMetadata = true });
                if (output.Length <= limit)
                {
                    media = output.ToArray();
                    return true;
                }

                if (!editedSize && !reserveArtworkMetadata)
                    break;
            }

            return false;
        }
        catch (Exception ex) when (ex is InvalidImageContentException or UnknownImageFormatException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}
