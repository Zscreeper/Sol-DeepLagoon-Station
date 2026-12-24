using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Exchange;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Database;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Database;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private readonly ExchangeSystem _tradeExchange = default!;
    [Dependency] private readonly IServerDbManager _sitesDatabase = default!;

    private sealed partial class UiSession
    {
        public DeepTradeSession? Trade;
        public TimeSpan? TradeOfflineUntil;
        public TimeSpan NextTradeHistory;
        public TimeSpan NextTradeWallet;
        public TimeSpan NextTradeOffer;
        public bool TradeBusy;
    }

    private readonly DeepTradeTicker _tradeTicker = new();
    private TimeSpan _nextTradeMaintenance;
    private TimeSpan _nextTradeAlertCheck;
    private bool _tradeMaintenance;
    private static long TradeNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private async void MaintainTradeHistory()
    {
        if (!_siteShutdown && _tradeExchange.Enabled && _timing.RealTime >= _nextTradeAlertCheck)
        {
            _nextTradeAlertCheck = _timing.RealTime + TimeSpan.FromSeconds(30);
            CheckTradeAlerts();
        }
        if (_siteShutdown || _tradeMaintenance || !_tradeExchange.Enabled || _timing.RealTime < _nextTradeMaintenance)
            return;
        _tradeMaintenance = true;
        try
        {
            var pending = await _sitesDatabase.MaintainDeepTradeHistoryAsync(TradeNow);
            _nextTradeMaintenance = _timing.RealTime + (pending ? TimeSpan.FromSeconds(2) : TimeSpan.FromHours(1));
        }
        catch (Exception ex)
        {
            _nextTradeMaintenance = _timing.RealTime + TimeSpan.FromMinutes(1);
            Log.Error($"DeepTrade history maintenance failed ({ex.GetType().Name}).");
        }
        finally
        {
            _tradeMaintenance = false;
        }
    }

    private async void CheckTradeAlerts()
    {
        var store = Sites;
        try
        {
            var instruments = await store.Run(store.PendingTradeAlerts);
            if (instruments.Length == 0 || _siteShutdown)
                return;
            var book = await _tradeTicker.Get(_timing.RealTime, () => _sitesDatabase.ReadDeepTradeMarketAsync(TradeNow));
            var spots = new Dictionary<string, long>();
            foreach (var instrument in instruments)
            {
                if (book.Spot(instrument) is { } price && price > 0 && price < long.MaxValue / 1000m)
                    spots.Add(instrument, (long) decimal.Round(price * 1000));
            }
            if (_siteShutdown)
                return;
            await store.Run(() =>
            {
                store.MatchTradeAlerts(spots, TradeNow);
                return true;
            });
        }
        catch (Exception ex)
        {
            if (!_siteShutdown)
                Log.Error($"DeepTrade alert evaluation failed ({ex.GetType().Name}).");
        }
    }

    private void DropTrade(EntityUid device, UiSession session, bool notify)
    {
        if (session.Trade is not { } access)
            return;

        access.Clear();
        session.Trade = null;
        session.TradeOfflineUntil = null;
        if (_prompts.TryGetValue(session.Player.Channel, out var grant) && grant.Device == device && grant.Request.Site == 17)
            _prompts.Remove(session.Player.Channel);
        if (notify)
            RefreshSiteWindow(device, 17);
    }

    private void OnTradeRevoked(DeepTradeSession revoked)
    {
        foreach (var (device, session) in _sessions)
        {
            if (session.Trade != revoked)
                continue;
            // The initiating form receives its own password_changed response.
            if (!session.Authenticating)
                DropTrade(device, session, true);
            return;
        }
    }

    private void TradeCoverageChanged(EntityUid device, UiSession session, bool connected)
    {
        if (session.Trade is not { } access)
            return;
        if (!connected)
        {
            access.CancelQuote();
            session.TradeOfflineUntil = _timing.RealTime + TimeSpan.FromSeconds(30);
            return;
        }
        CheckTradeLifetime(device, session);
        session.TradeOfflineUntil = null;
    }

    private void CheckTradeLifetime(EntityUid device, UiSession session)
    {
        if (session.Trade is not { } access)
            return;
        if (!_tradeExchange.Enabled || session.TradeOfflineUntil <= _timing.RealTime ||
            access.Address.Length != 0 && !_tradeExchange.IsDeepTradeSessionCurrent(
                session.Player, device, access, () => true))
            DropTrade(device, session, true);
    }

    private async Task<object> DeepTradeMarket(SiteRequest cmd, object? wallet, bool secure, string? uid = null)
    {
        if (!_tradeExchange.Enabled)
            return new { ok = true, enabled = false };
        var book = await _tradeTicker.Get(_timing.RealTime,
            () => _sitesDatabase.ReadDeepTradeMarketAsync(TradeNow));
        var tools = uid == null ? null : await Sites.Run(() => Sites.ReadTradeTools(uid));
        return book.View(cmd, wallet, secure, TradeNow, tools);
    }

    private static object[] TradeAddresses(ExchangeResult state) =>
        state.Wallets.Select(x => (object) new { address = x.Address, name = x.Name, needsPassword = x.NeedsPassword }).ToArray();

    private object TradeWallet(UiSession session, string address, string character, long bank,
        Dictionary<string, long> balances, object[]? wallets = null)
    {
        var hasBank = HasComp<BankAccountComponent>(session.Actor);
        return new { address, character, bank = hasBank ? bank : 0, hasBank, balances, wallets };
    }

    private async Task HandleDeepTrade(EntityUid device, UiSession session, SiteRequest cmd,
        string? password = null, string currentPassword = "")
    {
        var epoch = session.SiteEpoch;
        CheckTradeLifetime(device, session);
        if (!_tradeExchange.Enabled)
        {
            ReplySite(device, session, cmd.Request, new { ok = true, enabled = false });
            return;
        }
        if (cmd.Action == "logout")
        {
            // Closing a wallet is local to this browser, and never needs a database lock.
            DropTrade(device, session, false);
            _adminLog.Add(LogType.Action, LogImpact.Low,
                $"DeepTrade logout by {ToPrettyString(session.Actor):user} on {ToPrettyString(device):device}");
            ReplySite(device, session, cmd.Request, new { ok = true });
            return;
        }
        if (session.TradeBusy || session.Authenticating && password == null)
            throw new ArgumentException("busy");
        var access = session.Trade ??= new DeepTradeSession();
        bool Valid() => session.Trade == access && epoch == session.SiteEpoch && !_siteShutdown &&
            _tradeExchange.Enabled && (password == null || SecureCredentials) && HasSiteAccess(device, session);
        bool Unlocked() => _tradeExchange.IsDeepTradeSessionCurrent(session.Player, device, access, Valid);

        session.TradeBusy = true;
        try
        {
            if (!Valid())
                return;
            if (cmd.Action is "login" or "first" or "create" or "change")
            {
                if (cmd.Action is "change" or "create" && !Unlocked())
                    throw new InvalidOperationException("wallet_locked");
                if (password == null)
                {
                    access.CancelQuote();
                    PromptCredentials(device, session, cmd);
                    return;
                }
            }

            object reply;
            var generation = access.Generation;
            if (cmd.Action == "market")
            {
                object? wallet = null;
                if (Unlocked())
                {
                    var balance = await _sitesDatabase.ReadDeepTradePortfolioAsync(session.Player.UserId,
                        access.Slot, access.Profile, access.Address, access.Version);
                    if (generation != access.Generation || !Unlocked())
                        return;
                    wallet = TradeWallet(session, access.Address, balance.Character, balance.Bank, balance.Balances);
                }
                reply = await DeepTradeMarket(cmd, wallet, SecureCredentials, session.Player.UserId.UserId.ToString());
                if (generation != access.Generation || wallet != null && !Unlocked())
                    return;
            }
            else if (cmd.Action is "watch" or "alert_save" or "alert_delete" or "chart_prefs" or "chart_save" or "chart_delete")
            {
                var store = Sites;
                var instrument = cmd.Material.Length > 0 ? cmd.Material : cmd.Asset;
                if (cmd.Action is not ("alert_delete" or "chart_delete") &&
                    (cmd.Action is not ("chart_prefs" or "chart_save") || cmd.Material.Length > 0))
                {
                    var book = await _tradeTicker.Get(_timing.RealTime, () => _sitesDatabase.ReadDeepTradeMarketAsync(TradeNow));
                    if (book.Spot(instrument) == null)
                        throw new ArgumentException("not_found");
                }
                if (!Valid())
                    return;
                var uid = session.Player.UserId.UserId.ToString();
                reply = await store.Run(() => store.ChangeTradeTools(cmd, uid, instrument));
            }
            else if (cmd.Action is "portfolio" or "trade_report")
            {
                if (!Unlocked())
                    throw new InvalidOperationException("wallet_locked");
                if (session.NextTradeHistory > _timing.RealTime)
                    throw new ArgumentException("rate_limited");
                session.NextTradeHistory = _timing.RealTime + TimeSpan.FromSeconds(2);
                var store = Sites;
                var uid = session.Player.UserId.UserId.ToString();
                var tools = await store.Run(() => store.ReadTradeTools(uid));
                var report = cmd.Action == "trade_report";
                if (!(report ? tools.statistics : tools.portfolio) || generation != access.Generation || !Unlocked())
                    throw new ArgumentException("forbidden");
                var now = TradeNow;
                var from = report ? Math.Max(0, now - cmd.Period * 86_400_000L) : 0;
                var rows = new List<DeepTradeHistoryRow>();
                var indexing = false;
                var truncated = false;
                for (var i = 0; i < 20; i++)
                {
                    var page = await _sitesDatabase.ReadDeepTradeHistoryAsync(access.Address, access.Version, now,
                        "", "", from, now, i * 25);
                    if (generation != access.Generation || !Unlocked())
                        return;
                    rows.AddRange(page.Rows);
                    indexing = page.Indexing;
                    truncated = page.More;
                    if (!page.More)
                        break;
                }
                if (report)
                {
                    var reportBook = await _tradeTicker.Get(_timing.RealTime, () => _sitesDatabase.ReadDeepTradeMarketAsync(TradeNow));
                    if (generation != access.Generation || !Unlocked())
                        return;
                    reply = DeepTradeStatistics.Report(rows, reportBook, from, now, indexing || truncated);
                }
                else
                {
                    var dashboard = await _sitesDatabase.ReadDeepTradePortfolioAsync(session.Player.UserId,
                        access.Slot, access.Profile, access.Address, access.Version);
                    if (generation != access.Generation || !Unlocked())
                        return;
                    var book = await _tradeTicker.Get(_timing.RealTime, () => _sitesDatabase.ReadDeepTradeMarketAsync(TradeNow));
                    if (generation != access.Generation || !Unlocked())
                        return;
                    reply = DeepTradeStatistics.Summarize(rows, book, dashboard.Balances, now, indexing, truncated, tools.statistics);
                }
            }
            else if (cmd.Action == "history")
            {
                if (!Unlocked())
                    throw new InvalidOperationException("wallet_locked");
                if (session.NextTradeHistory > _timing.RealTime)
                    throw new ArgumentException("rate_limited");
                session.NextTradeHistory = _timing.RealTime + TimeSpan.FromMilliseconds(200);
                var page = await _sitesDatabase.ReadDeepTradeHistoryAsync(access.Address, access.Version, TradeNow,
                    cmd.Asset, cmd.Kind, cmd.From, cmd.To, cmd.Offset);
                if (generation != access.Generation || !Unlocked())
                    return;
                reply = new
                {
                    ok = true, more = page.More, indexing = page.Indexing,
                    rows = page.Rows.Select(r => new
                    {
                        at = r.At, kind = r.Kind, asset = r.Asset, units = r.Units, amount = r.Amount, fee = r.Fee,
                        balance = r.Balance, character = r.Character, counterparty = r.Counterparty, address = r.Address,
                        payment = r.Payment,
                    }).ToArray(),
                };
            }
            else
            {
                if (cmd.Action == "wallet")
                {
                    if (session.NextTradeWallet > _timing.RealTime)
                        throw new ArgumentException("rate_limited");
                    session.NextTradeWallet = _timing.RealTime + TimeSpan.FromMilliseconds(400);
                }
                if (cmd.Action is "buy" or "sell" or "deposit" or "transfer")
                {
                    if (session.NextTradeOffer > _timing.RealTime)
                        throw new ArgumentException("rate_limited");
                    session.NextTradeOffer = _timing.RealTime + TimeSpan.FromMilliseconds(250);
                }
                var changing = cmd.Action == "change";
                var action = cmd.Action == "first" ? "login" : cmd.Action;
                var command = new DeepTradeCommand(action, cmd.Asset, cmd.Units, cmd.Address, cmd.Token,
                    changing ? currentPassword : password ?? "", changing ? password ?? "" : "");
                var outcome = await _tradeExchange.RunDeepTrade(session.Player, device, access, command, Valid);
                if (!Valid())
                    return;
                if (cmd.Action == "confirm")
                    _tradeTicker.Invalidate();
                if (cmd.Action == "wallet" && outcome.State is { } state)
                {
                    var addresses = TradeAddresses(state);
                    reply = new
                    {
                        ok = true, wallets = addresses, secure = SecureCredentials,
                        wallet = Unlocked() && state.Address == access.Address && state.WalletVersion == access.Version
                            ? TradeWallet(session, access.Address, state.WalletCharacter, state.Bank, state.Wallet, addresses)
                            : null,
                    };
                }
                else
                {
                    // cmd.Action belongs to a fixed allow-list. No password, confirmation token,
                    // financial payload or URL parameters may enter the browser log.
                    if (cmd.Action is "login" or "first" or "change" or "create" or "confirm")
                        _adminLog.Add(LogType.Action, LogImpact.Low,
                            $"DeepTrade {cmd.Action:action} by {ToPrettyString(session.Actor):user} on {ToPrettyString(device):device}");
                    reply = new { ok = true, status = outcome.Status, confirmation = outcome.Confirmation, at = TradeNow };
                }
            }
            if (Valid())
                ReplySite(device, session, cmd.Request, reply);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            var code = ex.Message switch
            {
                "invalid_order" or "price_changed" or "insufficient_spessos" or "insufficient_crypto" or
                "insufficient_liquidity" or "quote_expired" or "busy" or "deposit_pending" or "hold_coins" or
                "character_changed" or "wallet_missing" or "self_transfer" or "no_bank" or "cash_pending" or
                "recovery_unavailable" or "wallet_locked" or "bad_credentials" or "password_length" or
                "login_wait" or "wallet_limit" or "rate_limited" or "secure_required" or "forbidden" or "limit" or "not_found" or "already_done" => ex.Message,
                "invalid_history" => "invalid_request",
                _ => "unavailable",
            };
            if (Valid())
            {
                if (code is "character_changed" or "wallet_locked")
                    access.Clear();
                if (code is "price_changed" or "insufficient_liquidity" || cmd.Action == "confirm")
                    _tradeTicker.Invalidate();
                ReplySite(device, session, cmd.Request, new { ok = false, error = code });
            }
        }
        finally
        {
            session.TradeBusy = false;
        }
    }
}
