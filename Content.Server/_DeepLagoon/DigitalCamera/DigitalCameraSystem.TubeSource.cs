using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private const int MaxTubeSources = 8;
    private static readonly TimeSpan TubeOutage = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TubeWarmup = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan TubeUploadLifetime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TubeReceiveInterval = TimeSpan.FromMilliseconds(1500);

    private readonly record struct TubeFrame(Vector2 Offset, float Rotation, float Zoom);
    private sealed class TubeSource(long id, EntityUid computer, EntityUid tripod, EntityUid camera,
        EntityUid actor, ICommonSession player, TubeFrame frame, TimeSpan now)
    {
        public readonly long Id = id;
        public readonly EntityUid Computer = computer;
        public EntityUid Tripod = tripod;
        public EntityUid Camera = camera;
        public readonly EntityUid Actor = actor;
        public readonly ICommonSession Player = player;
        public readonly INetChannel Channel = player.Channel;
        public bool Connected => Player.Status != SessionStatus.Disconnected &&
                                 Channel.IsConnected && Player.Channel == Channel;
        public TubeFrame Frame = frame;
        public readonly Queue<(int Sequence, byte[] Data)> Ring = new(TubeSourceProtocol.RingSize);
        public TimeSpan LastCharge = now;
        public TimeSpan LastSegment;
        public TimeSpan NextUpload;
        public TimeSpan? NoSignalSince;
        public int Generation;
        public int Sequence;
        public bool Subscribed;
        public bool Capturing;
    }

    private readonly Dictionary<EntityUid, TubeFrame> _tubeFrames = new();
    private readonly Dictionary<long, TubeSource> _tubeSources = new();
    private readonly Dictionary<EntityUid, TubeSource> _tubeTripods = new();
    private readonly Dictionary<INetChannel, TubeSource> _tubePublishers = new();
    private readonly Dictionary<INetChannel, int> _tubeReading = new();
    private readonly HashSet<INetChannel> _tubeValidating = new();
    private readonly SemaphoreSlim _tubeValidators = new(2);
    private int _tubeBufferedReads;
    private readonly List<TubeSource> _tubeUpdates = new(MaxTubeSources);

    private void InitializeTubeSources()
    {
        _siteTransfers.RegisterTransferMessage(TubeSourceProtocol.UploadKey, ReceiveTubeSegment, NetMessageAccept.Server);
        SubscribeNetworkEvent<TubeSourceFailed>(OnTubeSourceFailed);
        SubscribeNetworkEvent<TubeSourceReady>(OnTubeSourceReady);
    }

    private void SetTubeFrame(EntityUid tripod, TripodCommandMessage message)
    {
        if (_tubeTripods.ContainsKey(tripod) || !float.IsFinite(message.Offset.X) ||
            !float.IsFinite(message.Offset.Y) || message.Offset.LengthSquared() > 9.01f ||
            !float.IsFinite(message.Rotation) || Math.Abs(message.Rotation) > MathF.Tau ||
            !float.IsFinite(message.Zoom) || message.Zoom is < 1f or > 4f)
            return;

        _tubeFrames[tripod] = new TubeFrame(message.Offset, message.Rotation, message.Zoom);
        TripodNotice(tripod, message.Actor, "dl-tripod-tube-frame-saved");
    }

    internal bool CanStartTube(EntityUid computer, EntityUid actor) => TubeStartIssue(computer, actor) == "";

    internal string TubeStartIssue(EntityUid computer, EntityUid actor) =>
        TubeStartIssue(computer, actor, out _, out _, out _, out _);

    // Empty means ready. The device, studio and final start all use the same checks.
    private string TubeStartIssue(EntityUid computer, EntityUid actor, out EntityUid tripod, out EntityUid camera,
        out ICommonSession? player, out TubeFrame frame)
    {
        tripod = default;
        camera = default;
        player = null;
        frame = default;
        if (_roundEnded || !SecureCredentials)
            return "offline";
        if (!CanUseDevice(computer, actor) || !TryComp<ActorComponent>(actor, out var controller) ||
            !controller.PlayerSession.Channel.IsConnected)
            return "access";
        if (!_computerLinks.TryGetValue(computer, out var link))
            return "link";

        camera = link.Camera;
        if (!TryComp<DigitalCameraComponent>(camera, out var settings) || !settings.CanBroadcast)
            return "camera";
        player = controller.PlayerSession;
        if (!_mountedTripods.TryGetValue(camera, out tripod) || TerminatingOrDeleted(tripod) ||
            !Transform(tripod).Anchored || Transform(tripod).MapID == Robust.Shared.Map.MapId.Nullspace)
            return "mount";
        if (_tubeTripods.ContainsKey(tripod))
            return "active";
        if (!HasCameraPower(camera))
            return "power";
        if (!_tubeFrames.TryGetValue(tripod, out frame))
            return "frame";
        if (_tripodJobs.ContainsKey(tripod) || ActorHasCapture(actor) ||
            _tubeSources.Values.Any(source => source.Player.UserId == controller.PlayerSession.UserId))
            return "busy";
        if (_tubeSources.Count >= MaxTubeSources)
            return "limit";
        if (!_network.HasCoverage(tripod) || !_network.HasCoverage(computer))
            return "signal";
        return "";
    }

    internal bool StartTube(EntityUid computer, EntityUid actor, long broadcastId)
    {
        if (broadcastId <= 0 || _tubeSources.ContainsKey(broadcastId) ||
            TubeStartIssue(computer, actor, out var tripod, out var camera, out var player, out var frame) != "" ||
            player == null)
            return false;

        var source = new TubeSource(broadcastId, computer, tripod, camera, actor, player, frame, _timing.CurTime);
        _tubeSources.Add(broadcastId, source);
        _tubeTripods.Add(tripod, source);
        _tubePublishers.Add(source.Channel, source);
        SetTripodRecording(tripod, camera, true);
        ResumeTubeSource(source);
        BroadcastTripodState(tripod);
        return true;
    }

    internal void StopTube(long broadcastId)
    {
        if (_tubeSources.TryGetValue(broadcastId, out var source))
            EndTubeSource(source, "stopped");
    }

    private void StopLinkedTube(EntityUid computer, string reason)
    {
        if (_computerLinks.TryGetValue(computer, out var link) &&
            _mountedTripods.TryGetValue(link.Camera, out var tripod) &&
            _tubeTripods.TryGetValue(tripod, out var source) && source.Computer == computer)
            EndTubeSource(source, reason);
    }

    internal bool TubeSignal(long broadcastId) =>
        _tubeSources.TryGetValue(broadcastId, out var source) && source.NoSignalSince == null;

    internal (int Sequence, byte[]? Data) LatestTubeSegment(long broadcastId, int after)
    {
        if (!_tubeSources.TryGetValue(broadcastId, out var source) || source.NoSignalSince != null)
            return default;

        (int Sequence, byte[]? Data) result = default;
        foreach (var segment in source.Ring)
        {
            if (after > 0 && segment.Sequence > after)
                return segment;
            if (after == 0)
                result = segment;
        }
        return result;
    }

    private void ResumeTubeSource(TubeSource source)
    {
        if (!source.Player.ViewSubscriptions.Contains(source.Tripod))
        {
            _views.AddViewSubscriber(source.Tripod, source.Player);
            source.Subscribed = true;
        }

        source.Generation = ++_nextOperationId;
        source.Capturing = false;
        source.NoSignalSince = null;
        var now = _timing.RealTime;
        source.LastSegment = now;
        source.NextUpload = now + TubeReceiveInterval;
        SendTubeSourceState(source, true);
    }

    private void SuspendTubeSource(TubeSource source)
    {
        if (source.Subscribed)
        {
            source.Subscribed = false;
            if (source.Player.ViewSubscriptions.Contains(source.Tripod))
                _views.RemoveViewSubscriber(source.Tripod, source.Player);
        }
        source.Capturing = false;
        source.Ring.Clear();
        if (source.Connected)
            SendTubeSourceState(source, false);
    }

    private void SendTubeSourceState(TubeSource source, bool active) =>
        RaiseNetworkEvent(new TubeSourceState(source.Generation,
            active ? GetNetEntity(source.Tripod) : NetEntity.Invalid, active ? GetNetEntity(source.Camera) : NetEntity.Invalid,
            source.Frame.Offset, source.Frame.Rotation, source.Frame.Zoom, active), source.Channel);

    private void EndTubeSource(TubeSource source, string reason)
    {
        if (!_tubeSources.Remove(source.Id))
            return;

        _tubeTripods.Remove(source.Tripod);
        _tubePublishers.Remove(source.Channel);
        SuspendTubeSource(source);
        if (!TerminatingOrDeleted(source.Tripod) && !TerminatingOrDeleted(source.Camera))
        {
            SetTripodRecording(source.Tripod, source.Camera, false);
            BroadcastTripodState(source.Tripod);
        }
        TubeEnded(source.Id, reason);
    }

    private void UpdateTubeSources(TimeSpan now)
    {
        _tubeUpdates.Clear();
        _tubeUpdates.AddRange(_tubeSources.Values);
        foreach (var source in _tubeUpdates)
        {
            if (!source.Connected)
                EndTubeSource(source, "operator_disconnected");
            else if (!_media.Enabled || !_secureEndpoint)
                EndTubeSource(source, "transport");
            else if (TerminatingOrDeleted(source.Computer) || !HasComputerPower(source.Computer))
                EndTubeSource(source, "computer_power");
            else if (!_computerLinks.TryGetValue(source.Computer, out var link) || link.Camera != source.Camera)
                EndTubeSource(source, "unlinked");
            else if (TerminatingOrDeleted(source.Tripod) || TerminatingOrDeleted(source.Camera) ||
                     !Transform(source.Tripod).Anchored || MountedCamera(source.Tripod) != source.Camera)
                EndTubeSource(source, "unmounted");
            else if (!DrawTubeCharge(source, now))
                EndTubeSource(source, "camera_power");
            else
                UpdateTubeCoverage(source);
        }
        _tubeUpdates.Clear();
    }

    private bool DrawTubeCharge(TubeSource source, TimeSpan now)
    {
        if (!TryComp<DigitalCameraComponent>(source.Camera, out var settings) || !HasCameraPower(source.Camera))
            return false;

        var elapsed = (float) (now - source.LastCharge).TotalSeconds;
        source.LastCharge = now;
        return elapsed <= 0 || _powerCell.TryUseCharge(source.Camera, elapsed * settings.RecordingChargePerSecond) &&
            HasCameraPower(source.Camera);
    }

    private void UpdateTubeCoverage(TubeSource source)
    {
        if (!_tubeSources.ContainsKey(source.Id))
            return;

        var now = _timing.RealTime;
        if (source.NoSignalSince is { } since && now - since >= TubeOutage)
        {
            EndTubeSource(source, "no_signal");
            return;
        }

        if (_network.HasCoverage(source.Tripod) && _network.HasCoverage(source.Computer))
        {
            if (source.NoSignalSince != null)
                ResumeTubeSource(source);
            else if (now - source.LastSegment > TubeWarmup)
                EndTubeSource(source, "source_timeout");
            return;
        }

        if (source.NoSignalSince == null)
        {
            source.NoSignalSince = now;
            SuspendTubeSource(source);
        }
    }

    private void ResetTubeSources()
    {
        foreach (var source in new List<TubeSource>(_tubeSources.Values))
            EndTubeSource(source, "round_end");
        _tubeFrames.Clear();
        _studioCameras.Clear();
    }

    private void OnTubeSourceReady(TubeSourceReady ev, EntitySessionEventArgs args)
    {
        if (_tubePublishers.TryGetValue(args.SenderSession.Channel, out var source) &&
            source.Generation == ev.Generation && source.NoSignalSince == null)
            source.Capturing = true;
    }

    private void OnTubeSourceFailed(TubeSourceFailed ev, EntitySessionEventArgs args)
    {
        if (_tubePublishers.TryGetValue(args.SenderSession.Channel, out var source) &&
            source.Generation == ev.Generation && source.NoSignalSince == null)
            EndTubeSource(source, "source_failed");
    }

    private async void ReceiveTubeSegment(TransferReceivedEvent ev)
    {
        using var stream = ev.DataStream;
        var reading = _tubeReading.GetValueOrDefault(ev.Channel);
        if (reading >= 2)
        {
            // Ordered clients can have one stream ending while the next begins.
            ev.Channel.Disconnect("Too many concurrent DeepTube upload streams.");
            return;
        }
        _tubeReading[ev.Channel] = reading + 1;

        _tubePublishers.TryGetValue(ev.Channel, out var source);
        var started = _timing.RealTime;
        var generation = source is { Capturing: true, NoSignalSince: null } &&
            started >= source.NextUpload && _tubeBufferedReads < MaxTubeSources && !_tubeValidating.Contains(ev.Channel)
            ? source.Generation
            : 0;
        if (generation != 0)
            _tubeBufferedReads++;

        byte[]? segment = null;
        var invalidStream = false;
        try
        {
            // Drain one bounded segment even if coverage or authorization changed in flight.
            // A slow but well-formed transfer expires for playback without closing the game channel.
            segment = await ReadTubeSegment(stream, generation);
        }
        catch (InvalidDataException)
        {
            // A transfer that cannot be drained would otherwise block the shared transfer socket.
            invalidStream = true;
        }
        catch (Exception)
        {
            // An interrupted segment does not enter the validation queue.
        }
        finally
        {
            _siteTasks.RunOnMainThread(() =>
            {
                if (generation != 0)
                    _tubeBufferedReads--;

                var remaining = _tubeReading.GetValueOrDefault(ev.Channel) - 1;
                if (remaining <= 0)
                    _tubeReading.Remove(ev.Channel);
                else
                    _tubeReading[ev.Channel] = remaining;

                if (invalidStream && ev.Channel.IsConnected)
                    ev.Channel.Disconnect("Invalid DeepTube upload.");
                if (segment == null || source == null || !CurrentTubeUpload(source, ev.Channel, generation) ||
                    _timing.RealTime - started > TubeUploadLifetime || _timing.RealTime < source.NextUpload ||
                    _tubeValidating.Count >= MaxTubeSources ||
                    !_tubeValidating.Add(ev.Channel))
                    return;

                source.NextUpload = _timing.RealTime + TubeReceiveInterval;
                ValidateTubeSegment(source, ev.Channel, generation, segment);
            });
        }
    }

    private bool CurrentTubeUpload(TubeSource source, INetChannel channel, int generation) =>
        source.Connected && source.Channel == channel &&
        _tubePublishers.TryGetValue(channel, out var current) && current == source &&
        source.Capturing && source.Generation == generation && source.NoSignalSince == null;

    private async void ValidateTubeSegment(TubeSource source, INetChannel channel, int generation, byte[] segment)
    {
        var valid = false;
        try
        {
            await _tubeValidators.WaitAsync();
            try
            {
                valid = await Task.Run(() => CameraMediaWebm.HasTubeProfile(segment));
            }
            finally
            {
                _tubeValidators.Release();
            }
        }
        catch (Exception)
        {
            // Invalid media never reaches viewers.
        }
        finally
        {
            _siteTasks.RunOnMainThread(() =>
            {
                _tubeValidating.Remove(channel);
                if (!valid || !CurrentTubeUpload(source, channel, generation) ||
                    !_network.HasCoverage(source.Tripod) || !_network.HasCoverage(source.Computer))
                    return;

                if (source.Ring.Count == TubeSourceProtocol.RingSize)
                    source.Ring.Dequeue();
                source.Ring.Enqueue((++source.Sequence, segment));
                source.LastSegment = _timing.RealTime;
            });
        }
    }

    internal static async Task<byte[]?> ReadTubeSegment(Stream stream, int generation)
    {
        var header = new byte[2 * sizeof(int)];
        await stream.ReadExactlyAsync(header).ConfigureAwait(false);
        var size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(sizeof(int)));
        if (size is <= 0 or > TubeSourceProtocol.MaxSegmentBytes)
            throw new InvalidDataException();

        byte[]? bytes = null;
        if (generation != 0 && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header) == generation)
        {
            bytes = new byte[size];
            await stream.ReadExactlyAsync(bytes).ConfigureAwait(false);
        }
        else
        {
            var discard = new byte[4096];
            while (size > 0)
            {
                var count = Math.Min(size, discard.Length);
                await stream.ReadExactlyAsync(discard.AsMemory(0, count)).ConfigureAwait(false);
                size -= count;
            }
        }

        if (await stream.ReadAsync(header.AsMemory(0, 1)).ConfigureAwait(false) != 0)
            throw new InvalidDataException();
        return bytes;
    }
}
