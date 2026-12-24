using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

public sealed record ReservedWithdrawal(Guid Operation, Guid Manager, int Slot, int Profile, int Amount);

public static partial class ExchangeOperations
{
    public const string ReservedHotel = "Reserved";
    private const string ReservedTreasuryKey = "terminal:reserved:treasury:v1";
    private sealed record ReservedCashReceipt(ReservedWithdrawal Request, DateTime At, DateTime? RefundedAt = null);

    // This is a persistent organization account. Never credit the round-scoped sector bank as well.
    public static async Task<long> ReadReservedBalance(ServerDbContext db, CancellationToken cancel = default)
    {
        var data = await db.LagoonEconomyRecords.AsNoTracking().Where(r => r.Id == ReservedTreasuryKey)
            .Select(r => r.Data).SingleOrDefaultAsync(cancel);
        return data == null ? 0 : JsonSerializer.Deserialize<long>(data);
    }

    // Called inside the same writer transaction and LockMarket as the invoice or withdrawal receipt.
    private static async Task<long> ChangeReservedBalance(ServerDbContext db, long delta, CancellationToken cancel)
    {
        var row = await db.LagoonEconomyRecords.SingleOrDefaultAsync(r => r.Id == ReservedTreasuryKey, cancel);
        var before = row == null ? 0 : JsonSerializer.Deserialize<long>(row.Data);
        var after = checked(before + delta);
        if (after < 0)
            throw new InvalidOperationException("insufficient_funds");
        if (row == null)
        {
            row = new LagoonEconomyRecord { Id = ReservedTreasuryKey, UserId = Guid.Empty };
            db.LagoonEconomyRecords.Add(row);
        }

        row.Data = JsonSerializer.Serialize(after);
        return after;
    }

    /// <summary>
    /// Only a new debit authorizes the caller to dispense cash. A failed delivery can be reversed
    /// exactly once, including when a previous transaction committed but its acknowledgement was lost.
    /// </summary>
    public static async Task<bool> ReservedCash(ServerDbContext db, ReservedWithdrawal request,
        bool refund, CancellationToken cancel = default)
    {
        if (request.Operation == Guid.Empty || request.Manager == Guid.Empty || request.Amount is < 1 or > 1000000000)
            throw new InvalidOperationException("invalid_invoice");

        await using var tx = await db.Database.BeginTransactionAsync(cancel);
        await LockMarket(db, cancel);
        var key = "terminal:reserved:cash:" + request.Operation.ToString("N");
        var row = await db.LagoonEconomyRecords.SingleOrDefaultAsync(r => r.Id == key, cancel);
        if (row != null)
        {
            var receipt = JsonSerializer.Deserialize<ReservedCashReceipt>(row.Data)!;
            if (receipt.Request != request)
                throw new InvalidOperationException("invoice_changed");
            if (!refund || receipt.RefundedAt != null)
                return false;
            await ChangeReservedBalance(db, request.Amount, cancel);
            row.Data = JsonSerializer.Serialize(receipt with { RefundedAt = DateTime.UtcNow });
        }
        else
        {
            if (refund)
                return false;
            await AccountCurrencyOperations.LockAccount(db, request.Manager, cancel);
            if (!await db.Profile.AnyAsync(p => p.Preference.UserId == request.Manager &&
                p.Slot == request.Slot && p.Id == request.Profile, cancel))
                throw new InvalidOperationException("character_changed");
            await ChangeReservedBalance(db, -request.Amount, cancel);
            db.LagoonEconomyRecords.Add(new LagoonEconomyRecord
            {
                Id = key, UserId = request.Manager,
                Data = JsonSerializer.Serialize(new ReservedCashReceipt(request, DateTime.UtcNow)),
            });
        }

        await db.SaveChangesAsync(cancel);
        await tx.CommitAsync(cancel);
        return true;
    }
}
