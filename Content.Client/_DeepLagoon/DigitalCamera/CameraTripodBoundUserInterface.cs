using System.Numerics;
using Content.Client._DeepLagoon.WebUI;
using Content.Client.Popups;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Shared._DeepLagoon.DigitalCamera;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._DeepLagoon.DigitalCamera;

[UsedImplicitly]
public sealed class CameraTripodBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CameraCaptureSystem Capture => EntMan.System<CameraCaptureSystem>();
    private CameraMediaSystem Media => EntMan.System<CameraMediaSystem>();
    private TripodStateMessage? _state;
    private CameraTripodWindow? _controls;
    private TripodSaveProgress? _saveProgress;
    private DigitalCameraWindow? _codec;
    private bool _ready;
    private bool _browserUnavailable;
    private bool _requested;
    private bool _video;
    private bool _framingTube;
    private bool _encoding;
    private bool _stopping;
    private bool _uploading;
    private int _id;

    protected override void Open()
    {
        base.Open();
        _controls = this.CreateDisposableControl<CameraTripodWindow>();
        _controls.OnClose += OnClosed;
        _controls.Photo.OnPressed += _ => Aim(false);
        _controls.Video.OnPressed += _ => Aim(true);
        _controls.TubeFrame.OnPressed += _ => Aim(false, framingTube: true);
        _controls.Stop.OnPressed += _ => SendMessage(new TripodCommandMessage(TripodAction.Stop, id: _state?.CaptureId ?? 0));
        _controls.Eject.OnPressed += _ => SendMessage(new TripodCommandMessage(TripodAction.Eject));
        _controls.OpenCentered();
        SendMessage(new TripodCommandMessage(TripodAction.Refresh));
    }

    private void OnClosed()
    {
        // Closing the controls voluntarily must not stop a timed shot.
        if (_state?.Phase is TripodPhase.Countdown or TripodPhase.Capturing or TripodPhase.Uploading)
            return;
        Close();
    }

    private void PrepareCodec()
    {
        if (_codec != null)
            return;
        // A hidden Control receives no FrameUpdate in Robust. Keep the
        // trusted capture document ticking outside the visible window, without
        // intercepting input or attaching the player's eye to the remote feed.
        var host = this.CreateDisposableControl<LayoutContainer>();
        host.SetSize = new Vector2(680, 460);
        host.RectClipContent = true;
        host.MouseFilter = Control.MouseFilterMode.Ignore;
        LayoutContainer.SetPosition(host, new Vector2(-2048, -2048));
        _codec = this.CreateDisposableControl<DigitalCameraWindow>();
        _codec.Capture = Capture;
        _codec.Command = OnCodecCommand;
        _codec.BrowserUnavailable = () =>
        {
            _browserUnavailable = true;
            if (_controls != null && _state?.Phase == TripodPhase.Ready && !_ready)
                _controls.Status.Text = Loc.GetString("dl-camera-missing-browser");
        };
        _codec.SetSize = host.SetSize;
        host.AddChild(_codec);
        IoCManager.Resolve<IUserInterfaceManager>().WindowRoot.AddChild(host);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (_controls == null)
            return;

        if (message is CameraNoticeMessage notice)
        {
            if (_requested)
            {
                _requested = false;
                CancelPreview();
            }
            _controls.Status.Text = notice.Text;
            if (!_controls.Visible || !_controls.IsOpen || _state?.Phase == TripodPhase.Uploading)
                EntMan.System<PopupSystem>().PopupCursor(notice.Text);
            return;
        }

        if (message is not TripodStateMessage next)
            return;
        var previous = _state;
        _state = next;
        if (next.Phase == TripodPhase.Ready)
        {
            if (previous is { Phase: not TripodPhase.Ready } || _requested)
                Reset();
            PrepareCodec();
        }
        else if (next.Phase is TripodPhase.Busy or TripodPhase.Broadcasting)
        {
            if (Capture.IsAiming(Owner))
                CancelPreview();
        }
        else
        {
            if (_requested)
            {
                _requested = false;
                Capture.LockTripod(Owner);
                _controls.Visible = false;
            }
            if (_id == 0)
                _id = next.CaptureId;
            if (!_ready || _id <= 0 || _id != next.CaptureId || next.Video != _video ||
                !Capture.Owns(Owner) && !_uploading)
            {
                Fail(CameraClientFailure.StateMismatch);
                return;
            }

            if ((next.Phase is TripodPhase.Capturing or TripodPhase.Uploading) && !_uploading)
                ProcessCapture(next);
        }

        if (next.ShowControls || next.Phase is TripodPhase.Ready or TripodPhase.Busy or TripodPhase.Broadcasting)
        {
            _controls.Visible = true;
            if (!_controls.IsOpen)
                _controls.OpenCentered();
        }
        _controls.UpdateControls(next, _ready);
        if (_browserUnavailable && !_ready && next.Phase == TripodPhase.Ready)
            _controls.Status.Text = Loc.GetString("dl-camera-missing-browser");
    }

    private void Aim(bool video, bool framingTube = false)
    {
        if (_controls == null || _state is not { Phase: TripodPhase.Ready } state || !_ready || _requested ||
            video && !state.CanRecord || framingTube && !state.CanBroadcast)
            return;

        if (!framingTube)
        {
            if (!int.TryParse(_controls.Delay.LineEditControl.Text, out var seconds) || seconds is < 0 or > 60)
            {
                _controls.Status.Text = Loc.GetString("dl-tripod-invalid-time");
                return;
            }
            _controls.Delay.Value = seconds;
        }
        if (!Capture.Aim(Owner, video, state.Battery, Confirm, CancelPreview, Fail, state.Camera, framingTube: framingTube))
        {
            _controls.Status.Text = Loc.GetString("dl-tripod-occupied");
            return;
        }
        _video = video;
        _framingTube = framingTube;
        _controls.Visible = false;
    }

    private void Confirm()
    {
        if (_requested || _controls == null || _state?.Phase != TripodPhase.Ready)
            return;
        if (_framingTube)
        {
            var (offset, rotation, zoom) = Capture.GetTubeFrame();
            SendMessage(new TripodCommandMessage(TripodAction.SetTubeFrame, offset: offset, rotation: rotation, zoom: zoom));
            CancelPreview();
            return;
        }
        _requested = true;
        Capture.WaitForServer();
        SendMessage(new TripodCommandMessage(_video ? TripodAction.Record : TripodAction.Photo, _controls.Delay.Value));
    }

    private void CancelPreview()
    {
        if (_requested)
        {
            // Closing the BUI revokes an unacknowledged start on the server.
            _requested = false;
            Close();
            return;
        }
        if (Capture.Owns(Owner))
            Capture.Stop();
        if (_controls != null)
            _controls.Visible = true;
    }

    private void ProcessCapture(TripodStateMessage state)
    {
        if (_codec == null)
            return;

        var uploading = state.Phase == TripodPhase.Uploading;
        if (_stopping || _encoding && (!_video || !uploading))
            return;

        // Only the capture ID and codec mode are needed by the hidden page.
        var json = new TguiData().Bool("computer", false).Bool("online", true).Bool("paired", false)
            .Number("battery", state.Battery).Number("used", 0).Number("capacity", 67108864)
            .Array("files", Array.Empty<TguiData>()).Array("source", Array.Empty<TguiData>())
            .Number("capture", _id).Bool("recording", _video && !uploading).Bool("uploading", uploading);
        _codec.Execute("window.camera.state(" + json + ")");
        if (!_encoding)
        {
            _encoding = true;
            _codec.Bridge.Expect(_id, _video);
            _codec.Execute(_video ? "window.cameraCodec.start(true)" : "window.cameraCodec.start(false)");
            Capture.Start(Forward);
        }
        if (uploading && _video)
        {
            _stopping = true;
            Capture.FinishVideo();
            // The operator may have closed the controls or removed the camera.
            _saveProgress ??= this.CreateDisposableControl<TripodSaveProgress>();
            _saveProgress.ShowProgress(0);
            _codec.Execute($"window.cameraCodec.stop({state.CaptureDurationMs})");
        }
    }

    private void Forward(string json)
    {
        if (_encoding)
            _codec?.Execute("window.cameraCodec.event(" + json + ")");
    }

    private void OnCodecCommand(string command)
    {
        if (_codec == null || _controls == null)
            return;
        var parts = command.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[1], out var id))
            return;

        if (parts[0] == "ready" && !_ready)
        {
            _ready = true;
            _codec.ShowPage();
            if (_state != null)
                _controls.UpdateControls(_state, true);
            return;
        }
        if (id <= 0 || id != _id || !_encoding)
            return;

        var failure = CameraBridge.FailureCode(parts[0]);
        if (failure != CameraClientFailure.Unspecified)
            Fail(failure);
        else if (parts[0] == "stop" && _video && _state?.Phase == TripodPhase.Capturing)
            SendMessage(new TripodCommandMessage(TripodAction.Stop, id: id));
        else if (parts[0] == "done" && _state?.Phase == TripodPhase.Uploading)
        {
            _encoding = false;
            _uploading = true;
            if (Capture.Owns(Owner))
                Capture.Stop();
            var bytes = _codec.Bridge.Take(id);
            if (bytes == null || !Media.Upload(id, _video, bytes, percent =>
                {
                    if (_id == id)
                        _saveProgress?.ShowProgress(percent);
                }, ok =>
                {
                    if (!ok && _id == id)
                        Fail(CameraClientFailure.UploadUnavailable);
                }))
                Fail(bytes == null ? CameraClientFailure.MissingPayload : CameraClientFailure.UploadUnavailable);
        }
    }

    private void Fail() => Fail(CameraClientFailure.ViewLost);

    private void Fail(CameraClientFailure failure)
    {
        EntMan.System<PopupSystem>().PopupCursor(Loc.GetString("dl-camera-transfer-error"));
        if (_id > 0)
            SendMessage(new TripodCommandMessage(TripodAction.Cancel, id: _id, failure: failure));
        Reset();
        Close();
    }

    private void Reset()
    {
        if (_saveProgress != null)
            _saveProgress.Visible = false;
        if (Capture.Owns(Owner))
            Capture.Stop();
        var id = _id;
        _id = 0;
        _requested = _encoding = _stopping = _uploading = false;
        if (id > 0)
        {
            Media.Cancel(id);
            _codec?.Bridge.Expect(0, false);
            _codec?.Execute("window.cameraCodec.cancel()");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_controls != null)
                _controls.OnClose -= OnClosed;
            Reset();
            _controls = null;
            _codec = null;
        }
        base.Dispose(disposing);
    }
}

