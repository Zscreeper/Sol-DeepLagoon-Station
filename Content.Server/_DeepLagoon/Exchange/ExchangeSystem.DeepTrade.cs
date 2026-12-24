using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Server._NF.Bank;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Ghost;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Stacks;
using Robust.Server.Player;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Exchange;

internal sealed class DeepTradeSession
{
    internal string Address { get; set; } = "";
    internal Guid Version { get; set; }
    internal int Slot => Identity.Slot;
    internal int Profile => Identity.Profile;
    internal long Generation { get; private set; }
    internal DeepTradeIdentity Identity { get; set; }
    internal TimeSpan Until { get; set; }
    internal DeepTradeQuote? Quote { get; set; }

    internal void Clear()
    {
        Address = "";
        Version = Guid.Empty;
        Identity = default;
        Until = default;
        CancelQuote();
    }

    internal void CancelQuote()
    {
        Quote = null;
        Generation++;
    }
}

internal readonly record struct DeepTradeIdentity(ICommonSession Player, EntityUid Actor, EntityUid Device, int Slot, int Profile);

internal sealed record DeepTradeQuote(Guid Id, string Action, string Asset, long Units, long Amount, long Fee,
    string Address, string Character, bool Cash, TimeSpan Until, long Expires, Guid WalletVersion,
    ExchangeRecipient? Recipient = null, EntityUid Coin = default);

internal sealed record DeepTradeCommand(string Action, string Asset, long Units, string Address, string Token,
    string Password = "", string NewPassword = "")
{
    public override string ToString() => nameof(DeepTradeCommand);
}

internal sealed record DeepTradeResult(ExchangeResult? State, object? Confirmation = null, string Status = "");

public sealed partial class ExchangeSystem
{
    [Dependency] private IPlayerManager _exchangePlayers = default!;

    private readonly List<WeakReference<DeepTradeSession>> _deepTradeSessions = new();
    internal event Action<DeepTradeSession>? DeepTradeWalletRevoked;

    internal bool IsDeepTradeSessionCurrent(ICommonSession player, EntityUid device,
        DeepTradeSession access, Func<bool> valid) =>
        Enabled && access.Address.Length > 0 && access.Until > _timing.RealTime &&
        TryDeepTradeIdentity(player, device, valid, out var identity) && access.Identity == identity;

