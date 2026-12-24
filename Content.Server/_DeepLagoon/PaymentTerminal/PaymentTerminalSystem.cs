using Content.Shared._DeepLagoon.Reconstruction;
using System.Globalization;
using System.Linq;
using Content.Server._DeepLagoon.Currency;
using Content.Server._DeepLagoon.Exchange;
using Content.Server._NF.Bank;
using Content.Server.Database;
using Content.Server.Interaction;
using Content.Server.Radio.EntitySystems;
using Content.Shared._DeepLagoon.Economy;
using Content.Shared._DeepLagoon.PaymentTerminal;
using Content.Shared._Mono.Traits.Physical;
using Content.Shared._Mono.Company;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._DeepLagoon.PaymentTerminal;

public sealed partial class PaymentTerminalSystem : EntitySystem
{
    [Dependency] private SharedReconstructionSystem _trace = default!;
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private BankSystem _bank = default!;
    [Dependency] private ExchangeSystem _exchange = default!;
    [Dependency] private LagoonCoinSystem _lc = default!;
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private InteractionSystem _interaction = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private PaperSystem _paper = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _viewers = new();
    private readonly Dictionary<Guid, PaymentJob> _jobs = new();
    private TimeSpan _nextPrint;
    private sealed class PaymentJob(EntityUid terminal, TerminalPaymentRequest request, EntityUid payer, long link)
    {
        public readonly EntityUid Terminal = terminal;
        public readonly EntityUid Payer = payer;
        public readonly long Link = link;
        public readonly TerminalPaymentRequest Request = request;
        public bool Running;
        public TimeSpan RetryAt;
        public TerminalPaymentResult? Result;
        public bool Published;
    }

    public override void Initialize()
    {
        SubscribeLocalEvent<PaymentTerminalComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<PaymentTerminalComponent, InteractUsingEvent>(OnInteract);
        SubscribeLocalEvent<PaymentTerminalComponent, BoundUIOpenedEvent>(OnOpen);
        SubscribeLocalEvent<PaymentTerminalComponent, BoundUIClosedEvent>(OnClose);
        SubscribeLocalEvent<PaymentTerminalComponent, PaymentTerminalAction>(OnAction);
        SubscribeLocalEvent<PaymentTerminalComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<PaymentTerminalComponent, ComponentShutdown>((uid, _, _) => _viewers.Remove(uid));
    }

    private void OnStartup(EntityUid uid, PaymentTerminalComponent comp, ComponentStartup args)
        => comp.Paper = _containers.EnsureContainer<Container>(uid, "terminal_paper");

    private bool Alive(EntityUid actor) => Exists(actor) && !HasComp<GhostComponent>(actor) &&
        TryComp<MobStateComponent>(actor, out var mob) && mob.CurrentState == MobState.Alive;

    private bool Identity(EntityUid actor, out ICommonSession session, out BankCharacterComponent identity, out string name)
    {
        session = default!; identity = default!; name = "";
        if (!Alive(actor) || !TryComp<ActorComponent>(actor, out var attached) ||
            !_bank.TryGetCharacter(attached.PlayerSession, out _, out var profile, out _) ||
            !TryComp<BankCharacterComponent>(actor, out identity!) || identity.User != attached.PlayerSession.UserId.UserId)
            return false;
        session = attached.PlayerSession; name = profile.Name; return true;
    }

    private bool Owner(PaymentTerminalComponent comp, BankCharacterComponent identity)
        => comp.Owner == identity.User && comp.OwnerProfile == identity.Profile;

    private bool Controls(EntityUid uid, PaymentTerminalComponent comp, EntityUid actor, BankCharacterComponent identity, string name)
    {
        if (comp.Hotel != ReservedTerminalMode.None) return HotelAccess(actor, name);
        if (comp.Personal) return Owner(comp, identity);
        var company = comp.Account switch
        {
            SectorBankAccount.Frontier or SectorBankAccount.Medical => "Colonial",
            SectorBankAccount.Nfsd => "TSF",
            SectorBankAccount.Mieyo => "MMC",
            SectorBankAccount.BlackMarket => "PDV",
            _ => "",
        };
        // Restrict issuing invoices, never opening the UI: customers of any organization must be able to pay.
        return TryComp<CompanyComponent>(actor, out var employer) && employer.CompanyName == company &&
            HasComp<AccessReaderComponent>(uid) && _access.IsAllowed(actor, uid);
    }

