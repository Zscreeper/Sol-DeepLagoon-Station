using System.Linq;
using System.Numerics;
using Content.Client.Eui;
using Content.Shared._DeepLagoon.Performance;
using Content.Shared.Eui;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._DeepLagoon.Diagnostics;

public sealed partial class CleanupManagerEui : BaseEui
{
    private static readonly Color Accent = Color.FromHex("#76DECD");
    private static readonly Color Muted = Color.FromHex("#ABBDCF");
    private static readonly Color Warning = Color.FromHex("#FFC173");
    private readonly DefaultWindow _window = new()
    {
        Title = Loc.GetString("dl-cleanup-manager-title"), MinWidth = 680, MinHeight = 520, Resizable = true,
    };
    private readonly TabContainer _tabs = new() { HorizontalExpand = true, VerticalExpand = true };
    private readonly Label _status = Line("Ожидание данных сервера…", Muted);
    private readonly Label _tps = Line("—", Accent), _online = Line("—"), _tick = Line("—"), _physics = Line("—", Warning), _age = Line("—");
    private readonly RichTextLabel _operation = Text(), _queues = Text(), _result = Text();
    private readonly RichTextLabel _services = Text();
    private readonly BoxContainer _monitor = Row();
    private readonly Button _stop = new() { Text = "Остановить", Disabled = true };
    private readonly Button _resume = new() { Text = "Мой предпросмотр", Visible = false };
    private CleanupManagerState? _state;
    private string? _readyId;

    public CleanupManagerEui()
    {
        var root = Column();
        _window.Contents.AddChild(root);
        var metrics = Row();
        foreach (var (title, value) in new[] { ("TPS", _tps), ("В игре", _online), ("Тик · мс", _tick),
                     ("Физика · мс", _physics), ("Давность фаз", _age) })
        {
            value.AddStyleClass("LabelHeadingBigger");
            metrics.AddChild(Card(title, value));
        }
        root.AddChild(metrics);
        root.AddChild(_tabs);
        var main = Column();
        main.Margin = new Thickness(6);
        Tab("Очистка", main);
        var operation = Column();
        var actions = Row();
        _stop.OnPressed += _ =>
        {
            if (_state is { CanManage: true, CanStop: true, Active: { } active })
                SendMessage(new CleanupRequest(CleanupAction.Stop) { Id = active.Id });
        };
        _resume.OnPressed += _ => { if (_readyId != null) SelectOperation(_readyId); };
        actions.AddChild(_resume);
        actions.AddChild(_stop);
        operation.AddChild(_operation);
        operation.AddChild(actions);
        var sidebar = Column();
        sidebar.AddChild(Card("Ручная операция", operation, "#19323A"));
        sidebar.AddChild(Card("Результат  ·  минута до и после", _result));
        sidebar.AddChild(Card("Автоматика  ·  очереди и задержки", _queues));
        var services = new Button { Text = "▶ Уборщик и гидропоника", ToggleMode = true };
        _services.Visible = false;
        services.OnToggled += _ => DisplayServices(services);
        sidebar.AddChild(services);
        sidebar.AddChild(_services);
        _monitor.VerticalExpand = true;
        var graphs = BuildCharts();
        graphs.SizeFlagsStretchRatio = 1.8f;
        _monitor.AddChild(graphs);
        _monitor.AddChild(Scroll(sidebar));
        main.AddChild(_monitor);
        BuildControls(main);
        BuildHistory();
        BuildSettings();
        root.AddChild(_status);
        _window.OnClose += OnClose;
        _window.OnResized += Adapt;
        _tabs.OnTabChanged += tab =>
        {
            CloseConfirmation();
            if (tab == 1) HistoryPage(_state?.HistoryPage ?? 0);
            if (tab == 2) SendMessage(new CleanupRequest(CleanupAction.Settings));
        };
        UpdateActions();
    }

    private void DisplayServices(Button button)
    {
        _services.Visible = button.Pressed;
        button.Text = (button.Pressed ? "▼ " : "▶ ") + "Уборщик и гидропоника";
    }

    private void Adapt()
    {
        var mode = _window.Width < 890 ? BoxContainer.LayoutOrientation.Vertical : BoxContainer.LayoutOrientation.Horizontal;
        if (_monitor.Orientation != mode) _monitor.Orientation = mode;
    }

