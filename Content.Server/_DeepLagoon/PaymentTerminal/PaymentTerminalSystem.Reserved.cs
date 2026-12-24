using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._NF.Bank;
using Content.Server.Database;
using Content.Server.Stack;
using Content.Shared._DeepLagoon.PaymentTerminal;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Mind.Components;
using Content.Shared.Roles.Jobs;
using Content.Shared.Stacks;

namespace Content.Server._DeepLagoon.PaymentTerminal;

public sealed partial class PaymentTerminalSystem
{
    [Dependency] private SharedJobSystem _roles = default!;
    [Dependency] private SharedIdCardSystem _cards = default!;
    [Dependency] private StackSystem _stacks = default!;
    [Dependency] private ISharedAdminLogManager _adminLog = default!;

    private long _hotelBalance = -1;
    private long _balanceRead;
    private TimeSpan _nextHotelRead;
    private readonly Dictionary<ReservedWithdrawal, TimeSpan> _pendingHotelRefunds = new();

    private bool HotelAccess(EntityUid actor, string name, bool manager = false)
    {
        if (!TryComp<MindContainerComponent>(actor, out var mind) ||
            !_roles.MindTryGetJob(mind.Mind, out var job) ||
            job.ID is not ("DLReservedGuard" or "DLReservedWorker" or "DLReservedDoctor" or "DLReservedManager") ||
            manager && job.ID != "DLReservedManager" ||
            !_cards.TryFindIdCard(actor, out var card) ||
            !string.Equals(card.Comp.FullName, name, StringComparison.Ordinal))
            return false;

        // Both tags must come from this character's ID. Do not combine other carried access sources.
        var tags = _access.FindAccessTags(card.Owner, [card.Owner]);
        return tags.Contains("DLReservedStaff") && (!manager || tags.Contains("DLReservedManagement"));
    }

    private void RefreshHotelIfManager(PaymentTerminalComponent comp, EntityUid actor)
    {
        if (comp.Hotel == ReservedTerminalMode.Manager && _timing.RealTime >= _nextHotelRead &&
            Identity(actor, out _, out _, out var name) && HotelAccess(actor, name, true))
            RefreshHotelBalance();
    }

    private async void RefreshHotelBalance()
    {
        _nextHotelRead = _timing.RealTime + TimeSpan.FromSeconds(2);
        var read = ++_balanceRead;
        long balance;
        try
        {
            balance = await _db.ReadReservedBalanceAsync();
        }
        catch (Exception e)
        {
            Log.Warning($"Reserved treasury read failed ({e.GetType().Name}).");
            balance = -1;
        }

        if (read != _balanceRead)
            return;
        _hotelBalance = balance;
        foreach (var uid in _viewers.Keys.ToArray())
            if (TryComp<PaymentTerminalComponent>(uid, out var comp) && comp.Hotel == ReservedTerminalMode.Manager)
                SendAll(uid, comp);
    }

    private void UpdateHotelCash()
    {
        foreach (var (request, retryAt) in _pendingHotelRefunds.ToArray())
            if (_timing.RealTime >= retryAt)
                _ = RefundHotelCash(request);

        // A manager can take off the ID, transfer the body or regain access with the UI open.
        foreach (var (uid, viewers) in _viewers.ToArray())
        {
            if (!TryComp<PaymentTerminalComponent>(uid, out var comp) ||
                comp.Hotel != ReservedTerminalMode.Manager || comp.Busy)
                continue;
            foreach (var actor in viewers.ToArray())
            {
                var allowed = Identity(actor, out _, out _, out var name) && HotelAccess(actor, name, true);
                if (allowed != comp.WithdrawalTokens.ContainsKey(actor))
                    Send(uid, comp, actor);
                if (allowed && _timing.RealTime >= _nextHotelRead)
                    RefreshHotelBalance();
            }
        }
    }

