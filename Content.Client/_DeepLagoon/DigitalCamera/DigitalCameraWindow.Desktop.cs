using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraWindow
{
    private const float GripSize = 32;
    private DesktopGrip? _desktopGrip;

    // Apply this once per BUI, never on a gallery refresh or a battery update.
    internal void EnableDesktop()
    {
        if (_desktopGrip != null || Parent == null)
            return;

        _desktopGrip = new DesktopGrip();
        AddChild(_desktopGrip);
        var available = Parent.Size;
        if (available.X <= 0 || available.Y <= 0)
            return;

        MinSize = Vector2.Min(MinSize, available);
        SetSize = Vector2.Max(MinSize, new Vector2(MathF.Floor(available.X * 0.85f), MathF.Floor(available.Y * 0.85f)));
        Measure(available);
        RecenterWindow(new Vector2(0.5f));
    }

    protected override DragMode GetDragModeFor(Vector2 position)
    {
        if (Resizable && _desktopGrip != null &&
            position.X >= Width - GripSize && position.Y >= Height - GripSize)
            return DragMode.Bottom | DragMode.Right;

        return base.GetDragModeFor(position);
    }

    // Above the WebView, with space reserved beside the clock in desktop.css.
    // Pass input to BaseWindow so capture and release follow the native drag.
    private sealed class DesktopGrip : Control
    {
        private static readonly Color Normal = Color.FromHex("#78B7C7");
        private static readonly Color Hover = Color.FromHex("#92F5DD");

        public DesktopGrip()
        {
            HorizontalAlignment = HAlignment.Right;
            VerticalAlignment = VAlignment.Bottom;
            SetSize = new Vector2(GripSize);
            MouseFilter = MouseFilterMode.Pass;
            DefaultCursorShape = CursorShape.NWSEResize;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            var color = UserInterfaceManager.CurrentlyHovered == this ? Hover : Normal;
            var corner = (Size - new Vector2(6)) * UIScale;
            for (var length = 6; length <= 18; length += 6)
            {
                var a = corner - new Vector2(length * UIScale, 0);
                var b = corner - new Vector2(0, length * UIScale);
                handle.DrawLine(a, b, color);
                handle.DrawLine(a - Vector2.UnitX, b - Vector2.UnitX, color);
            }
        }
    }
}
