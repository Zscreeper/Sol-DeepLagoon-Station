using System.Threading.Tasks;
using Content.Server.Database;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Exchange;

public sealed partial class ExchangeSystem
{
    private sealed class CashSaleJob(ICommonSession session, EntityUid pda, EntityUid cash,
        EntityUid escrow, ExchangeTradeRequest request, int period, bool notifyPda)
    {
        public readonly ICommonSession Session = session;
        public readonly EntityUid Pda = pda, Cash = cash, Escrow = escrow;
        public readonly ExchangeTradeRequest Request = request;
        public readonly int Period = period;
        public readonly bool NotifyPda = notifyPda;
        public ExchangeResult? Result;
        public bool Busy;
    }
    private readonly Dictionary<Guid, CashSaleJob> _cashSales = new();

    private async Task<(ExchangeResult? State, string Status)> BeginCashSale(ICommonSession session, EntityUid pda,
        Quote quote, bool notifyPda = true)
    {
        if (quote.SellProceeds is <= 0 or > int.MaxValue) throw new InvalidOperationException("invalid_order");
        var escrow = Spawn(null, MapCoordinates.Nullspace);
        var cash = Spawn("SpaceCash", MapCoordinates.Nullspace);
        try
        {
            EntityManager.System<Content.Server.Stack.StackSystem>().SetCount(cash, (int)quote.SellProceeds);
            if (!_containers.Insert(cash, _containers.EnsureContainer<Container>(escrow, "crypto-cash")))
                throw new InvalidOperationException("busy");
            var capture = _recovery.CaptureExternalDelivery(session.UserId.UserId, quote.ProfileId, [cash]);
            if (_timing.RealTime >= quote.Expires)
                throw new InvalidOperationException("quote_expired");
            var request = new ExchangeTradeRequest(quote.Id, quote.Slot, quote.Asset, quote.Units, false,
                quote.SellProceeds, quote.ProfileId, true, capture, quote.WalletAddress, quote.WalletVersion);
            var job = new CashSaleJob(session, pda, cash, escrow, request, quote.Period, notifyPda);
            _cashSales.Add(session.UserId.UserId, job);
            return await ProcessCashSale(job);
        }
        catch
        {
            // ProcessCashSale handles ambiguous outcomes internally; this branch precedes its DB write.
            if (Exists(escrow)) QueueDel(escrow);
            if (Exists(cash)) QueueDel(cash);
            throw;
        }
    }

    private async Task<(ExchangeResult? State, string Status)> ProcessCashSale(CashSaleJob job)
    {
        if (job.Busy) return (null, "cash_pending");
        job.Busy = true;
        try
        {
            job.Result ??= await _database.TradeExchangeAsync(job.Session.UserId, job.Request, Now);
            if (!TryGetExchangeDeliveryBody(job.Session.UserId, job.Request.Slot, job.Request.ExpectedProfileId, out var actor))
                return (null, "cash_pending");
            _recovery.AcceptExternalDelivery(job.Request.CashRecovery, [job.Cash]);
            _containers.TryRemoveFromContainer(job.Cash, force: true);
            _transform.DropNextTo(job.Cash, actor);
            _hands.TryPickupAnyHand(actor, job.Cash, animateUser: false);
            _cashSales.Remove(job.Session.UserId.UserId);
            QueueDel(job.Escrow);
            PurchaseSound(Exists(job.Pda) ? job.Pda : actor);
            if (job.NotifyPda && _walletSessions.GetValueOrDefault(job.Session.UserId.UserId) is { } access &&
                access.Address == job.Request.WalletAddress && access.Version == job.Request.WalletVersion)
                Publish(job.Session, job.Pda, job.Result, job.Request.Asset, job.Request.Units, job.Period, "cash_paid");
            return (job.Result, "cash_paid");
        }
        catch (InvalidOperationException e) when (job.Result == null && KnownErrors.Contains(e.Message))
        {
            _cashSales.Remove(job.Session.UserId.UserId);
            QueueDel(job.Escrow);
            if (Exists(job.Cash)) QueueDel(job.Cash);
            if (job.NotifyPda && CanUse(job.Session, job.Pda)) RaiseNetworkEvent(new Content.Shared._DeepLagoon.Exchange.ExchangeSnapshot
                { Pda = GetNetEntity(job.Pda), At = Now, Enabled = Enabled, Status = e.Message }, job.Session);
            return (null, e.Message);
        }
        catch (Exception e)
        {
            Log.Warning($"Crypto cash sale awaits receipt confirmation ({Content.Server._DeepLagoon.Diagnostics.ExceptionDiagnostics.Describe(e)}).");
            return (null, "cash_pending");
        }
        finally { job.Busy = false; }
    }
}
