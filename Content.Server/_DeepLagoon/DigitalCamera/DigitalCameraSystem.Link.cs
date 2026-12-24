using System.Linq;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Database;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private sealed class CameraLink(EntityUid camera)
    {
        public readonly EntityUid Camera = camera;
        public string Title = string.Empty;
    }

    private readonly Dictionary<EntityUid, CameraLink> _computerLinks = new();
    private readonly Dictionary<EntityUid, EntityUid> _cameraLinks = new();

    private void LinkCamera(EntityUid computer, EntityUid camera)
    {
        if (_computerLinks.TryGetValue(computer, out var existing) && existing.Camera == camera)
            return;

        UnlinkCamera(camera);
        DetachComputer(computer);
        _computerLinks.Add(computer, new CameraLink(camera));
        _cameraLinks.Add(camera, computer);
    }

    private void UnlinkCamera(EntityUid camera)
    {
        ForgetStudioCamera(camera);
        if (_cameraLinks.TryGetValue(camera, out var computer))
            DetachComputer(computer);
    }

    private void UnlinkComputer(EntityUid computer)
    {
        _studioCameras.Remove(computer);
        DetachComputer(computer);
    }

    private void DetachComputer(EntityUid computer)
    {
        StopLinkedTube(computer, "unlinked");
        if (!_computerLinks.Remove(computer, out var link))
            return;

        _cameraLinks.Remove(link.Camera);
        if (_sessions.TryGetValue(computer, out var session) && !TerminatingOrDeleted(computer))
            SendState(computer, session);
    }

    internal (bool Mounted, bool Ready, string? Title) GetStreamAvailability(EntityUid computer)
    {
        if (!_computerLinks.TryGetValue(computer, out var link))
            return default;

        var mounted = _mountedTripods.TryGetValue(link.Camera, out var tripod) &&
            !TerminatingOrDeleted(tripod) && Transform(tripod).Anchored;
        var ready = mounted && TryComp<DigitalCameraComponent>(link.Camera, out var settings) &&
            settings.CanBroadcast && !_roundEnded && _media.Enabled && HasCameraPower(link.Camera) && HasComputerPower(computer);
        return (mounted, ready, link.Title);
    }

    private void RefreshCameraLink(EntityUid camera)
    {
        if (_cameraLinks.TryGetValue(camera, out var computer) && _sessions.TryGetValue(computer, out var session))
            SendState(computer, session);
    }

    private void SetStreamTitle(EntityUid computer, UiSession session, string? title)
    {
        if (!_computerLinks.TryGetValue(computer, out var link) || title == null ||
            !DigitalCameraLimits.IsValidTitle(title))
            return;

        link.Title = title.Trim();
        SendState(computer, session);
    }

    private const int MaxEditorFiles = 16;

    private sealed class EditorSession
    {
        public readonly int OriginalId;
        public readonly bool ArtworkSize;
        public readonly bool FromProject;
        public readonly ArtworkCredit[] Credits;
        public readonly Dictionary<int, MediaBlob> Sources = new();

        public EditorSession(int originalId, MediaBlob original)
        {
            OriginalId = originalId;
            ArtworkSize = original.ArtworkSize;
            Credits = [];
            Sources[originalId] = original;
        }

        public EditorSession(bool artwork, ArtworkCredit[] credits)
        {
            ArtworkSize = artwork;
            Credits = credits;
            FromProject = true;
        }
    }

    private bool EditorSourcesCurrent(EntityUid device, UiSession session, EditorSession editor) =>
        (!editor.FromProject || session.NetworkConnected && GuestProfile(session) > 0 &&
            session.DriveProjectGeneration == Sites.DriveGeneration &&
            !editor.Credits.Any(credit => _artVisibility.Hidden(credit.Work, credit.Hash))) &&
        editor.Sources.All(entry => TryGetMedia(device, entry.Key, out var source) && source == entry.Value);

    private static ArtworkCredit[] EditorCredits(EditorSession editor)
    {
        var credits = editor.Credits.Concat(editor.Sources.Values.Where(blob => blob.HasArtworkCredits)
                .SelectMany(blob => ArtworkCredits.Read(blob.Bytes)))
            .DistinctBy(credit => (credit.Work, credit.Hash)).Take(ArtworkCredits.MaxSources + 1).ToArray();
        if (credits.Length > ArtworkCredits.MaxSources)
            throw new ArgumentException("invalid_photo");
        if (credits.Length > 0 && (editor.Sources.Count > 1 || editor.FromProject && editor.Sources.Count != 0))
            credits[0] = credits[0] with { Montage = true };
        return credits;
    }

    private sealed partial class UiSession
    {
        public EditorSession? Editor;
    }

    private void OpenPhotoEditor(EntityUid device, UiSession session, int sourceId)
    {
        if (HasComp<DigitalCameraComponent>(device) || session.Capture != null ||
            !TryGetMedia(device, sourceId, out var original) || original.Video)
        {
            Notice(device, session, "dl-camera-transfer-failed");
            return;
        }

        session.Editor = new EditorSession(sourceId, original);
    }

    private void ViewEditorLayer(EntityUid device, UiSession session, int id)
    {
        if (session.Editor is not { } editor || session.Capture != null ||
            !TryGetMedia(device, id, out var source) || source.Video)
        {
            Notice(device, session, "dl-camera-transfer-failed");
            return;
        }

        if (editor.Sources.Count >= MaxEditorFiles && !editor.Sources.ContainsKey(id))
        {
            Notice(device, session, "dl-camera-art-edit-too-large");
            return;
        }

        if (ViewFile(device, session, id))
            editor.Sources[id] = source;
    }

    private void EditPhoto(Entity<DigitalCameraGalleryComponent> computer, UiSession session, int sourceId)
    {
        if (HasComp<DigitalCameraComponent>(computer))
            return;

        if (ActorHasCapture(session.Actor) || _artworkScans.Contains(computer) ||
            session.Editor is not { } editor || editor.OriginalId != sourceId ||
            !EditorSourcesCurrent(computer, session, editor))
        {
            Notice(computer, session, "dl-camera-transfer-failed");
            return;
        }

        if (!_media.Enabled)
        {
            Notice(computer, session, "dl-camera-transport-offline");
            return;
        }

        if (GetUsed(computer) >= computer.Comp.CapacityBytes)
        {
            Notice(computer, session, "dl-camera-memory-full");
            return;
        }

        var capture = new Capture(++_nextOperationId, false, _timing.CurTime);
        if (!_media.ExpectUpload(session.Actor, capture.Id, false, 0,
            bytes => CompleteEdit(computer, session, capture, editor, bytes), artworkSize: editor.ArtworkSize,
            reserveArtworkMetadata: editor.Credits.Length > 0 || editor.Sources.Values.Any(blob => blob.HasArtworkCredits), editedSize: true))
        {
            Notice(computer, session, "dl-camera-transfer-failed");
            return;
        }

        session.Capture = capture;
        SendState(computer, session);
    }

    private void CompleteEdit(Entity<DigitalCameraGalleryComponent> computer, UiSession session, Capture capture,
        EditorSession editor, byte[]? bytes)
    {
        if (!_sessions.TryGetValue(computer, out var current) || current != session || session.Capture != capture)
            return;

        session.Capture = null;
        if (!CanUseDevice(computer, session.Actor) || !_ui.IsUiOpen(computer.Owner, UiKey, session.Actor))
        {
            CloseSession(computer);
            return;
        }

        if (bytes == null || session.Editor != editor || !EditorSourcesCurrent(computer, session, editor))
        {
            Notice(computer, session, "dl-camera-transfer-failed");
            SendState(computer, session);
            return;
        }

        ArtworkCredit[] credits;
        try
        {
            credits = EditorCredits(editor);
            bytes = ArtworkCredits.Attach(bytes, credits);
        }
        catch (ArgumentException)
        {
            Notice(computer, session, "dl-camera-art-edit-too-large");
            SendState(computer, session);
            return;
        }

        var id = AddCapture(computer, bytes, false, 0, editor.ArtworkSize, credits.Length > 0);
        if (id == 0)
        {
            Notice(computer, session, "dl-camera-memory-full");
            SendState(computer, session);
            return;
        }

        session.Editor = null;
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Digital camera photo {editor.OriginalId} edited as {id} by {ToPrettyString(session.Actor):user} on {ToPrettyString(computer.Owner):device}");
        RefreshGallery(computer);
    }
}
