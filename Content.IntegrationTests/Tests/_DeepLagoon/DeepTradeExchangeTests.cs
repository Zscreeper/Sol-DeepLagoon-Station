using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._DeepLagoon.Exchange;
using Content.Server._NF.Bank;
using Content.Server.CartridgeLoader;
using Content.Server.Database;
using Content.Server.Preferences.Managers;
using Content.Shared._DeepLagoon.Exchange;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.PDA;
using Content.Shared.Stacks;
using Robust.Shared.Asynchronous;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class DeepTradeExchangeTests
{
    private static DeepTradeCommand Cmd(string action, string asset = "", long units = 0, string address = "",
        string token = "", string password = "", string replacement = "") =>
        new(action, asset, units, address, token, password, replacement);

    private static string Token(DeepTradeResult result) =>
        JsonSerializer.SerializeToElement(result.Confirmation).GetProperty("token").GetString()!;

    private static T Complete<T>(ITaskManager tasks, Task<T> operation)
    {
        tasks.BlockWaitOnTask(operation);
        return operation.GetAwaiter().GetResult();
    }

    [Test]
    public async Task BrowserConfirmsAnOfferOnceAndRejectsAnAlteredCoinStack()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var player = pair.Player!;
        var preferences = server.ResolveDependency<IServerPreferencesManager>();
        var tasks = server.ResolveDependency<ITaskManager>();
        var database = server.ResolveDependency<IServerDbManager>();
        var exchange = entities.System<ExchangeSystem>();
        var first = new DeepTradeSession();
        var second = new DeepTradeSession();
        EntityUid actor = default, device = default, otherDevice = default, coin = default;
        ExchangeResult initial = null!;

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(ExchangeCVars.Enabled, true);
            server.CfgMan.SetCVar(RecoveryCVars.Enabled, true);
            server.CfgMan.SetCVar(RecoveryCVars.Scope, "deeptrade-test-" + Guid.NewGuid().ToString("N"));
        });
        await PoolManager.WaitUntil(server, () => entities.System<CrashRecoverySystem>().Ready, 3600);
        await server.WaitAssertion(() =>
        {
            actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(player, actor);
            var slot = preferences.GetPreferences(player.UserId).SelectedCharacterIndex;
            initial = Complete(tasks, database.ReadExchangeAsync(player.UserId, slot, 1));
            entities.EnsureComponent<BankAccountComponent>(actor);
            entities.System<BankSystem>().SetConfirmedBankBalance(actor, initial.Bank);
            entities.System<CrashRecoverySystem>().RegisterBody(actor, player.UserId.UserId, initial.ProfileId, slot);
            device = entities.SpawnAttachedTo(null, map.GridCoords);
            otherDevice = entities.SpawnAttachedTo(null, map.GridCoords);
        });

        async Task<DeepTradeResult> Run(DeepTradeSession access, DeepTradeCommand command, EntityUid target)
        {
            Task<DeepTradeResult> pending = null!;
            await server.WaitAssertion(() => pending = exchange.RunDeepTrade(player, target, access, command, () => true));
            await PoolManager.WaitUntil(server, () => pending.IsCompleted);
            return await pending;
        }

        var locked = (await Run(first, Cmd("wallet"), device)).State!;
        Assert.That(locked.Wallet, Is.Empty);
        Assert.That(locked.WalletVersion, Is.EqualTo(Guid.Empty));
        Assert.That(locked.Bank, Is.Zero);
        Assert.That(locked.Wallets.Single().Address, Is.EqualTo(initial.Address));

        const string password = "browser-fixture-wallet";
        await Run(first, Cmd("login", address: initial.Address, password: password), device);
        var quote = Token(await Run(first, Cmd("buy", "contrib", 1000), device));
        var unchanged = (await Run(first, Cmd("wallet"), device)).State!;
        Assert.That(unchanged.Bank, Is.EqualTo(initial.Bank));
        Assert.That(unchanged.Wallet.GetValueOrDefault("contrib"), Is.Zero);

        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Run(second, Cmd("confirm", token: quote), otherDevice))!.Message, Is.EqualTo("quote_expired"));
        var purchased = await Run(first, Cmd("confirm", token: quote), device);
        Assert.That(purchased.State!.Bank, Is.LessThan(initial.Bank));
        Assert.That(purchased.State.Wallet["contrib"], Is.EqualTo(1000));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Run(first, Cmd("confirm", token: quote), device))!.Message, Is.EqualTo("quote_expired"));

        await server.WaitAssertion(() =>
        {
            coin = entities.SpawnAttachedTo("BitcoinContribcoin", map.GridCoords);
            entities.System<Content.Server.Stack.StackSystem>().SetCount(coin, 2);
            Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(actor, coin), Is.True);
        });
        var deposit = Token(await Run(first, Cmd("deposit", "contrib"), device));
        await server.WaitAssertion(() => entities.System<Content.Server.Stack.StackSystem>().SetCount(coin, 3));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Run(first, Cmd("confirm", token: deposit), device))!.Message, Is.EqualTo("hold_coins"));
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<StackComponent>(coin).Count, Is.EqualTo(3));
            Assert.That(entities.System<SharedHandsSystem>().EnumerateHeld(actor), Does.Contain(coin));
        });

        deposit = Token(await Run(first, Cmd("deposit", "contrib"), device));
        var deposited = await Run(first, Cmd("confirm", token: deposit), device);
        Assert.That(deposited.State!.Wallet["contrib"], Is.EqualTo(1000 + 3 * ExchangeMarket.PhysicalCoinUnits));
        Assert.That(deposited.Status, Is.EqualTo("deposited"));
        await server.WaitAssertion(() => Assert.That(entities.EntityExists(coin), Is.False));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Run(first, Cmd("confirm", token: deposit), device))!.Message, Is.EqualTo("quote_expired"));

        quote = Token(await Run(first, Cmd("buy", "contrib", 100), device));
        await server.WaitAssertion(first.CancelQuote);
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Run(first, Cmd("confirm", token: quote), device))!.Message, Is.EqualTo("quote_expired"));
        var timeBeforeQuote = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var expiring = await Run(first, Cmd("buy", "contrib", 100), device);
        var timeAfterQuote = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.That(JsonSerializer.SerializeToElement(expiring.Confirmation).GetProperty("expires").GetInt64(),
            Is.InRange(timeBeforeQuote + 30_000, timeAfterQuote + 30_000));
        await server.WaitAssertion(() =>
        {
            var timing = server.ResolveDependency<IGameTiming>();
            first.Quote = first.Quote! with { Until = timing.RealTime };
        });
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Run(first, Cmd("confirm", token: Token(expiring)), device))!.Message, Is.EqualTo("quote_expired"));
        Assert.That(first.Address, Is.EqualTo(initial.Address), "Only the quote expires.");

        await server.WaitAssertion(() => entities.RemoveComponent<BankAccountComponent>(actor));
        var sale = await Run(first, Cmd("sell", "contrib", 100), device);
        var terms = JsonSerializer.SerializeToElement(sale.Confirmation);
        Assert.That(terms.GetProperty("cash").GetBoolean(), Is.True);
        var paid = await Run(first, Cmd("confirm", token: Token(sale)), device);
        Assert.That(paid.Status, Is.EqualTo("cash_paid"));
        Assert.That(paid.State!.Bank, Is.EqualTo(purchased.State.Bank));
        Assert.That(paid.State.Wallet["contrib"], Is.EqualTo(deposited.State.Wallet["contrib"] - 100));
        await server.WaitAssertion(() =>
        {
            var cash = entities.System<SharedHandsSystem>().EnumerateHeld(actor).Single();
            Assert.That(entities.GetComponent<StackComponent>(cash).Count, Is.EqualTo(terms.GetProperty("amount").GetInt64()));
        });
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Run(first, Cmd("confirm", token: Token(sale)), device))!.Message, Is.EqualTo("quote_expired"));
        await server.WaitAssertion(() =>
        {
            first.Clear();
            server.PlayerMan.SetAttachedEntity(player, null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChangingPasswordThroughEitherSurfaceClosesEveryWalletSession()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var player = pair.Player!;
        var preferences = server.ResolveDependency<IServerPreferencesManager>();
        var tasks = server.ResolveDependency<ITaskManager>();
        var database = server.ResolveDependency<IServerDbManager>();
        var exchange = entities.System<ExchangeSystem>();
        var first = new DeepTradeSession();
        var second = new DeepTradeSession();
        var revoked = new HashSet<DeepTradeSession>();
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        IDictionary Limit(string field) => (IDictionary)typeof(ExchangeSystem).GetField(field, privateInstance)!.GetValue(exchange)!;
        bool Busy() => ((HashSet<Guid>)typeof(ExchangeSystem).GetField("_busy", privateInstance)!.GetValue(exchange)!).Count > 0;
        EntityUid pda = default, pc = default, otherPc = default;
        ExchangeResult initial = null!;

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(ExchangeCVars.Enabled, true);
            var actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(player, actor);
            var slot = preferences.GetPreferences(player.UserId).SelectedCharacterIndex;
            initial = Complete(tasks, database.ReadExchangeAsync(player.UserId, slot, 1));
            pc = entities.SpawnAttachedTo(null, map.GridCoords);
            otherPc = entities.SpawnAttachedTo(null, map.GridCoords);
            pda = entities.SpawnAttachedTo("ContractorPDA", new EntityCoordinates(actor, Vector2.Zero));
            var loader = entities.System<CartridgeLoaderSystem>();
            Assert.That(loader.TryGetProgram<ExchangeCartridgeComponent>(pda, out var program, installedOnly: true), Is.True);
            loader.ActivateProgram(pda, program!.Value);
            entities.System<SharedUserInterfaceSystem>().OpenUi(pda, PdaUiKey.Key, actor);
            exchange.DeepTradeWalletRevoked += access => revoked.Add(access);
        });

        async Task<DeepTradeResult> Browser(DeepTradeSession access, EntityUid device, DeepTradeCommand command)
        {
            Task<DeepTradeResult> pending = null!;
            await server.WaitAssertion(() =>
            {
                Limit("_loginAllowed").Clear();
                pending = exchange.RunDeepTrade(player, device, access, command, () => true);
            });
            await PoolManager.WaitUntil(server, () => pending.IsCompleted);
            return await pending;
        }

        async Task Pda(ExchangeAction action, string password, string replacement = "")
        {
            await server.WaitAssertion(() =>
            {
                Limit("_loginAllowed").Clear();
                Limit("_nextMutation").Clear();
                typeof(ExchangeSystem).GetMethod("OnRequest", privateInstance)!.Invoke(exchange,
                    [new ExchangeRequest(entities.GetNetEntity(pda), action, "contrib", 100,
                        recipient: initial.Address, password: password, newPassword: replacement), new EntitySessionEventArgs(player)]);
            });
            await PoolManager.WaitUntil(server, () => !Busy());
        }

        const string original = "first-fixture-password";
        const string fromBrowser = "browser-fixture-password";
        const string fromPda = "pda-fixture-password";
        await Browser(first, pc, Cmd("login", address: initial.Address, password: original));
        await Browser(second, otherPc, Cmd("login", address: initial.Address, password: original));
        await Pda(ExchangeAction.Login, original);
        await server.WaitAssertion(() => Assert.That(exchange.TryGetAuthenticatedWallet(player, out _), Is.True));
        var change = await Browser(first, pc, Cmd("change", password: original, replacement: fromBrowser));
        Assert.That(change.Status, Is.EqualTo("password_changed"));
        Assert.That(change.State!.Wallet, Is.Empty);
        Assert.That(first.Address, Is.Empty);
        Assert.That(second.Address, Is.Empty);
        Assert.That(revoked, Is.EquivalentTo(new[] { first, second }));
        await server.WaitAssertion(() => Assert.That(exchange.TryGetAuthenticatedWallet(player, out _), Is.False));

        await Browser(first, pc, Cmd("login", address: initial.Address, password: fromBrowser));
        await Pda(ExchangeAction.Login, fromBrowser);
        await server.WaitAssertion(() => revoked.Clear());
        await Pda(ExchangeAction.ChangePassword, fromBrowser, fromPda);
        Assert.That(first.Address, Is.Empty);
        Assert.That(revoked, Does.Contain(first));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Browser(first, pc, Cmd("login", address: initial.Address, password: fromBrowser)))!.Message,
            Is.EqualTo("bad_credentials"));
        await Browser(first, pc, Cmd("login", address: initial.Address, password: fromPda));
        Assert.That(first.Profile, Is.EqualTo(initial.ProfileId));

        await server.WaitAssertion(() => server.PlayerMan.SetAttachedEntity(player, null));
        await pair.CleanReturnAsync();
    }
}
