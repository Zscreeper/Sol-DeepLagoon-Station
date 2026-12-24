using System.Numerics;
using System.Threading;
using Content.Client._DeepLagoon.WebUI;
using Robust.Client.UserInterface;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Asynchronous;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class CameraCaptureSystem
{
    [Dependency] private IClientNetManager _tubeNet = default!;
    [Dependency] private ITransferManager _tubeTransfer = default!;
    [Dependency] private ITaskManager _tubeTasks = default!;

    private TubeSourceState? _tubeState;
    private LayoutContainer? _tubeHost;
    private DigitalCameraWindow? _tubeCodec;
    private TimeSpan _tubeDeadline;
    private bool _tubeCodecReady;
    private bool _tubeCapturing;
    private INetChannel? _tubeChannel;
    private sealed class TubeUpload(INetChannel channel)
    {
        public readonly INetChannel Channel = channel;
    }

    private TubeUpload? _tubeSend;

    private void InitializeTubeClient()
    {
        SubscribeNetworkEvent<TubeSourceState>(OnTubeSourceState);
        _tubeNet.Disconnect += OnTubeDisconnected;
    }

    private void ShutdownTubeClient()
    {
        _tubeNet.Disconnect -= OnTubeDisconnected;
        StopTubeClient();
        _tubeSend = null;
    }

    private void OnTubeDisconnected(object? sender, NetDisconnectedArgs e)
    {
        if (_tubeChannel == e.Channel)
            StopTubeClient();
        if (_tubeSend?.Channel == e.Channel)
            _tubeSend = null;
    }

    internal (Vector2 Offset, float Rotation, float Zoom) GetTubeFrame() =>
        ((-_mountRotation).RotateVec(_offset),
            (float) (_rotation + _mountRotation).Reduced().Theta, _zoom);

    private void OnTubeSourceState(TubeSourceState message)
    {
        if (!message.Active)
        {
            if (_tubeState?.Generation == message.Generation)
                StopTubeClient();
            return;
        }

        StopTubeClient();
        if (_viewport != null)
        {
            RaiseNetworkEvent(new TubeSourceFailed(message.Generation));
            return;
        }

        if (_tubeNet.ServerChannel is not { IsConnected: true } channel)
            return;

        _tubeState = message;
        _tubeChannel = channel;
        _tubeDeadline = _timing.RealTime + TimeSpan.FromSeconds(9);
        var host = new LayoutContainer
        {
            SetSize = new Vector2(680, 460),
            RectClipContent = true,
            MouseFilter = Control.MouseFilterMode.Ignore,
        };
        LayoutContainer.SetPosition(host, new Vector2(-2048, -2048));
        var codec = new DigitalCameraWindow
        {
            Capture = this,
            SetSize = host.SetSize,
            Command = OnTubeCodecCommand,
            BrowserUnavailable = () => _ui.DeferAction(() =>
            {
                if (_tubeState == message)
                    FailTubeClient();
            }),
        };
        _tubeHost = host;
        _tubeCodec = codec;
        host.AddChild(codec);
        _ui.WindowRoot.AddChild(host);
    }

    private void UpdateTubeClient()
    {
        if (_tubeState is not { } state || _tubeCapturing)
            return;
        if (_timing.RealTime >= _tubeDeadline)
        {
            FailTubeClient();
            return;
        }
        if (!_tubeCodecReady || _tubeCodec is not { } codec || _timing.TickRate == 0 ||
            !TryGetEntity(state.Tripod, out var tripod) ||
            !TryComp<TransformComponent>(tripod, out var transform) || transform.MapID == MapId.Nullspace)
            return;

        if (_viewport != null)
        {
            FailTubeClient();
            return;
        }

        _camera = tripod.Value;
        _mounted = _video = _tubeCapturing = true;
        _mediaSource = state.Camera;
        _offset = state.Offset;
        _rotation = new Angle(state.Rotation);
        _mountRotation = Angle.Zero;
        _zoom = state.Zoom;
        _map = transform.MapID;
        _rate = _timing.TickRate;
        _viewport = new CameraCaptureViewport(_clyde, _tubeTasks);
        _cancel = FailTubeClient;

        codec.Bridge.Expect(state.Generation, true, TubeSourceProtocol.MaxSegmentBytes);
        var json = new TguiData().Bool("computer", false).Bool("online", true).Bool("paired", false)
            .Number("battery", 100).Number("used", 0).Number("capacity", TubeSourceProtocol.MaxSegmentBytes)
            .Array("files", Array.Empty<TguiData>()).Array("source", Array.Empty<TguiData>())
            .Number("capture", state.Generation).Bool("recording", true).Bool("uploading", true);
        codec.Execute("window.camera.state(" + json + ")");
        codec.Execute("window.cameraCodec.start(true,true)");
        Start(eventJson => codec.Execute("window.cameraCodec.event(" + eventJson + ")"));
        RaiseNetworkEvent(new TubeSourceReady(state.Generation));
    }

    private void OnTubeCodecCommand(string command)
    {
        if (_tubeState is not { } state || _tubeCodec is not { } codec)
            return;

        var parts = command.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[1], out var id))
            return;

        if (parts[0] == "ready" && !_tubeCodecReady)
        {
            _tubeCodecReady = true;
            codec.ShowPage();
            return;
        }
        if (id != state.Generation)
            return;
        if (parts[0] == "cancel")
            FailTubeClient();
        else if (parts[0] == "done")
        {
            var bytes = codec.Bridge.Take(id);
            codec.Bridge.Expect(id, true, TubeSourceProtocol.MaxSegmentBytes);
            if (bytes != null && _tubeSend == null)
                UploadTubeSegment(state, bytes);
        }
    }

    private async void UploadTubeSegment(TubeSourceState state, byte[] bytes)
    {
        if (_tubeChannel is not { IsConnected: true } channel || channel != _tubeNet.ServerChannel)
            return;

        var upload = new TubeUpload(channel);
        _tubeSend = upload;
        try
        {
            await using var stream = _tubeTransfer.StartTransfer(channel, TubeSourceProtocol.UploadKey);
            // Cancelling a send can abort the shared Robust transfer socket. Keep one bounded write in flight.
            await CameraMediaProtocol.WriteBlock(stream, state.Generation, bytes.Length, bytes, CancellationToken.None);
        }
        catch (Exception)
        {
            // The ring can skip a segment when the transfer is congested.
        }
        finally
        {
            _tubeTasks.RunOnMainThread(() =>
            {
                if (_tubeSend == upload)
                    _tubeSend = null;
            });
        }
    }

    private void FailTubeClient()
    {
        if (_tubeState is not { } state)
            return;

        var channel = _tubeChannel;
        StopTubeClient();
        if (channel is { IsConnected: true } && channel == _tubeNet.ServerChannel)
            RaiseNetworkEvent(new TubeSourceFailed(state.Generation));
    }

    private void StopTubeClient()
    {
        _tubeState = null;
        _tubeChannel = null;
        _tubeCodecReady = false;
        if (_tubeCapturing)
        {
            _tubeCapturing = false;
            Stop();
        }

        var host = _tubeHost;
        _tubeCodec?.Execute("window.cameraCodec.cancel()");
        _tubeCodec = null;
        _tubeHost = null;
        host?.Orphan();
        host?.Dispose();
    }
}