    private async void WithdrawHotelCash(EntityUid uid, PaymentTerminalComponent comp, PaymentTerminalAction action,
        BankCharacterComponent identity)
    {
        var actor = action.Actor;
        if (!comp.WithdrawalTokens.TryGetValue(actor, out var token) || token != action.Invoice)
            return;
        comp.WithdrawalTokens.Remove(actor);
        if (action.Currency != "spessos" ||
            !int.TryParse(action.Amount, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) ||
            amount is <= 0 or > 1000000000)
        {
            Tell(uid, actor, "hotel_amount");
            Send(uid, comp, actor);
            return;
        }
        if (!_hands.TryGetEmptyHand(actor, out _))
        {
            Tell(uid, actor, "hotel_hand");
            Send(uid, comp, actor);
            return;
        }

        // A server-issued single-use ticket binds this operation to the UI and the current character.
        var request = new ReservedWithdrawal(token, identity.User, identity.Slot, identity.Profile, amount);
        comp.Busy = true;
        SendAll(uid, comp);
        bool? debited = null; // A lost commit acknowledgement must also be checked for reversal.
        var delivered = false;
        EntityUid? cash = null;
        var status = "hotel_hand";
        try
        {
            debited = await _db.ReservedCashAsync(request, refund: false);
            if (!debited.Value)
                return; // A duplicate acknowledgement never grants another physical stack.

            if (comp.Deleted || !Exists(uid) || !Identity(actor, out _, out var current, out var name) ||
                current.User != request.Manager || current.Profile != request.Profile || current.Slot != request.Slot ||
                !_ui.IsUiOpen(uid, PaymentTerminalUiKey.Key, actor) || !_interaction.InRangeUnobstructed(actor, uid) ||
                comp.Hotel != ReservedTerminalMode.Manager || !HotelAccess(actor, name, true) ||
                !_hands.TryGetEmptyHand(actor, out _))
            {
                status = "hotel_cancelled";
                return;
            }

            cash = SpawnAtPosition("SpaceCash", Transform(actor).Coordinates);
            _stacks.SetCount(cash.Value, amount);
            if (Comp<StackComponent>(cash.Value).Count != amount ||
                !_hands.TryPickupAnyHand(actor, cash.Value, animate: false))
                return;

            delivered = true;
            status = "hotel_paid";
            _adminLog.Add(LogType.ATMUsage, LogImpact.Low,
                $"{ToPrettyString(actor):actor} withdrew {amount} spessos from Reserved via {ToPrettyString(uid):terminal} ({token}).");
            _trace.Record(TraceKind.Dispense, actor, cash.Value, source: uid, detail: $"Казна отеля · выдано {amount} спессо", user: request.Manager);
        }
        catch (InvalidOperationException e) when (debited == null && Known(e))
        {
            debited = false;
            status = e.Message == "insufficient_funds" ? "hotel_funds" : "hotel_cancelled";
        }
        catch (Exception e)
        {
            Log.Error($"Reserved withdrawal {token} failed ({e.GetType().Name}).");
            if (!delivered)
                status = "hotel_cancelled";
        }
        finally
        {
            if (!delivered && cash is { } stack && Exists(stack))
                Del(stack);
            if (!delivered && debited != false)
                await RefundHotelCash(request);
            if (!comp.Deleted && Exists(uid))
            {
                comp.Busy = false;
                if (Exists(actor))
                    Tell(uid, actor, status);
                SendAll(uid, comp);
            }
            RefreshHotelBalance();
        }
    }

    private async Task RefundHotelCash(ReservedWithdrawal request)
    {
        var retry = _pendingHotelRefunds.ContainsKey(request);
        _pendingHotelRefunds[request] = TimeSpan.MaxValue;
        try
        {
            await _db.ReservedCashAsync(request, refund: true);
            _pendingHotelRefunds.Remove(request);
            if (retry)
                RefreshHotelBalance();
        }
        catch (Exception e)
        {
            Log.Error($"Reserved refund {request.Operation} pending retry ({e.GetType().Name}).");
            _pendingHotelRefunds[request] = _timing.RealTime + TimeSpan.FromSeconds(5);
        }
    }
}
