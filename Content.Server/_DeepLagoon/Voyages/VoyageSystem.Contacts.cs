using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._DeepLagoon.Voyages;
using Content.Shared.Preferences;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._DeepLagoon.Voyages;

public sealed partial class VoyageSystem
{
    [Dependency] private IRobustRandom _contactRandom = default!;
    [Dependency] private Robust.Shared.ContentPack.IResourceManager _portraitResources = default!;
    private VoyagePortraitCatalog? _customerCatalog;
    private readonly Dictionary<string, VoyageCustomerView> _orderCustomers = new();
    private readonly Dictionary<(Guid User, int Profile, string Planet), int> _planetReputation = new();
    private readonly Dictionary<(Guid User, int Profile, string Order), VoyageDeal> _contactDeals = new();
    private readonly HashSet<Guid> _reputationDeliveries = new();
    private Guid _contactRound = Guid.NewGuid();

    private VoyageCustomerView OrderCustomer(string order)
    {
        if (_orderCustomers.TryGetValue(order, out var customer)) return customer;
        var appearance = VoyageCustomers.Appearance(order, _customerCatalog ??= VoyagePortraitCatalog.Load(_portraitResources));
        customer = new(HumanoidCharacterProfile.GetName(appearance.Species, appearance.Gender), appearance.Portrait, order);
        return _orderCustomers[order] = customer;
    }

    private void ResetContactReputation()
    {
        _contactRound = Guid.NewGuid();
        _planetReputation.Clear();
        _orderCustomers.Clear();
        _customerCatalog = null;
        _contactDeals.Clear();
        _reputationDeliveries.Clear();
    }

    private Order PersonalOrder(Order order, Guid user, int profile, bool requireAgreement = false)
    {
        if (_contactDeals.TryGetValue((user, profile, order.View.Id), out var deal) && deal.Accepted)
            return order with { View = order.View with { Reward = deal.Price } };
        if (requireAgreement) throw new InvalidOperationException("Сначала согласуйте условия с заказчиком");
        return order;
    }

    private VoyageJob WithContact(VoyageJob job, Order? order)
    {
        if (order == null || !_contactDeals.TryGetValue((job.User, job.Profile, order.View.Id), out var deal)) return job;
        return job with { Customer = order.View.Customer!.Id, ReputationDiscount = deal.Discount, ReputationRound = _contactRound };
    }

    private void AwardCustomerReputation(VoyageJob job)
    {
        if (!job.ReputationDiscount || !job.Delivered || job.Failed || job.ReputationRound != _contactRound ||
            job.Destination.Length == 0 || !_reputationDeliveries.Add(job.Id)) return;
        var key = (job.User, job.Profile, job.Destination);
        _planetReputation[key] = Math.Min(100, _planetReputation.GetValueOrDefault(key) + 5);
    }

    private async Task ContactRequest(VoyageRequest request, ICommonSession session, EntityUid console, int profile, int slot)
    {
        var user = session.UserId.UserId;
        var order = Orders().FirstOrDefault(o => o.View.Id == request.Order)
            ?? throw new InvalidOperationException("Заказ уже недоступен");
        var key = (user, profile, order.View.Id);
        var reputationKey = (user, profile, order.View.Destination);
        var reputation = _planetReputation.GetValueOrDefault(reputationKey);
        var deal = _contactDeals.GetValueOrDefault(key) ?? new VoyageDeal(Price: order.View.Reward);
        if (request.Action == VoyageAction.ReplyContact)
        {
            if (!Enum.IsDefined(request.Reply)) throw new InvalidOperationException("Неизвестный ответ");
            (deal, reputation) = VoyageNegotiation.Reply(deal, request.Reply, order.View.Reward, reputation, _contactRandom.NextDouble());
            if (order.Prototype.VoyageRareTechnology) deal = deal with { Price = Math.Clamp(deal.Price, 50000, 100000) };
            _planetReputation[reputationKey] = reputation;
            _cartQuotes.Remove(user);
        }
        _contactDeals[key] = deal;
        var tone = VoyageNegotiation.Tone(reputation);
        var variant = VoyageCustomers.StableHash(order.View.Id) % 3 + 1;
        var story = VoyageOrderStories.Select(order.Prototype, order.Data.Instance);
        var storyKey = "dl-voyage-story-" + story?.Id + "-" + deal.Outcome + "-" + tone + "-" + variant;
        var message = deal.Outcome == "initial" ? order.View.Description :
            story != null && Loc.TryGetString(storyKey, out var contextual) ? contextual :
                Loc.GetString("dl-voyage-contact-" + deal.Outcome + "-" + tone + "-" + variant);
        var followup = deal.Outcome switch { "accept-after-no" => "accept", "discount-after-no" => "discount", _ => deal.Outcome };
        if (story != null && deal.Outcome != "initial" && Loc.TryGetString("dl-voyage-story-" + story.Id + "-reply-" + followup, out var motivation))
            message += "\n\n" + motivation;
        if (message.Length == 0) message = "Нужна поставка: " + order.View.Manifest + ". Оплата — " + order.View.Reward + " спессо.";
        var response = new VoyageContactResponse
        {
            Console = GetNetEntity(console), Operation = request.Operation,
            Order = PersonalOrder(order, user, profile).View,
            Reputation = reputation, Chance = VoyageNegotiation.Chance(reputation), Tried = deal.Tried, Accepted = deal.Accepted,
            Message = message, Emotion = deal.Outcome == "initial" || tone == "positive" ? "calm" : tone == "negative" ? "irritated" : "bored"
        };
        await Board(session, console, profile, "", order.View.Destination);
        if (CanUse(session, console) && _bank.IsCharacter(session, slot)) RaiseNetworkEvent(response, session);
    }
}
