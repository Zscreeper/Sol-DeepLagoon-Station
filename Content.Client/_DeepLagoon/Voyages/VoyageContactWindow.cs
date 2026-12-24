using System.Globalization;
using System.Numerics;
using Content.Client._DeepLagoon.Economy;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Shared.CCVar;
using Content.Shared._DeepLagoon.Voyages;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio.Sources;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._DeepLagoon.Voyages;

public sealed class VoyageContactWindow : FancyWindow
{
    private readonly VoyagePortraitControl _portrait = new() { Name = "VoyageContactPortrait", SetSize = new Vector2(96),
        Stretch = TextureRect.StretchMode.KeepAspectCentered, CanShrink = true };
    private readonly RichTextLabel _message = new() { Name = "VoyageContactMessage", HorizontalExpand = true, MinHeight = 80 };
    private readonly RichTextLabel _terms = new() { HorizontalExpand = true };
    private readonly Label _price = new(), _reputation = new();
    private readonly Button _accept = new() { Name = "VoyageContactAccept", Text = "Согласиться на текущую цену", HorizontalExpand = true };
    private readonly Button _haggle = new() { Name = "VoyageContactHaggle", HorizontalExpand = true };
    private readonly Button _discount = new() { Name = "VoyageContactDiscount", Text = "Снизить оплату на 10% · +5 репутации после доставки", HorizontalExpand = true };
    private readonly Button _prepare = new() { Text = "Подготовить рейс", HorizontalExpand = true };
    private readonly Button _cart = new() { Text = "В корзину доставки", HorizontalExpand = true };
    private readonly IResourceCache _resources = IoCManager.Resolve<IResourceCache>();
    private readonly IRobustRandom _random = IoCManager.Resolve<IRobustRandom>();
    private IAudioSource? _typingSound;
    private string _fullText = "", _finalEmotion = "calm";
    private int _characters;
    private double _letterTime, _faceTime;
    private bool _waiting = true, _accepted, _tried;
    private readonly bool _live;
    public bool IsTyping { get; private set; }
    public VoyageOrder Order { get; private set; }
    public string Destination { get; }
    public Guid Operation;
    public event Action<VoyageReply>? ReplySelected;
    public event Action? PrepareRequested, CartRequested;

