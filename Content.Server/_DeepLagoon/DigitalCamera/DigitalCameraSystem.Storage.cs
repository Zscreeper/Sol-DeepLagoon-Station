using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    // Count each encoded payload once. Copies still use space in each device's own catalog.
    private const int ServerCapacityBytes = 512 * 1024 * 1024;
    private const int MaxDeviceEntries = 512;
    private const int MaxServerEntries = 16384;

    private sealed class MediaBlob(byte[] bytes, bool video, int durationMs, bool artworkSize, bool hasArtworkCredits)
    {
        public readonly byte[] Bytes = bytes;
        public readonly bool Video = video;
        public readonly int DurationMs = durationMs;
        public readonly bool ArtworkSize = artworkSize;
        public readonly bool HasArtworkCredits = hasArtworkCredits;
        public int References;
        public bool Hidden;
    }

    private sealed class Gallery
    {
        public readonly Dictionary<int, MediaBlob> Files = new();
        public readonly Dictionary<int, string> Titles = new();
        public int Used;
    }

    private readonly Dictionary<EntityUid, Gallery> _galleries = new();
    private int _serverBytes;
    private int _serverEntries;
    private int _nextFileId;

    private Gallery GetGallery(EntityUid device)
    {
        if (!_galleries.TryGetValue(device, out var gallery))
            _galleries.Add(device, gallery = new Gallery());
        return gallery;
    }

    internal int GetUsed(EntityUid device) => _galleries.TryGetValue(device, out var gallery) ? gallery.Used : 0;

    internal CameraFileInfo[] GetFiles(EntityUid device)
    {
        if (!_galleries.TryGetValue(device, out var gallery))
            return [];

        var files = new List<CameraFileInfo>(gallery.Files.Count);
        foreach (var (id, blob) in gallery.Files)
        {
            if (!blob.Hidden)
                files.Add(new CameraFileInfo(id, blob.Video, blob.Bytes.Length, blob.DurationMs, blob.ArtworkSize,
                    gallery.Titles.GetValueOrDefault(id, "")));
        }

        files.Sort(static (a, b) => b.Id.CompareTo(a.Id));
        return files.ToArray();
    }

    internal int AddCapture(Entity<DigitalCameraGalleryComponent> device, byte[] bytes, bool video, int durationMs,
        bool artworkSize = false, bool hasArtworkCredits = false, string title = "", VideoSaveTrace? trace = null)
    {
        if (bytes.Length <= 0 ||
            bytes.Length > (video ? DigitalCameraLimits.MaxVideoBytes : DigitalCameraLimits.MaxPhotoBytes) ||
            durationMs < 0 || durationMs > DigitalCameraLimits.MaxDurationMs)
        {
            trace?.Fail("invalid_media", $"size={bytes.Length}");
            return 0;
        }

        return AddFile(device, new MediaBlob(bytes, video, durationMs, artworkSize, hasArtworkCredits), title, trace);
    }

    internal int? CopyFile(EntityUid source, int id, Entity<DigitalCameraGalleryComponent> destination)
    {
        return TryGetMedia(source, id, out var blob) ? AddFile(destination, blob, FileTitle(source, id)) : null;
    }

    private int AddFile(Entity<DigitalCameraGalleryComponent> device, MediaBlob blob, string title = "", VideoSaveTrace? trace = null)
    {
        if (_serverEntries >= MaxServerEntries || blob.References == 0 &&
            blob.Bytes.Length > ServerCapacityBytes - _serverBytes)
        {
            trace?.Fail(_serverEntries >= MaxServerEntries ? "server_file_limit" : "server_full",
                $"used={_serverBytes} capacity={ServerCapacityBytes} entries={_serverEntries} size={blob.Bytes.Length}");
            return 0;
        }

        var gallery = GetGallery(device);
        if (gallery.Files.Count >= MaxDeviceEntries || blob.Bytes.Length > device.Comp.CapacityBytes - gallery.Used)
        {
            trace?.Fail(gallery.Files.Count >= MaxDeviceEntries ? "camera_file_limit" : "camera_full",
                $"used={gallery.Used} capacity={device.Comp.CapacityBytes} entries={gallery.Files.Count} size={blob.Bytes.Length}");
            return 0;
        }

        if (blob.References++ == 0)
            _serverBytes += blob.Bytes.Length;

        var id = ++_nextFileId;
        gallery.Files.Add(id, blob);
        if (LagoonNoteLimits.IsValidTitle(title))
            gallery.Titles.Add(id, title);
        gallery.Used += blob.Bytes.Length;
        _serverEntries++;
        return id;
    }

    private string FileTitle(EntityUid device, int id) =>
        _galleries.TryGetValue(device, out var gallery) ? gallery.Titles.GetValueOrDefault(id, "") : "";

    internal bool RenameLocalFile(EntityUid device, int id, string? title)
    {
        if (title == null || !LagoonNoteLimits.IsValidTitle(title) ||
            !_galleries.TryGetValue(device, out var gallery) || !gallery.Files.TryGetValue(id, out var blob) || blob.Hidden)
            return false;

        gallery.Titles[id] = title.Trim();
        return true;
    }

    private bool TryGetMedia(EntityUid device, int id, out MediaBlob blob)
    {
        if (_galleries.TryGetValue(device, out var gallery) && gallery.Files.TryGetValue(id, out var file) && !file.Hidden)
        {
            blob = file;
            return true;
        }

        blob = default!;
        return false;
    }

    internal bool DeleteFile(EntityUid device, int id)
    {
        if (!_galleries.TryGetValue(device, out var gallery) || !gallery.Files.Remove(id, out var blob))
            return false;

        gallery.Titles.Remove(id);
        gallery.Used -= blob.Bytes.Length;
        Release(blob);
        return true;
    }

    private void RemoveGallery(EntityUid device)
    {
        if (!_galleries.Remove(device, out var gallery))
            return;

        foreach (var blob in gallery.Files.Values)
            Release(blob);
    }

    private void Release(MediaBlob blob)
    {
        _serverEntries--;
        if (--blob.References == 0)
            _serverBytes -= blob.Bytes.Length;
    }
}
