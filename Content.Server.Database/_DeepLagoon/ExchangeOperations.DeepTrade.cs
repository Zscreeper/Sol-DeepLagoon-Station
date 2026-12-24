using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

public sealed record DeepTradeHistoryRow(long At, string Kind, string Asset, long Units, long Amount, long Fee,
    long Balance, string Character, string Counterparty, string Address, string Payment);

public sealed record DeepTradeHistoryPage(DeepTradeHistoryRow[] Rows, bool More, bool Indexing);
public sealed record DeepTradePortfolio(long Bank, string Character, Dictionary<string, long> Balances);

public static partial class ExchangeOperations
{
    private const string DeepTradeRows = "deeptrade:history:v1:";
    private const string DeepTradeExpiry = "deeptrade:expiry:v1:";
    private const string DeepTradeStateKey = "deeptrade:state:v1";
    private const long DeepTradeRetentionMs = 90L * 24 * 60 * 60 * 1000;
    private const int DeepTradePageSize = 25;
    private const int DeepTradeBatch = 256;
    private const long DeepTradeMaxTime = 253402300799999;

    private sealed record DeepTradeIndexState(DateTime At, Guid Id, DateTime Through, bool Complete);

    // The market row is an immutable JSON snapshot from the reader's perspective.
    // A cold read only constructs the configured initial market in memory.
    public static async Task<ExchangeMarket> ReadDeepTradeMarket(ServerDbContext db, long now,
        CancellationToken cancel = default)
    {
        var saved = await db.LagoonEconomyRecords.AsNoTracking().Where(row => row.Id == MarketId)
            .Select(row => row.Data).SingleOrDefaultAsync(cancel);
        if (saved == null)
            return ExchangeMarket.Create(now);
        var market = JsonSerializer.Deserialize<ExchangeMarket>(saved)!;
        market.UpgradeDenomination();
        return market;
    }

