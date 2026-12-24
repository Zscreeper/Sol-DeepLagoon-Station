using System.Linq;
using Content.Server.Database;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitializeTradeTools()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS dx_watch (
                player TEXT NOT NULL, instrument TEXT NOT NULL, PRIMARY KEY(player,instrument)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dx_alerts (
                id INTEGER PRIMARY KEY AUTOINCREMENT, player TEXT NOT NULL, instrument TEXT NOT NULL,
                target INTEGER NOT NULL, below INTEGER NOT NULL, reached INTEGER NOT NULL DEFAULT 0,
                UNIQUE(player,instrument,target,below)
            );
            CREATE INDEX IF NOT EXISTS dx_pending_alerts ON dx_alerts(instrument,below,target) WHERE reached=0;
            CREATE TABLE IF NOT EXISTS dx_chart_settings (
                player TEXT PRIMARY KEY, asset TEXT NOT NULL, material TEXT NOT NULL, period INTEGER NOT NULL,
                indicators INTEGER NOT NULL, colors TEXT NOT NULL
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dx_chart_presets (
                player TEXT NOT NULL, slot INTEGER NOT NULL, title TEXT NOT NULL,
                asset TEXT NOT NULL, material TEXT NOT NULL, period INTEGER NOT NULL,
                indicators INTEGER NOT NULL, colors TEXT NOT NULL, PRIMARY KEY(player,slot)
            ) WITHOUT ROWID;
            """);
    }

    internal sealed record TradeTools(bool watch, bool indicators, bool compare, bool alerts, bool portfolio, bool statistics,
        List<object> watchlist, List<object> price_alerts, object? chart_settings, List<object> chart_presets, int chart_slots);

    private static int TradeChartSlots(int tier) => tier switch { 1 => 2, 2 => 3, 3 => 5, >= 4 => 8, _ => 0 };

    internal TradeTools ReadTradeTools(string uid)
    {
        var tier = UserTier(uid);
        var watched = tier >= 1 ? ContentRows("SELECT instrument FROM dx_watch WHERE player=$p0 ORDER BY instrument",
            row => row.GetString(0), uid) : [];
        var alerts = tier >= 3 ? ContentRows("SELECT id,instrument,target,below,reached FROM dx_alerts WHERE player=$p0 ORDER BY id DESC",
            row => new { id = row.GetInt64(0), instrument = row.GetString(1), target = row.GetInt64(2) / 1000m,
                below = row.GetBoolean(3), reached = row.GetInt64(4) }, uid) : [];
        var chart = tier >= 1 ? ContentRows("""
            SELECT asset,material,period,indicators,colors FROM dx_chart_settings WHERE player=$p0
            """, row => new { asset = row.GetString(0), material = row.GetString(1), period = row.GetInt32(2),
                indicators = row.GetInt32(3) & (tier >= 2 ? 7 : 3), colors = row.GetString(4) }, uid).SingleOrDefault() : null;
        var slots = TradeChartSlots(tier);
        var presets = ContentRows("""
            SELECT slot,title,asset,material,period,indicators,colors FROM dx_chart_presets WHERE player=$p0 AND slot<=$p1 ORDER BY slot
            """, row => new { slot = row.GetInt32(0), title = row.GetString(1), asset = row.GetString(2), material = row.GetString(3),
                period = row.GetInt32(4), indicators = row.GetInt32(5) & (tier >= 2 ? 7 : 3), colors = row.GetString(6) }, uid, slots);
        return new(tier >= 1, tier >= 1, tier >= 2, tier >= 3, tier >= 3, tier >= 4, watched, alerts, chart, presets, slots);
    }

    internal object ChangeTradeTools(SiteRequest req, string uid, string instrument)
    {
        var tier = UserTier(uid);
        switch (req.Action)
        {
            case "chart_save":
                if (req.Slot < 1 || req.Slot > TradeChartSlots(tier) || tier < 2 && (req.Units & 4) != 0)
                    throw new ArgumentException("forbidden");
                var name = req.Title.Trim();
                if (name.Length == 0)
                    throw SiteRequest.Invalid();
                ExecuteContent("""
                    INSERT INTO dx_chart_presets VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7)
                    ON CONFLICT(player,slot) DO UPDATE SET title=excluded.title,asset=excluded.asset,material=excluded.material,
                        period=excluded.period,indicators=excluded.indicators,colors=excluded.colors
                    """, uid, req.Slot, name, req.Asset, req.Material, req.Period, req.Units, req.Kind);
                break;
            case "chart_delete":
                ExecuteContent("DELETE FROM dx_chart_presets WHERE player=$p0 AND slot=$p1", uid, req.Slot);
                break;
            case "chart_prefs":
                if (tier < 1 || tier < 2 && (req.Units & 4) != 0)
                    throw new ArgumentException("forbidden");
                ExecuteContent("""
                    INSERT INTO dx_chart_settings VALUES($p0,$p1,$p2,$p3,$p4,$p5)
                    ON CONFLICT(player) DO UPDATE SET asset=excluded.asset,material=excluded.material,period=excluded.period,
                        indicators=excluded.indicators,colors=excluded.colors
                    """, uid, req.Asset, req.Material, req.Period, req.Units, req.Kind);
                break;
            case "watch":
                if (tier < 1)
                    throw new ArgumentException("forbidden");
                if (req.Enabled)
                {
                    if (Number("SELECT COUNT(*) FROM dx_watch WHERE player=$p0", uid) >= 25)
                        throw new ArgumentException("limit");
                    ExecuteContent("INSERT OR IGNORE INTO dx_watch VALUES($p0,$p1)", uid, instrument);
                }
                else
                    ExecuteContent("DELETE FROM dx_watch WHERE player=$p0 AND instrument=$p1", uid, instrument);
                break;
            case "alert_save":
                if (tier < 3)
                    throw new ArgumentException("forbidden");
                if (Number("SELECT COUNT(*) FROM dx_alerts WHERE player=$p0", uid) >= 20)
                    throw new ArgumentException("limit");
                if (ExecuteContent("INSERT OR IGNORE INTO dx_alerts(player,instrument,target,below) VALUES($p0,$p1,$p2,$p3)",
                        uid, instrument, req.From, req.Kind == "below") == 0)
                    throw new ArgumentException("already_done");
                break;
            case "alert_delete":
                ExecuteContent("DELETE FROM dx_alerts WHERE id=$p0 AND player=$p1", req.Id, uid);
                break;
        }
        return new { ok = true, tools = ReadTradeTools(uid) };
    }

    internal string[] PendingTradeAlerts() => ContentRows("""
        SELECT DISTINCT a.instrument FROM dx_alerts a JOIN plus_access p ON p.uid=a.player
        WHERE a.reached=0 AND p.tier>=3 AND p.until>$p0
        """, row => row.GetString(0), Now).Cast<string>().ToArray();

    internal void MatchTradeAlerts(Dictionary<string, long> spots, long now)
    {
        foreach (var (instrument, price) in spots)
            ExecuteContent("""
                UPDATE dx_alerts SET reached=$p2 WHERE instrument=$p0 AND reached=0 AND
                    ((below=1 AND target>=$p1) OR (below=0 AND target<=$p1))
                    AND EXISTS (SELECT 1 FROM plus_access p WHERE p.uid=dx_alerts.player AND p.tier>=3 AND p.until>$p3)
                """, instrument, price, now, Now);
    }
}

internal static class DeepTradeStatistics
{
    internal static object Report(List<DeepTradeHistoryRow> history, DeepTradeBook book, long from, long until, bool partial)
    {
        var assets = ExchangeMarket.Assets.Select(asset =>
        {
            var trades = history.Where(row => row.Asset == asset.Id && row.At >= from && row.At <= until && row.Kind is ("buy" or "sell")).ToArray();
            var buys = trades.Where(row => row.Kind == "buy").Sum(row => (decimal) row.Amount);
            var sells = trades.Where(row => row.Kind == "sell").Sum(row => (decimal) row.Amount);
            var units = trades.Sum(row => (decimal) row.Units);
            return new { asset = asset.Id, buys, sells, fees = trades.Sum(row => (decimal) row.Fee), count = trades.Length,
                pnl = sells - buys + units * book.Spot(asset.Id).GetValueOrDefault() / 10 };
        }).ToArray();
        return new { ok = true, from, until, partial, assets, total = assets.Sum(row => row.pnl) };
    }
    internal static object Summarize(List<DeepTradeHistoryRow> history, DeepTradeBook book, Dictionary<string, long> balances,
        long now, bool indexing, bool truncated, bool statistics)
    {
        var trades = history.Where(row => row.Kind is "buy" or "sell").ToArray();
        var assets = ExchangeMarket.Assets.Select(asset =>
        {
            var selected = trades.Where(row => row.Asset == asset.Id).ToArray();
            var purchased = selected.Where(row => row.Kind == "buy").Sum(row => (decimal) row.Amount);
            var proceeds = selected.Where(row => row.Kind == "sell").Sum(row => (decimal) row.Amount);
            var net = selected.Sum(row => (decimal) row.Units);
            return new
            {
                asset = asset.Id, pnl = proceeds - purchased + net * book.Spot(asset.Id).GetValueOrDefault() / 10,
                count = statistics ? selected.Length : 0,
                volume = statistics ? selected.Sum(row => Math.Abs((decimal) row.Units)) / 10 : 0,
                fees = statistics ? selected.Sum(row => (decimal) row.Fee) : 0,
            };
        }).ToArray();
        var values = PortfolioValues(history, balances, now, indexing, truncated, book.PortfolioPrice);
        return new { ok = true, assets, total = assets.Sum(row => row.pnl), partial = indexing || truncated, statistics, values };
    }

    internal sealed record ValuePoint(long at, decimal value);

    internal static ValuePoint[] PortfolioValues(List<DeepTradeHistoryRow> history, Dictionary<string, long> balances,
        long now, bool indexing, bool truncated, Func<string, long, decimal?> price)
    {
        const long hour = 3_600_000;
        var held = ExchangeMarket.Assets.ToDictionary(item => item.Id, item => balances.GetValueOrDefault(item.Id));
        var values = new List<ValuePoint>();
        var changes = history.Where(row => held.ContainsKey(row.Asset)).GroupBy(row => row.At).OrderByDescending(group => group.Key)
            .Select(group => (At: group.Key, Units: group.GroupBy(row => row.Asset)
                .ToDictionary(g => g.Key, g => g.Sum(row => (decimal) row.Units)))).ToArray();
        var earliest = Math.Max(0, now - 7 * 24 * hour);
        if (truncated && changes.Length > 0)
            earliest = Math.Max(earliest, changes[^1].At + 1);
        else if (changes.Length > 0 && held.All(item => item.Value == changes.Sum(change => change.Units.GetValueOrDefault(item.Key))))
            earliest = Math.Max(earliest, changes[^1].At);

        var inconsistent = history.GroupBy(row => row.Asset).Where(group => held.ContainsKey(group.Key)).Any(group =>
        {
            var latest = group.Max(row => row.At);
            return !group.Any(row => row.At == latest && row.Balance == held[group.Key]);
        });
        if (indexing || inconsistent || changes.Length == 0 && held.Values.All(units => units == 0))
            earliest = now;

        var index = 0;
        for (var at = now; at >= earliest; at = at == now ? now - now % hour - (now % hour == 0 ? hour : 0) : at - hour)
        {
            while (index < changes.Length && changes[index].At > at)
            {
                foreach (var (asset, units) in changes[index].Units)
                {
                    var balance = held[asset] - units;
                    if (balance is < 0 or > long.MaxValue)
                    {
                        values.Reverse();
                        return values.ToArray();
                    }
                    held[asset] = (long) balance;
                }
                index++;
            }
            var total = 0m;
            var available = true;
            foreach (var (asset, units) in held)
            {
                if (units == 0)
                    continue;
                var rate = price(asset, at == now ? long.MaxValue : at);
                if (rate is not > 0)
                {
                    available = false;
                    break;
                }
                total += units * rate.Value / ExchangeMarket.UnitsPerCoin;
            }
            if (available)
                values.Add(new(at, decimal.Round(total, 2)));
        }
        values.Reverse();
        return values.ToArray();
    }
}
