using System.Globalization;
using System.Numerics;
using Content.Shared._DeepLagoon.Reconstruction;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Input;

namespace Content.Client._DeepLagoon.Reconstruction;

/// <summary>Full round and a fine-grained cursor. A scrub sends one seek when released.</summary>
public sealed class TraceTimeline : Control
{
    private static readonly Color Rail = Color.FromHex("#344E61");
    private static readonly Color Text = Color.FromHex("#B2C7D7");
    private static readonly Color Active = Color.FromHex("#64DFCE");
    private static readonly Color Orange = Color.FromHex("#FFB65C");
    private static readonly Color Hit = Color.FromHex("#F47770");
    private static readonly Color Chat = Color.FromHex("#B79BEF");
    private readonly Font _font;
    private (long Start, long End, bool Detail, int Round)? _drag;
    private long _preview;
    private TraceFrame? _frame;
    private float Left => Math.Min(12 * UIScale, PixelWidth / 4f);
    private float Span => Math.Max(1f, PixelWidth - 2 * Left);
    private bool ShowBounds => PixelWidth > 375 * UIScale;
    private float FineLeft => Left + (ShowBounds ? 92 * UIScale : 0);
    private float FineSpan => Math.Max(1f, PixelWidth - 2 * FineLeft);
    private float MainY => PixelHeight * .42f;
    private float FineY => PixelHeight * .78f;

    public TraceFrame? Frame
    {
        get => _frame;
        set
        {
            if (value is not { CanDrive: true } || value.Round != _frame?.Round)
                _drag = null;
            _frame = value;
        }
    }

    public event Action<long>? Seek;

