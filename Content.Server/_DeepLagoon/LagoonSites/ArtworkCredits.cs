using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.LagoonSites;

// Work identifies the canvas, never an account. Author is the saved in-world name.
// Only server-produced stills can carry this segment. Client uploads are decoded
// and re-encoded without metadata before any trusted sources are attached.
internal sealed record ArtworkCredit(Guid Work, string Hash, string Title, string Author, bool Montage = false);

internal static class ArtworkCredits
{
    internal const int MaxSources = 16;
    private static ReadOnlySpan<byte> Magic => "DLART1"u8;
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = 4,
    };

    private static bool Valid(ArtworkCredit? source) =>
        source is { Hash.Length: 64, Title.Length: <= 80, Author.Length: <= 128 } &&
        source.Work != Guid.Empty && source.Hash.All(char.IsAsciiHexDigit);

    public static bool Tagged(ReadOnlySpan<byte> jpeg) =>
        jpeg.Length >= 6 + Magic.Length && jpeg[0] == 0xff && jpeg[1] == 0xd8 &&
        jpeg[2] == 0xff && jpeg[3] == 0xef && jpeg.Slice(6, Magic.Length).SequenceEqual(Magic);

    // Keep an APP15 segment immediately after SOI. This survives file copies,
    // message forwarding, storage deduplication and moderation snapshots without
    // changing the pixels or attaching user-supplied EXIF data.
    public static byte[] Attach(byte[] jpeg, IReadOnlyList<ArtworkCredit> credits)
    {
        if (credits.Count == 0)
            return jpeg;
        if (credits.Count > MaxSources || jpeg.Length < 4 || jpeg[0] != 0xff || jpeg[1] != 0xd8 ||
            Tagged(jpeg) || credits.Any(c => !Valid(c)))
            throw new ArgumentException("invalid_photo");

        var json = JsonSerializer.SerializeToUtf8Bytes(credits, Json);
        var length = 2 + Magic.Length + json.Length;
        if (length > ushort.MaxValue || jpeg.Length > DigitalCameraLimits.MaxPhotoBytes - length - 2)
            throw new ArgumentException("invalid_photo");
        var result = new byte[jpeg.Length + length + 2];
        result[0] = 0xff;
        result[1] = 0xd8;
        result[2] = 0xff;
        result[3] = 0xef;
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(4), (ushort) length);
        Magic.CopyTo(result.AsSpan(6));
        json.CopyTo(result, 6 + Magic.Length);
        jpeg.AsSpan(2).CopyTo(result.AsSpan(4 + length));
        return result;
    }

    public static ArtworkCredit[] Read(byte[] jpeg)
    {
        if (!Tagged(jpeg))
            return [];
        var end = 4 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4));
        var start = 6 + Magic.Length;
        if (end <= start || end >= jpeg.Length || jpeg[end] != 0xff)
            throw new ArgumentException("invalid_photo");
        try
        {
            var credits = JsonSerializer.Deserialize<ArtworkCredit[]>(jpeg.AsSpan(start, end - start), Json);
            if (credits is not { Length: > 0 and <= MaxSources } || credits.Any(c => !Valid(c)))
                throw new ArgumentException("invalid_photo");
            return credits;
        }
        catch (JsonException)
        {
            throw new ArgumentException("invalid_photo");
        }
    }

    public static byte[] Combine(byte[] jpeg, IEnumerable<byte[]> sources, bool montage = false)
    {
        var credits = sources.SelectMany(Read).DistinctBy(c => (c.Work, c.Hash)).Take(MaxSources + 1).ToArray();
        if (credits.Length != 0 && (montage || credits.Length > 1))
            credits[0] = credits[0] with { Montage = true };
        return Attach(jpeg, credits);
    }
}

// Read by both the game thread and the LagoonNet storage queue. Only the
// existing art archive owns the permanent tombstones. Fail closed for artwork
// until its small (work, revision) index is available after a restart.
internal sealed class ArtworkVisibility
{
    private readonly ConcurrentDictionary<(Guid, string), byte> _hidden = new();
    public volatile bool Ready;
    public void Hide(Guid work, string hash) => _hidden.TryAdd((work, hash), 0);
    public bool Hidden(Guid work, string hash) => !Ready || _hidden.ContainsKey((work, hash));
    public bool Hidden(byte[] bytes)
    {
        if (!ArtworkCredits.Tagged(bytes))
            return false;
        if (!Ready)
            return true;
        try
        {
            foreach (var source in ArtworkCredits.Read(bytes))
                if (_hidden.ContainsKey((source.Work, source.Hash)))
                    return true;
        }
        catch (ArgumentException)
        {
            return true;
        }
        return false;
    }
}

public sealed partial class LagoonSitesStore
{
    internal ArtworkVisibility Artwork { get; init; } = new() { Ready = true };

    private byte[] VisiblePhoto(byte[]? image, bool moderate = false)
    {
        if (image == null || !moderate && Artwork.Hidden(image))
            throw new ArgumentException("not_found");
        return image;
    }
}
