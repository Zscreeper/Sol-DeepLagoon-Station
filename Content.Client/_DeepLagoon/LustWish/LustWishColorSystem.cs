using Content.Client.UserInterface.Systems.Chat.Controls;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Clothing.Components;
using Content.Shared.Inventory;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._DeepLagoon.LustWish;

public sealed partial class LustWishColorSystem : EntitySystem
{
    private DefaultWindow? _window;
    public override void Initialize() => SubscribeNetworkEvent<LustWishColorPickerEvent>(OnPicker);

    private void OnPicker(LustWishColorPickerEvent ev)
    {
        _window?.Close();
        var window = _window = new DefaultWindow { Title = ev.Name, MinWidth = 260 };
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        var colors = new BoxContainer { SeparationOverride = 12 };
        var (mainLabel, trimLabel) = ("dl-lustwish-color-fabric", "dl-lustwish-color-trim");
        if (ev.TrimColor != null && TryGetEntity(ev.Item, out var item) && item is { } uid)
        {
            if (Comp<MetaDataComponent>(uid).EntityPrototype?.ID == "DLLustWishKittyEars")
                (mainLabel, trimLabel) = ("dl-lustwish-color-fur", "dl-lustwish-color-inner-ears");
            else if (TryComp<ClothingComponent>(uid, out var clothing) && (clothing.Slots & SlotFlags.SOCKS) != 0)
                (mainLabel, trimLabel) = ("dl-lustwish-color-stockings", "dl-lustwish-color-garters");
        }
        var main = AddWheel(ev.Color, ev.TrimColor == null ? null : mainLabel);
        var trim = ev.TrimColor is { } trimColor ? AddWheel(trimColor, trimLabel) : null;
        var apply = new Button { Text = Loc.GetString("dl-lustwish-color-apply") };
        apply.OnPressed += _ =>
        {
            RaiseNetworkEvent(new LustWishSetColorEvent(ev.Item, main.SelectedColor.ToHexNoAlpha(),
                trim?.SelectedColor.ToHexNoAlpha()));
            window.Close();
        };
        box.AddChild(colors);
        box.AddChild(apply);
        window.Contents.AddChild(box);
        window.OnClose += () => { if (_window == window) _window = null; };
        EntityManager.System<LustWishStudioSystem>().OpenEditor(ev.Item, window);

        ChatColorWheel AddWheel(Color initial, string? label)
        {
            var column = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                SeparationOverride = 6,
                MinWidth = 240,
                HorizontalExpand = true,
            };
            if (label != null)
                column.AddChild(new Label { Text = Loc.GetString(label) });
            var wheel = new ChatColorWheel { SelectedColor = initial.WithAlpha(1f), HorizontalExpand = true, MinHeight = 220 };
            var brightness = new Slider { MinValue = 0, MaxValue = 1, Value = Color.ToHsv(initial).Z, HorizontalExpand = true };
            brightness.OnValueChanged += _ => wheel.SetBrightness(brightness.Value);
            column.AddChild(wheel);
            column.AddChild(new Label { Text = Loc.GetString("chat-panel-brightness") });
            column.AddChild(brightness);
            colors.AddChild(column);
            return wheel;
        }
    }

    public override void Shutdown() { _window?.Close(); _window = null; base.Shutdown(); }
}