internal sealed class TripodSaveProgress : PanelContainer
{
    private readonly Label _label = new() { MouseFilter = MouseFilterMode.Ignore };
    private readonly ProgressBar _bar = new() { MinHeight = 6, MouseFilter = MouseFilterMode.Ignore };

    public TripodSaveProgress()
    {
        MouseFilter = MouseFilterMode.Ignore;
        Margin = new Thickness(0, 52, 0, 0);
        StyleClasses.Add(StyleNano.StyleClassTransparentBorderedWindowPanel);
        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            MouseFilter = MouseFilterMode.Ignore,
            Margin = new Thickness(10, 6),
            MinWidth = 230,
        };
        body.AddChild(_label);
        body.AddChild(_bar);
        AddChild(body);
        IoCManager.Resolve<IUserInterfaceManager>().StateRoot.AddChild(this);
        LayoutContainer.SetAnchorPreset(this, LayoutContainer.LayoutPreset.CenterTop);
        LayoutContainer.SetGrowHorizontal(this, LayoutContainer.GrowDirection.Both);
    }

    internal void ShowProgress(int percent)
    {
        Visible = percent < 100;
        _label.Text = Loc.GetString("dl-tripod-saving-progress", ("percent", percent));
        _bar.Value = percent;
    }
}

public sealed class CameraTripodWindow : FancyWindow
{
    internal readonly Label Status = new();
    internal readonly SpinBox Delay = new() { IsValid = n => n is >= 0 and <= 60, Value = 0 };
    internal readonly Button Photo = new() { Text = Loc.GetString("dl-tripod-photo"), HorizontalExpand = true };
    internal readonly Button Video = new() { Text = Loc.GetString("dl-tripod-video"), HorizontalExpand = true };
    internal readonly Button TubeFrame = new() { Text = Loc.GetString("dl-tripod-tube-frame"), HorizontalExpand = true };
    internal readonly Button Stop = new() { Text = Loc.GetString("dl-tripod-stop"), Visible = false };
    internal readonly Button Eject = new() { Text = Loc.GetString("dl-tripod-eject") };
    private readonly BoxContainer _timing;
    private readonly BoxContainer _modes;

