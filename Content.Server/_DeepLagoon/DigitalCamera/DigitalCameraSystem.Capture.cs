using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Database;
using Content.Shared.Examine;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private readonly SharedAudioSystem _cameraAudio = default!;
    [Dependency] private readonly ExamineSystemShared _cameraExamine = default!;

    private const float CaptureSoundRange = 5f;
    private static readonly SoundPathSpecifier ShutterSound = new("/Audio/_DeepLagoon/Camera/shutter.ogg");
    private static readonly SoundPathSpecifier RecordSound = new("/Audio/_DeepLagoon/Camera/record.ogg");

    private void PlayCaptureSound(EntityUid camera, bool video)
    {
        var coordinates = _transform.GetMapCoordinates(camera);
        // Filter.AddInRange excludes the boundary. The shutter and the
        // microphone both include a listener exactly five metres away.
        var recipients = Filter.Empty().AddWhere(session =>
            session.AttachedEntity is { } listener && TryComp<TransformComponent>(listener, out var transform) &&
            transform.MapID == coordinates.MapId &&
            (_transform.GetWorldPosition(transform) - coordinates.Position).LengthSquared() <= CaptureSoundRange * CaptureSoundRange &&
            _cameraExamine.InRangeUnOccluded(camera, listener, CaptureSoundRange + 0.1f));
        _cameraAudio.PlayStatic(video ? RecordSound : ShutterSound, recipients, Transform(camera).Coordinates,
            recordReplay: true, AudioParams.Default.WithMaxDistance(CaptureSoundRange));
    }

    private sealed class Capture(int id, bool video, TimeSpan started)
    {
        public readonly int Id = id;
        public readonly bool Video = video;
        public readonly TimeSpan Started = started;
        public bool Recording = video;
        public int DurationMs;
        public VideoSaveTrace? Trace;
    }

    private void OnCommand(Entity<DigitalCameraGalleryComponent> ent, ref CameraCommandMessage args)
    {
        var device = ent.Owner;
        if (!_sessions.TryGetValue(device, out var session) || session.Actor != args.Actor ||
            !_ui.IsUiOpen(device, UiKey, args.Actor) || !CanUseDevice(device, args.Actor))
            return;

        switch (args.Action)
        {
            case CameraAction.Photo:
            case CameraAction.Record:
                if (TryComp<DigitalCameraComponent>(device, out var camera))
                    StartCapture(ent, session, camera, args.Action == CameraAction.Record);
                break;
            case CameraAction.Stop:
                if (session.Capture is { Recording: true } capture && capture.Id == args.Id)
                    EndRecording(device, session, capture, _timing.CurTime);
                break;
            case CameraAction.Cancel:
                if (session.Capture is { } cancelled && cancelled.Id == args.Id)
                {
                    if (args.Failure != CameraClientFailure.Unspecified)
                        cancelled.Trace?.ClientFailed(args.Failure);
                    else if (!cancelled.Recording)
                        cancelled.Trace?.ClientFailed(CameraClientFailure.Unspecified);
                    else
                        cancelled.Trace = null; // The operator pressed Escape during recording.
                    CancelCapture(device, session, sendState: true);
                }
                break;
            case CameraAction.View:
                ViewFile(device, session, args.Id);
                break;
            case CameraAction.Delete:
                DeleteFromUi(device, session, args.Id);
                break;
            case CameraAction.RenameFile:
                if (RenameLocalFile(device, args.Id, args.Title))
                    RefreshGallery(device);
                else
                    Notice(device, session, "dl-camera-transfer-failed");
                break;
            case CameraAction.Copy:
                CopyFromCamera(ent, session, args.Id);
                break;
            case CameraAction.Edit:
                EditPhoto(ent, session, args.Id);
                break;
            case CameraAction.OpenEditor:
                OpenPhotoEditor(device, session, args.Id);
                break;
            case CameraAction.EditorLayer:
                ViewEditorLayer(device, session, args.Id);
                break;
            case CameraAction.CloseEditor:
                session.Editor = null;
                break;
            case CameraAction.Unlink when !HasComp<DigitalCameraComponent>(device):
                UnlinkComputer(device);
                break;
            case CameraAction.Title when !HasComp<DigitalCameraComponent>(device):
                SetStreamTitle(device, session, args.Title);
                break;
            case CameraAction.Refresh:
                if (!HasComp<DigitalCameraComponent>(device) && RoomKind(device) == LagoonRoomMediaKind.None && !session.DriveDesktopReady)
                {
                    session.DriveDesktopReady = true;
                    session.DriveDesktopDirty = true;
                }
                if (_timing.CurTime >= session.NextRefresh)
                {
                    session.NextRefresh = _timing.CurTime + TimeSpan.FromSeconds(1);
                    SendState(device, session);
                }
                break;
        }
    }

    private void StartCapture(Entity<DigitalCameraGalleryComponent> device, UiSession session,
        DigitalCameraComponent camera, bool video)
    {
        if (video && !camera.CanRecord)
        {
            Notice(device, session, "dl-camera-record-unsupported");
            return;
        }

        if (!_media.Enabled)
        {
            Notice(device, session, "dl-camera-transport-offline");
            return;
        }

        if (SavingTripodVideo(session.Actor, device))
        {
            Notice(device, session, "dl-tripod-saving-busy");
            return;
        }

        if (ActorHasCapture(session.Actor))
        {
            Notice(device, session, "dl-camera-transfer-failed");
            return;
        }

        if (GetUsed(device) >= device.Comp.CapacityBytes)
        {
            Notice(device, session, "dl-camera-memory-full");
            return;
        }

        if (!HasCameraPower(device) || !video && !_powerCell.HasCharge(device, camera.PhotoCharge))
        {
            Notice(device, session, "dl-camera-no-power");
            return;
        }

        var now = _timing.CurTime;
        var capture = new Capture(++_nextOperationId, video, now);
        session.Capture = capture;
        if (video)
        {
            capture.Trace = new VideoSaveTrace(_timing, message => Log.Warning(message), capture.Id,
                session.Player.Name, session.Actor, device);
            session.LastCharge = now;
            _appearance.SetData(device, DigitalCameraVisuals.Recording, true);
            SendState(device, session);
            return;
        }

        RegisterUpload(device, session, capture);
    }

    private void TickCapture(EntityUid device, UiSession session, TimeSpan now)
    {
        if (session.Capture is not { } capture)
            return;

        if (!_media.Enabled)
        {
            capture.Trace?.Fail("transport_disabled");
            CancelCapture(device, session, sendState: true);
            return;
        }

        if (capture.Recording && (now - capture.Started).TotalMilliseconds >= DigitalCameraLimits.MaxDurationMs)
            EndRecording(device, session, capture, now);
    }

    private void EndRecording(EntityUid device, UiSession session, Capture capture, TimeSpan now)
    {
        if (!TryComp<DigitalCameraComponent>(device, out var settings) || !CanUseCamera(device, session.Actor))
        {
            CancelCapture(device, session, sendState: true);
            return;
        }

        var elapsed = (float) (now - session.LastCharge).TotalSeconds;
        session.LastCharge = now;
        if (elapsed > 0 && (!_powerCell.TryUseCharge(device, elapsed * settings.RecordingChargePerSecond) ||
            !HasCameraPower(device)))
        {
            capture.Trace?.Fail("power_lost");
            _popup.PopupEntity(Loc.GetString("dl-camera-no-power"), device, session.Actor);
            LoseCameraAccess(device);
            return;
        }

        capture.DurationMs = Math.Clamp((int) (now - capture.Started).TotalMilliseconds, 1, DigitalCameraLimits.MaxDurationMs);
        capture.Recording = false;
        _appearance.SetData(device, DigitalCameraVisuals.Recording, false);
        RegisterUpload(device, session, capture);
    }

    private void RegisterUpload(EntityUid device, UiSession session, Capture capture)
    {
        if (!_media.ExpectUpload(session.Actor, capture.Id, capture.Video, capture.DurationMs,
            bytes => CompleteCapture(device, session, capture, bytes), trace: capture.Trace))
        {
            Notice(device, session, "dl-camera-transfer-failed");
            CancelCapture(device, session, sendState: true);
            return;
        }

        if (!capture.Video)
            PlayCaptureSound(device, video: false);
        SendState(device, session);
    }

    private void CompleteCapture(EntityUid device, UiSession session, Capture capture, byte[]? bytes)
    {
        if (!_sessions.TryGetValue(device, out var current) || current != session || session.Capture != capture)
        {
            capture.Trace?.Fail("session_changed");
            return;
        }

        session.Capture = null;
        if (!CanUseCamera(device, session.Actor) || !_ui.IsUiOpen(device, UiKey, session.Actor) ||
            !TryComp<DigitalCameraGalleryComponent>(device, out var gallery) ||
            !TryComp<DigitalCameraComponent>(device, out var camera))
        {
            capture.Trace?.Fail("camera_access_lost");
            CloseSession(device);
            return;
        }

        if (bytes == null)
        {
            Notice(device, session, "dl-camera-transfer-failed");
            SendState(device, session);
            return;
        }

        if (!capture.Video && !_powerCell.TryUseCharge(device, camera.PhotoCharge))
        {
            Notice(device, session, "dl-camera-no-power");
            SendState(device, session);
            return;
        }

        // A rigged cell can remove the camera or its UI while drawing the charge.
        if (TerminatingOrDeleted(device) || !_sessions.TryGetValue(device, out current) || current != session)
            return;

        var id = AddCapture((device, gallery), bytes, capture.Video, capture.DurationMs, trace: capture.Trace);
        if (id == 0)
        {
            Notice(device, session, "dl-camera-memory-full");
            SendState(device, session);
            return;
        }

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Digital camera capture {id} ({(capture.Video ? "video" : "photo")}, {bytes.Length} bytes) by {ToPrettyString(session.Actor):user} on {ToPrettyString(device):device}");
        RefreshGallery(device);
    }

    private void CancelCapture(EntityUid device, UiSession session, bool sendState)
    {
        if (session.Capture is not { } capture)
            return;

        capture.Trace?.Fail(!_media.Enabled ? "transport_disabled" :
            !session.Player.Channel.IsConnected ? "disconnected" :
            _roundEnded ? "round_ended" :
            TerminatingOrDeleted(device) ? "camera_removed" :
            !HasCameraPower(device) ? "power_lost" :
            !IsActiveHand(session.Actor, device) ? "active_hand_changed" :
            !CanControl(session.Actor, device) ? "interaction_lost" : "interface_closed");
        session.Capture = null;
        _media.Cancel(session.Actor, capture.Id);
        if (capture.Recording && !TerminatingOrDeleted(device))
            _appearance.SetData(device, DigitalCameraVisuals.Recording, false);
        if (sendState)
            SendState(device, session);
    }

    public bool TryGetRecording(EntityUid actor, out EntityUid camera)
    {
        foreach (var source in _tubeSources.Values)
        {
            if (source.Player.AttachedEntity == actor && source.Capturing &&
                source.Channel.IsConnected && source.Player.Channel == source.Channel)
            {
                camera = source.Camera;
                return true;
            }
        }

        if (FindTripodRecording(actor) is { } tripod)
        {
            camera = tripod.Camera;
            return true;
        }

        return TryGetHandheldRecording(actor, out camera);
    }

    internal bool TryGetHandheldRecording(EntityUid actor, out EntityUid camera)
    {
        foreach (var (device, session) in _sessions)
        {
            if (session.Actor == actor && IsRecording(device, session))
            {
                camera = device;
                return true;
            }
        }

        camera = default;
        return false;
    }

    public IEnumerable<(EntityUid Actor, EntityUid Camera, ICommonSession Session, int CaptureId)> GetRecordings()
    {
        foreach (var (device, session) in _sessions)
        {
            if (session.Capture is { } capture && IsRecording(device, session) &&
                TryComp<ActorComponent>(session.Actor, out var actor))
                yield return (session.Actor, device, actor.PlayerSession, capture.Id);
        }

        foreach (var recording in GetTripodRecordings())
            yield return recording;
    }

    internal IEnumerable<(EntityUid Actor, EntityUid Camera, ICommonSession Session, int CaptureId)> GetTripodRecordings()
    {
        foreach (var source in _tubeSources.Values)
        {
            if (source.Capturing && source.Channel.IsConnected && source.Player.Channel == source.Channel)
                yield return (source.Player.AttachedEntity ?? source.Actor, source.Camera, source.Player, source.Generation);
        }

        foreach (var (tripod, job) in _tripodJobs)
        {
            if (IsTripodRecording(tripod, job))
                yield return (job.Actor, job.Camera, job.Session, job.Id);
        }
    }

    private bool IsRecording(EntityUid device, UiSession session)
        => session.Capture is { Recording: true } capture && _media.Enabled &&
            (_timing.CurTime - capture.Started).TotalMilliseconds < DigitalCameraLimits.MaxDurationMs &&
            CanUseCamera(device, session.Actor) && _ui.IsUiOpen(device, UiKey, session.Actor);

    private bool ViewFile(EntityUid device, UiSession session, int id)
    {
        if (!TryGetMedia(device, id, out var blob))
            return false;

        if (!_media.Enabled)
        {
            Notice(device, session, "dl-camera-transport-offline");
            return false;
        }

        CancelDownload(session);
        var transferId = ++_nextOperationId;
        if (!_media.OfferDownload(session.Actor, transferId, blob.Bytes))
        {
            Notice(device, session, "dl-camera-transfer-failed");
            return false;
        }

        session.DownloadId = transferId;
        session.DownloadFileId = id;
        _ui.ServerSendUiMessage(device, UiKey,
            new CameraDownloadMessage(id, transferId, blob.Video, blob.Bytes.Length), session.Actor);
        return true;
    }

    private void CancelDownload(UiSession session)
    {
        if (session.DownloadId == 0)
            return;

        _media.Cancel(session.Actor, session.DownloadId);
        session.DownloadId = 0;
        session.DownloadFileId = 0;
    }

    private void DeleteFromUi(EntityUid device, UiSession session, int id)
    {
        if (session.DownloadFileId == id)
            CancelDownload(session);
        if (!DeleteFile(device, id))
            return;

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Digital camera media {id} deleted by {ToPrettyString(session.Actor):user} from {ToPrettyString(device):device}");
        RefreshGallery(device);
    }

    private void CopyFromCamera(Entity<DigitalCameraGalleryComponent> computer, UiSession session, int id)
    {
        if (HasComp<DigitalCameraComponent>(computer) || session.PairedCamera is not { } source ||
            !CanUseCamera(source, session.Actor))
            return;

        if (CopyFile(source, id, computer) is not { } copyId)
            return;
        if (copyId == 0)
        {
            Notice(computer, session, "dl-camera-memory-full");
            return;
        }

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Digital camera media {id} copied as {copyId} by {ToPrettyString(session.Actor):user} from {ToPrettyString(source):source} to {ToPrettyString(computer.Owner):destination}");
        RefreshGallery(computer);
    }
}
