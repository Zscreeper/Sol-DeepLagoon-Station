using System.Numerics;
using Content.Client._DeepLagoon.WebUI;
using Content.Client.UserInterface.Controls;
using Content.Client.Viewport;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Hands.EntitySystems;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.Timing;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.ContentPack;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class CameraCaptureSystem : EntitySystem
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IEyeManager _eyes = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly IClientGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private const int SoundCacheLimit = 128;
    private const int SoundAssetLimit = 1024 * 1024;
    private const int SoundBytesLimit = 8 * 1024 * 1024;

    private readonly object _media = new();
    private readonly CameraFrameBuffers _frames = new();
    private readonly CameraCaptions _captions = new();
    private Font? _captionFont;
    private readonly Dictionary<int, byte[]> _sounds = new();
    private readonly Dictionary<string, int> _soundIds = new(StringComparer.Ordinal);
    private readonly Queue<(string Asset, int Id)> _tubeSoundOrder = new();
    private CameraCaptureViewport? _viewport;
    private CameraViewfinder? _finder;
    private DigitalCameraWindow? _gallery;
    private Vector2 _galleryPosition;
    private ScalingViewport? _hiddenWorld;
    private Action? _cancel;
    private Vector2 _offset;
    private bool _rendered;
    private bool _finishing;
    private bool _waiting;
    private TimeSpan _requestDeadline;
    private int _battery;
    private EntityUid _camera;
    private NetEntity _mediaSource;
    private bool _mounted;
    private float _zoom = 1f;
    private Angle _rotation;
    private Angle _mountRotation;
    private int _photoSequence;
    private MapId _map;
    private bool _video;
    private ushort _rate;
    private uint _origin;
    private int _lastSlot = -1;
    private int _nextFrame;
    private int _nextSound;
    private int _soundBytes;
    private Action<string>? _notify;

    public override void Initialize()
    {
        SubscribeNetworkEvent<CameraCaptureEvent>(OnMedia);
        InitializeTubeClient();
        SubscribeNetworkEvent<CameraMusicEvent>(OnMusic);
    }

    public override void Shutdown()
    {
        ShutdownTubeClient();
        Stop();
        base.Shutdown();
    }

    internal bool IsAiming(EntityUid camera) => _finder != null && _camera == camera;
    // Tripod and gallery windows own manual captures only. Reopening and
    // closing a live tripod must leave its background encoder running.
    internal bool Owns(EntityUid device) => !_tubeCapturing && _viewport != null && _camera == device;
    internal void Notice(EntityUid device, string text)
    {
        if (IsAiming(device))
            _finder?.ShowNotice(text);
    }

    internal bool Aim(EntityUid camera, bool video, int battery, Action shutter, Action cancel,
        Action lost, NetEntity? mountedCamera = null, DigitalCameraWindow? gallery = null, bool framingTube = false)
    {
        if (_viewport != null || _ui.ActiveScreen == null ||
            !_ui.ActiveScreen.TryGetWidget<MainViewport>(out var main) ||
            !TryComp<TransformComponent>(camera, out var transform) || transform.MapID == MapId.Nullspace ||
            _timing.TickRate == 0)
            return false;

        _camera = camera;
        _mounted = mountedCamera.HasValue;
        _mediaSource = mountedCamera ?? GetNetEntity(camera);
        _rotation = _eyes.CurrentEye.Rotation;
        _mountRotation = _transform.GetWorldRotation(transform);
        _zoom = 1f;
        _map = transform.MapID;
        _video = video;
        _rate = _timing.TickRate;
        _battery = battery;
        _cancel = lost;
        _viewport = new CameraCaptureViewport(_clyde, _tubeTasks);
        _finder = new CameraViewfinder(video, shutter, cancel, () => ChatHasPriority,
            TryClosePriorityChat, RestorePriorityChatFocus, _mounted, framingTube);
        LayoutContainer.SetAnchorPreset(_finder, LayoutContainer.LayoutPreset.Wide);
        // The native chat input lives below WindowRoot. Move the gallery out
        // of the hit-test area but keep its CEF document ticking for uploads.
        if (gallery != null)
        {
            _gallery = gallery;
            _galleryPosition = gallery.Position;
            LayoutContainer.SetPosition(gallery, -gallery.Size - Vector2.One);
        }
        AttachFinder(_finder);
        // The finder covers the entire game. Render the world only once and
        // read the same texture at 15 Hz, without the UI drawn on top.
        if (main.Viewport.Visible)
        {
            _hiddenWorld = main.Viewport;
            _hiddenWorld.Visible = false;
        }
        return true;
    }

    internal void UpdateBattery(EntityUid camera, int battery)
    {
        if (IsAiming(camera))
            _battery = battery;
    }

    internal void WaitForServer()
    {
        _waiting = true;
        _requestDeadline = _timing.RealTime + TimeSpan.FromSeconds(10);
    }

    // Keep the viewport alive while an accepted photo is in flight, or for
    // off-screen recording on a tripod. Neither case needs a second preview.
    internal void HideFinder(EntityUid device)
    {
        if (Owns(device))
            RestoreWorld();
    }

    internal void LockTripod(EntityUid device)
    {
        if (!_mounted || !Owns(device))
            return;

        _waiting = false;
        RestoreWorld();
    }

    internal void PhotoFinished(EntityUid device)
    {
        if (!Owns(device) || _video || _mounted)
            return;

        if (_finder == null)
        {
            Stop();
            return;
        }

        _notify = null;
        _waiting = false;
        _lastSlot = -1;
        _frames.Clear();
        _photoSequence++;
    }

    internal void Start(Action<string> onEvent)
    {
        _waiting = false;
        _origin = _timing.LastRealTick.Value;
        _notify = onEvent;
    }

    internal void FinishVideo()
    {
        _finishing = true;
        _waiting = false;
        RestoreWorld();
    }

    private void RestoreWorld()
    {
        if (_hiddenWorld is { Disposed: false } world)
            world.Visible = true;
        _hiddenWorld = null;
        if (_gallery is { Disposed: false, Parent: { } root } gallery)
            LayoutContainer.SetPosition(gallery, Vector2.Clamp(_galleryPosition, Vector2.Zero,
                Vector2.Max(Vector2.Zero, root.Size - gallery.Size)));
        _gallery = null;
        DetachFinder();
        _finder?.Orphan();
        _finder?.Dispose();
        _finder = null;
    }

    public void Stop()
    {
        _captions.Clear();
        RestoreWorld();
        _cancel = null;
        _offset = default;
        _mounted = false;
        _photoSequence = 0;
        _rendered = _finishing = _waiting = false;
        _notify = null;
        _viewport?.Dispose();
        _viewport = null;
        _lastSlot = -1;
        _soundIds.Clear();
        _tubeSoundOrder.Clear();
        _soundBytes = 0;
        StopMusic();
        _frames.Clear();
        lock (_media)
        {
            _sounds.Clear();
        }
    }

    public byte[]? TakeFrame(int slot, int completed) => _frames.Read(slot, completed);

    public byte[]? GetSound(int id)
    {
        lock (_media)
        {
            if (_musicBuffer is { } song && song.Id == id)
            {
                _musicBuffer = null;
                return song.Bytes;
            }
            return _sounds.GetValueOrDefault(id);
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        UpdateTubeClient();
        if (_viewport is not { } viewport || _finishing)
            return;

        if (_tubeCapturing)
        {
            if (!TryComp<TransformComponent>(_camera, out var tubeTransform) || tubeTransform.MapID == MapId.Nullspace)
                return;
            _map = tubeTransform.MapID;
        }

        var finder = _finder;
        if (finder is { IsInsideTree: false } || !_tubeCapturing && _players.LocalEntity == null ||
            !_mounted && (_players.LocalEntity is not { } actor || !_hands.TryGetActiveItem(actor, out var held) || held != _camera) ||
            _waiting && _timing.RealTime > _requestDeadline ||
            !TryComp<TransformComponent>(_camera, out var transform) || transform.MapID != _map || _map == MapId.Nullspace)
        {
            _cancel?.Invoke();
            return;
        }

        var capturing = _notify != null;
        if (capturing && _video)
            PumpMusic();
        // Resizing the game can bring an off-screen BaseWindow back into view.
        if (_gallery is { } gallery && gallery.Position.X + gallery.Size.X > 0)
            LayoutContainer.SetPosition(gallery, -gallery.Size - Vector2.One);
        var elapsed = capturing ? unchecked(_timing.LastRealTick.Value - _origin) : 0u;
        // Hold the last presented photo while waiting for server approval.
        // Moving the mouse after pressing the shutter must not reframe it.
        if (finder != null && (!_rendered || _video || (!capturing && !_waiting) || _lastSlot >= 0))
        {
            _rotation = _eyes.CurrentEye.Rotation;
            if (_mounted)
                _mountRotation = _transform.GetWorldRotation(transform);
            var direction = new Vector2(finder.Aim.X, -finder.Aim.Y);
            var target = TargetOffset(direction, (float) _rotation.Theta);
            _offset = Vector2.Lerp(_offset, target, 1f - MathF.Exp(-18f * frameTime));
            _zoom = Math.Clamp(finder.Zoom, 1f, 4f);
            viewport.Render(_transform.GetMapCoordinates(transform), _offset, _zoom, _rotation);
            _rendered = true;
        }

        if (finder != null && _captions.Active)
        {
            _captions.Project((long) elapsed * 1000 / _rate, _zoom, LocateSpeaker);
            finder.Captions = _captions.Visible;
        }
        finder?.ShowFrame(viewport.Texture, capturing && _video, Math.Min(60f, elapsed / (float) _rate),
            _battery, _waiting || capturing && !_video);
        if (!capturing || !_tubeCapturing && elapsed >= _rate * 60)
            return;
        var slot = _video ? (int) ((ulong) elapsed * CameraCaptureViewport.FramesPerSecond / _rate) : 0;
        var readSlot = _video ? slot : _photoSequence;
        if (slot <= _lastSlot || !viewport.CanRead(readSlot))
            return;

        if (_mounted && finder == null)
        {
            // Freeze the framing relative to the grid. Render only at the
            // capture cadence, even if the operator is playing at 300 FPS.
            var delta = _transform.GetWorldRotation(transform) - _mountRotation;
            viewport.Render(_transform.GetMapCoordinates(transform),
                delta.RotateVec(_offset), _zoom, _rotation - delta);
            if (_captions.Active)
                _captions.Project((long) elapsed * 1000 / _rate, _zoom, LocateSpeaker);
        }

        if (viewport.TryRead(readSlot, FrameReceiver(), _frames.Rent, OnReadFailed))
            _lastSlot = slot;
    }

    private Vector2? LocateSpeaker(NetEntity speaker)
    {
        if (_viewport == null || !TryGetEntity(speaker, out var source) ||
            !TryComp<TransformComponent>(source, out var transform) || transform.MapID != _map ||
            !TryComp<MetaDataComponent>(source, out var meta) || (meta.Flags & MetaDataFlags.Detached) != 0)
            return null;
        return _viewport.Project(_transform.GetMapCoordinates(transform).Position);
    }

    private Action<int, byte[]> FrameReceiver()
    {
        if (_captions.Visible.Count == 0) return AcceptFrame;
        return WithCaptions(_captions.Snapshot());
    }

    private Action<int, byte[]> WithCaptions(TguiData[] captions) =>
        (slot, frame) => AcceptFrame(slot, frame, captions);

    internal static Vector2 TargetOffset(Vector2 direction, float rotation)
    {
        if (direction.LengthSquared() > 1f)
            direction = Vector2.Normalize(direction);
        return Vector2.Transform(direction * 3f, Matrix3x2.CreateRotation(-rotation));
    }

    private void OnReadFailed()
    {
        if (!_finishing && _notify != null)
            _cancel?.Invoke();
    }

    private void AcceptFrame(int slot, byte[] frame) => AcceptFrame(slot, frame, null);

    private void AcceptFrame(int slot, byte[] frame, TguiData[]? captions)
    {
        if (_notify == null || !_video && slot != _photoSequence)
            return;
        if (!_video)
            slot = 0;

        var id = ++_nextFrame;
        _frames.Publish(id, frame);

        var payload = new TguiData().String("type", "frame").Number("slot", id)
            .Number("ms", (long) slot * 1000 / CameraCaptureViewport.FramesPerSecond);
        if (captions != null) payload.Array("captions", captions);
        _notify.Invoke(payload.ToString());
    }

    private void OnMedia(CameraCaptureEvent ev)
    {
        if (!_video || _viewport == null || _notify is not { } notify ||
            ev.Camera != _mediaSource)
            return;

        var elapsed = unchecked(ev.Tick.Value - _origin);
        if (unchecked((int) elapsed) < 0 || !_tubeCapturing && elapsed >= _rate * 60)
            return;
        var ms = (long) elapsed * 1000 / _rate;

        if (ev.Text is { Length: > 0 } text)
        {
            _captionFont ??= new VectorFont(IoCManager.Resolve<IResourceCache>()
                .GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf"), 12);
            _captions.Add(ev.Source, ms, text, ev.Emote, rune => _captionFont.GetCharMetrics(rune, 1f)?.Advance ?? 0);
        }

        if (ev.Asset == null || ev.Offsets == null || ev.Pitches == null ||
            ev.Offsets.Length != ev.Pitches.Length || ev.Offsets.Length > 256 || !float.IsFinite(ev.Gain))
            return;
        if (!TryGetSound(ev.Asset, out var id))
            return;

        var notes = new List<TguiData>(ev.Offsets.Length);
        for (var i = 0; i < ev.Offsets.Length; i++)
        {
            if (float.IsFinite(ev.Pitches[i]) && ev.Pitches[i] > 0)
                notes.Add(new TguiData().Number("ms", ms + ev.Offsets[i]).Number("pitch", ev.Pitches[i]));
        }

        notify(new TguiData().String("type", "sound").Number("id", id).Number("gain", ev.Gain)
            .Array("notes", notes).ToString());
    }

    private bool TryGetSound(string asset, out int id)
    {
        if (_soundIds.TryGetValue(asset, out id))
            return true;

        if (!_tubeCapturing && _soundIds.Count >= SoundCacheLimit || !asset.StartsWith("/Audio/", StringComparison.Ordinal) ||
            !_resources.TryContentFileRead(new ResPath(asset), out var stream))
            return false;

        using (stream)
        {
            var length = stream.Length;
            if (length <= 0 || length > SoundAssetLimit)
                return false;
            if (_tubeCapturing)
            {
                while (_soundIds.Count >= SoundCacheLimit || length > SoundBytesLimit - _soundBytes)
                {
                    var expired = _tubeSoundOrder.Dequeue();
                    _soundIds.Remove(expired.Asset);
                    lock (_media)
                    {
                        if (_sounds.Remove(expired.Id, out var old))
                            _soundBytes -= old.Length;
                    }
                }
            }
            else if (length > SoundBytesLimit - _soundBytes)
                return false;

            var bytes = new byte[(int) length];
            var read = 0;
            while (read < bytes.Length)
            {
                var count = stream.Read(bytes, read, bytes.Length - read);
                if (count == 0)
                    return false;
                read += count;
            }

            id = ++_nextSound;
            _soundIds.Add(asset, id);
            if (_tubeCapturing)
                _tubeSoundOrder.Enqueue((asset, id));
            _soundBytes += bytes.Length;
            lock (_media)
                _sounds.Add(id, bytes);
        }

        return true;
    }
}
