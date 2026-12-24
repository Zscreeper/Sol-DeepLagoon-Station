using System;
using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.Network;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    Task<ExchangeMarket> ReadDeepTradeMarketAsync(long now, CancellationToken cancel = default);
    Task<DeepTradePortfolio> ReadDeepTradePortfolioAsync(NetUserId user, int slot, int profile, string address,
        Guid version, CancellationToken cancel = default);
    Task<DeepTradeHistoryPage> ReadDeepTradeHistoryAsync(string address, Guid version, long now, string asset,
        string kind, long from, long to, int offset, CancellationToken cancel = default);
    Task<bool> MaintainDeepTradeHistoryAsync(long now, CancellationToken cancel = default);
}

public sealed partial class ServerDbManager
{
    public Task<ExchangeMarket> ReadDeepTradeMarketAsync(long now, CancellationToken cancel = default) =>
        RunDbCommand(() => _db.ReadDeepTradeMarketAsync(now, cancel));

    public Task<DeepTradePortfolio> ReadDeepTradePortfolioAsync(NetUserId user, int slot, int profile, string address,
        Guid version, CancellationToken cancel = default) =>
        RunDbCommand(() => _db.ReadDeepTradePortfolioAsync(user, slot, profile, address, version, cancel));

    public Task<DeepTradeHistoryPage> ReadDeepTradeHistoryAsync(string address, Guid version, long now, string asset,
        string kind, long from, long to, int offset, CancellationToken cancel = default) =>
        RunDbCommand(() => _db.ReadDeepTradeHistoryAsync(address, version, now, asset, kind, from, to, offset, cancel));

    public Task<bool> MaintainDeepTradeHistoryAsync(long now, CancellationToken cancel = default) =>
        RunDbCommand(() => _db.MaintainDeepTradeHistoryAsync(now, cancel));
}

public abstract partial class ServerDbBase
{
    public async Task<ExchangeMarket> ReadDeepTradeMarketAsync(long now, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await ExchangeOperations.ReadDeepTradeMarket(db.DbContext, now, cancel);
    }

    public async Task<DeepTradePortfolio> ReadDeepTradePortfolioAsync(NetUserId user, int slot, int profile, string address,
        Guid version, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await ExchangeOperations.ReadDeepTradePortfolio(db.DbContext, user.UserId, slot, profile, address,
            version, cancel);
    }

    public async Task<DeepTradeHistoryPage> ReadDeepTradeHistoryAsync(string address, Guid version, long now, string asset,
        string kind, long from, long to, int offset, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await ExchangeOperations.ReadDeepTradeHistory(db.DbContext, address, version, now, asset, kind, from, to,
            offset, cancel);
    }

    public async Task<bool> MaintainDeepTradeHistoryAsync(long now, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await ExchangeOperations.MaintainDeepTradeHistory(db.DbContext, now, cancel);
    }
}
