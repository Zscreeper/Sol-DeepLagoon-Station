using System.Linq;
using System.Numerics;
using System.Text;
using Content.Client._DeepLagoon.WebUI;
using Content.Client.GameTicking.Managers;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared._DeepLagoon.DigitalCamera;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.DigitalCamera;

[UsedImplicitly]
public sealed partial class DigitalCameraBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private DigitalCameraWindow? _window;
    private DigitalCameraState? _state;
    private int _captureId;
    private int _downloadId;
    private bool _ready;
    private bool _recording;
    private bool _capturing;
    private bool _video;
    private bool _requested;
    private bool _discardRequest;
    private bool _stopRequested;
    private int _battery;
    private CameraMediaSystem Media => EntMan.System<CameraMediaSystem>();
    private CameraCaptureSystem Capture => EntMan.System<CameraCaptureSystem>();

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<DigitalCameraWindow>();
        if (EntMan.HasComponent<DigitalCameraComponent>(Owner))
            RestoreCameraWindow(_window);
        _window.Capture = Capture;
        _window.Command = OnCommand;
    }

    // The engine remembers the position before Dispose can restore a gallery hidden
    // behind the viewfinder. Keep a reachable title bar when reopening that camera.
    internal static void RestoreCameraWindow(Control window)
    {
        if (window.Parent is not { } root)
            return;

        var size = Vector2.Max(window.DesiredSize, window.SetSize);
        var pos = window.Position;
        if (pos.X + size.X >= 48 && pos.X <= root.Width - 48 && pos.Y >= 0 && pos.Y <= root.Height - 24)
            return;

        LayoutContainer.SetPosition(window, Vector2.Max(Vector2.Zero, (root.Size - size) / 2));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (ReceiveAppearance(message) || ReceiveNotes(message) || ReceiveBrowser(message) || ReceiveSite(message))
            return;

        switch (message)
        {
            case CameraStateMessage update:
                _state = update.State;
                if (_state.Computer)
                    _window?.EnableDesktop();
                _battery = _state.Battery;
                _networkEnabled = _state.NetworkEnabled;
                SetNetworkConnected(_state.NetworkConnected);
                Publish();
                break;
            case CameraBatteryMessage charge:
                _battery = charge.Battery;
                Capture.UpdateBattery(Owner, _battery);
                Execute($"window.camera.battery({_battery})");
                break;
            case CameraNoticeMessage notice:
                if (_requested)
                {
                    _requested = _discardRequest = false;
                    if (_video)
                        EndAim();
                    else
                        Capture.PhotoFinished(Owner);
                }
                Error(notice.Text);
                break;
            case CameraDownloadMessage download when _ready:
                Download(download);
                break;
        }
    }

    private void Execute(string script)
    {
        if (_ready)
            _window?.Execute(script);
    }

    private void Error(string text)
    {
        Capture.Notice(Owner, text);
        Execute("window.camera.error(" + GameWebView.Quote(text) + ")");
    }
    private void Progress(int value) => Execute($"window.camera.progress({Math.Clamp(value, 0, 100)})");

    private static IEnumerable<TguiData> Catalog(CameraFileInfo[] files) =>
        files.Select(file => new TguiData().Number("id", file.Id).Bool("video", file.Video)
            .Number("size", file.Size).Number("ms", file.DurationMs).Bool("artworkSize", file.ArtworkSize)
            .String("title", file.Title));

    private void Publish()
    {
        if (!_ready || _state is not { } state || _window == null)
            return;

        Capture.UpdateBattery(Owner, _battery);
        if (_requested && state.CaptureId > 0)
        {
            _requested = false;
            if (_discardRequest)
            {
                _discardRequest = false;
                SendMessage(new CameraCommandMessage(CameraAction.Cancel, state.CaptureId));
                return;
            }
        }
        var deviceName = EntMan.GetComponent<MetaDataComponent>(Owner).EntityName;
        var propertyTerminal = EntMan.HasComponent<ApartmentTerminalComponent>(Owner);
        _window.Title = propertyTerminal ? Loc.GetString("dl-property-workshop-verb") :
            state.Computer && state.RoomMedia == LagoonRoomMediaKind.None
                ? Loc.GetString(state.Laptop ? "dl-camera-laptop" : "dl-camera-gallery") : deviceName;
        if (state.Computer && state.RoomMedia == LagoonRoomMediaKind.None && _window.StationSeconds == null)
        {
            var ticker = EntMan.System<ClientGameTicker>();
            var timing = IoCManager.Resolve<IGameTiming>();
            _window.StationSeconds = () => Math.Max(0, (int) (timing.CurTime - ticker.RoundStartTimeSpan).TotalSeconds);
        }

        var data = new TguiData().Bool("computer", state.Computer).Bool("laptop", state.Laptop)
            .Bool("propertyTerminal", propertyTerminal)
            .String("deviceName", deviceName).Bool("canRecord", state.CanRecord).Bool("online", state.Online).Bool("openImport", state.OpenImport).Number("scannedArtwork", state.ScannedArtwork)
            .Number("roomMedia", (int) state.RoomMedia).Number("battery", _battery).Number("used", state.Used).Number("capacity", state.Capacity)
            .Bool("paired", state.Paired).Number("pairedUsed", state.PairedUsed)
            .Bool("streamLinked", state.StreamLinked).Bool("streamMounted", state.StreamMounted)
            .Bool("streamReady", state.StreamReady).String("streamTitle", state.StreamTitle)
            .String("streamIssue", state.StreamIssue)
            .Array("files", Catalog(state.Files)).Array("source", Catalog(state.Source))
            .Number("capture", state.CaptureId).Bool("recording", state.Recording)
            .Bool("uploading", state.Uploading);
        // An editor export uses the gallery's upload bridge but never owns
        // the game viewport. Arm it before the document receives the grant.
        if (state.Computer)
        {
            var propertyStartup = "";
            if (!state.Laptop)
            {
                var appearance = EntMan.System<SharedAppearanceSystem>();
                data.Number("propertyTheme", appearance.TryGetData<int>(Owner, LagoonPropertyDesktopVisuals.Theme, out var theme) ? theme : -1)
                    .Number("propertySplash", appearance.TryGetData<int>(Owner, LagoonPropertyDesktopVisuals.Splash, out var splash) ? splash : -1);
                if (appearance.TryGetData<string>(Owner, LagoonPropertyDesktopVisuals.SplashText, out var splashText))
                    propertyStartup = $"window.lagoonProperty?.startupText({GameWebView.Quote(splashText)});";
            }
            if (state.CaptureId != _captureId)
            {
                ClearCapture();
                if (state is { Online: true, Uploading: true, CaptureId: > 0 })
                {
                    _captureId = state.CaptureId;
                    _capturing = true;
                    _video = false;
                    _window.Bridge.Expect(_captureId, false, DigitalCameraLimits.MaxEditorBytes);
                }
            }
            Execute(propertyStartup + "window.camera.state(" + data + ");" + NetworkScript);
            if (state.RoomMedia == LagoonRoomMediaKind.None && !_appearanceStarted)
            {
                _appearanceStarted = true;
                Execute("window.lagoonStyle?.start()");
            }
            return;
        }

        Execute("window.camera.state(" + data + ")");

        if (state.CaptureId != _captureId)
        {
            ClearCapture();
            if (state.CaptureId <= 0 || state.Computer || !state.Online)
                return;
            _captureId = state.CaptureId;
            _video = _recording = state.Recording;
            if (!Capture.Owns(Owner) && !BeginAim(_video))
            {
                Abort(_captureId, CameraClientFailure.ViewLost);
                return;
            }
            _capturing = true;
            _window.Bridge.Expect(_captureId, _video);
            Execute(_video ? "window.cameraCodec.start(true)" : "window.cameraCodec.start(false)");
            var capture = _captureId;
            Capture.Start(json =>
            {
                if (_captureId == capture && _capturing)
                    Execute("window.cameraCodec.event(" + json + ")");
            });
        }
        else if (_recording && state.Uploading)
        {
            _recording = false;
            Capture.FinishVideo();
            Execute($"window.cameraCodec.stop({state.CaptureDurationMs})");
        }
    }

    private bool BeginAim(bool video)
    {
        if (video && _state is not { CanRecord: true })
            return false;

        if (_requested || _state is not { Computer: false, Online: true } ||
            !Capture.Aim(Owner, video, _battery, Shutter, CancelAim, LoseAim, gallery: _window))
            return false;
        _video = video;
        _stopRequested = false;
        return true;
    }

    private void Shutter()
    {
        if (_requested || _stopRequested || !Capture.IsAiming(Owner))
            return;
        if (_captureId == 0)
        {
            _requested = true;
            Capture.WaitForServer();
            SendMessage(new CameraCommandMessage(_video ? CameraAction.Record : CameraAction.Photo));
        }
        else if (_recording)
        {
            _stopRequested = true;
            Capture.WaitForServer();
            SendMessage(new CameraCommandMessage(CameraAction.Stop, _captureId));
        }
    }

    private void EndAim()
    {
        if (Capture.Owns(Owner))
            Capture.Stop();
    }

    private void CancelAim()
    {
        if (_window == null || !Capture.IsAiming(Owner))
            return;
        if (!_video && (_requested || _captureId != 0))
        {
            // Esc closes only the overlay. The shot was already requested
            // and must finish even if the server reply is still in transit.
            Capture.HideFinder(Owner);
            return;
        }
        LoseAim(CameraClientFailure.Unspecified);
    }

    private void LoseAim() => LoseAim(CameraClientFailure.ViewLost);

    private void LoseAim(CameraClientFailure failure)
    {
        _discardRequest = _requested;
        if (_captureId > 0)
        {
            SendMessage(new CameraCommandMessage(CameraAction.Cancel, _captureId, failure: failure));
            ClearCapture();
        }
        EndAim();
        Execute("window.camera.cancelAim()");
    }

    internal static string? ReadTitle(string encoded)
    {
        if (encoded.Length > 344)
            return null;
        try
        {
            var value = encoded.Replace('-', '+').Replace('_', '/');
            value += new string('=', (4 - value.Length % 4) % 4);
            var title = Encoding.UTF8.GetString(Convert.FromBase64String(value)).Trim();
            return DigitalCameraLimits.IsValidTitle(title) ? title : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void OnCommand(string command)
    {
        if (OnAppearanceCommand(command) || OnNotesCommand(command) || OnSiteCommand(command) || OnBrowserCommand(command))
            return;

        // The last field is a monotonic nonce so CEF never serves a cached command response.
        var parts = command.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[1], out var id) || id < 0 ||
            !int.TryParse(parts[2], out _) || _window == null)
            return;
        if (parts[0] == "ready")
        {
            if (_ready)
                return;
            _ready = true;
            _window.ShowPage();
            Execute("window.camera.language(" + GameWebView.Quote(Loc.GetString("dl-camera-language")) + ")");
            Publish();
            PublishTwinkerBadge();
            PublishTubeBadge();
            PublishDLChatBadge();
            SendMessage(new CameraCommandMessage(CameraAction.Refresh));
            return;
        }
        if (!_ready || _state == null)
            return;

        switch (parts[0])
        {
            case "room-stop" when _state.RoomMedia != LagoonRoomMediaKind.None:
                _window.ClearTubeMedia();
                break;
            case "desktop-notice" when _state.Computer && id is >= 0 and <= 6:
                _desktopNotice = id;
                break;
            case "desktop-shutdown" when _state.Computer && id is >= 0 and <= 3:
                _desktopShutdown = id;
                break;
            case "desktop-tone" when _state.Computer:
                PlayDesktopTone(id);
                break;
            case "done" when id > 0 && id == _driveGrant:
                UploadDrive(id);
                break;
            case "cancel" when id > 0 && id == _driveGrant:
                ClearDriveAccess();
                break;
            case "done" when id > 0 && id == _tubeGrant:
                UploadTubeFrame(id);
                break;
            case "cancel" when id > 0 && id == _tubeGrant:
                FinishTubeFrame(id, false);
                break;
            case "done" when id == _captureId && id > 0 && _state.Uploading:
                Upload(id);
                break;
            case var commandName when id == _captureId && id > 0 &&
                                      CameraBridge.FailureCode(commandName) != CameraClientFailure.Unspecified:
                Abort(id, CameraBridge.FailureCode(commandName));
                break;
            case "stop" when _recording && id == _captureId:
                SendMessage(new CameraCommandMessage(CameraAction.Stop, id));
                break;
            case "photo" or "record" when _captureId == 0:
                if (BeginAim(parts[0] == "record"))
                    Execute("window.camera.aim()");
                else
                    Error(Loc.GetString("dl-camera-transfer-error"));
                break;
            case "view" when _captureId == 0:
                SendMessage(new CameraCommandMessage(CameraAction.View, id));
                break;
            case "editor-open" when _state.Computer && _captureId == 0 && id > 0:
                SendMessage(new CameraCommandMessage(CameraAction.OpenEditor, id));
                break;
            case "editor-layer" when _state.Computer && _captureId == 0 && id > 0:
                SendMessage(new CameraCommandMessage(CameraAction.EditorLayer, id));
                break;
            case "editor-close" when _state.Computer:
                SendMessage(new CameraCommandMessage(CameraAction.CloseEditor));
                break;
            case "edit" when _state.Computer && _captureId == 0:
                SendMessage(new CameraCommandMessage(CameraAction.Edit, id));
                break;
            case "unlink" when _state.Computer && _state.StreamLinked:
                SendMessage(new CameraCommandMessage(CameraAction.Unlink));
                break;
            case var rename when _captureId == 0 && id > 0 && rename.StartsWith("rename-", StringComparison.Ordinal):
                if (ReadTitle(rename[7..]) is { } fileTitle)
                    SendMessage(new CameraCommandMessage(CameraAction.RenameFile, id, fileTitle));
                else
                    Error(Loc.GetString("dl-camera-transfer-error"));
                break;
            case var name when _state.Computer && _state.StreamLinked && name.StartsWith("title-", StringComparison.Ordinal):
                if (ReadTitle(name[6..]) is { } title)
                    SendMessage(new CameraCommandMessage(CameraAction.Title, title: title));
                else
                    Error(Loc.GetString("dl-tripod-title-invalid"));
                break;
            case "copy" when _state.Paired:
                SendMessage(new CameraCommandMessage(CameraAction.Copy, id));
                break;
            case "delete" when _captureId == 0:
                SendMessage(new CameraCommandMessage(CameraAction.Delete, id));
                break;
            case "refresh":
                SendMessage(new CameraCommandMessage(CameraAction.Refresh));
                break;
        }
    }

    private void Upload(int id)
    {
        if (!_capturing || _window == null)
            return;
        _capturing = false;
        if (_video)
            EndAim();
        var bytes = _window.Bridge.Take(id);
        // The large transport is used for lossless editor input. Its server
        // grant still validates the payload as an image, not a recording.
        if (bytes == null || !Media.Upload(id, _video || _state?.Computer == true, bytes,
                progress => { if (_captureId == id) Progress(progress); },
                ok => { if (_captureId == id && !ok) Abort(id, CameraClientFailure.UploadUnavailable); }))
            Abort(id, bytes == null ? CameraClientFailure.MissingPayload : CameraClientFailure.UploadUnavailable);
    }

    private void Download(CameraDownloadMessage file)
    {
        CancelDownload();
        _downloadId = file.TransferId;
        if (!Media.Receive(file.TransferId, file.Video, file.Size,
                progress => { if (_downloadId == file.TransferId) Progress(progress); },
                bytes =>
                {
                    if (_window == null || _downloadId != file.TransferId)
                        return;
                    _downloadId = 0;
                    if (bytes == null || bytes.Length != file.Size)
                    {
                        Error(Loc.GetString("dl-camera-transfer-error"));
                        return;
                    }

                    _window.Bridge.SetPlayback(file.TransferId, bytes);
                    Execute($"window.camera.play({file.Id},{file.TransferId},{(file.Video ? 1 : 0)})");
                }))
        {
            _downloadId = 0;
            Error(Loc.GetString("dl-camera-transfer-error"));
        }
    }

    private void Abort(int id, CameraClientFailure failure)
    {
        if (id <= 0 || id != _captureId)
            return;
        SendMessage(new CameraCommandMessage(CameraAction.Cancel, id, failure: failure));
        ClearCapture();
        Error(Loc.GetString("dl-camera-transfer-error"));
    }

    private void CancelDownload()
    {
        var id = _downloadId;
        _downloadId = 0;
        if (id > 0)
            Media.Cancel(id);
        _window?.Bridge.SetPlayback(0, null);
    }

    private void ClearCapture()
    {
        if (_captureId == 0)
            return;
        var id = _captureId;
        _captureId = 0;
        _recording = false;
        if (_video)
            EndAim();
        else
            Capture.PhotoFinished(Owner);
        _capturing = false;
        _window?.Bridge.Expect(0, false);
        Media.Cancel(id);
        Execute("window.cameraCodec.cancel()");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_desktopShutdown > 0)
            {
                PlayDesktopTone(_desktopShutdown, shutdown: true);
                _desktopShutdown = 0;
            }
            EndAim();
            ClearCapture();
            CancelDownload();
            _ready = false;
            ClearTubeAccess();
            ClearDriveAccess();
            CloseSitePrompt();
            _window = null;
        }
        base.Dispose(disposing);
    }
}