    public override void Opened()
    {
        var room = IoCManager.Resolve<IUserInterfaceManager>().WindowRoot.Size;
        _window.SetSize = Vector2.Clamp(room - new Vector2(30), _window.MinSize, new Vector2(1240, 850));
        _window.OpenCentered();
    }

    private void OnClose()
    {
        CloseConfirmation();
        SendMessage(new CloseEuiMessage());
    }

    public override void Closed()
    {
        CloseConfirmation();
        _window.OnClose -= OnClose;
        _window.Close();
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not CleanupManagerState data) return;
        var previous = _state;
        _state = data;
        var reset = previous?.Round != data.Round;
        if (reset)
        {
            _samples.Clear();
            _readyId = null;
            _keepId.Text = _destinationId.Text = "";
            _cursorTime = null;
        }
        var changed = reset || previous?.Selected?.Id != data.Selected?.Id;
        if (changed || !data.CanManage || !data.CanApply || previous?.Count != data.Count ||
            previous?.Passengers != data.Passengers || previous?.Orphans != data.Orphans ||
            previous?.EvacuateEnabled != data.EvacuateEnabled || previous?.OrphansEnabled != data.OrphansEnabled ||
            previous?.Containers != data.Containers || previous?.Contents != data.Contents ||
            _confirmation != null && previous != null && !previous.Risks.SequenceEqual(data.Risks))
            CloseConfirmation();
        if (data.CanApply && data.CanManage && data.Selected != null) _readyId = data.Selected.Id;
        else if (!data.CanManage || _readyId == data.Selected?.Id) _readyId = null;
        _resume.Visible = _readyId != null && _readyId != data.Selected?.Id;
        _window.Title = Loc.GetString("dl-cleanup-manager-title") + $"  ·  Раунд #{data.Round}" +
            (data.CanManage ? "" : "  ·  Только просмотр");
        Set(_status, data.Message.Length > 0 ? data.Message :
            data.CanManage ? "Управление доступно  ·  Server" : "Только просмотр  ·  для управления нужны права Server");
        UpdateCharts(data);
        var active = data.Active ?? data.Selected;
        _operation.SetMessage(active == null ? "Нет запущенных операций." :
            $"{active.Category}  ·  {active.Owner}\n{active.Phase}  ·  {active.Progress}");
        _stop.Visible = data.Active != null;
        _stop.Disabled = !data.CanManage || !data.CanStop;
        _queues.SetMessage(data.Queues.Length == 0 ? "Нет сведений об очередях." : string.Join("\n", data.Queues));
        if (previous?.Services != data.Services)
            _services.SetMessage(data.Services);
        var selected = data.Selected;
        _result.SetMessage(selected == null ? "Выберите категорию или откройте операцию из истории." :
            $"{selected.Category}  ·  {selected.Owner}\n{selected.Phase}" +
            (selected.Started > 0 ? $"  ·  {Clock(selected.Started)} МСК" : "") +
            (selected.Result.Length > 0 ? "\n" + selected.Result : "") +
            (selected.Comparison.Length > 0 ? "\n" + selected.Comparison : ""));
        UpdateControls(data, previous, changed);
        UpdateHistory(data, previous);
        UpdateSettings(data, previous);
        UpdateActions();
    }

    private void Tab(string title, Control body)
    {
        _tabs.AddChild(body);
        TabContainer.SetTabTitle(body, title);
    }

    private static BoxContainer Row() => new()
        { HorizontalExpand = true, Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
    private static BoxContainer Column(int gap = 6) => new()
        { HorizontalExpand = true, Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = gap };
    private static ScrollContainer Scroll(Control body) => new()
        { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false, Children = { body } };
    private static Label Line(string text, Color? color = null) => new()
        { Text = text, ClipText = true, ToolTip = text, HorizontalExpand = true, FontColorOverride = color };
    private static void Set(Label label, string text) => label.Text = label.ToolTip = text;

    // Server strings include entity names and admin input. Never parse markup.
    private static RichTextLabel Text(string message = "")
    {
        var label = new RichTextLabel { HorizontalExpand = true };
        label.SetMessage(message);
        return label;
    }

    private static PanelContainer Card(string title, Control content, string colour = "#1D2A38")
    {
        var box = Column(3);
        box.Margin = new Thickness(8, 5);
        box.AddChild(Line(title, Muted));
        box.AddChild(content);
        return new PanelContainer
        {
            HorizontalExpand = true,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex(colour) },
            Children = { box },
        };
    }
}