    internal async Task<DeepTradeResult> RunDeepTrade(ICommonSession player, EntityUid device,
        DeepTradeSession access, DeepTradeCommand cmd, Func<bool> valid)
    {
        if (!TryDeepTradeIdentity(player, device, valid, out var identity))
            throw new InvalidOperationException("character_changed");
        if (!Enabled)
            return new(null, Status: "disabled");

        var user = player.UserId.UserId;
        // A private read does not lock the PDA. The public market has a separate cache.
        var observing = cmd.Action == "wallet";
        var serial = !observing;
        if (serial && !_busy.Add(user))
            throw new InvalidOperationException("busy");
        try
        {
            if (access.Address.Length > 0 && (access.Identity != identity || access.Until <= _timing.RealTime))
                access.Clear();
            if (cmd.Action is not ("wallet" or "confirm"))
                access.CancelQuote();
            var generation = access.Generation;

            bool Current() => Enabled && access.Generation == generation &&
                TryDeepTradeIdentity(player, device, valid, out var live) && live == identity;
            void EnsureCurrent()
            {
                if (!Current())
                    throw new InvalidOperationException("character_changed");
            }

            async Task<ExchangeResult> Read(string address)
            {
                EnsureCurrent();
                var result = await _database.ReadExchangeAsync(player.UserId, identity.Slot, Now, walletAddress: address);
                EnsureCurrent();
                if (result.ProfileId != identity.Profile || result.Slot != identity.Slot)
                    throw new InvalidOperationException("character_changed");
                return result;
            }

            async Task<ExchangeResult> ReadOpen()
            {
                if (access.Address.Length == 0)
                    throw new InvalidOperationException("wallet_locked");
                var state = await Read(access.Address);
                if (state.Address != access.Address || state.WalletVersion != access.Version)
                {
                    access.Clear();
                    throw new InvalidOperationException("wallet_locked");
                }
                access.Until = _timing.RealTime + TimeSpan.FromMinutes(15);
                return state;
            }

            if (observing)
            {
                var state = await Read(access.Address);
                if (access.Address.Length == 0)
                    return new(RedactDeepTradeWallet(state));
                if (state.WalletVersion != access.Version || state.Address != access.Address)
                {
                    access.Clear();
                    return new(RedactDeepTradeWallet(state), Status: "wallet_locked");
                }
                access.Until = _timing.RealTime + TimeSpan.FromMinutes(15);
                return new(state);
            }

            if (_cashSales.ContainsKey(user))
                throw new InvalidOperationException("cash_pending");

            switch (cmd.Action)
            {
                case "login" or "create":
                    ThrottleWalletLogin(user);
                    var create = cmd.Action == "create";
                    var address = create ? "" : DeepTradeAddress(cmd.Address, "bad_credentials");
                    if (create)
                        await ReadOpen();
                    EnsureCurrent();
                    var opened = await _database.LoginExchangeWalletAsync(player.UserId, identity.Slot,
                        new(address, cmd.Password, identity.Profile, create));
                    EnsureCurrent();
                    var openedState = await Read(opened.Address);
                    if (openedState.WalletVersion != opened.Version || openedState.Address != opened.Address)
                        throw new InvalidOperationException("wallet_locked");
                    access.Identity = identity;
                    access.Address = opened.Address;
                    access.Version = opened.Version;
                    access.Until = _timing.RealTime + TimeSpan.FromMinutes(15);
                    TrackDeepTradeSession(access);
                    return new(openedState);
                case "change":
                    ThrottleWalletLogin(user);
                    var previous = await ReadOpen();
                    EnsureCurrent();
                    await _database.ChangeExchangePasswordAsync(player.UserId, identity.Slot,
                        new(previous.Address, identity.Profile, cmd.Password, cmd.NewPassword));
                    var canReply = Current();
                    RevokeWalletSessions(previous.Address);
                    if (!canReply)
                        return new(null, Status: "password_changed");
                    generation = access.Generation;
                    return new(RedactDeepTradeWallet(await Read("")), Status: "password_changed");
                case "buy" or "sell" or "transfer" or "deposit":
                    var quote = await QuoteDeepTrade(identity, cmd, ReadOpen, EnsureCurrent);
                    access.Quote = quote;
                    return new(null, new
                    {
                        token = quote.Id.ToString("N"), action = quote.Action, asset = quote.Asset, units = quote.Units,
                        amount = quote.Amount, fee = quote.Fee, address = quote.Address, character = quote.Character,
                        cash = quote.Cash, expires = quote.Expires,
                    });
                case "confirm":
                    if (access.Quote is not { } pending || !Guid.TryParseExact(cmd.Token, "N", out var token) ||
                        token != pending.Id)
                        throw new InvalidOperationException("quote_expired");
                    access.Quote = null;
                    if (pending.Until <= _timing.RealTime || pending.WalletVersion != access.Version)
                        throw new InvalidOperationException("quote_expired");
                    var current = await ReadOpen();
                    if (pending.Until <= _timing.RealTime)
                        throw new InvalidOperationException("quote_expired");
                    return await ConfirmDeepTrade(identity, pending, current, EnsureCurrent);
                default:
                    throw new InvalidOperationException("invalid_order");
            }
        }
        finally
        {
            if (serial)
                _busy.Remove(user);
        }
    }

