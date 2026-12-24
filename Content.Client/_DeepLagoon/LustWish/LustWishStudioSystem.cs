using System.Numerics;
using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Storage.EntitySystems;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Player;

namespace Content.Client._DeepLagoon.LustWish;

/// <summary>Editors are bound to one item and close on a change between worn and held.</summary>
public sealed partial class LustWishStudioSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private IPlayerManager _players = default!;
    private DefaultWindow? _editor;
    private EntityUid _item;
    private bool _inHand;

    public override void Initialize()
    {
        // Pairing is authoritative on the server. Suppress the predicted pocket insertion and its size popup.
        SubscribeLocalEvent<LustWishStudioComponent, InteractUsingEvent>((_, item, ev) =>
        {
            if (!ev.Handled && item.Kind == StudioKind.TagCollar &&
                CompOrNull<LustWishStudioComponent>(ev.Used)?.Kind == StudioKind.Clicker)
                ev.Handled = true;
        }, before: [typeof(SharedStorageSystem)]);
        SubscribeNetworkEvent<PortalDeviceStateEvent>(OnPortalState);
        SubscribeNetworkEvent<LustWishEditLabelEvent>(EditLabel);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => _editor?.Close());
    }

    private bool Held(EntityUid item)
    {
        if (_players.LocalEntity is not { } user || TerminatingOrDeleted(item)) return false;
        return _inHand ? _hands.IsHolding(user, item, out _) :
            TryComp<LustWishWornEffectsComponent>(user, out var worn) && worn.Items.ContainsValue(GetNetEntity(item));
    }

    public void OpenEditor(NetEntity item, DefaultWindow window)
    {
        _editor?.Close();
        _inHand = _players.LocalEntity is { } user && TryGetEntity(item, out var id) && id is { } held && _hands.IsHolding(user, held, out _);
        if (!TryGetEntity(item, out var entity) || entity is not { } uid || !Held(uid))
        {
            window.Dispose();
            return;
        }
        _item = uid;
        _editor = window;
        window.OnClose += () => { if (_editor == window) _editor = null; };
        window.OpenCentered();
    }

    private TguiPanel? _portal;
    private Guid _session;

    private void OnPortalState(PortalDeviceStateEvent ev)
    {
        if (ev.Open)
        {
            var window = new DefaultWindow
            {
                Title = Loc.GetString("dl-studio-portal"),
                MinSize = new Vector2(430, 460),
                SetSize = new Vector2(565, 690),
            };
            var panel = new TguiPanel(inheritChatAppearance: false, showWindowControls: false, forceTgui: true);
            panel.OnAction += (action, data) =>
            {
                if (_editor == window && Held(_item))
                    RaiseNetworkEvent(new PortalDeviceActionEvent(ev.Session, action, data));
            };
            panel.OnClose += window.Close;
            window.Contents.AddChild(panel);
            window.OnClose += () =>
            {
                if (_portal != panel) return;
                _portal = null;
                if (_players.LocalEntity != null)
                    RaiseNetworkEvent(new PortalDeviceActionEvent(ev.Session, "close", "{}"));
            };
            OpenEditor(ev.Item, window);
            if (_editor != window) return;
            _session = ev.Session;
            _portal = panel;
        }
        if (_session == ev.Session && _portal != null && Held(_item))
            _portal.SetState("PortalDevice", ev.Data, Loc.GetString("dl-studio-portal"));
    }

    private void EditLabel(LustWishEditLabelEvent ev)
    {
        var window = new DefaultWindow { Title = ev.Title, MinWidth = 365 };
        var body = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        var input = new LineEdit
        {
            Text = ev.Text,
            PlaceHolder = Loc.GetString("dl-studio-input"),
            IsValid = text => text.Length <= (ev.Invitation ? 80 : 28),
        };
        var submit = new Button { Text = Loc.GetString(ev.Invitation ? "dl-studio-sign" : "dl-studio-engrave") };
        void Save()
        {
            if (_editor != window || !Held(_item) || string.IsNullOrWhiteSpace(input.Text)) return;
            RaiseNetworkEvent(new LustWishSetLabelEvent(ev.Item, input.Text));
            window.Close();
        }
        submit.OnPressed += _ => Save();
        input.OnTextEntered += _ => Save();
        body.AddChild(input);
        body.AddChild(submit);
        window.Contents.AddChild(body);
        OpenEditor(ev.Item, window);
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_editor != null && !Held(_item)) _editor.Close();
    }

    public override void Shutdown()
    {
        _editor?.Close();
        base.Shutdown();
    }
}
