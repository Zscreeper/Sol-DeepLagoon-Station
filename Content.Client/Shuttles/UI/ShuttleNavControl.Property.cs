using Content.Shared._DeepLagoon.Loadouts;
using Robust.Client.Graphics;

namespace Content.Client.Shuttles.UI;

public partial class ShuttleNavControl
{
    private void DrawPropertyRadarAccent(DrawingHandleScreen handle)
    {
        if (_consoleEntity is not { } console || CircularRadar || PixelWidth < 4 || PixelHeight < 4 ||
            !EntManager.TryGetComponent<AppearanceComponent>(console, out var appearance) ||
            !EntManager.System<SharedAppearanceSystem>().TryGetData<Color>(console, PersonalLoadoutVisuals.Color, out var tint, appearance) ||
            tint == Color.White)
            return;

        handle.DrawRect(new UIBox2(1f, 1f, PixelWidth - 1f, PixelHeight - 1f), tint.WithAlpha(.75f), filled: false);
    }
}
