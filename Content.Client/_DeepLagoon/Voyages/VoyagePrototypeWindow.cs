using Content.Shared._DeepLagoon.Voyages;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client._DeepLagoon.Economy;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.Voyages;

public sealed partial class VoyagePrototypeWindow : DefaultWindow
{
    public VoyagePrototype Model { get; } = new();
    public VoyageMapControl Map { get; }
    private readonly Label _summary, _systemName, _systemRole, _result;
    private readonly BoxContainer _orders, _flights, _crews;
    private int? _crewId;
    private readonly TabContainer _details;
    private readonly Dictionary<string, Label> _budgetLabels = new();
    private readonly Dictionary<VoyageFlight, Label> _flightValues = new();
    private string _selected = VoyagePrototype.Home;
    private VoyageOrder? _order;
    private int _revision = -1, _flightCount = -1;
    private TimeSpan _lastFrame, _nextText;
    private readonly IGameTiming _clock = IoCManager.Resolve<IGameTiming>();

    public NetEntity? Console { get; }
    public event Action<VoyageRequest>? Request;
    private Guid? _selectedCrew;
    private DefaultWindow? _crewDismissal;
    public void Apply(VoyageSnapshot snapshot)
    {
        RefreshContactAvailability(snapshot);
        if (snapshot.Origin.Length == 0) { SetResult(snapshot.Status); ApplyBaskets(snapshot); RenderOrders(); RenderAdventure(); ApplyFlightSetup(snapshot); return; }
        var previousRevision = Model.Revision;
        var selectedWasInRoster = _selectedCrew is { } previous && Model.CrewIdentifiers.ContainsValue(previous);
        Model.Apply(snapshot);
        ApplyBaskets(snapshot);
        if (_selectedCrew is { } selected)
        {
            _crewId = Model.CrewIdentifiers.Where(c => c.Value == selected).Select(c => (int?)c.Key).FirstOrDefault();
            if (_crewId == null && selectedWasInRoster) _selectedCrew = null;
        }
        if (previousRevision != Model.Revision) { RenderCrews(); RenderOrders(); RenderAdventure(); }
        foreach (var budget in Model.Budgets)
            if (_budgetLabels.TryGetValue(budget.Key, out var value)) value.Text = budget.Key + ": " + Money(budget.Value);
        if (snapshot.Status.Length > 0) SetResult(snapshot.Status);
        else if (_result.Text is "Система рейсов ещё не готова" or "Система рейсов отключена настройками экономики" or
            "Рейсы недоступны между раундами" or "Загрузка системы рейсов. Повторите запрос через несколько секунд") SetResult("");
        ApplyFlightSetup(snapshot);
    }
    private void Send(VoyageAction action, string offer = "")
    {
        if (Console is not { } console) return;
        var operation = Guid.NewGuid();
        if (action == VoyageAction.Hire) _selectedCrew = operation;
        Request?.Invoke(new VoyageRequest { Console = console, Operation = operation, Action = action, Offer = offer,
            Order = _order?.Id ?? "", Destination = _selected, Survey = !Model.System(_selected).Known,
            Crew = _crewId is { } id ? Model.CrewIdentifiers.GetValueOrDefault(id) : Guid.Empty });
    }
    public VoyagePrototypeWindow(NetEntity? console = null)
    {
        Console = console; if (console != null) Model.UseServer();
        Title = console == null ? "Консоль рейсов · прототип" : "Консоль рейсов";
        MinSize = new Vector2(920, 640); SetSize = new Vector2(1240, 790);
        var root = Column(10); Contents.AddChild(root);
        var header = Row();
        var title = Text("СЕКТОР / ЛОГИСТИКА", true); title.FontColorOverride = Color.FromHex("#6AE1D5"); header.AddChild(title);
        header.AddChild(new Label { Text = console == null ? "ПРОТОТИП" : "", FontColorOverride = Color.FromHex("#BAA8FF") }); root.AddChild(header);
        _summary = Text(""); root.AddChild(_summary);
        var toolbar = Row();
        var demand = new CheckBox { Text = "Товары", Pressed = true };
        var unknown = new CheckBox { Text = "Неизученное", Pressed = true };
        demand.AddStyleClass(ContainerButton.StyleClassButton);
        unknown.AddStyleClass(ContainerButton.StyleClassButton);
        toolbar.AddChild(demand); toolbar.AddChild(unknown);
        var center = new Button { Text = "Центр" }; var zoomIn = new Button { Text = "+" }; var zoomOut = new Button { Text = "−" };
        toolbar.AddChild(center); toolbar.AddChild(zoomIn); toolbar.AddChild(zoomOut);
        var overview = new Button { Text = "Весь сектор" }; toolbar.AddChild(overview);
        var pause = new Button { Text = "Пауза", ToggleMode = true }; toolbar.AddChild(pause);
        var speed = new OptionButton(); foreach (var value in new[] { "×1", "×8", "×32" }) speed.AddItem(value); speed.SelectId(1);
        speed.OnItemSelected += e => { speed.SelectId(e.Id); Model.Speed = new[] { 1, 8, 32 }[e.Id]; }; toolbar.AddChild(speed);
        pause.Visible = speed.Visible = console == null;
        root.AddChild(toolbar);
        var body = Row(); body.SeparationOverride = 0; body.VerticalExpand = true; root.AddChild(body);
        Map = new VoyageMapControl(Model); body.AddChild(Map);
        overview.OnPressed += _ => { Map.Offset = Map.TargetOffset = Vector2.Zero; Map.ShowSector(); };
        Map.SelectedSystem += SelectSystem;
        demand.OnToggled += e => Map.ShowDemand = e.Pressed; unknown.OnToggled += e => Map.ShowUnknown = e.Pressed;
        center.OnPressed += _ => Map.CenterOnPlayer();
        zoomIn.OnPressed += _ => Map.AddRadarRange(-45); zoomOut.OnPressed += _ => Map.AddRadarRange(45);
        pause.OnPressed += _ => Model.Paused = pause.Pressed;
        var sidebar = Column(8); sidebar.Name = "VoyageSidebar"; sidebar.VerticalExpand = true;
        _sidebarPanel = new PanelContainer
        {
            Name = "VoyageSidebarPanel", SetWidth = 360, MinWidth = 360, MaxWidth = 360,
            VerticalExpand = true, PanelOverride = new StyleBoxFlat(Color.FromHex("#0B1118")),
            Children = { sidebar }
        };
        sidebar.Margin = new Thickness(10);
        _sidebarToggle = new Button { Name = "VoyageSidebarToggle", Text = "›", ToolTip = "Скрыть панель заказов", SetWidth = 26, VerticalExpand = true };
        _sidebarToggle.RemoveStyleClass(ContainerButton.StyleClassButton);
        _sidebarToggle.StyleBoxOverride = new StyleBoxFlat(Color.FromHex("#25282C"));
        _sidebarToggle.OnPressed += _ => SetSidebarVisible(!_sidebarPanel.Visible);
        body.AddChild(_sidebarToggle); body.AddChild(_sidebarPanel);
        var systemHeader = Row();
        var systemLabels = Column(2);
        _systemName = Text("", true); _systemName.Align = Label.AlignMode.Center; systemLabels.AddChild(_systemName);
        _systemRole = Text(""); _systemRole.Align = Label.AlignMode.Center; _systemRole.FontColorOverride = Color.FromHex("#9BB0BE"); systemLabels.AddChild(_systemRole);
        systemHeader.AddChild(systemLabels);
        _systemPreview = new VoyageSystemPreview(Map) { SetSize = new Vector2(44), VerticalAlignment = VAlignment.Center };
        systemHeader.AddChild(_systemPreview); sidebar.AddChild(systemHeader);
        _sectionTabs = Row(); _sectionTabs.SeparationOverride = 1; sidebar.AddChild(_sectionTabs);
        _details = new TabContainer { HorizontalExpand = true, VerticalExpand = true, TabsVisible = false,
            PanelStyleBoxOverride = new StyleBoxFlat(Color.FromHex("#0B1118")) }; sidebar.AddChild(_details);
        _details.OnTabChanged += _ => RefreshSectionTabs();
        var orderScroll = new ScrollContainer { Name = "VoyageOrdersScroll", HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false };
        _orders = Column(8); orderScroll.AddChild(_orders); _details.AddChild(orderScroll); _details.SetTabTitle(0, "Заказы");
        var flightScroll = new ScrollContainer { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false };
        _flights = Column(8); flightScroll.AddChild(_flights); _details.AddChild(flightScroll); _details.SetTabTitle(1, "Рейсы");
        var crewScroll = new ScrollContainer { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false };
        _crews = Column(8); crewScroll.AddChild(_crews); _details.AddChild(crewScroll); _details.SetTabTitle(2, "Экипажи");
        _result = Text(""); _result.Visible = false; _result.FontColorOverride = Color.FromHex("#86D9B5");
        sidebar.AddChild(_result);
        InitializeAdventure();
        InitializeBaskets();
        InitializeSectionTabs();
        OnClose += CloseFlightSetup;
        OnClose += CloseContact;
        OnClose += CloseCrewDismissal;
        var legend = Row();
        foreach (var (name, hex) in new[] { ("Маршрут", "#34636F"), ("Неизучено", "#75899D"),
                     ("Опасный участок", "#D18B61"), ("Мой рейс", "#63DED6"), ("Разведка", "#BCACFF"), ("Чужой рейс", "#9AA5AE") })
        { var label = Text(name); label.FontColorOverride = Color.FromHex(hex); legend.AddChild(label); }
        root.AddChild(legend);
        RenderCrews(); SelectSystem(_selected);
    }
    private static BoxContainer Column(int separation) => new() { Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = separation, HorizontalExpand = true };
    private static BoxContainer Row() => new() { Orientation = BoxContainer.LayoutOrientation.Horizontal,
        SeparationOverride = 10, HorizontalExpand = true };
    private static Label Text(string text, bool heading = false)
    {
        var label = new Label { Text = text, HorizontalExpand = true, ClipText = true, MinWidth = 0 };
        if (heading) label.AddStyleClass(StyleNano.StyleClassLabelHeading);
        return label;
    }
    private static PanelContainer Card(Control contents, string background = "#1B2C38")
    {
        contents.Margin = new Thickness(10);
        return new PanelContainer { HorizontalExpand = true, PanelOverride = RoundedPanel(background), Children = { contents } };
    }
    private static string Money(long value) => value.ToString("N0", CultureInfo.GetCultureInfo("ru-RU")) + " спессо";

