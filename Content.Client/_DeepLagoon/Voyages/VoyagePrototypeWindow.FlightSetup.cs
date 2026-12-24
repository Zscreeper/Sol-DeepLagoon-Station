using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared._DeepLagoon.Voyages;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._DeepLagoon.Voyages;

public sealed partial class VoyagePrototypeWindow
{
    private FlightSetup? _flightSetup;
    private bool _manualDispatchPending;
    private Guid _manualDispatchOperation;

    private sealed class FlightSetup
    {
        public readonly FancyWindow Window = new()
        {
            Title = "Подготовка рейса", MinSize = new Vector2(460, 420), SetSize = new Vector2(560, 560)
        };
        public readonly Label Heading = Text("1. Выбор экипажа", true);
        public readonly OptionButton Picker = new() { Name = "VoyageFlightCrewPicker", HorizontalExpand = true };
        public readonly BoxContainer Offers = Column(8);
        public readonly Label Status = Text("");
        public readonly BoxContainer CrewPage = Column(8);
        public readonly BoxContainer Confirmation = Column(8);
        public readonly TabContainer Pages = new() { TabsVisible = false, HorizontalExpand = true, VerticalExpand = true };
        public readonly Button Next = new() { Text = "Далее: отправка", HorizontalExpand = true };
        public readonly Button Back = new() { Text = "Назад: выбор экипажа", HorizontalExpand = true };
        public readonly Button Confirm = new() { Text = "Отправить рейс", HorizontalExpand = true };
        public string Destination = "", OrderId = "", CrewKey = "", OfferKey = "", SummaryKey = "";
        public int? CrewNumber;
        public Guid CrewIdentity, PendingHire;
        public bool Patrol;
    }

    private void OpenFlightSetup(VoyageOrder? order = null, bool patrol = false)
    {
        if (_manualDispatchPending || _cartPending)
            return;
        CloseFlightSetup();
        var setup = _flightSetup = new FlightSetup { Destination = _selected, OrderId = order?.Id ?? "", Patrol = patrol };
        var page = Column(10);
        setup.Window.ContentsContainer.AddChild(page);
        page.AddChild(setup.Heading);
        page.AddChild(OrderText(Model.System(setup.Destination).Name));
        page.AddChild(setup.Pages);

        var crewScroll = new ScrollContainer { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false };
        crewScroll.AddChild(setup.CrewPage);
        setup.Pages.AddChild(crewScroll);
        setup.CrewPage.AddChild(Text("Свободный экипаж"));
        setup.CrewPage.AddChild(setup.Picker);
        setup.CrewPage.AddChild(Text("Найм экипажа", true));
        setup.CrewPage.AddChild(setup.Offers);
        var confirmationScroll = new ScrollContainer { HorizontalExpand = true, VerticalExpand = true, HScrollEnabled = false };
        confirmationScroll.AddChild(setup.Confirmation);
        setup.Pages.AddChild(confirmationScroll);

        page.AddChild(setup.Status);
        page.AddChild(setup.Next);
        page.AddChild(setup.Back);
        page.AddChild(setup.Confirm);
        setup.Picker.OnItemSelected += e =>
        {
            setup.CrewNumber = e.Id < 0 ? null : e.Id;
            setup.CrewIdentity = Model.CrewIdentifiers.GetValueOrDefault(e.Id);
            _crewId = setup.CrewNumber;
            _selectedCrew = Model.Live && setup.CrewNumber != null ? setup.CrewIdentity : null;
            setup.Picker.SelectId(e.Id);
            RefreshFlightSetup();
        };
        setup.Next.OnPressed += _ =>
        {
            RefreshFlightSetup();
            if (setup.Next.Disabled) return;
            setup.Pages.CurrentTab = 1;
            RefreshFlightSetup();
        };
        setup.Back.OnPressed += _ => { setup.Pages.CurrentTab = 0; RefreshFlightSetup(); };
        setup.Confirm.OnPressed += _ => DispatchPreparedFlight(setup);
        setup.Window.OnClose += () =>
        {
            if (_flightSetup == setup) _flightSetup = null;
            setup.Window.Dispose();
        };
        RefreshFlightSetup();
        setup.Window.OpenCentered();
    }

    private void CloseFlightSetup()
    {
        var setup = _flightSetup;
        _flightSetup = null;
        setup?.Window.Close();
    }

