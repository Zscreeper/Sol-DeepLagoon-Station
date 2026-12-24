using System.Buffers.Binary;
using System.Text.Json;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.LagoonSites;

internal static class DriveProject
{
    private static ArgumentException Invalid() => new("drive_project");

    internal static void Validate(byte[] bytes)
    {
        if (bytes.Length is <= 0 or > DigitalCameraLimits.MaxVideoBytes)
            throw Invalid();
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetProperty("version").GetInt32() != 1)
                throw Invalid();
            var width = root.GetProperty("width").GetInt32();
            var height = root.GetProperty("height").GetInt32();
            if (width is <= 0 or > 1024 || height is <= 0 or > 1024)
                throw Invalid();
            var layers = root.GetProperty("layers");
            var count = layers.GetArrayLength();
            if (count is < 1 or > 12 ||
                root.TryGetProperty("activeLayer", out var active) && (!active.TryGetInt32(out var layerIndex) || layerIndex < 0 || layerIndex >= count))
                throw Invalid();
            foreach (var layer in layers.EnumerateArray())
            {
                if (!LagoonNoteLimits.IsValidTitle(layer.GetProperty("name").GetString()) ||
                    Math.Abs((long) layer.GetProperty("x").GetInt32()) > width * 4 ||
                    Math.Abs((long) layer.GetProperty("y").GetInt32()) > height * 4 ||
                    layer.GetProperty("opacity").GetDouble() is < 0 or > 1)
                    throw Invalid();
                _ = layer.GetProperty("visible").GetBoolean();
                var png = layer.GetProperty("png").GetBytesFromBase64();
                if (png.Length < 33 || !png.AsSpan(0, 16).SequenceEqual(
                        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 }) ||
                    BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)) != width ||
                    BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)) != height)
                    throw Invalid();
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            throw Invalid();
        }
    }
}