    private void SetResult(string text)
    {
        _result.Text = text;
        _result.Visible = text.Length > 0;
    }

    public void SelectSystem(string id)
    {
        if (_selected != id) _order = null;
        _selected = Map.Selected = id;
        SetSidebarVisible(true);
        _details.CurrentTab = 0; RenderOrders(); RenderAdventure();
    }
    private void RenderOrders()
    {
        var system = Model.System(_selected);
        _systemName.Text = system.Known ? system.Name : "Неисследованная система";
        _systemRole.Text = system.Known ? system.Role + " · " + system.Orders.Length + " заказа" : system.Name + " · маршрут не изучен";
        _systemPreview.SystemId = _selected;
        _orders.DisposeAllChildren();
        if (!system.Known)
        {
            _orders.AddChild(Card(Text("Данные о спросе отсутствуют")));
            Map.Planned = Model.SurveyPath(_selected);
            var survey = new Button { Text = "Подготовить разведку", HorizontalExpand = true, Disabled = Map.Planned.Length < 2 };
            survey.OnPressed += _ => OpenFlightSetup();
            _orders.AddChild(survey);
            return;
        }
        RenderOrderCards(system);
        Map.Planned = Model.Path(VoyagePrototype.Home, _selected);
    }
    private void RenderCrews()
    {
        var available = Model.Crews.Where(c => !Model.IsBusy(c)).ToArray();
        if (!available.Any(c => c.Id == _crewId)) _crewId = available.FirstOrDefault()?.Id;
        _crews.DisposeAllChildren();
        _crews.AddChild(Text((Model.Live ? "Банковский счёт: " : "Демо-бюджет: ") + Money(Model.Live ? Model.BankBalance : Model.HiringBudget), true));
        var offers = Model.Live ? Model.HireOffers : VoyagePrototype.CrewOffers.Select(o => new VoyageHireView(o.Id, o.Id, 1, o.Cost)).ToArray();
        foreach (var listing in offers.OrderBy(o => o.Offer).ThenBy(o => o.Level))
        {
            var offer = VoyagePrototype.CrewOffers.Single(o => o.Id == listing.Offer);
            var body = Column(6); body.AddChild(Text(offer.Name, true));
            body.AddChild(Text("Уровень " + listing.Level + " · состав " + offer.Members));
            var hire = new Button { Text = "Нанять · " + Money(listing.Cost), HorizontalExpand = true, Disabled = (Model.Live ? Model.BankBalance : Model.HiringBudget) < listing.Cost };
            hire.OnPressed += _ =>
            {
                if (Model.Live) { Send(VoyageAction.Hire, listing.Id); return; }
                var recruited = Model.Hire(offer.Id); if (recruited == null) return;
                _crewId = recruited.Id; RenderCrews(); RenderOrders(); SetResult("Нанят экипаж №" + recruited.Id);
            };
            body.AddChild(hire); _crews.AddChild(Card(body));
        }
        _budgetLabels.Clear();
        foreach (var budget in Model.Budgets)
        {
            var value = Text(budget.Key + ": " + Money(budget.Value)); _crews.AddChild(value); _budgetLabels[budget.Key] = value;
        }
        foreach (var crew in Model.Crews)
        {
            var busy = Model.IsBusy(crew);
            var name = "№" + crew.Id + " · " + crew.Offer.Name;
            var body = Column(5);
            body.AddChild(Text(name));
            body.AddChild(Text("Ур. " + crew.Level + " · опыт " + crew.Experience + "/" +
                (crew.Level * (crew.Level + 1) * 30) + " · " + (busy ? "В рейсе" : "Свободен")));
            if (Console != null && !busy && Model.CrewIdentifiers.TryGetValue(crew.Id, out var crewId))
            {
                var dismiss = new Button { Text = "Уволить экипаж", HorizontalExpand = true };
                dismiss.OnPressed += _ => ConfirmCrewDismissal(crewId, name);
                body.AddChild(dismiss);
            }
            _crews.AddChild(Card(body));
        }
        var patrol = new Button { Text = "Подготовить патруль", HorizontalExpand = true };
        patrol.OnPressed += _ => OpenFlightSetup(patrol: true);
        _crews.AddChild(patrol);
        RefreshFlightSetup();
    }