    private void RefreshFlightSetup()
    {
        if (_flightSetup is not { } setup) return;
        var system = Model.System(setup.Destination);
        var survey = !system.Known && !setup.Patrol;
        var path = survey ? Model.SurveyPath(setup.Destination) : Model.Path(VoyagePrototype.Home, setup.Destination);
        var order = system.Orders.FirstOrDefault(o => o.Id == setup.OrderId);
        var available = Model.Crews.Where(c => !Model.IsBusy(c) && (c.Offer.Id == "mercenary") == setup.Patrol).ToArray();

        if (Model.Live && setup.CrewIdentity != Guid.Empty)
            setup.CrewNumber = available.Where(c => Model.CrewIdentifiers.GetValueOrDefault(c.Id) == setup.CrewIdentity).Select(c => (int?)c.Id).FirstOrDefault();
        var crew = available.FirstOrDefault(c => c.Id == setup.CrewNumber);
        if (crew == null) setup.CrewNumber = null;
        var crewKey = string.Join("|", available.Select(c => c.Id + ":" + c.Level + ":" + Model.CrewIdentifiers.GetValueOrDefault(c.Id)));
        if (setup.CrewKey != crewKey || setup.Picker.ItemCount == 0)
        {
            setup.CrewKey = crewKey;
            setup.Picker.Clear();
            setup.Picker.AddItem(available.Length == 0 ? "Нет свободного экипажа" : "Выберите экипаж", -1);
            foreach (var free in available)
                setup.Picker.AddItem("№" + free.Id + " · " + free.Offer.Name + " · ур. " + free.Level, free.Id);
        }
        setup.Picker.SelectId(setup.CrewNumber ?? -1);
        setup.Picker.Disabled = _manualDispatchPending || setup.PendingHire != Guid.Empty || available.Length == 0;

        var offers = Model.Live ? Model.HireOffers : VoyagePrototype.CrewOffers.Select(o => new VoyageHireView(o.Id, o.Id, 1, o.Cost)).ToArray();
        var balance = Model.Live ? Model.BankBalance : Model.HiringBudget;
        var offerKey = balance + ":" + _manualDispatchPending + ":" + setup.PendingHire + ":" + string.Join("|", offers.Select(o => o.Id + ":" + o.Cost));
        if (setup.OfferKey != offerKey)
        {
            setup.OfferKey = offerKey;
            setup.Offers.DisposeAllChildren();
            setup.Offers.AddChild(Text("Доступно: " + Money(balance)));
            foreach (var listing in offers.OrderBy(o => o.Cost))
            {
                var offer = VoyagePrototype.CrewOffers.Single(o => o.Id == listing.Offer);
                if ((offer.Id == "mercenary") != setup.Patrol) continue;
                var body = Column(5);
                body.AddChild(OrderText(offer.Name + " · ур. " + listing.Level));
                var hire = new Button
                {
                    Text = "Нанять · " + Money(listing.Cost), HorizontalExpand = true,
                    Disabled = balance < listing.Cost || _manualDispatchPending || setup.PendingHire != Guid.Empty
                };
                hire.OnPressed += _ => HireFlightCrew(setup, listing);
                body.AddChild(hire);
                setup.Offers.AddChild(Card(body));
            }
        }

        var invalidOrder = !survey && !setup.Patrol && (order == null || _deliveryCart.ContainsKey(setup.OrderId));
        var blocked = _manualDispatchPending || setup.PendingHire != Guid.Empty || crew == null || path.Length < 2 || invalidOrder;
        setup.Next.Disabled = setup.Confirm.Disabled = blocked;
        setup.Next.Visible = setup.Pages.CurrentTab == 0;
        setup.Back.Visible = setup.Confirm.Visible = setup.Pages.CurrentTab == 1;
        setup.Back.Disabled = _manualDispatchPending;
        setup.Heading.Text = setup.Pages.CurrentTab == 0 ? "1. Выбор экипажа" : "2. Отправка";
        setup.Confirm.Text = survey ? "Отправить разведку" : setup.Patrol ? "Отправить наёмников" : "Отправить рейс";
        var status = _manualDispatchPending ? "Ожидание подтверждения сервера…" : setup.PendingHire != Guid.Empty ? "Ожидание найма экипажа…" :
            invalidOrder ? "Заказ недоступен или уже находится в корзине." : path.Length < 2 ? "Нет доступного маршрута." :
            crew == null ? "Выберите свободный экипаж или наймите новый." : "";
        setup.Status.Text = status;
        setup.Status.Visible = status.Length > 0;

        if (setup.Pages.CurrentTab != 1) return;
        var travelSeconds = crew == null ? 0 : Model.TravelSeconds(path, crew, survey) * (Model.Live ? Model.TimeScale : 1);
        var minutes = (int)Math.Ceiling(travelSeconds / 60d);
        var returnMinutes = (int)Math.Ceiling(travelSeconds * 2 / 60d);
        var summaryKey = crew?.Id + ":" + crew?.Level + ":" + order?.Id + ":" + order?.Reward + ":" + string.Join(",", path) + ":" + minutes;
        if (setup.SummaryKey == summaryKey) return;
        setup.SummaryKey = summaryKey;
        setup.Confirmation.DisposeAllChildren();
        if (order != null)
        {
            setup.Confirmation.AddChild(OrderCustomer(order));
            setup.Confirmation.AddChild(OrderText(Model.Live ? Model.Manifests.GetValueOrDefault(order.Id, order.Name) : order.Name + " ×" + order.Quantity));
        }
        setup.Confirmation.AddChild(Text(survey ? "Маршрут разведки" : setup.Patrol ? "Маршрут патруля" : "Маршрут поставки", true));
        setup.Confirmation.AddChild(OrderText(string.Join(" → ", path.Select(id => Model.System(id).Name))));
        if (crew != null)
        {
            setup.Confirmation.AddChild(OrderText("Экипаж №" + crew.Id + " · " + crew.Offer.Name + " · ур. " + crew.Level));
            setup.Confirmation.AddChild(Text("До прибытия: " + minutes + " мин"));
            setup.Confirmation.AddChild(Text("До возвращения: " + returnMinutes + " мин"));
        }
        if (order != null) setup.Confirmation.AddChild(Text("Награда: " + Money(order.Reward), true));
    }

