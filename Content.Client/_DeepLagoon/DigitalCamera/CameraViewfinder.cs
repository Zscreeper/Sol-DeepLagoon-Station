using System.Globalization;
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.Client._DeepLagoon.DigitalCamera;

internal sealed class CameraViewfinder : Control
{
    private const float FrameAspect = 16f / 9f;
    private const float MinimumZoom = 1f;
    private const float MaximumZoom = 4f;
    private const float DialSweep = MathF.PI * 1.5f;
    private const float DialStart = MathF.PI * 0.75f;

    private static readonly Color Background = Color.FromHex("#090F13");
    private static readonly Color EmptyFrame = Color.FromHex("#05090C");
    private static readonly Color Marker = Color.FromHex("#638B98");
    private static readonly Color Text = Color.FromHex("#C3D5DC");
    private static readonly Color Muted = Color.FromHex("#899FA8");
    private static readonly Color DialSurface = Color.FromHex("#14242B");
    private static readonly Color RecordingColor = Color.FromHex("#F07873");

    private readonly Action _shutter;
    private readonly Action _cancel;
    private readonly Func<bool> _chatActive;
    private readonly Func<bool> _closeChat;
    private readonly Action _focusChat;
    private readonly Font _font;
    private readonly string _mode;
    private readonly string _readyHint;
    private readonly string _recordingHint;
    private readonly string _waitingHint;
    private readonly string _zoomHint;
    private readonly string _recordingStatus;
    private Texture? _texture;
    private bool _recording;
    private bool _waiting;
    private bool _leftPressed;
    private bool _dialDragging;
    private Vector2 _dialDragStart;
    private float _dialStartZoom;
    private int _battery = -1;
    private int _elapsed = -1;
    private string _batteryText = "";
    private string _timestamp = "00:00";
    private string _zoomText = "1.0×";
    private string? _notice;
    private float _noticeSeconds;

    internal Vector2 Aim { get; private set; }
    internal IReadOnlyList<CameraCaptions.Caption>? Captions { get; set; }
    internal float Zoom { get; private set; } = MinimumZoom;

    internal CameraViewfinder(bool video, Action shutter, Action cancel, Func<bool> chatActive,
        Func<bool> closeChat, Action focusChat, bool tripod, bool framingTube = false)
    {
        _shutter = shutter;
        _cancel = cancel;
        _chatActive = chatActive;
        _closeChat = closeChat;
        _focusChat = focusChat;
        var resources = IoCManager.Resolve<IResourceCache>();
        _font = new VectorFont(resources.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf"), 12);
        _mode = Loc.GetString(framingTube ? "dl-tripod-tube-frame" :
            video ? "dl-camera-viewfinder-video" : "dl-camera-viewfinder-photo");
        _readyHint = Loc.GetString(tripod ? "dl-tripod-confirm" :
            video ? "dl-camera-viewfinder-start" : "dl-camera-viewfinder-shutter");
        _recordingHint = Loc.GetString("dl-camera-viewfinder-stop");
        _waitingHint = Loc.GetString(!video && !tripod ? "dl-camera-saving-photo" : "dl-camera-viewfinder-waiting");
        _zoomHint = Loc.GetString("dl-camera-viewfinder-zoom");
        _recordingStatus = Loc.GetString("dl-camera-viewfinder-recording");
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
    }

    internal void ShowFrame(Texture texture, bool recording, float elapsedSeconds, int battery, bool waiting)
    {
        _texture = texture;
        _recording = recording;
        _waiting = waiting;
        battery = Math.Clamp(battery, 0, 100);
        if (battery != _battery)
        {
            _battery = battery;
            _batteryText = Loc.GetString("dl-camera-viewfinder-battery", ("percent", battery));
        }

        var elapsed = float.IsFinite(elapsedSeconds) ? (int) Math.Clamp(elapsedSeconds, 0f, 60f) : 0;
        if (elapsed != _elapsed)
        {
            _elapsed = elapsed;
            _timestamp = $"{elapsed / 60:00}:{elapsed % 60:00}";
        }
    }

    internal void ShowNotice(string text)
    {
        _notice = text;
        _noticeSeconds = 3f;
    }

    protected override void FrameUpdate(Robust.Shared.Timing.FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_notice != null && (_noticeSeconds -= args.DeltaSeconds) <= 0f)
            _notice = null;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function == EngineKeyFunctions.CloseModals || args.Function == EngineKeyFunctions.EscapeMenu)
        {
            args.Handle();
            if (!_closeChat())
                _cancel();
            return;
        }

