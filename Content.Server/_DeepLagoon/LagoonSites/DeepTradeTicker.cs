using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;

namespace Content.Server._DeepLagoon.LagoonSites;

// All consumers, including administrators, share a single pending market read.
// No account data or executable quotes are retained in the public cache.
internal sealed class DeepTradeTicker
{
    private Task<DeepTradeBook>? _book;
    private TimeSpan _until;

    public Task<DeepTradeBook> Get(TimeSpan now, Func<Task<ExchangeMarket>> read)
    {
        if (_book != null && (!_book.IsCompleted || _book.IsCompletedSuccessfully && now < _until))
            return _book;
        _until = now + TimeSpan.FromSeconds(2);
        return _book = Build(read());
    }

    private static async Task<DeepTradeBook> Build(Task<ExchangeMarket> pending)
    {
        var market = await pending.ConfigureAwait(false);
        return new DeepTradeBook(market);
    }

    public void Invalidate() => _book = null;
}

internal sealed class DeepTradeBook(ExchangeMarket market)
{
    // Bounded by real instruments and the four allowed periods. Do not retain
    // request-supplied quantities, material names or any private state as keys.
    private readonly Dictionary<string, string> _materialNames = new();
    private string MaterialName(string id)
    {
        if (!_materialNames.TryGetValue(id, out var name))
            _materialNames[id] = name = Loc.GetString("dl-exchange-material-" + id);
        return name;
    }

    private readonly Dictionary<(string Id, int Hours), (decimal[][] Full, decimal[][] Summary)> _series = new();

    private decimal[][] History(string id, List<ExchangeCandle> source, int period, long now, bool selected)
    {
        var key = (id, period);
        if (!_series.TryGetValue(key, out var cached))
        {
            var start = now - period * 3600000L;
            var first = source.FindIndex(p => p.At >= start);
            if (first < 0)
                return [];
            var count = source.Count - first;
            // Keep the PDA's grouping and volume totals. Only the displayed chart
            // gets all data points; the watchlist needs the two endpoints.
            var stride = count <= 120 ? 1 : (int) Math.Ceiling(count / 119d);
            var points = new decimal[(count + stride - 1) / stride][];
            for (var i = 0; i < points.Length; i++)
            {
                var begin = first + i * stride;
                var end = Math.Min(source.Count, begin + stride);
                var last = source[end - 1];
                var volume = 0m;
                for (var j = begin; j < end; j++)
                    volume += source[j].Volume;
                points[i] = [last.At, decimal.Round(last.Price, 6), volume];
            }
            cached = (points, points.Length <= 2 ? points : [points[0], points[^1]]);
            _series.Add(key, cached);
        }
        return selected ? cached.Full : cached.Summary;
    }

    internal decimal? Spot(string id) => market.Pools.ContainsKey(id) ? market.Spot(id) :
        market.Materials.TryGetValue(id, out var history) ? history.LastOrDefault()?.Price : null;

    internal decimal? PortfolioPrice(string id, long at) => at == long.MaxValue ? Spot(id) :
        market.Pools.TryGetValue(id, out var pool) ? pool.History.LastOrDefault(candle => candle.At < at)?.Price : null;

    internal object View(SiteRequest cmd, object? wallet, bool secure, long now, LagoonSitesStore.TradeTools? tools = null)
    {
        var quote = market.Quote(cmd.Asset, cmd.Units);
        var selected = market.Materials.ContainsKey(cmd.Material) ? cmd.Material : cmd.Asset;
        var assets = ExchangeMarket.Assets.Select(item =>
        {
            var pool = market.Pools[item.Id];
            return new
            {
                id = item.Id, symbol = item.Symbol, price = decimal.Round(market.Spot(item.Id), 6), liquidity = pool.Cash,
                history = History(item.Id, pool.History, cmd.Period, now, item.Id == selected || tools?.compare == true),
            };
        }).ToArray();
        var materials = market.Materials.Select(item => new
        {
            id = item.Key, name = MaterialName(item.Key),
            @base = market.MaterialBase.GetValueOrDefault(item.Key),
            price = decimal.Round(item.Value.LastOrDefault()?.Price ?? 0, 6),
                history = History(item.Key, item.Value, cmd.Period, now, item.Key == selected),
        }).ToArray();
        return new
        {
            ok = true, enabled = true, secure, at = now, assets, materials, wallet, tools,
            quote = new
            {
                units = quote.Units, buyCost = quote.BuyCost, buyFee = quote.BuyFee,
                sellProceeds = quote.SellProceeds, sellFee = quote.SellFee, canSell = quote.CanSell,
            },
        };
    }
}