    private void HireFlightCrew(FlightSetup setup, VoyageHireView listing)
    {
        if (_flightSetup != setup || setup.PendingHire != Guid.Empty || _manualDispatchPending) return;
        if (Model.Live)
        {
            if (Console is not { } console) return;
            setup.PendingHire = Guid.NewGuid();
            Request?.Invoke(new VoyageRequest { Console = console, Operation = setup.PendingHire, Action = VoyageAction.Hire,
                Offer = listing.Id, Destination = setup.Destination });
        }
        else if (Model.Hire(listing.Offer) is { } hired)
        {
            setup.CrewNumber = _crewId = hired.Id;
            RenderCrews();
        }
        RefreshFlightSetup();
    }

    private void DispatchPreparedFlight(FlightSetup setup)
    {
        if (_flightSetup != setup || setup.Pages.CurrentTab != 1) return;
        RefreshFlightSetup();
        if (setup.Confirm.Disabled || setup.CrewNumber is not { } crew) return;
        var survey = !Model.System(setup.Destination).Known && !setup.Patrol;
        if (!Model.Live)
        {
            if (!Model.Dispatch(setup.Destination, survey, crew)) return;
            CloseFlightSetup(); _details.CurrentTab = 1; _revision = -1;
            SetResult(survey ? "Разведывательный рейс отправлен" : "Демонстрационный рейс отправлен");
            return;
        }
        if (Console is not { } console) return;
        _manualDispatchPending = true;
        _manualDispatchOperation = Guid.NewGuid();
        RefreshFlightSetup(); RenderOrders();
        Request?.Invoke(new VoyageRequest
        {
            Console = console, Operation = _manualDispatchOperation,
            Action = setup.Patrol ? VoyageAction.Patrol : VoyageAction.Dispatch,
            Order = setup.OrderId, Destination = setup.Destination, Survey = survey,
            Crew = setup.CrewIdentity
        });
    }

    private void ApplyFlightSetup(VoyageSnapshot snapshot)
    {
        var wasPending = _manualDispatchPending;
        if (_manualDispatchPending && snapshot.Flights.Any(f => f.Id == _manualDispatchOperation))
        {
            _manualDispatchPending = false;
            CloseFlightSetup();
            _details.CurrentTab = 1;
        }
        else if (_manualDispatchPending && snapshot.Status.Length > 0)
            _manualDispatchPending = false;

        if (_flightSetup is { } setup && setup.PendingHire != Guid.Empty)
        {
            var hired = Model.CrewIdentifiers.FirstOrDefault(c => c.Value == setup.PendingHire);
            if (hired.Value != Guid.Empty)
            {
                setup.CrewIdentity = hired.Value;
                _selectedCrew = hired.Value;
                setup.CrewNumber = _crewId = hired.Key;
                setup.PendingHire = Guid.Empty;
            }
            else if (snapshot.Status.Length > 0) setup.PendingHire = Guid.Empty;
        }
        if (wasPending != _manualDispatchPending) RenderOrders();
        RefreshFlightSetup();
        if (_flightSetup is { } active && snapshot.Status.Length > 0 && !_manualDispatchPending)
        {
            active.Status.Text = snapshot.Status;
            active.Status.Visible = true;
        }
    }
}
