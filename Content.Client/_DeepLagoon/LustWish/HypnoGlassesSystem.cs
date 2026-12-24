using Content.Shared._DeepLagoon.LustWish;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Player;

namespace Content.Client._DeepLagoon.LustWish;

public sealed partial class HypnoGlassesSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    private HypnoVisionOverlay _overlay = default!;
    private DefaultWindow? _settings;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(_overlay = new HypnoVisionOverlay());
        SubscribeNetworkEvent<OpenHypnoSettingsEvent>(OpenSettings);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => _settings?.Close());
    }

    private void OpenSettings(OpenHypnoSettingsEvent ev)
    {
        _settings?.Close();
        var window = _settings = new DefaultWindow { Title = Loc.GetString("dl-hypno-settings"), MinWidth = 390 };
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
        window.Contents.AddChild(box);
        box.AddChild(new Label { Text = Loc.GetString("dl-hypno-hue") });
        var hues = new OptionButton();
        hues.AddItem(Loc.GetString("dl-hypno-violet"), (int) HypnoHue.Violet);
        hues.AddItem(Loc.GetString("dl-hypno-pink"), (int) HypnoHue.Pink);
        hues.AddItem(Loc.GetString("dl-hypno-navy"), (int) HypnoHue.Navy);
        hues.AddItem(Loc.GetString("dl-hypno-turquoise"), (int) HypnoHue.Turquoise);
        hues.SelectId((int) ev.Hue);
        hues.OnItemSelected += args => hues.SelectId(args.Id);
        box.AddChild(hues);
        box.AddChild(new Label { Text = Loc.GetString("dl-hypno-phrase", ("max", HypnoVisionComponent.MaxLength)) });
        var input = new LineEdit
        {
            Text = ev.Suggestion,
            PlaceHolder = Loc.GetString("dl-hypno-empty"),
            IsValid = text => text.Length <= HypnoVisionComponent.MaxLength,
        };
        box.AddChild(input);
        var save = new Button { Text = Loc.GetString("dl-hypno-save") };
        save.OnPressed += _ =>
        {
            RaiseNetworkEvent(new SetHypnoSettingsEvent(ev.Item, (HypnoHue) hues.SelectedId, input.Text));
            window.Close();
        };
        box.AddChild(save);
        window.OnClose += () => { if (_settings == window) _settings = null; };
        EntityManager.System<LustWishStudioSystem>().OpenEditor(ev.Item, window);
    }

    public override void Shutdown()
    {
        _settings?.Close();
        _overlays.RemoveOverlay(_overlay);
        _overlay.Dispose();
        base.Shutdown();
    }
}
