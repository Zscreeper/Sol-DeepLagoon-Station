using System.Linq;
using System.Numerics;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.VendingMachines;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;

namespace Content.Client.VendingMachines;

public sealed partial class VendingMachineBoundUserInterface
{
    private DefaultWindow? _studioPicker;

    private void ConfigureOrVend(VendingMachineInventoryEntry entry)
    {
        if (_inventoryPack?.ID != "DLLustWishInventory" || !_prototypes.TryIndex<EntityPrototype>(entry.ID, out var prototype) ||
            !prototype.TryGetComponent<LustWishStudioComponent>(out var c) ||
            !c.IsCollar && c.Labels.Length == 0 && !prototype.TryGetComponent<LustWishPaletteComponent>(out _))
        {
            SendMessage(new VendingMachineEjectMessage(entry.Type, entry.ID));
            return;
        }

        _studioPicker?.Close();
        var window = _studioPicker = new DefaultWindow { Title = prototype.Name, MinWidth = 325 };
        var body = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        window.Contents.AddChild(body);
        var preview = new TextureRect { MinSize = new Vector2(96, 96), Stretch = TextureRect.StretchMode.KeepAspectCentered };
        body.AddChild(preview);
        // The confirmation may outlive a catalogue refresh, price update or interface switch.
        var price = entry.Price;
        var currency = entry.Currency;
        var paid = _requiresCash;
        var presentation = _tguiWindow?.Panel.Web.Presentation;
        var variant = c.Variant;
        var tint = "";
        // Use the resolved sprite, including inherited artwork (e.g. portal briefs).
        prototype.TryGetComponent<SpriteComponent>(out var sprite);
        prototype.TryGetComponent<LustWishPaletteComponent>(out var palette);
        var states = c.Kind == StudioKind.Privacy ? c.Labels : c.Variants;
        void Refresh()
        {
            var name = variant >= 0 && variant < states.Length ? states[variant] : "icon";
            preview.Texture = sprite?.BaseRSI is { } rsi && rsi.TryGetState(name, out var state)
                ? state.Frame0
                : sprite?.Icon?.Default;
            preview.Modulate = tint == "" ? palette?.Color ?? Color.White : Color.FromHex(tint);
        }
        if (c.Labels.Length > 0)
        {
            var choice = new OptionButton();
            for (var i = 0; i < c.Labels.Length; i++)
                choice.AddItem(Loc.GetString("dl-studio-" + c.Labels[i]), i);
            choice.SelectId(variant);
            choice.OnItemSelected += e => { choice.SelectId(e.Id); variant = e.Id; Refresh(); };
            body.AddChild(choice);
        }
        if (palette != null)
        {
            var row = new BoxContainer { SeparationOverride = 5 };
            foreach (var color in LustWishEquipment.Colors)
            {
                var button = new Button { MinSize = new Vector2(36, 32), Modulate = Color.FromHex(color), ToolTip = color };
                button.OnPressed += _ => { tint = color; Refresh(); };
                row.AddChild(button);
            }
            body.AddChild(row);
        }
        var input = new LineEdit { IsValid = s => s.Length <= 28, PlaceHolder = Loc.GetString("dl-studio-tag-input") };
        if (c.IsCollar) body.AddChild(input);
        var buy = new Button { Text = Loc.GetString("dl-studio-buy") };
        buy.OnPressed += _ =>
        {
            if (_studioPicker != window) return;
            window.Close();
            if (IsOpened && _requiresCash == paid && presentation == _tguiWindow?.Panel.Web.Presentation &&
                EntMan.System<VendingMachineSystem>().GetAllInventory(Owner).Any(p =>
                    p.ID == entry.ID && p.Type == entry.Type && p.Amount > 0 && p.Price == price && p.Currency == currency))
                SendMessage(new VendingMachineEjectMessage(entry.Type, entry.ID, variant, tint, input.Text));
        };
        body.AddChild(buy);
        window.OnClose += () => { if (_studioPicker == window) _studioPicker = null; };
        Refresh();
        window.OpenCentered();
    }
}
