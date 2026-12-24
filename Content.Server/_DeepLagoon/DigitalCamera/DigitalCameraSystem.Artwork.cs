using System.IO;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Art;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.Art;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Database;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private const int MaxArtworkScans = 2;
    private readonly HashSet<EntityUid> _artworkScans = new();

    private async void ScanArtwork(Entity<DigitalCameraGalleryComponent> computer, EntityUid canvas, ArtCanvasComponent art, EntityUid actor)
    {
        void Tell(LocId message) => _popup.PopupEntity(Loc.GetString(message), computer.Owner, actor);

        if (!CanUseDevice(computer, actor) || !IsActiveHand(actor, canvas))
        {
            Tell("dl-camera-art-unavailable");
            return;
        }

        if (art.RevisionHash.Length == 0 || HasComp<ArtPhotoPrintComponent>(canvas))
        {
            Tell("dl-camera-art-empty");
            return;
        }

        if (_sessions.TryGetValue(computer, out var existing) && existing.Actor != actor)
        {
            _popup.PopupEntity(Loc.GetString("machine-already-in-use", ("machine", computer.Owner)), computer.Owner, actor);
            return;
        }

        if (_artworkScans.Count >= MaxArtworkScans || existing?.Capture != null || !_artworkScans.Add(computer))
        {
            Tell("dl-camera-art-busy");
            return;
        }

        if (!_ui.TryOpenUi(computer.Owner, UiKey, actor) || !_sessions.TryGetValue(computer, out var session))
        {
            _artworkScans.Remove(computer);
            return;
        }

        var document = art.Document;
        var credit = new ArtworkCredit(art.WorkId, art.RevisionHash, art.Title, art.AuthorName);
        Tell("dl-camera-art-scanning");
        byte[]? jpeg = null;
        try
        {
            jpeg = await Task.Run(() => EncodeArtwork(document, credit)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warning($"Canvas scan encoding failed: {ex.GetType().Name}");
        }

        _siteTasks.RunOnMainThread(() =>
        {
            _artworkScans.Remove(computer);
            if (!_sessions.TryGetValue(computer, out var current) || current != session ||
                !SessionPlayerMatches(session) || !CanUseDevice(computer, actor) || !_ui.IsUiOpen(computer.Owner, UiKey, actor))
                return;

            if (jpeg == null || TerminatingOrDeleted(canvas) || !IsActiveHand(actor, canvas) ||
                !TryComp<ArtCanvasComponent>(canvas, out var latest) || latest != art ||
                latest.Document != document || latest.WorkId != credit.Work || latest.RevisionHash != credit.Hash ||
                IsRemovedArtwork(jpeg))
            {
                Notice(computer, session, "dl-camera-art-failed");
                return;
            }

            var id = AddCapture(computer, jpeg, false, 0, artworkSize: true, hasArtworkCredits: true);
            if (id == 0)
            {
                Notice(computer, session, "dl-camera-memory-full");
                return;
            }

            _adminLog.Add(LogType.Action, LogImpact.Low,
                $"Artwork {ToPrettyString(canvas):canvas} scanned as {id} by {ToPrettyString(actor):user} on {ToPrettyString(computer.Owner):device}");
            session.ScannedArtwork = id;
            RefreshGallery(computer);
        });
    }

    internal static byte[]? EncodeArtwork(string document, ArtworkCredit credit)
    {
        var baked = ArtDocument.Bake(document, fullResolution: true);
        if (!baked.HasInk || baked.Hash != credit.Hash)
            return null;

        using var painting = Image.Load(Convert.FromBase64String(baked.Preview));
        using var output = new MemoryStream();
        foreach (var quality in new[] { 92, 82, 70, 55, 40 })
        {
            output.SetLength(0);
            painting.Save(output, new JpegEncoder { Quality = quality, SkipMetadata = true });
            if (output.Length <= DigitalCameraLimits.MaxPhotoBytes - CameraMediaValidation.ArtworkMetadataReserve)
                return ArtworkCredits.Attach(output.ToArray(), [credit]);
        }

        return null;
    }

    internal void RefreshArtworkGalleries()
    {
        var checkedBlobs = new HashSet<MediaBlob>();
        foreach (var gallery in _galleries.Values)
        {
            foreach (var blob in gallery.Files.Values)
            {
                if (blob.HasArtworkCredits && !blob.Hidden && checkedBlobs.Add(blob) && IsRemovedArtwork(blob.Bytes))
                    blob.Hidden = true;
            }
        }

        foreach (var (device, session) in _sessions)
        {
            if (session.DownloadFileId != 0 && !TryGetMedia(device, session.DownloadFileId, out _))
                CancelDownload(session);
            SendState(device, session);
        }
    }
}