    public CameraTripodWindow()
    {
        Title = Loc.GetString("dl-tripod-window");
        MinSize = new Vector2(380, 210);
        var body = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 10 };
        ContentsContainer.AddChild(body);
        body.AddChild(Status);
        _timing = new BoxContainer { SeparationOverride = 12 };
        _timing.AddChild(new Label { Text = Loc.GetString("dl-tripod-delay"), HorizontalExpand = true });
        _timing.AddChild(Delay);
        body.AddChild(_timing);
        _modes = new BoxContainer { SeparationOverride = 8 };
        _modes.AddChild(Photo);
        _modes.AddChild(Video);
        _modes.AddChild(TubeFrame);
        body.AddChild(_modes);
        body.AddChild(Stop);
        body.AddChild(Eject);
        Photo.Disabled = Video.Disabled = TubeFrame.Disabled = Eject.Disabled = true;
        Status.Text = Loc.GetString("dl-camera-connecting");
    }

    internal void UpdateControls(TripodStateMessage state, bool ready)
    {
        var setup = state.Phase == TripodPhase.Ready;
        _timing.Visible = _modes.Visible = setup;
        Video.Visible = state.CanRecord;
        TubeFrame.Visible = state.CanBroadcast;
        Photo.Disabled = Video.Disabled = TubeFrame.Disabled = !setup || !ready || state.Battery <= 0;
        Eject.Disabled = state.Camera == NetEntity.Invalid;
        Stop.Visible = !setup && state.Phase != TripodPhase.Uploading;
        Status.Text = state.Phase switch
        {
            TripodPhase.Ready when !ready => Loc.GetString("dl-camera-connecting"),
            TripodPhase.Ready => Loc.GetString("dl-tripod-ready", ("charge", state.Battery)),
            TripodPhase.Countdown => Loc.GetString("dl-tripod-countdown", ("seconds", state.Seconds)),
            TripodPhase.Broadcasting => Loc.GetString("dl-tripod-tube-live"),
            TripodPhase.Capturing => Loc.GetString("dl-tripod-recording", ("seconds", state.Seconds)),
            TripodPhase.Uploading when state.Video => Loc.GetString("dl-tripod-saving-busy"),
            TripodPhase.Uploading => Loc.GetString("dl-camera-viewfinder-waiting"),
            _ => Loc.GetString("dl-tripod-occupied"),
        };
    }
}