    public TraceTimeline()
    {
        MinHeight = 68;
        HorizontalExpand = true;
        RectClipContent = true;
        MouseFilter = MouseFilterMode.Stop;
        _font = new VectorFont(IoCManager.Resolve<IResourceCache>()
            .GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf"), 10);
    }

    private static string Time(long at, bool precise) => DateTimeOffset.FromUnixTimeMilliseconds(at)
        .ToOffset(TimeSpan.FromHours(3))
        .ToString(precise ? "HH:mm:ss.fff" : "dd.MM HH:mm:ss", CultureInfo.InvariantCulture);

    private static (long Start, long End) Fine(TraceFrame frame)
    {
        const long window = 20000;
        var start = Math.Clamp(frame.At - window / 2, frame.Start, Math.Max(frame.Start, frame.End - window));
        return (start, Math.Min(frame.End, start + window));
    }

    private float X(long at, long start, long end, bool detail = false) =>
        (detail ? FineLeft : Left) + (detail ? FineSpan : Span) *
        (float)Math.Clamp((double)(at - start) / Math.Max(1L, end - start), 0, 1);

    private long At(float x, long start, long end, bool detail)
    {
        var fraction = (double)(x - (detail ? FineLeft : Left)) / (detail ? FineSpan : Span);
        return start + (long)Math.Round(Math.Clamp(fraction, 0, 1) * (end - start));
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || _frame is not { CanDrive: true } f || f.End < f.Start)
            return;
        var detail = args.RelativePixelPosition.Y > (MainY + FineY) * .5f;
        var (start, end) = detail ? Fine(f) : (f.Start, f.End);
        _drag = (start, end, detail, f.Round);
        _preview = At(args.RelativePixelPosition.X, start, end, detail);
        args.Handle();
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (_frame is not { } f || f.End < f.Start)
            return;
        if (_drag is { } drag)
        {
            _preview = At(args.RelativePixelPosition.X, drag.Start, drag.End, drag.Detail);
            args.Handle();
            return;
        }
        var detail = args.RelativePixelPosition.Y > (MainY + FineY) * .5f;
        var (start, end) = detail ? Fine(f) : (f.Start, f.End);
        var t = At(args.RelativePixelPosition.X, start, end, detail);
        ToolTip = $"{Time(t, true)} МСК · " + (detail
            ? "Точный переход. Метки показывают загруженные события."
            : "Переход по всему раунду");
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick || _drag is not { } drag)
            return;
        _drag = null;
        args.Handle();
        if (_frame is { CanDrive: true } f && f.Round == drag.Round)
            Seek?.Invoke(At(args.RelativePixelPosition.X, drag.Start, drag.End, drag.Detail));
    }

    protected override void ControlFocusExited()
    {
        base.ControlFocusExited();
        _drag = null;
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        h.DrawRect(PixelSizeBox, Color.FromHex("#121F2C"));
        if (_frame is not { } f || f.Start <= 0 || f.End < f.Start)
            return;
        var now = _drag != null ? _preview : f.At;
        var (start, end) = _drag is { Detail: true } fine ? (fine.Start, fine.End) : Fine(f);
        var main = X(now, f.Start, f.End);
        var mainTitle = Time(now, true) + " МСК";
        var w = h.GetDimensions(_font, mainTitle, UIScale).X;
        h.DrawString(_font, new Vector2((PixelWidth - w) * .5f, UIScale), mainTitle, UIScale, Active);
        if (PixelWidth > 425 * UIScale)
        {
            var last = Time(f.End, false);
            h.DrawString(_font, new Vector2(Left, UIScale), Time(f.Start, false), UIScale, Text);
            h.DrawString(_font, new Vector2(PixelWidth - Left - h.GetDimensions(_font, last, UIScale).X, UIScale),
                last, UIScale, Text);
        }

        h.DrawRect(UIBox2.FromDimensions(new Vector2(Left, MainY - 2 * UIScale), new Vector2(Span, 4 * UIScale)), Rail);
        h.DrawRect(UIBox2.FromDimensions(new Vector2(Left, MainY - 2 * UIScale), new Vector2(main - Left, 4 * UIScale)),
            Active.WithAlpha(.55f));
        h.DrawCircle(new Vector2(main, MainY), 5 * UIScale, Active);
        h.DrawLine(new Vector2(FineLeft, FineY), new Vector2(FineLeft + FineSpan, FineY), Rail);
        for (var i = 0; i <= 20; i++)
        {
            var x = FineLeft + FineSpan * i / 20;
            var length = (i % 5 == 0 ? 6 : 3) * UIScale;
            h.DrawLine(new Vector2(x, FineY - length), new Vector2(x, FineY + length), Text.WithAlpha(.55f));
        }

        // Only the detailed strip has event glyphs, since the archive supplies a local slice.
        foreach (var e in f.Events)
        {
            if (e.Time < start || e.Time > end || e.Kind is TraceKind.Move or TraceKind.Relocate or TraceKind.Spawn)
                continue;
            var color = e.Kind switch
            {
                TraceKind.Shot or TraceKind.Impact or TraceKind.Damage or TraceKind.BlastHit or TraceKind.Explosion => Hit,
                TraceKind.Document or TraceKind.Announcement or TraceKind.Chat => Chat,
                TraceKind.Refusal or TraceKind.Gap or TraceKind.ShotDenied => Orange,
                _ => Text
            };
            var x = X(e.Time, start, end, true);
            h.DrawLine(new Vector2(x, FineY - 7 * UIScale), new Vector2(x, FineY + 5 * UIScale), color);
        }
        if (now >= start && now <= end)
        {
            var cursor = X(now, start, end, true);
            h.DrawRect(UIBox2.FromDimensions(new Vector2(cursor - UIScale, FineY - 11 * UIScale),
                new Vector2(2 * UIScale, 21 * UIScale)), Active);
        }
        if (ShowBounds)
        {
            var left = Time(start, true);
            var right = Time(end, true);
            DrawEnd(h, left, Left);
            DrawEnd(h, right, PixelWidth - Left - h.GetDimensions(_font, right, UIScale).X);
        }
    }

    private void DrawEnd(DrawingHandleScreen h, string text, float x)
    {
        var size = h.GetDimensions(_font, text, UIScale);
        var pos = new Vector2(x, FineY - size.Y * .5f);
        h.DrawString(_font, pos, text, UIScale, Text);
    }
}
