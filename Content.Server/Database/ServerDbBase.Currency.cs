using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Network;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    Task<bool> HasLagoonDebitAsync(NetUserId user, string operation, string reason, int price, CancellationToken cancel = default);
    Task<LagoonCoinTransfer> TransferLagoonCoinsAsync(NetUserId sender, NetUserId recipient, Guid transferId,
        long amount, string debitReason, string creditReason, CancellationToken cancel = default);
}

public abstract partial class ServerDbBase
{
    public async Task<bool> HasLagoonDebitAsync(NetUserId user, string operation, string reason, int price, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return price > 0 && await db.DbContext.LagoonCoinOperations.AsNoTracking().AnyAsync(
            entry => entry.UserId == user.UserId && entry.OperationId == operation &&
                entry.Amount == -price && entry.Reason == reason && entry.ActorId == null, cancel);
    }

    public async Task<LagoonCoinTransfer> TransferLagoonCoinsAsync(NetUserId sender, NetUserId recipient, Guid transferId,
        long amount, string debitReason, string creditReason, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await AccountCurrencyOperations.TransferLagoonCoins(db.DbContext, sender.UserId, recipient.UserId,
            transferId, amount, debitReason, creditReason, cancel);
    }

    public async Task RetryLagoonCoinWebhookAsync(Guid user, string key, Guid owner, DateTime retryAt, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        await AccountCurrencyOperations.RetryLagoonCoinWebhook(db.DbContext, user, key, owner, retryAt, cancel);
    }

    public async Task<LagoonCoinOperation?> ClaimLagoonCoinWebhookAsync(Guid owner, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await AccountCurrencyOperations.ClaimLagoonCoinWebhook(db.DbContext, owner, cancel);
    }

    public async Task CompleteLagoonCoinWebhookAsync(Guid user, string key, Guid owner, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        await AccountCurrencyOperations.CompleteLagoonCoinWebhook(db.DbContext, user, key, owner, cancel);
    }

    public async Task<long> WithdrawBankAsync(NetUserId user, int slot, long expectedBalance, long amount, CancellationToken cancel = default, RecoveryPayment? recovery = null, int? expectedProfile = null)
    {
        await using var db = await GetDb(cancel);
        return await AccountCurrencyOperations.WithdrawBank(db.DbContext, user.UserId, slot, expectedBalance, amount, cancel, recovery, expectedProfile);
    }

    public async Task<long> DepositBankAsync(NetUserId user, int slot, long expectedBalance, long amount, CancellationToken cancel = default,
        IReadOnlyList<SpawnedCashSource>? origins = null, RecoveryRemoval? recovery = null, int? expectedProfile = null)
    {
        await using var db = await GetDb(cancel);
        return await AccountCurrencyOperations.DepositBank(db.DbContext, user.UserId, slot, expectedBalance, amount, cancel, origins, recovery, expectedProfile);
    }

    public async Task<BankTransfer> TransferBankAsync(NetUserId sender, int senderSlot, long senderBalance,
        NetUserId recipient, int recipientSlot, long recipientBalance, long amount, CancellationToken cancel = default, int? expectedSenderProfile = null, int? expectedRecipientProfile = null)
    {
        await using var db = await GetDb(cancel);
        return await AccountCurrencyOperations.TransferBank(db.DbContext, sender.UserId, senderSlot, senderBalance,
            recipient.UserId, recipientSlot, recipientBalance, amount, cancel, expectedSenderProfile, expectedRecipientProfile);
    }

    public async Task<long> GetLagoonCoinsAsync(NetUserId user, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await db.DbContext.Preference.Where(p => p.UserId == user.UserId)
            .Select(p => (long?)p.LagoonCoins).SingleOrDefaultAsync(cancel) ?? 0;
    }

    public async Task<List<LagoonCoinOperation>> GetLagoonCoinHistoryAsync(NetUserId user, int page, CancellationToken cancel = default)
    {
        if (page is < 1 or > 100000) throw new ArgumentOutOfRangeException(nameof(page));
        await using var db = await GetDb(cancel);
        return await AccountCurrencyOperations.GetLagoonCoinHistory(db.DbContext, user.UserId, page, cancel);
    }

    public async Task<LagoonCoinResult> AwardLagoonCoinsAsync(NetUserId user, string operationId, long amount,
        string reason, NetUserId? actor = null, long playedTicks = 0, long subscriberTicks = 0,
        CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await AccountCurrencyOperations.AwardLagoonCoins(db.DbContext, user.UserId, operationId, amount,
            reason, actor?.UserId, playedTicks, subscriberTicks, cancel);
    }
}
