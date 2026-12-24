using System.Linq;
using System.Text.Json;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Database;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

// Present only in the deposit serializer. No stable device IDs, credentials or
// content in the map YAML. Part numbers are local to one stored root item.
[RegisterComponent]
public sealed partial class DepositDeviceComponent : Component
{
    [DataField(required: true)] public int Manifest;
}

public sealed partial class DigitalCameraSystem
{
    private sealed record StoredFile(int Size, bool Video, int DurationMs, bool ArtworkSize, string? Title = null);
    private sealed record DeviceContents(int Version, StoredFile[] Files, StoredNote[] Notes,
        LagoonBrowserPage[] Bookmarks, string[] GuestBookmarks);

    private IEnumerable<EntityUid> DepositDevices(EntityUid root)
    {
        if (HasComp<DigitalCameraComponent>(root) || HasComp<LagoonLaptopComponent>(root))
            yield return root;
        var children = Transform(root).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            foreach (var device in DepositDevices(child))
                yield return device;
        }
    }

    internal bool SnapshotDeposit(EntityUid root, List<SafetyDepositPart> parts, List<EntityUid> marked)
    {
        foreach (var device in DepositDevices(root))
        {
            if (_roundEnded || HasComp<DepositDeviceComponent>(device) ||
                TryComp<LagoonLaptopComponent>(device, out var laptop) && laptop.Open)
                return false;

            var files = _galleries.TryGetValue(device, out var gallery)
                ? gallery.Files.OrderBy(f => f.Key).ToArray() : [];
            var notes = _deviceNotes.TryGetValue(device, out var saved)
                ? saved.OrderBy(n => n.Key).Select(n => n.Value).ToArray() : [];
            var bookmarks = GetBrowserBookmarks(device);
            var guest = _guestBookmarks.GetValueOrDefault(device)?.ToArray() ?? [];
            if (files.Length + notes.Length + bookmarks.Length + guest.Length == 0)
                continue;

            var contents = new DeviceContents(1, files.Select(f =>
                new StoredFile(f.Value.Bytes.Length, f.Value.Video, f.Value.DurationMs, f.Value.ArtworkSize, FileTitle(device, f.Key))).ToArray(), notes, bookmarks, guest);
            var marker = AddComp<DepositDeviceComponent>(device);
            marked.Add(device);
            marker.Manifest = parts.Count + 1;
            parts.Add(new SafetyDepositPart { Part = marker.Manifest, Data = JsonSerializer.SerializeToUtf8Bytes(contents) });
            // Media blobs are immutable. Let the database worker write them without
            // copying/encoding the videos on the simulation thread.
            foreach (var file in files)
                parts.Add(new SafetyDepositPart { Part = parts.Count + 1, Data = file.Value.Bytes });
        }

        return true;
    }

    internal bool HasDepositData(EntityUid root)
        => DepositDevices(root).Any(device => HasComp<DepositDeviceComponent>(device));

    internal bool RestoreDeposit(EntityUid root, List<SafetyDepositPart> parts)
    {
        if (_roundEnded || parts.Count == 0)
            return false;

        var byPart = parts.ToDictionary(p => p.Part);
        foreach (var device in DepositDevices(root))
        {
            if (!TryComp<DepositDeviceComponent>(device, out var marker))
                continue;
            var index = marker.Manifest;
            RemComp<DepositDeviceComponent>(device);
            if (!TryComp<DigitalCameraGalleryComponent>(device, out var gallery) ||
                !byPart.Remove(index, out var manifest) || manifest.Size != manifest.Data.Length ||
                manifest.Size > 512 * 1024 || _galleries.ContainsKey(device) || _deviceNotes.ContainsKey(device))
                return false;

            var data = JsonSerializer.Deserialize<DeviceContents>(manifest.Data);
            if (data is not { Version: 1, Files.Length: <= MaxDeviceEntries,
                    Notes.Length: <= LagoonNoteLimits.MaxNotesPerDevice, Bookmarks: not null, GuestBookmarks.Length: <= 64 } ||
                _noteCount + data.Notes.Length > LagoonNoteLimits.MaxTotalNotes ||
                !HasComp<LagoonLaptopComponent>(device) && data.Notes.Length + data.Bookmarks.Length + data.GuestBookmarks.Length > 0 ||
                data.Notes.Any(n => !LagoonNoteLimits.IsValidTitle(n.Title) || !LagoonNoteLimits.IsValidBody(n.Body)) ||
                data.Bookmarks.Any(page => !Enum.IsDefined(page)) ||
                data.GuestBookmarks.Any(slug => !LagoonSitesStore.IsGuestSlug(slug)))
                return false;

            foreach (var file in data.Files)
            {
                if (!byPart.Remove(++index, out var part) || part.Size != file.Size || part.Data.Length != file.Size ||
                    file.Size <= 0 || file.Size > (file.Video ? DigitalCameraLimits.MaxVideoBytes : DigitalCameraLimits.MaxPhotoBytes) ||
                    file.DurationMs is < 0 or > DigitalCameraLimits.MaxDurationMs)
                    return false;
                var credited = !file.Video && ArtworkCredits.Tagged(part.Data);
                if (credited && !_artVisibility.Ready)
                {
                    EnsureArtworkVisibility();
                    return false;
                }

                var blob = new MediaBlob(part.Data, file.Video, file.DurationMs, file.ArtworkSize, credited)
                {
                    Hidden = credited && IsRemovedArtwork(part.Data),
                };
                if (AddFile((device, gallery), blob, file.Title ?? "") == 0)
                    return false;
            }

            if (data.Notes.Length > 0)
            {
                _deviceNotes[device] = data.Notes.ToDictionary(_ => ++_nextNoteId);
                _noteCount += data.Notes.Length;
            }
            if (data.Bookmarks.Length > 0)
                _browserBookmarks[device] = new SortedSet<LagoonBrowserPage>(data.Bookmarks);
            if (data.GuestBookmarks.Length > 0)
                _guestBookmarks[device] = new SortedSet<string>(data.GuestBookmarks, StringComparer.Ordinal);
        }
        // On any failure the caller deletes the entire staged item, which also
        // releases any files and notes already installed in its components.
        return byPart.Count == 0;
    }
}