    private bool TryDeepTradeIdentity(ICommonSession player, EntityUid device, Func<bool> valid, out DeepTradeIdentity identity)
    {
        identity = default;
        if (!valid() || !Exists(device) || EntityManager.IsQueuedForDeletion(device) ||
            player.AttachedEntity is not { } actor || !Exists(actor) || EntityManager.IsQueuedForDeletion(actor) ||
            HasComp<GhostComponent>(actor) || !TryComp<MobStateComponent>(actor, out var state) ||
            state.CurrentState != MobState.Alive || !_bank.TryGetCharacter(player, out _, out _, out var slot) ||
            !TryComp<BankCharacterComponent>(actor, out var character) || character.User != player.UserId.UserId ||
            character.Slot != slot || character.Profile <= 0)
            return false;
        identity = new(player, actor, device, slot, character.Profile);
        return true;
    }

    private static ExchangeResult RedactDeepTradeWallet(ExchangeResult state) => state with
    {
        Bank = 0, Address = "", WalletCharacter = "", WalletVersion = Guid.Empty, Wallet = new(), Withdrawals = [],
        NeedsPassword = state.Wallets.FirstOrDefault()?.NeedsPassword ?? false,
    };

    private static string DeepTradeAddress(string input, string error)
    {
        var address = input.Trim().ToUpperInvariant();
        if (address.Length is < 1 or > 6 || address.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new InvalidOperationException(error);
        return address;
    }

    private async Task<DeepTradeQuote> QuoteDeepTrade(DeepTradeIdentity identity, DeepTradeCommand cmd,
        Func<Task<ExchangeResult>> read, Action ensureCurrent)
    {
        if (cmd.Action == "deposit")
        {
            if (cmd.Asset.Length > 0 && !ExchangeMarket.Assets.Any(a => a.Id == cmd.Asset))
                throw new InvalidOperationException("invalid_order");
        }
        else if (cmd.Units is < 1 or > ExchangeMarket.MaxOrderUnits ||
                 !ExchangeMarket.Assets.Any(a => a.Id == cmd.Asset))
            throw new InvalidOperationException("invalid_order");

        var state = await read();
        ensureCurrent();
        var asset = cmd.Asset;
        var units = cmd.Units;
        var address = state.Address;
        var character = state.WalletCharacter;
        var cash = false;
        long fee = 0, amount = 0;
        var coin = EntityUid.Invalid;
        ExchangeRecipient? recipient = null;
        switch (cmd.Action)
        {
            case "deposit":
                if (_deposits.Values.Any(job => job.Session.UserId == identity.Player.UserId))
                    throw new InvalidOperationException("deposit_pending");
                coin = _hands.EnumerateHeld(identity.Actor).FirstOrDefault(candidate =>
                    ExchangeMarket.Assets.Any(a => (asset.Length == 0 || a.Id == asset) &&
                        a.CoinPrototype == MetaData(candidate).EntityPrototype?.ID));
                var held = GetExchangeCoin(identity.Actor, coin);
                asset = held.Asset;
                units = held.Units;
                break;
            case "transfer":
                recipient = await _database.FindExchangeRecipientAsync(DeepTradeAddress(cmd.Address, "wallet_missing"));
                ensureCurrent();
                address = recipient.Address;
                character = recipient.Character;
                if (address == state.Address)
                    throw new InvalidOperationException("self_transfer");
                if (state.Wallet.GetValueOrDefault(asset) < units)
                    throw new InvalidOperationException("insufficient_crypto");
                break;
            case "buy":
                if (!HasComp<BankAccountComponent>(identity.Actor))
                    throw new InvalidOperationException("no_bank");
                var buy = state.Market.Quote(asset, units);
                amount = buy.BuyCost;
                fee = buy.BuyFee;
                if (amount <= 0)
                    throw new InvalidOperationException("insufficient_liquidity");
                if (state.Bank < amount)
                    throw new InvalidOperationException("insufficient_spessos");
                if (_bank.TryGetCharacter(identity.Player, out _, out var payer, out _))
                    character = payer.Name;
                break;
            case "sell":
                var sell = state.Market.Quote(asset, units);
                amount = sell.SellProceeds;
                fee = sell.SellFee;
                cash = !HasComp<BankAccountComponent>(identity.Actor);
                if (state.Wallet.GetValueOrDefault(asset) < units)
                    throw new InvalidOperationException("insufficient_crypto");
                if (!sell.CanSell || amount <= 0)
                    throw new InvalidOperationException("insufficient_liquidity");
                if (cash && amount > int.MaxValue)
                    throw new InvalidOperationException("invalid_order");
                if (_bank.TryGetCharacter(identity.Player, out _, out var payee, out _))
                    character = payee.Name;
                break;
        }

        return new(Guid.NewGuid(), cmd.Action, asset, units, amount, fee, address, character, cash,
            _timing.RealTime + TimeSpan.FromSeconds(30), Now + 30_000, state.WalletVersion, recipient, coin);
    }

    private async Task<DeepTradeResult> ConfirmDeepTrade(DeepTradeIdentity identity, DeepTradeQuote quote,
        ExchangeResult wallet, Action ensureCurrent)
    {
        var (player, actor, device, slot, profile) = identity;
        ensureCurrent();
        switch (quote.Action)
        {
            case "deposit":
                var coin = GetExchangeCoin(actor, quote.Coin);
                if (coin.Asset != quote.Asset || coin.Units != quote.Units)
                    throw new InvalidOperationException("hold_coins");
                var job = StageExchangeDeposit(quote.Id, player, device, slot, profile, quote.Asset, quote.Units,
                    quote.Coin, wallet.Address, wallet.WalletVersion, false);
                var (deposit, depositStatus) = await ProcessDeposit(job);
                ensureCurrent();
                if (deposit == null && depositStatus != "deposit_pending")
                    throw new InvalidOperationException(depositStatus);
                return new(deposit, Status: depositStatus);
            case "transfer":
                var recipient = quote.Recipient ?? throw new InvalidOperationException("quote_expired");
                var transfer = await _database.TransferExchangeAsync(player.UserId,
                    new(quote.Id, slot, profile, recipient.Address, recipient.ProfileId, quote.Asset, quote.Units,
                        wallet.Address, wallet.WalletVersion), Now);
                LogTransfer(transfer.Transfer, device, "DeepTrade");
                ensureCurrent();
                return new(transfer, Status: "transferred");
        }

        var buy = quote.Action == "buy";
        var hasBank = HasComp<BankAccountComponent>(actor);
        if (buy && !hasBank)
            throw new InvalidOperationException("no_bank");
        if (quote.Cash == hasBank)
            throw new InvalidOperationException("quote_expired");
        if (!_bank.BeginExchangePayment(player.UserId))
            throw new InvalidOperationException("busy");
        try
        {
            if (quote.Cash)
            {
                var proceeds = wallet.Market.Quote(quote.Asset, quote.Units).SellProceeds;
                if (proceeds < quote.Amount)
                    throw new InvalidOperationException("price_changed");
                var cashQuote = new Quote(quote.Id, device, slot, profile, quote.Asset, quote.Units, 0,
                    proceeds, 24, quote.Until, wallet.Address, wallet.WalletVersion);
                var (state, status) = await BeginCashSale(player, device, cashQuote, false);
                ensureCurrent();
                if (state == null && status != "cash_pending")
                    throw new InvalidOperationException(status);
                return new(state, Status: status);
            }
            var result = await _database.TradeExchangeAsync(player.UserId, new(quote.Id, slot, quote.Asset,
                quote.Units, buy, quote.Amount, profile, WalletAddress: wallet.Address, WalletVersion: wallet.WalletVersion), Now);
            // Delivery of the bank update is tied to the committed payment, even if the browser closed meanwhile.
            await _bank.PublishExchangeBalance(player.UserId, slot);
            ensureCurrent();
            if (result.Applied)
                PurchaseSound(device);
            return new(result);
        }
        finally
        {
            _bank.EndExchangePayment(player.UserId);
        }
    }

    private (string Asset, long Units) GetExchangeCoin(EntityUid actor, EntityUid coin)
    {
        if (!Exists(coin) || !_hands.EnumerateHeld(actor).Contains(coin) ||
            !TryComp<StackComponent>(coin, out var stack) || stack.Count <= 0)
            throw new InvalidOperationException("hold_coins");
        var asset = ExchangeMarket.Assets.FirstOrDefault(a => a.CoinPrototype == MetaData(coin).EntityPrototype?.ID)
            ?? throw new InvalidOperationException("hold_coins");
        if (stack.StackTypeId.Id != asset.CoinPrototype)
            throw new InvalidOperationException("hold_coins");
        var units = checked((long)stack.Count * ExchangeMarket.PhysicalCoinUnits);
        if (units > 1_000_000_000)
            throw new InvalidOperationException("busy");
        return (asset.Id, units);
    }

    private void ThrottleWalletLogin(Guid user)
    {
        if (_loginAllowed.GetValueOrDefault(user) > _timing.RealTime)
            throw new InvalidOperationException("login_wait");
        _loginAllowed[user] = _timing.RealTime + TimeSpan.FromSeconds(2);
    }

    private void TrackDeepTradeSession(DeepTradeSession access)
    {
        if (!_deepTradeSessions.Any(reference => reference.TryGetTarget(out var existing) && existing == access))
            _deepTradeSessions.Add(new(access));
    }

    private bool TryGetExchangeDeliveryBody(NetUserId user, int slot, int profile, out EntityUid actor)
    {
        actor = default;
        if (!_exchangePlayers.TryGetSessionById(user, out var session) || session.AttachedEntity is not { } current ||
            !Exists(current) || EntityManager.IsQueuedForDeletion(current) || !_bank.IsCharacter(session, slot) ||
            !TryComp<BankCharacterComponent>(current, out var bank) || bank.User != user.UserId || bank.Profile != profile)
            return false;
        actor = current;
        return true;
    }

    private void RevokeWalletSessions(string address, Guid skipPdaNotification = default)
    {
        foreach (var (user, access) in _walletSessions.Where(p => p.Value.Address == address).ToArray())
        {
            _walletSessions.Remove(user);
            _quotes.Remove(user, out var display);
            _transfers.Remove(user);
            if (user != skipPdaNotification && display != null &&
                _exchangePlayers.TryGetSessionById(new NetUserId(user), out var session) && CanUse(session, access.Pda))
                _ = PublishRevokedPda(session, access, display);
        }

        var revoked = new List<DeepTradeSession>();
        foreach (var reference in _deepTradeSessions)
        {
            if (!reference.TryGetTarget(out var browser) || browser.Address != address)
                continue;
            browser.Clear();
            revoked.Add(browser);
        }
        foreach (var browser in revoked)
            DeepTradeWalletRevoked?.Invoke(browser);
    }

    private async Task PublishRevokedPda(ICommonSession player, WalletSession revoked, Quote display)
    {
        try
        {
            var state = await _database.ReadExchangeAsync(player.UserId, revoked.Slot, Now);
            if (_walletSessions.ContainsKey(player.UserId.UserId) || !CanUse(player, revoked.Pda) ||
                state.ProfileId != revoked.Profile ||
                !TryGetExchangeDeliveryBody(player.UserId, revoked.Slot, revoked.Profile, out var actor) ||
                player.AttachedEntity != actor)
                return;
            Publish(player, revoked.Pda, state, display.Asset, display.Units, display.Period, "wallet_locked");
        }
        catch (Exception e)
        {
            Log.Warning($"Exchange wallet revocation refresh failed ({Content.Server._DeepLagoon.Diagnostics.ExceptionDiagnostics.Describe(e)}).");
        }
    }
}