    public VoyageContactWindow(VoyageOrder order, string destination, string destinationName, bool live)
    {
        Order = order;
        _live = live;
        Destination = destination;
        Name = "VoyageContactWindow";
        Title = "Сеанс связи";
        MinSize = new Vector2(520, 500);
        SetSize = new Vector2(620, 740);
        var root = Column(10);
        root.VerticalExpand = true;
        root.Margin = new Thickness(12);
        ContentsContainer.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat(Color.FromHex("#0B1118")),
            Children = { root }
        });
        var scroll = new ScrollContainer { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false };
        var body = Column(10);
        body.VerticalExpand = true;
        scroll.AddChild(body);
        root.AddChild(scroll);
        var title = new Label
        {
            Name = "VoyageContactOrderTitle",
            Text = order.Title.Length == 0 ? "Заказ на поставку" : order.Title,
            Align = Label.AlignMode.Center,
            HorizontalExpand = true,
            ClipText = true,
            MinWidth = 0,
            FontColorOverride = Color.FromHex("#9BEBD9")
        };
        title.ToolTip = title.Text;
        title.AddStyleClass(StyleNano.StyleClassLabelHeading);
        body.AddChild(title);
        var header = new BoxContainer { SeparationOverride = 14, HorizontalExpand = true };
        var portraitFrame = new PanelContainer
        {
            Name = "VoyageContactPortraitFrame",
            SetSize = new Vector2(112),
            VerticalAlignment = VAlignment.Center,
            PanelOverride = RoundedPanel("#101D27", 0)
        };
        // Siblings draw in order: interference stays behind the opaque portrait pixels.
        portraitFrame.AddChild(new SignalNoise { Margin = new Thickness(7) });
        _portrait.Margin = new Thickness(8);
        portraitFrame.AddChild(_portrait);
        header.AddChild(portraitFrame);
        var identity = Column(5);
        identity.MinWidth = 0;
        identity.VerticalAlignment = VAlignment.Center;
        var name = new Label { Text = order.Customer!.Name, HorizontalExpand = true, ClipText = true, MinWidth = 0 };
        name.AddStyleClass(StyleNano.StyleClassLabelHeading);
        identity.AddChild(name);
        identity.AddChild(new Label { Text = order.Buyer, FontColorOverride = Color.FromHex("#9CB1BD"), ClipText = true, MinWidth = 0 });
        identity.AddChild(_reputation);
        header.AddChild(identity);
        body.AddChild(Card(header, "#17232D"));

        var terms = Column(8);
        terms.AddChild(new Label { Text = "ДОСТАВКА · " + destinationName,
            FontColorOverride = Color.FromHex("#9CB1BD"), ClipText = true, ToolTip = destinationName });
        var goods = new BoxContainer { HorizontalExpand = true, SeparationOverride = 12 };
        var icon = new TradeItemPreview { Name = "VoyageContactGoodsIcon", SetSize = new Vector2(48),
            VerticalAlignment = VAlignment.Center };
        icon.SetPrototype(order.Prototype);
        var iconFrame = Card(icon, "#0B1118", 6);
        iconFrame.HorizontalExpand = false;
        goods.AddChild(iconFrame);
        _terms.VerticalAlignment = VAlignment.Center;
        // Live manifests already include quantities; preview names do not.
        _terms.SetMessage(FormattedMessage.FromUnformatted(live ? order.Name : order.Name + " ×" + order.Quantity));
        goods.AddChild(_terms);
        terms.AddChild(goods);
        var payment = new BoxContainer { HorizontalExpand = true, SeparationOverride = 10 };
        payment.AddChild(new Label { Text = "За весь заказ", FontColorOverride = Color.FromHex("#9CB1BD") });
        _price.HorizontalExpand = true;
        _price.Align = Label.AlignMode.Right;
        _price.FontColorOverride = Color.FromHex("#8EE4C0");
        _price.AddStyleClass(StyleNano.StyleClassLabelHeading);
        payment.AddChild(_price);
        terms.AddChild(payment);
        body.AddChild(Card(terms, "#17232D"));

        var speechBody = Column(8);
        speechBody.AddChild(new Label { Text = "СООБЩЕНИЕ ЗАКАЗЧИКА", FontColorOverride = Color.FromHex("#9CB1BD") });
        speechBody.AddChild(_message);
        var speech = Card(speechBody, "#101820");
        speech.Name = "VoyageContactSpeech";
        speech.VerticalExpand = true;
        speech.MouseFilter = MouseFilterMode.Stop;
        body.AddChild(speech);
        speech.OnKeyBindDown += SkipMessage;
        OnKeyBindDown += SkipMessage;
        var actions = Column(6);
        foreach (var button in new[] { _accept, _haggle, _discount, _prepare, _cart })
        {
            button.MinHeight = 34;
            actions.AddChild(button);
        }
        root.AddChild(actions);
        _cart.Visible = live;
        _accept.OnPressed += _ => Choose(VoyageReply.Accept);
        _haggle.OnPressed += _ => Choose(VoyageReply.Haggle);
        _discount.OnPressed += _ => Choose(VoyageReply.Discount);
        _prepare.OnPressed += _ => { if (!IsTyping && !_waiting && _accepted) PrepareRequested?.Invoke(); };
        _cart.OnPressed += _ => { if (!IsTyping && !_waiting && _accepted) CartRequested?.Invoke(); };
        OnClose += StopTyping;
        var config = IoCManager.Resolve<IConfigurationManager>();
        var soundPath = config.GetCVar(CCVars.UIHoverSound);
        if (config.GetCVar(Robust.Shared.CVars.InterfaceAudio) && soundPath.Length > 0)
        {
            if (!_resources.TryGetResource<AudioResource>(soundPath, out var sound))
                sound = _resources.GetResource<AudioResource>(CCVars.UIHoverSound.DefaultValue);
            _typingSound = IoCManager.Resolve<IAudioManager>().CreateAudioSource(sound);
            if (_typingSound != null) { _typingSound.Global = true; _typingSound.Gain = .05f * config.GetCVar(CCVars.InterfaceVolume); }
        }
        _message.SetMessage(FormattedMessage.FromUnformatted("Устанавливаем соединение…"));
        SetPortrait("calm");
        RefreshActions();
    }

    private static BoxContainer Column(int gap) => new() { Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = gap, HorizontalExpand = true };

    private static StyleBoxTexture RoundedPanel(string color, int padding)
    {
        var style = new StyleBoxTexture
        {
            Texture = IoCManager.Resolve<IResourceCache>().GetResource<TextureResource>(
                "/Textures/Interface/Nano/rounded_button.svg.96dpi.png").Texture,
            Modulate = Color.FromHex(color)
        };
        style.SetPatchMargin(StyleBox.Margin.All, 6);
        style.SetContentMarginOverride(StyleBox.Margin.All, padding);
        return style;
    }

    private static PanelContainer Card(Control content, string color, int padding = 12) => new()
    {
        HorizontalExpand = true,
        PanelOverride = RoundedPanel(color, padding),
        Children = { content }
    };

    private sealed class SignalNoise : Control
    {
        private float _elapsed;
        private int _phase;

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            _elapsed += args.DeltaSeconds;
            if (_elapsed < .12f) return;
            _elapsed %= .12f;
            _phase = (_phase + 1) % 1024;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            // Inset from the rounded frame's corners; no textures or entities are allocated per frame.
            var tint = Color.FromHex("#9BEBD9").WithAlpha(.045f);
            for (var y = 0; y < PixelHeight; y += 4)
                handle.DrawLine(new Vector2(0, y), new Vector2(PixelWidth, y), tint);
            for (var i = 0; i < 60 && PixelWidth > 0 && PixelHeight > 0; i++)
            {
                var x = (i * 37 + _phase * 13) % PixelWidth;
                var y = (i * 19 + _phase * 7) % PixelHeight;
                handle.DrawRect(UIBox2.FromDimensions(new Vector2(x, y),
                    new Vector2(Math.Min(3, PixelWidth - x), 1)), tint.WithAlpha(.09f));
            }
        }
    }

    public void SetResponse(VoyageContactResponse response)
    {
        var view = response.Order;
        Order = new(view.Id, view.Prototype, view.Manifest, view.Quantity, view.Reward, view.Buyer,
            view.Description, view.Summary, view.Title, view.Category, view.Customer ?? Order.Customer);
        _waiting = false;
        _accepted = response.Accepted;
        _tried = response.Tried;
        var chance = (response.Chance * 100).ToString("0.#", CultureInfo.GetCultureInfo("ru-RU")) + "%";
        _reputation.Text = "Репутация на планете: " + response.Reputation + "\nШанс торга: " + chance;
        _price.Text = view.Reward.ToString("N0", CultureInfo.GetCultureInfo("ru-RU")) + " спессо";
        _haggle.Text = _tried ? "Попытка торга уже использована" : "Запросить +10% к оплате · шанс " + chance;
        _finalEmotion = response.Emotion;
        _fullText = response.Message;
        _characters = 0;
        _letterTime = 0;
        _faceTime = _random.NextFloat(.3f, .8f);
        IsTyping = _fullText.Length > 0;
        _message.SetMessage(FormattedMessage.FromUnformatted(""));
        SetPortrait("calm");
        if (!IsTyping) RevealMessage();
        RefreshActions();
    }

    public void SetError(string message)
    {
        _waiting = false;
        StopTyping();
        _message.SetMessage(FormattedMessage.FromUnformatted(message));
        _accept.Disabled = _haggle.Disabled = _discount.Disabled = _prepare.Disabled = _cart.Disabled = true;
    }

    private void Choose(VoyageReply reply)
    {
        if (IsTyping || _waiting || _accepted || reply == VoyageReply.Haggle && _tried) return;
        _waiting = true;
        _typingSound?.StopPlaying();
        RefreshActions();
        ReplySelected?.Invoke(reply);
    }

    private void SkipMessage(GUIBoundKeyEventArgs args)
    {
        if (!IsTyping || args.Function != EngineKeyFunctions.UIClick) return;
        RevealMessage();
        args.Handle();
    }

    public void RevealMessage()
    {
        StopTyping();
        _characters = _fullText.Length;
        _message.SetMessage(FormattedMessage.FromUnformatted(_fullText));
        SetPortrait(_finalEmotion);
        RefreshActions();
    }

    private void StopTyping() { IsTyping = false; _typingSound?.StopPlaying(); }

    private void SetPortrait(string emotion)
    {
        _portrait.SetPortrait(Order.Customer!.Portrait, emotion);
    }

    private void RefreshActions()
    {
        var disabled = _waiting || IsTyping;
        _accept.Visible = _haggle.Visible = _discount.Visible = !_accepted;
        _accept.Disabled = _discount.Disabled = disabled;
        _haggle.Disabled = disabled || _tried;
        _prepare.Visible = _accepted;
        _prepare.Disabled = _cart.Disabled = disabled || !_accepted;
        // The basket action is only relevant after the price is agreed.
        _cart.Visible = _accepted && _live;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!IsTyping) return;
        _letterTime += args.DeltaSeconds;
        _faceTime -= args.DeltaSeconds;
        if (_faceTime <= 0)
        {
            SetPortrait(_random.Next(2) == 0 ? "calm" : "bored");
            _faceTime = _random.NextFloat(.3f, .8f);
        }
        while (_letterTime >= 1d / 30 && _characters < _fullText.Length)
        {
            _letterTime -= 1d / 30;
            var letter = _fullText[_characters++];
            if (char.IsHighSurrogate(letter) && _characters < _fullText.Length && char.IsLowSurrogate(_fullText[_characters])) _characters++;
            if (char.IsLetterOrDigit(letter)) _typingSound?.Restart();
        }
        _message.SetMessage(FormattedMessage.FromUnformatted(_fullText[.._characters]));
        if (_characters >= _fullText.Length) RevealMessage();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { StopTyping(); _typingSound?.Dispose(); _typingSound = null; }
        base.Dispose(disposing);
    }
}