    public static async Task<DeepTradePortfolio> ReadDeepTradePortfolio(ServerDbContext db, Guid user, int slot,
        int profile, string address, Guid version, CancellationToken cancel = default)
    {
        address = address.Trim().ToUpperInvariant();
        if (!IsDeepTradeAddress(address) || version == Guid.Empty)
            throw new InvalidOperationException("wallet_locked");
        if (user == Guid.Empty || slot < 0 || profile <= 0)
            throw new InvalidOperationException("character_changed");

        var ownerData = await db.LagoonEconomyRecords.AsNoTracking().Where(row => row.Id == "exchange:address:" + address)
            .Select(row => row.Data).SingleOrDefaultAsync(cancel);
        if (ownerData == null)
            throw new InvalidOperationException("wallet_locked");
        var owner = JsonSerializer.Deserialize<WalletOwner>(ownerData)!;
        var balanceKey = BalanceKey(owner);
        var passwordKey = "exchange:password:" + address;

        // The address-to-owner mapping is immutable. Read both financial balances,
        // the owner and the password revision in a single statement snapshot.
        var snapshot = await db.Profile.AsNoTracking()
            .Where(actor => actor.Preference.UserId == user && actor.Slot == slot && actor.Id == profile)
            .Select(actor => new
            {
                Bank = actor.BankBalance,
                Character = db.Profile.Where(identity => identity.Id == owner.Profile &&
                        identity.Preference.UserId == owner.User)
                    .Select(identity => identity.CharacterName).FirstOrDefault(),
                Password = db.LagoonEconomyRecords.Where(row => row.Id == passwordKey)
                    .Select(row => row.Data).FirstOrDefault(),
                Wallet = db.LagoonEconomyRecords.Where(row => row.Id == balanceKey)
                    .Select(row => row.Data).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancel);
        if (snapshot == null)
            throw new InvalidOperationException("character_changed");
        if (snapshot.Character == null || snapshot.Password == null ||
            JsonSerializer.Deserialize<PasswordRecord>(snapshot.Password)?.Version != version)
            throw new InvalidOperationException("wallet_locked");

        return new(snapshot.Bank, snapshot.Character, snapshot.Wallet == null ? new() :
            JsonSerializer.Deserialize<Dictionary<string, long>>(snapshot.Wallet)!);
    }

    public static async Task<DeepTradeHistoryPage> ReadDeepTradeHistory(ServerDbContext db, string address, Guid version,
        long now, string asset, string kind, long from, long to, int offset, CancellationToken cancel = default)
    {
        address = address.Trim().ToUpperInvariant();
        if (!IsDeepTradeAddress(address) || version == Guid.Empty)
            throw new InvalidOperationException("wallet_locked");
        if (now is < 0 or > DeepTradeMaxTime || from < 0 || to < 0 || (to > 0 && from > to) || offset is < 0 or > 100_000 ||
            (asset.Length != 0 && !ExchangeMarket.Assets.Any(item => item.Id == asset)) || !IsDeepTradeKind(kind))
            throw new ArgumentException("invalid_history");

        await CheckWalletVersion(db, address, version, cancel);
        await Recipient(db, address, cancel);
        var state = await db.LagoonEconomyRecords.AsNoTracking().Where(row => row.Id == DeepTradeStateKey)
            .Select(row => row.Data).SingleOrDefaultAsync(cancel);
        var indexing = state == null || !JsonSerializer.Deserialize<DeepTradeIndexState>(state)!.Complete;
        var start = Math.Max(from, Math.Max(0, now - DeepTradeRetentionMs));
        var end = to == 0 ? now : Math.Min(now, to);
        if (start > end)
            return new([], false, indexing);

        var prefix = DeepTradeRows + address + ":";
        var low = prefix + DeepTradeTimeKey(start);
        var high = prefix + DeepTradeTimeKey(end + 1);
        var filter = prefix + "%:" + (kind.Length == 0 ? "%" : kind) + ":" + (asset.Length == 0 ? "%" : asset) + ":%";
        // Both providers can use the existing primary key for the address/date range.
        // Filters are evaluated by SQL before applying the page's offset.
        var data = await db.LagoonEconomyRecords.FromSqlInterpolated($"""
                SELECT lagoon_economy_records_id,user_id,data FROM lagoon_economy_records
                WHERE lagoon_economy_records_id>={low} AND lagoon_economy_records_id<{high}
                    AND lagoon_economy_records_id LIKE {filter}
                """).AsNoTracking().OrderByDescending(row => row.Id).Skip(offset).Take(DeepTradePageSize + 1)
            .Select(row => row.Data).ToArrayAsync(cancel);
        await CheckWalletVersion(db, address, version, cancel);
        return new(data.Take(DeepTradePageSize).Select(row => JsonSerializer.Deserialize<DeepTradeHistoryRow>(row)!)
            .ToArray(), data.Length > DeepTradePageSize, indexing);
    }

    // Call once per background maintenance step, never for public chart refreshes.
    // A durable cursor bounds old audit work and makes the backfill resumable across restarts.
    public static async Task<bool> MaintainDeepTradeHistory(ServerDbContext db, long now, CancellationToken cancel = default)
    {
        if (now is < 0 or > DeepTradeMaxTime)
            throw new ArgumentOutOfRangeException(nameof(now));
        var cutoff = Math.Max(0, now - DeepTradeRetentionMs);
        await using var tx = await db.Database.BeginTransactionAsync(cancel);
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(785120261127)", cancel);

        var marker = await db.LagoonEconomyRecords.SingleOrDefaultAsync(row => row.Id == DeepTradeStateKey, cancel);
        var state = marker == null
            ? new DeepTradeIndexState(DateTimeOffset.FromUnixTimeMilliseconds(cutoff).UtcDateTime, Guid.Empty,
                DateTimeOffset.FromUnixTimeMilliseconds(now).UtcDateTime, false)
            : JsonSerializer.Deserialize<DeepTradeIndexState>(marker.Data)!;
        if (!state.Complete)
        {
            var audits = await DeepTradeBackfillBatch(db, state, cancel);
            await IndexDeepTradeBackfillBatch(db, audits, cutoff, cancel);
            state = audits.Length >= DeepTradeBatch
                ? state with { At = audits[^1].CreatedAt, Id = audits[^1].TransactionId }
                : state with { Complete = true };
            if (marker == null)
            {
                marker = new LagoonEconomyRecord { Id = DeepTradeStateKey };
                db.LagoonEconomyRecords.Add(marker);
            }
            marker.Data = JsonSerializer.Serialize(state);
        }

        var expiryEnd = DeepTradeExpiry + DeepTradeTimeKey(cutoff);
        var expired = await db.LagoonEconomyRecords.FromSqlInterpolated($"""
                SELECT lagoon_economy_records_id,user_id,data FROM lagoon_economy_records
                WHERE lagoon_economy_records_id>={DeepTradeExpiry} AND lagoon_economy_records_id<{expiryEnd}
                """).AsNoTracking().OrderBy(row => row.Id).Take(DeepTradeBatch).ToArrayAsync(cancel);
        if (expired.Length > 0)
        {
            var historyIds = expired.Select(x => x.Data).ToArray();
            await db.LagoonEconomyRecords.Where(row => historyIds.Contains(row.Id)).ExecuteDeleteAsync(cancel);
            db.LagoonEconomyRecords.RemoveRange(expired);
        }
        await db.SaveChangesAsync(cancel);
        await tx.CommitAsync(cancel);
        return !state.Complete || expired.Length == DeepTradeBatch;
    }

    private static Task<BankFinancialOperation[]> DeepTradeBackfillBatch(ServerDbContext db, DeepTradeIndexState state,
        CancellationToken cancel)
    {
        // The existing (delivered, created_at) index serves each arm. UNION ALL puts
        // both deliverability states in the same statement snapshot as delivery can change.
        return db.BankFinancialOperations.FromSqlInterpolated($"""
                SELECT * FROM (
                    SELECT * FROM bank_financial_operations WHERE delivered={false} AND created_at>={state.At}
                        AND created_at<={state.Through} AND (created_at>{state.At} OR transaction_id>{state.Id})
                    ORDER BY created_at,transaction_id LIMIT {DeepTradeBatch}
                ) AS unsettled
                UNION ALL
                SELECT * FROM (
                    SELECT * FROM bank_financial_operations WHERE delivered={true} AND created_at>={state.At}
                        AND created_at<={state.Through} AND (created_at>{state.At} OR transaction_id>{state.Id})
                    ORDER BY created_at,transaction_id LIMIT {DeepTradeBatch}
                ) AS settled
                """).AsNoTracking().OrderBy(row => row.CreatedAt).ThenBy(row => row.TransactionId)
            .Take(DeepTradeBatch).ToArrayAsync(cancel);
    }

    private static async Task IndexDeepTradeBackfillBatch(ServerDbContext db, BankFinancialOperation[] audits,
        long cutoff, CancellationToken cancel)
    {
        var candidates = audits.Where(row => DeepTradeKind(row.Kind) != null).ToArray();
        if (candidates.Length == 0)
            return;
        var ids = candidates.Select(row => AuditPrefix + row.TransactionId.ToString("N")).ToArray();
        var auditData = await db.LagoonEconomyRecords.AsNoTracking().Where(row => ids.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.Data, cancel);
        var rows = new List<LagoonEconomyRecord>();
        foreach (var audit in candidates)
        {
            if (DeepTradeAt(audit) < cutoff || !auditData.TryGetValue(AuditPrefix + audit.TransactionId.ToString("N"), out var data))
                continue;
            ExchangeAudit? details;
            try
            {
                details = JsonSerializer.Deserialize<ExchangeAudit>(data);
            }
            catch (JsonException)
            {
                continue;
            }
            if (details != null)
                AddDeepTradeRows(rows, audit, details);
        }
        if (rows.Count == 0)
            return;
        // A live write already indexed rows in the same transaction as its audit.
        // Skip those rows and their expiry entries rather than duplicating them.
        foreach (var batch in rows.Chunk(DeepTradeBatch))
        {
            var keys = batch.Select(row => row.Id).ToArray();
            var existing = (await db.LagoonEconomyRecords.AsNoTracking().Where(row => keys.Contains(row.Id))
                .Select(row => row.Id).ToListAsync(cancel)).ToHashSet();
            db.LagoonEconomyRecords.AddRange(batch.Where(row => !existing.Contains(row.Id)));
        }
    }

    private static void AddDeepTradeRows(ICollection<LagoonEconomyRecord> rows, BankFinancialOperation audit,
        ExchangeAudit details)
    {
        var kind = DeepTradeKind(audit.Kind);
        if (kind == null || !ExchangeMarket.Assets.Any(asset => asset.Id == details.Asset) ||
            !IsDeepTradeAddress(details.Address))
            return;
        var at = DeepTradeAt(audit);
        var counterparty = details.RecipientAddress is { } address && IsDeepTradeAddress(address) ? address : "";
        // The player can pay with their own bank account while signed into a
        // different character's wallet. Show the actual payer/payee on those entries.
        var character = audit.Character;
        var counterpartyName = audit.RecipientCharacter ?? "";
        var amount = audit.Amount == long.MinValue ? long.MaxValue : Math.Abs(audit.Amount);
        if (details.After != details.Before)
        {
            AddDeepTradeRow(rows, audit.TransactionId, details.Address, new(
                at, kind, details.Asset, details.After - details.Before, amount, details.Fee, details.After,
                character, counterpartyName, counterparty, details.Payment));
        }
        if (counterparty.Length != 0 && details.RecipientAfter is { } after && details.RecipientBefore is { } before &&
            after != before && kind is "transferOut" or "terminalOut")
        {
            AddDeepTradeRow(rows, audit.TransactionId, counterparty, new(
                at, kind == "transferOut" ? "transferIn" : "terminalIn", details.Asset, after - before, amount, 0,
                after, counterpartyName, character, details.Address, details.Payment));
        }
    }

    private static void AddDeepTradeRow(ICollection<LagoonEconomyRecord> rows, Guid audit, string address,
        DeepTradeHistoryRow row)
    {
        var time = DeepTradeTimeKey(row.At);
        var id = $"{DeepTradeRows}{address}:{time}:{row.Kind}:{row.Asset}:{audit:N}";
        rows.Add(new LagoonEconomyRecord { Id = id, Data = JsonSerializer.Serialize(row) });
        rows.Add(new LagoonEconomyRecord { Id = $"{DeepTradeExpiry}{time}:{address}:{row.Kind}:{row.Asset}:{audit:N}", Data = id });
    }

    private static long DeepTradeAt(BankFinancialOperation row) =>
        new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    private static string DeepTradeTimeKey(long value) => value.ToString("D19", CultureInfo.InvariantCulture);

    private static bool IsDeepTradeAddress(string? address) =>
        address is { Length: 6 } && address.All(ch => ch is >= 'A' and <= 'Z' or >= '0' and <= '9');

    private static string? DeepTradeKind(string kind) => kind switch
    {
        "crypto_buy" => "buy",
        "crypto_sell" => "sell",
        "crypto_deposit" => "deposit",
        "crypto_transfer" => "transferOut",
        "crypto_mining" => "mining",
        "crypto_convert" => "convert",
        "terminal_crypto_payment" => "terminalOut",
        _ when kind.StartsWith("crypto_market_", StringComparison.Ordinal) => "market",
        _ => null,
    };

    private static bool IsDeepTradeKind(string kind) => kind is "" or "buy" or "sell" or "deposit" or
        "transferIn" or "transferOut" or "mining" or "convert" or "terminalIn" or "terminalOut" or "market";
}