    private void ConfirmCrewDismissal(Guid crew, string name)
    {
        CloseCrewDismissal();
        var dialog = _crewDismissal = new DefaultWindow { Title = "Уволить экипаж", MinSize = new Vector2(400, 140) };
        var content = Column(10);
        content.AddChild(Text(name));
        content.AddChild(Text("Оплата найма не возвращается."));
        var buttons = Row();
        var confirm = new Button { Text = "Уволить", HorizontalExpand = true };
        var cancel = new Button { Text = "Отмена", HorizontalExpand = true };
        buttons.AddChild(confirm);
        buttons.AddChild(cancel);
        content.AddChild(buttons);
        dialog.Contents.AddChild(content);
        confirm.OnPressed += _ =>
        {
            var request = RefreshRequest();
            request.Action = VoyageAction.DismissCrew;
            request.Crew = crew;
            dialog.Close();
            Request?.Invoke(request);
        };
        cancel.OnPressed += _ => dialog.Close();
        dialog.OnClose += () =>
        {
            _crewDismissal = null;
            dialog.Dispose();
        };
        dialog.OpenCentered();
    }

    private void CloseCrewDismissal() => _crewDismissal?.Close();

    private string CrewState() => string.Join(",", Model.Crews.Select(c => c.Id + ":" + Model.IsBusy(c)));
    private string _crewState = "";
    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        var now = _clock.RealTime;
        UpdateContactRequest(now);
        if (_lastFrame != TimeSpan.Zero && VisibleInTree) Model.Advance((now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        if (now < _nextText) return;
        _nextText = now + TimeSpan.FromSeconds(.25);
        _summary.Text = (Model.Live ? "Счёт " + Money(Model.BankBalance) + " · " : "") + "Системы " + Model.Systems.Count(s => s.Known) + "/" + Model.Systems.Count + " · Заказы " +
            Model.Systems.Where(s => s.Known).Sum(s => s.Orders.Length) + " · В пути " + Model.Flights.Count(f => f.Progress(Model.Clock) < 1);
        var crewState = CrewState();
        if (_crewState != crewState) { _crewState = crewState; RenderCrews(); RenderOrders(); }
        if (_revision != Model.Revision) { _revision = Model.Revision; RenderOrders(); if (Model.Live) _flightCount = -1; }
        if (_flightCount != Model.Flights.Count)
        {
            _flightCount = Model.Flights.Count; _flights.DisposeAllChildren(); _flightValues.Clear();
            foreach (var flight in Model.Flights.AsEnumerable().Reverse())
            {
                var body = Column(6); body.AddChild(Text(flight.Name, true));
                var route = Text(Model.System(flight.Stops[0]).Name + " → " + Model.System(flight.Stops[^1]).Name); route.ToolTip = route.Text; body.AddChild(route);
                var live = Model.Live ? Model.ServerFlights[Model.Flights.IndexOf(flight)] : null;
                if (live is { Kind: 2, Paid: true, Failed: false, CargoIssued: false } parcel)
                { var claim = new Button { Text = "Получить груз", HorizontalExpand = true }; claim.OnPressed += _ => SendAdventure(VoyageAction.ClaimCargo, operation: parcel.Id); body.AddChild(claim); }
                if (flight.CrewId is { } crewId) body.AddChild(Text("Мой рейс · экипаж №" + crewId));
                else if (live?.Kind == 4) body.AddChild(Text(flight.IsLocal ? "Моя экспедиционная команда" : "Команда другого игрока"));
                else if (flight.IsLocal) body.AddChild(Text(live?.Failed == true ? "Мой рейс · экипаж потерян" : "Мой рейс"));
                else body.AddChild(Text("Другой перевозчик"));
                var value = Text(""); _flightValues[flight] = value; body.AddChild(value); _flights.AddChild(Card(body));
            }
        }
        foreach (var (flight, label) in _flightValues)
        {
            var progress = flight.Progress(Model.Clock);
            if (Model.Live)
            {
                var index = Model.Flights.IndexOf(flight); var live = Model.ServerFlights[index];
                var leg = live.Failed ? "Провал · экипаж и груз потеряны" : live.Paid ? (live.Kind == 2 ? (live.CargoIssued ? "Груз получен" : "Груз прибыл") : "Экипаж вернулся") : live.Delivered ? "Обратный рейс" : "В пути";
                if (live.Combat >= 0) leg += live.Combat == 0 ? " · без результата" : live.Combat == 1 ? " · пираты подавлены" : " · путь зачищен";
                label.Text = leg + (live.Paid ? "" : " · " + (int)Math.Ceiling(Math.Max(0, live.Return - Model.Clock) / 60) + " мин");
                label.ToolTip = live.Origin + " · " + live.Name; continue;
            }
            label.Text = progress >= 1 ? "Прибыл" : (int)(progress * 100) + "% · " + (int)Math.Ceiling((flight.Departure + flight.Seconds - Model.Clock) / Model.Speed) + " с";
            label.FontColorOverride = progress >= 1 ? Color.FromHex("#87DAB3") : Color.FromHex("#63DED6");
        }
    }
}
