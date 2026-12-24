using System.Linq;
using Content.Shared._DeepLagoon.Voyages;
using Robust.Shared.Random;

namespace Content.Client._DeepLagoon.Voyages;

public sealed partial class VoyagePrototypeWindow
{
    private VoyageContactWindow? _contactWindow;
    private VoyageRequest? _pendingContactRequest;
    private TimeSpan _contactRetryAt;
    private readonly Dictionary<string, VoyageDeal> _previewDeals = new();
    private readonly Dictionary<string, int> _previewReputation = new();
    private readonly Dictionary<string, int> _previewPrices = new();

    private void OpenContact(VoyageOrder order)
    {
        CloseContact();
        _order = order;
        var window = _contactWindow = new VoyageContactWindow(order with { Customer = CustomerFor(order) }, _selected,
            Model.System(_selected).Name, Model.Live);
        window.ReplySelected += reply => SendContact(window, reply);
        window.PrepareRequested += () =>
        {
            var agreed = window.Order;
            var destination = window.Destination;
            CloseContact();
            SelectSystem(destination);
            OpenFlightSetup(agreed);
        };
        window.CartRequested += () =>
        {
            var agreed = window.Order;
            CloseContact();
            _order = agreed;
            if (Model.Live) AddDelivery(agreed);
        };
        window.OnClose += () => { if (_contactWindow == window) { _contactWindow = null; _pendingContactRequest = null; } window.Dispose(); };
        window.OpenCentered();
        SendContact(window, null);
    }

    private void SendContact(VoyageContactWindow window, VoyageReply? reply)
    {
        window.Operation = Guid.NewGuid();
        if (Console is { } console)
        {
            _pendingContactRequest = new VoyageRequest { Console = console, Operation = window.Operation,
                Action = reply == null ? VoyageAction.OpenContact : VoyageAction.ReplyContact,
                Order = window.Order.Id, Destination = window.Destination, Reply = reply ?? VoyageReply.Accept };
            _contactRetryAt = _clock.RealTime + TimeSpan.FromSeconds(1.25);
            Request?.Invoke(_pendingContactRequest);
            return;
        }
        var order = window.Order;
        _previewPrices.TryAdd(order.Id, order.Reward);
        var deal = _previewDeals.GetValueOrDefault(order.Id) ?? new VoyageDeal(Price: order.Reward);
        var reputation = _previewReputation.GetValueOrDefault(window.Destination);
        if (reply != null)
            (deal, reputation) = VoyageNegotiation.Reply(deal, reply.Value, _previewPrices[order.Id], reputation,
                IoCManager.Resolve<IRobustRandom>().NextDouble());
        _previewDeals[order.Id] = deal;
        _previewReputation[window.Destination] = reputation;
        var tone = VoyageNegotiation.Tone(reputation);
        var message = deal.Outcome == "initial" ? order.Description : Loc.GetString("dl-voyage-contact-" + deal.Outcome + "-" + tone + "-1");
        if (message.Length == 0) message = "Нужна поставка: " + order.Name + ". Оплата — " + Money(order.Reward) + ".";
        window.SetResponse(new VoyageContactResponse
        {
            Operation = window.Operation,
            Order = new(order.Id, window.Destination, order.Id, order.Prototype, order.Quantity,
                deal.Accepted ? deal.Price : _previewPrices[order.Id], order.Buyer, order.Name, order.Description, order.Summary, order.Title, order.Category, order.Customer),
            Reputation = reputation, Chance = VoyageNegotiation.Chance(reputation), Accepted = deal.Accepted, Tried = deal.Tried,
            Message = message, Emotion = tone == "negative" ? "irritated" : tone == "neutral" && deal.Outcome != "initial" ? "bored" : "calm"
        });
    }

    public void ApplyContactResponse(VoyageContactResponse response)
    {
        if (_contactWindow is not { } window || window.Operation != response.Operation ||
            _pendingContactRequest?.Operation != response.Operation) return;
        _pendingContactRequest = null;
        if (response.Error.Length > 0) { window.SetError(response.Error); return; }
        if (window.Order.Id != response.Order.Id) return;
        window.SetResponse(response);
        _order = window.Order;
    }

    private void RefreshContactAvailability(VoyageSnapshot snapshot)
    {
        if (_contactWindow is not { } window) return;
        if (snapshot.Origin.Length > 0 && !snapshot.Orders.Any(o => o.Id == window.Order.Id))
        {
            CloseContact();
            SetResult("Заказ уже недоступен");
        }
    }

    private void CloseContact()
    {
        _pendingContactRequest = null;
        var window = _contactWindow;
        _contactWindow = null;
        window?.Close();
        window?.Dispose();
    }

    private void UpdateContactRequest(TimeSpan now)
    {
        if (_contactWindow == null || _pendingContactRequest == null || now < _contactRetryAt) return;
        _contactRetryAt = now + TimeSpan.FromSeconds(1.25);
        Request?.Invoke(_pendingContactRequest);
    }
}