    private string Recipient(PaymentTerminalComponent comp) => comp.Hotel != ReservedTerminalMode.None
        ? Loc.GetString("dl-terminal-reserved-hotel")
        : comp.Personal
        ? comp.Owner == Guid.Empty ? Loc.GetString("dl-terminal-unbound") : comp.OwnerName
        : Loc.GetString("ledger-tab-" + comp.Account);

    private void OnOpen(EntityUid uid, PaymentTerminalComponent comp, BoundUIOpenedEvent args)
    {
        if (!_viewers.TryGetValue(uid, out var viewers)) _viewers[uid] = viewers = new();
        viewers.Add(args.Actor); Send(uid, comp, args.Actor);
        RefreshHotelIfManager(comp, args.Actor);
    }

    private void OnClose(EntityUid uid, PaymentTerminalComponent comp, BoundUIClosedEvent args)
    {
        if (_viewers.TryGetValue(uid, out var viewers) && viewers.Remove(args.Actor) && viewers.Count == 0)
            _viewers.Remove(uid);
        comp.Authorizations.Remove(args.Actor);
        comp.WithdrawalTokens.Remove(args.Actor);
    }

    private void OnExamined(EntityUid uid, PaymentTerminalComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange) return;
        args.PushText(Loc.GetString("dl-terminal-examine", ("recipient", Recipient(comp)),
            ("paper", comp.Paper.ContainedEntities.Count), ("pending", comp.Receipts.Count)));
    }

    private void OnInteract(EntityUid uid, PaymentTerminalComponent comp, InteractUsingEvent args)
    {
        if (args.Handled || !Alive(args.User) || !_interaction.InRangeUnobstructed(args.User, uid)) return;
        if (TryComp<PaperComponent>(args.Used, out var paper))
        {
            args.Handled = true;
            if (paper.Content.Length > 0 || paper.StampedBy.Count > 0 || paper.StampState != null || paper.EditingDisabled)
                Tell(uid, args.User, "blank_paper");
            else if (comp.Paper.ContainedEntities.Count >= PaymentTerminalComponent.PaperCapacity)
                Tell(uid, args.User, "paper_full");
            else if (_hands.TryDropIntoContainer(args.User, args.Used, comp.Paper))
            {
                Print(uid, comp); SendAll(uid, comp);
            }
            return;
        }
        if (!HasComp<IdCardComponent>(args.Used) || comp.Busy ||
            !Identity(args.User, out _, out var identity, out var name)) return;
        args.Handled = true;
        // The card authorizes its user's character; it never exposes somebody else's bank account.
        if (comp.Personal && comp.Owner == Guid.Empty && comp.Invoice == null)
        {
            comp.Owner = identity.User; comp.OwnerProfile = identity.Profile;
            comp.OwnerSlot = identity.Slot; comp.OwnerName = name; comp.Status = "bound";
            comp.OwnerBankRestricted = HasComp<IronmanComponent>(args.User);
            _trace.Record(TraceKind.Action, args.User, uid, source: args.Used, detail: "Привязка платёжного терминала");
        }
        if (comp.Invoice is { } invoice)
            comp.Authorizations[args.User] = new(invoice.Id, identity.User, identity.Profile);
        _ui.OpenUi(uid, PaymentTerminalUiKey.Key, args.User);
        SendAll(uid, comp);
    }

    private async void OnAction(EntityUid uid, PaymentTerminalComponent comp, PaymentTerminalAction args)
    {
        var actor = args.Actor;
        if (!Alive(actor) || !_interaction.InRangeUnobstructed(actor, uid) ||
            !_ui.IsUiOpen(uid, PaymentTerminalUiKey.Key, actor) ||
            !Identity(actor, out var session, out var identity, out var name)) return;
        if (args.Action == "refresh") { Send(uid, comp, actor); RefreshHotelIfManager(comp, actor); return; }
        if (args.Action == "withdraw")
        {
            if (!comp.Busy && comp.Hotel == ReservedTerminalMode.Manager && HotelAccess(actor, name, true))
                WithdrawHotelCash(uid, comp, args, identity);
            return;
        }
        if (args.Action is not ("create" or "cancel" or "pay" or "unbind"))
            return;
        var link = _trace.NewLink();
        void Refuse(string reason)
        {
            if (_trace.Enabled)
                _trace.Record(TraceKind.Refusal, actor, uid, detail: $"Терминал · {args.Action} · {reason}",
                    link: link, user: identity.User);
        }
        if (comp.Busy) { Refuse("занят"); return; }
        switch (args.Action)
        {
            case "unbind":
                if (!comp.Personal || !Owner(comp, identity) || comp.Invoice != null)
                { Refuse("нет прав на отвязку или есть открытый счёт"); return; }
                comp.Owner = Guid.Empty; comp.OwnerProfile = comp.OwnerSlot = 0; comp.OwnerName = "";
                comp.OwnerBankRestricted = false;
                comp.Authorizations.Clear(); comp.Status = "unbound";
                break;
            case "cancel":
                if (comp.Invoice is not { } cancelled || cancelled.Id != args.Invoice ||
                    cancelled.Creator != identity.User || cancelled.CreatorProfile != identity.Profile ||
                    comp.Hotel != ReservedTerminalMode.None && !HotelAccess(actor, name))
                { Refuse("счёт изменился или нет прав на отмену"); return; }
                comp.Invoice = null; comp.Authorizations.Clear(); comp.Status = "cancelled";
                break;
            case "create":
                if (comp.Invoice != null || !Controls(uid, comp, actor, identity, name) || comp.Receipts.Count >= PaymentTerminalComponent.ReceiptCapacity)
                { Refuse("счёт открыт, нет прав или очередь чеков полна"); return; }
                if (args.Purpose is not ("service" or "contract" or "medical" or "trade") ||
                    !Parse(args.Amount, args.Currency, out var units) ||
                    !comp.Personal && args.Currency != "spessos")
                { comp.Status = "invalid_invoice"; break; }
                if (args.Currency == "spessos" && comp.OwnerBankRestricted)
                { comp.Status = "bank_restricted"; break; }
                comp.Busy = true;
                try
                {
                    var address = "";
                    if (args.Currency is "contrib" or "ideas" or "goida")
                    {
                        if (!_exchange.Enabled) throw new InvalidOperationException("wallet_locked");
                        var wallet = await _db.ReadExchangeAsync(session.UserId, comp.OwnerSlot, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                        if (wallet.ProfileId != comp.OwnerProfile) throw new InvalidOperationException("recipient_changed");
                        address = wallet.Address;
                    }
                    if (!Exists(uid) || comp.Deleted || !Identity(actor, out _, out var current, out _) ||
                        current.User != identity.User || current.Profile != identity.Profile || !Controls(uid, comp, actor, current, name))
                    { Refuse("доступ изменился"); return; }
                    comp.Invoice = new() { Id = Guid.NewGuid(), Creator = identity.User, CreatorProfile = identity.Profile,
                        CreatorName = name, Units = units, Purpose = args.Purpose, Currency = args.Currency, RecipientAddress = address };
                    comp.Authorizations.Clear(); comp.Status = "invoice_ready";
                }
                catch (Exception e) { comp.Status = e is OverflowException ? "overflow" : Known(e) ? e.Message : "unavailable"; }
                finally { comp.Busy = false; }
                break;
            case "pay":
                if (comp.Invoice is not { } payable || payable.Id != args.Invoice ||
                    !comp.Authorizations.TryGetValue(actor, out var authorization) || authorization.Invoice != payable.Id ||
                    authorization.User != identity.User || authorization.Profile != identity.Profile)
                { Refuse("счёт изменился или оплата не авторизована"); return; }
                if (payable.Currency == "spessos" && (HasComp<IronmanComponent>(actor) || comp.OwnerBankRestricted))
                { comp.Status = "bank_restricted"; break; }
                ExchangeWalletBinding? source = null;
                if (payable.Currency is "contrib" or "ideas" or "goida")
                {
                    if (!_exchange.TryGetAuthenticatedWallet(session, out source)) { comp.Status = "wallet_locked"; break; }
                }
                Guid budgetEpoch = default;
                if (comp.Account != SectorBankAccount.Invalid && !_bank.TryGetTerminalBudget(comp.Account, payable.Units, out budgetEpoch))
                { comp.Status = "unavailable"; break; }
                var request = new TerminalPaymentRequest(payable.Id, identity.User, identity.Slot, identity.Profile,
                    comp.Owner, comp.OwnerSlot, comp.OwnerProfile,
                    comp.Hotel != ReservedTerminalMode.None ? ExchangeOperations.ReservedHotel :
                        comp.Personal ? "" : comp.Account.ToString(), payable.Currency, payable.Units,
                    payable.CreatorName, Recipient(comp), payable.Purpose, source?.Address ?? "", source?.Version, payable.RecipientAddress, budgetEpoch);
                var job = new PaymentJob(uid, request, actor, link);
                if (!_jobs.TryAdd(payable.Id, job)) { comp.Status = "verifying"; break; }
                comp.Busy = true; comp.Status = "paying";
                if (_trace.Enabled)
                    _trace.Record(TraceKind.Order, actor, uid, detail: $"Оплата счёта · {Format(payable.Units, payable.Currency)}",
                        link: link, user: identity.User);
                Process(job);
                if (Exists(uid)) SendAll(uid, comp);
                return;
        }
        if (_trace.Enabled)
        {
            if (comp.Status is "cancelled" or "unbound" or "invoice_ready")
            {
                var info = comp.Invoice is { } created
                    ? $"Выставлен счёт · {Format(created.Units, created.Currency)}"
                    : comp.Status == "cancelled" ? "Счёт отменён" : "Терминал отвязан";
                _trace.Record(TraceKind.Action, actor, uid, detail: info, link: link, user: identity.User);
            }
            else
                Refuse(comp.Status);
        }
        if (Exists(uid)) SendAll(uid, comp);
    }

    public static bool Parse(string text, string currency, out long units)
    {
        if (currency != "LC") return TradeCurrency.TryParse(text, currency, out units);
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out units) && units is >= 1 and <= 1000000000;
    }

    private static bool Known(Exception e) => e is OverflowException || e is InvalidOperationException && e.Message is
        "invalid_invoice" or "invoice_changed" or "character_changed" or "recipient_changed" or "self_transfer" or
        "insufficient_funds" or "wallet_locked" or "wallet_missing";

    private async void Process(PaymentJob job)
    {
        if (job.Running) return;
        job.Running = true;
        try
        {
            if (job.Result == null)
            {
                job.Result = await _db.PayTerminalAsync(job.Request);
                _exchange.LogTransfer(job.Result.Transfer, job.Terminal, "Платёжный терминал");
            }
            if (!Complete(job, job.Result)) { job.RetryAt = _timing.RealTime + TimeSpan.FromSeconds(5); return; }
            _jobs.Remove(job.Request.Invoice);
            if (_trace.Enabled)
                _trace.Record(TraceKind.Payment, job.Payer, job.Terminal, link: job.Link, user: job.Request.Sender,
                    detail: $"Счёт оплачен · {Format(job.Request.Units, job.Request.Currency)}");
        }
        catch (Exception e)
        {
            if (Known(e) && job.Result == null)
            {
                _jobs.Remove(job.Request.Invoice);
                if (_trace.Enabled)
                    _trace.Record(TraceKind.Refusal, job.Payer, job.Terminal, link: job.Link, user: job.Request.Sender,
                        detail: $"Счёт · {(e is OverflowException ? "overflow" : e.Message)}");
                if (TryComp<PaymentTerminalComponent>(job.Terminal, out var comp))
                { comp.Busy = false; comp.Status = e is OverflowException ? "overflow" : e.Message; SendAll(job.Terminal, comp); }
            }
            else
            {
                // A lost commit acknowledgment must never create a new payment ID or unlock cancellation.
                job.RetryAt = _timing.RealTime + TimeSpan.FromSeconds(5);
                if (TryComp<PaymentTerminalComponent>(job.Terminal, out var comp))
                { comp.Status = "verifying"; SendAll(job.Terminal, comp); }
                Log.Warning($"Terminal invoice {job.Request.Invoice} awaits confirmation ({e.GetType().Name}).");
            }
        }
        finally { job.Running = false; }
    }

    private bool Complete(PaymentJob job, TerminalPaymentResult result)
    {
        var request = result.Request;
        if (request.Organization == ExchangeOperations.ReservedHotel)
            RefreshHotelBalance();
        else if (request.Organization.Length > 0 && (!_bank.TryCreditTerminalPayment(request.Invoice,
                Enum.Parse<SectorBankAccount>(request.Organization), request.Units, request.BudgetEpoch))) return false;
        // Cache/UI publication is separate from the durable receipt and must not retry the money movement.
        if (!job.Published)
        {
            try
            {
                _bank.PublishTerminalPayment(result);
                if (request.Currency == "LC") _lc.PublishTerminalPayment(result);
                job.Published = true;
            }
            catch (Exception e) { Log.Warning($"Terminal balance display update deferred ({e.GetType().Name})."); }
        }
        if (!TryComp<PaymentTerminalComponent>(job.Terminal, out var comp)) return true;
        if (comp.LastCompleted == request.Invoice) return true;
        comp.LastCompleted = request.Invoice;
        comp.Receipts.Add(new() { Invoice = request.Invoice, Text = ReceiptText(result) });
        comp.Invoice = null; comp.Authorizations.Clear(); comp.Busy = false; comp.Status = "paid";
        if (comp.RadioChannel is { } channel)
        {
            try
            {
                _radio.SendRadioMessage(job.Terminal, Loc.GetString("dl-terminal-radio",
                    ("purpose", Purpose(request.Purpose)), ("creator", request.Creator),
                    ("amount", Format(request.Units, request.Currency)), ("recipient", request.RecipientName),
                    ("invoice", request.Invoice.ToString("N")[..8])), channel, job.Terminal);
            }
            catch (Exception e) { Log.Warning($"Paid terminal invoice radio notification unavailable ({e.GetType().Name})."); }
        }
        Print(job.Terminal, comp); SendAll(job.Terminal, comp);
        return true;
    }

    private string Purpose(string purpose) => Loc.GetString("dl-terminal-purpose-" + purpose);
    public static string Format(long units, string currency) => currency == "LC"
        ? units.ToString(CultureInfo.CurrentCulture) + " LC" : TradeCurrency.Format(units, currency);

    private string ReceiptText(TerminalPaymentResult result) => Loc.GetString("dl-terminal-receipt",
        ("invoice", result.Request.Invoice.ToString("N")), ("time", result.At.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)),
        ("recipient", FormattedMessage.EscapeText(result.Request.RecipientName)),
        ("creator", FormattedMessage.EscapeText(result.Request.Creator)), ("payer", FormattedMessage.EscapeText(result.PayerName)),
        ("purpose", Purpose(result.Request.Purpose)), ("amount", Format(result.Request.Units, result.Request.Currency)));

    private void Print(EntityUid uid, PaymentTerminalComponent comp)
    {
        while (comp.Receipts.Count > 0 && comp.Paper.ContainedEntities.Count > 0)
        {
            var sheet = comp.Paper.ContainedEntities[0];
            if (!TryComp<PaperComponent>(sheet, out var paper) || paper.Content.Length > 0 || paper.StampedBy.Count > 0)
            { _containers.Remove(sheet, comp.Paper); _transform.SetCoordinates(sheet, Transform(uid).Coordinates); continue; }
            var receipt = comp.Receipts[0];
            if (!_containers.Remove(sheet, comp.Paper)) return;
            _transform.SetCoordinates(sheet, Transform(uid).Coordinates);
            _paper.SetContent((sheet, paper), receipt.Text);
            paper.EditingDisabled = true; Dirty(sheet, paper);
            _meta.SetEntityName(sheet, Loc.GetString("dl-terminal-receipt-title"));
            comp.Receipts.RemoveAt(0);
        }
    }

    public override void Update(float frameTime)
    {
        foreach (var job in _jobs.Values.ToArray())
            if (!job.Running && _timing.RealTime >= job.RetryAt) Process(job);
        if (_timing.RealTime < _nextPrint) return;
        _nextPrint = _timing.RealTime + TimeSpan.FromSeconds(1);
        UpdateHotelCash();
        var query = EntityQueryEnumerator<PaymentTerminalComponent>();
        while (query.MoveNext(out var uid, out var comp))
            if (comp.Receipts.Count > 0 && comp.Paper.ContainedEntities.Count > 0)
            { Print(uid, comp); SendAll(uid, comp); }
    }

    private void Tell(EntityUid uid, EntityUid actor, string status)
        => _popup.PopupEntity(Loc.GetString("dl-terminal-status-" + status), uid, actor);

    private void SendAll(EntityUid uid, PaymentTerminalComponent comp)
    {
        if (_viewers.TryGetValue(uid, out var viewers)) foreach (var actor in viewers.ToArray()) Send(uid, comp, actor);
    }

    private void Send(EntityUid uid, PaymentTerminalComponent comp, EntityUid actor)
    {
        if (!Identity(actor, out _, out var identity, out var name))
        {
            comp.WithdrawalTokens.Remove(actor);
            return;
        }
        var invoice = comp.Invoice;
        var manager = comp.Hotel == ReservedTerminalMode.Manager && HotelAccess(actor, name, true);
        if (!manager || comp.Busy)
            comp.WithdrawalTokens.Remove(actor);
        else if (!comp.WithdrawalTokens.ContainsKey(actor))
            comp.WithdrawalTokens[actor] = Guid.NewGuid();
        _ui.ServerSendUiMessage(uid, PaymentTerminalUiKey.Key, new PaymentTerminalState
        {
            Personal = comp.Personal, Bound = !comp.Personal || comp.Owner != Guid.Empty,
            TreasuryBalance = manager ? _hotelBalance : -1,
            WithdrawalToken = comp.WithdrawalTokens.GetValueOrDefault(actor),
            Recipient = Recipient(comp), Creator = invoice?.CreatorName ?? "", Amount = invoice == null ? "" : Format(invoice.Units, invoice.Currency),
            Currency = invoice?.Currency ?? "spessos", Purpose = invoice?.Purpose ?? "service", Wallet = invoice?.RecipientAddress ?? "",
            Invoice = invoice?.Id ?? Guid.Empty, Busy = comp.Busy, Paper = comp.Paper.ContainedEntities.Count, PendingReceipts = comp.Receipts.Count,
            CanCreate = !comp.Busy && invoice == null && Controls(uid, comp, actor, identity, name) && comp.Receipts.Count < PaymentTerminalComponent.ReceiptCapacity,
            CanCancel = !comp.Busy && invoice != null && invoice.Creator == identity.User && invoice.CreatorProfile == identity.Profile &&
                        (comp.Hotel == ReservedTerminalMode.None || HotelAccess(actor, name)),
            CanUnbind = !comp.Busy && comp.Personal && invoice == null && Owner(comp, identity),
            CanPay = !comp.Busy && invoice != null && comp.Authorizations.TryGetValue(actor, out var auth) && auth.Invoice == invoice.Id &&
                auth.User == identity.User && auth.Profile == identity.Profile,
            Status = comp.Status,
        }, actor);
    }
}