        if (!TryHandleClick(args))
            return;

        if (_chatActive())
        {
            _focusChat();
            _dialDragging = false;
            return;
        }

        if (_leftPressed)
            return;

        _leftPressed = true;
        var point = args.RelativePixelPosition;
        var frame = FrameBounds;
        if (DialBounds(frame).Contains(point))
        {
            _dialDragging = true;
            _dialDragStart = point;
            _dialStartZoom = Zoom;
        }
        else if (frame.Width > 0 && frame.Contains(point) && !_waiting)
        {
            UpdateAim(point, frame);
            _shutter();
        }
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (!TryHandleClick(args))
            return;

        _leftPressed = false;
        _dialDragging = false;
    }

    internal static bool TryHandleClick(GUIBoundKeyEventArgs args)
    {
        // MoveStoredItem has higher priority on MouseLeft. Handling it would
        // stop the engine before it dispatches UIClick for the same press.
        if (args.Function != EngineKeyFunctions.UIClick)
            return false;

        args.Handle();
        return true;
    }

    protected override void ControlFocusExited()
    {
        base.ControlFocusExited();
        _leftPressed = false;
        _dialDragging = false;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        args.Handle();
        if (_chatActive())
        {
            _dialDragging = false;
            return;
        }
        var point = args.RelativePixelPosition;
        var frame = FrameBounds;
        if (_dialDragging)
        {
            var delta = point - _dialDragStart;
            SetZoom(_dialStartZoom + (delta.X - delta.Y) / (64f * UIScale));
        }
        else if (frame.Width > 0 && frame.Contains(point) && !DialBounds(frame).Contains(point))
        {
            UpdateAim(point, frame);
        }
    }

    protected override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);
        args.Handle();
        if (!_chatActive() && !_dialDragging && args.Delta.Y != 0)
            SetZoom(Zoom * MathF.Pow(1.5f, args.Delta.Y));
    }

    private void SetZoom(float zoom)
    {
        var clamped = Math.Clamp(zoom, MinimumZoom, MaximumZoom);
        if (clamped == Zoom)
            return;

        Zoom = clamped;
        _zoomText = Zoom.ToString("0.0", CultureInfo.InvariantCulture) + "×";
    }

    private void UpdateAim(Vector2 point, UIBox2 frame)
    {
        var aim = (point - frame.Center) / (0.45f * MathF.Min(frame.Width, frame.Height));
        Aim = aim.LengthSquared() > 1 ? Vector2.Normalize(aim) : aim;
    }

    private UIBox2 FrameBounds
    {
        get
        {
            var limits = Vector2.Max(Vector2.Zero, (Vector2) PixelSize - new Vector2(32f, 112f) * UIScale);
            var width = MathF.Min(limits.X, limits.Y * FrameAspect);
            var size = new Vector2(width, width / FrameAspect);
            var origin = ((Vector2) PixelSize - size) / 2f - new Vector2(0, 12f * UIScale);
            return UIBox2.FromDimensions(origin, size);
        }
    }

    private UIBox2 DialBounds(UIBox2 frame) =>
        UIBox2.FromDimensions(new Vector2(frame.Right - 79f * UIScale, frame.Bottom + 8f * UIScale),
            new Vector2(79f, 47f) * UIScale);

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        handle.DrawRect(PixelSizeBox, Background);
        var frame = FrameBounds;
        if (frame.Width <= 0)
            return;

        handle.DrawRect(frame, EmptyFrame);
        if (_texture is { } texture)
            handle.DrawTextureRect(texture, frame);

        var scale = UIScale;
        var corner = MathF.Min(23f * scale, frame.Height / 6f);
        DrawCorner(handle, frame.TopLeft, new Vector2(corner, corner));
        DrawCorner(handle, frame.TopRight, new Vector2(-corner, corner));
        DrawCorner(handle, frame.BottomLeft, new Vector2(corner, -corner));
        DrawCorner(handle, frame.BottomRight, new Vector2(-corner, -corner));
        DrawReticle(handle, frame.Center, MathF.Min(18f * scale, frame.Height / 6f));
        if (_recording && Captions is { Count: > 0 } captions)
        {
            var ratio = frame.Width / CameraCaptureViewport.Width;
            foreach (var caption in captions)
            {
                var origin = frame.TopLeft + caption.Box.TopLeft * ratio;
                handle.DrawRect(UIBox2.FromDimensions(origin, caption.Box.Size * ratio),
                    caption.Emote ? new Color(42, 27, 49, 230) : new Color(17, 26, 34, 230));
                var pos = origin + new Vector2(7, 2) * ratio;
                foreach (var line in caption.Lines)
                {
                    var size = handle.GetDimensions(_font, line, ratio);
                    var textScale = ratio * MathF.Min(1, (caption.Box.Width - 12) * ratio / MathF.Max(1, size.X));
                    handle.DrawString(_font, pos, line, textScale, Color.White);
                    pos.Y += CameraCaptions.LineHeight * ratio;
                }
            }
        }

        var header = new Vector2(frame.Left, frame.Top - 27f * scale);
        handle.DrawString(_font, header, _mode, scale, Text);
        if (_recording)
        {
            var recordPosition = new Vector2(frame.Center.X - 46f * scale, header.Y);
            handle.DrawCircle(recordPosition + new Vector2(0, 8f * scale), 3f * scale, RecordingColor);
            handle.DrawString(_font, recordPosition + new Vector2(9f * scale, 0), _recordingStatus, scale, RecordingColor);
            handle.DrawString(_font, recordPosition + new Vector2(52f * scale, 0), _timestamp, scale, Text);
        }

        var batteryPosition = new Vector2(frame.Right - 78f * scale, header.Y);
        handle.DrawString(_font, batteryPosition, _batteryText, scale, _battery is >= 0 and < 15 ? RecordingColor : Text);

        var footer = new Vector2(frame.Left, frame.Bottom + 11f * scale);
        handle.DrawString(_font, footer, _waiting ? _waitingHint : _notice ??
            (_recording ? _recordingHint : _readyHint), scale, _notice != null && !_waiting ? RecordingColor : Text);
        handle.DrawString(_font, footer + new Vector2(0, 20f * scale), _zoomHint, scale, Muted);
        DrawDial(handle, DialBounds(frame));
    }

    private static void DrawCorner(DrawingHandleScreen handle, Vector2 origin, Vector2 size)
    {
        handle.DrawLine(origin, origin + new Vector2(size.X, 0), Marker);
        handle.DrawLine(origin, origin + new Vector2(0, size.Y), Marker);
    }

    private static void DrawReticle(DrawingHandleScreen handle, Vector2 center, float radius)
    {
        var arm = radius * 0.48f;
        var horizontal = new Vector2(arm, 0);
        var vertical = new Vector2(0, arm);
        handle.DrawCircle(center, radius, Marker, filled: false);
        handle.DrawLine(center - horizontal, center + horizontal, Marker);
        handle.DrawLine(center - vertical, center + vertical, Marker);
    }

    private void DrawDial(DrawingHandleScreen handle, UIBox2 bounds)
    {
        var scale = UIScale;
        var center = bounds.TopRight + new Vector2(-23f, 23f) * scale;
        handle.DrawCircle(center, 20f * scale, DialSurface);
        handle.DrawCircle(center, 20f * scale, Marker, filled: false);
        for (var step = 0; step <= 6; step++)
        {
            var angle = DialStart + DialSweep * step / 6f;
            var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            handle.DrawLine(center + direction * (15f * scale), center + direction * (18f * scale), Marker);
        }

        var needleAngle = DialStart + DialSweep * (Zoom - MinimumZoom) / (MaximumZoom - MinimumZoom);
        var needle = new Vector2(MathF.Cos(needleAngle), MathF.Sin(needleAngle));
        handle.DrawLine(center + needle * (4f * scale), center + needle * (12f * scale), Text);
        handle.DrawCircle(center, 2f * scale, Text);
        handle.DrawString(_font, bounds.TopLeft + new Vector2(1f, 15f) * scale, _zoomText, scale, Text);
    }
}
