using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._DeepLagoon.PaymentTerminal;
using Content.Server._NF.Bank;
using Content.Server.Database;
using Content.Server.Mind;
using Content.Server.Preferences.Managers;
using Content.Shared._DeepLagoon.PaymentTerminal;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Stacks;
using Content.Shared.Stunnable;
using Robust.Shared.Asynchronous;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ReservedPaymentTerminalTests
{
    [Test]
    public async Task StaffCollectsForHotelOnlyManagerCanWithdrawOnceIntoFreeHand()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var e = server.EntMan;
        var world = await pair.CreateTestMap();
        var owner = pair.Player!;
        var guest = await server.AddDummySession("hotel_guest");
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        await PoolManager.WaitUntil(server, () => prefs.TryGetCachedPreferences(guest.UserId, out _));
        var db = server.ResolveDependency<IServerDbManager>();
        var tasks = server.ResolveDependency<ITaskManager>();
        T Finish<T>(Task<T> task) { tasks.BlockWaitOnTask(task); return task.GetAwaiter().GetResult(); }
        EntityUid manager = default, customer = default, employeeId = default, guestId = default;
        EntityUid staff = default, executive = default;
        PaymentTerminalComponent receivables = null!, treasury = null!;
        Guid request = default;
        long before = 0;
        void Swipe(EntityUid terminal, EntityUid actor, EntityUid card)
            => e.EventBus.RaiseLocalEvent(terminal, new InteractUsingEvent(actor, card, terminal, world.GridCoords));
        void Act(EntityUid terminal, EntityUid actor, string operation, Guid id = default, string amount = "40", string currency = "spessos")
            => e.EventBus.RaiseLocalEvent(terminal, new PaymentTerminalAction(operation, id, amount, currency)
                { Actor = actor, UiKey = PaymentTerminalUiKey.Key });

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(RecoveryCVars.Enabled, false);
            var minds = e.System<MindSystem>();
            var roles = e.System<SharedRoleSystem>();
            var bank = e.System<BankSystem>();
            var hands = e.System<SharedHandsSystem>();
            manager = e.SpawnAttachedTo("MobHuman", world.GridCoords);
            customer = e.SpawnAttachedTo("MobHuman", world.GridCoords);
            var mind = minds.GetOrCreateMind(owner.UserId);
            minds.TransferTo(mind.Owner, manager);
            foreach (var (body, session) in new[] { (manager, owner), (customer, guest) })
            {
                var slot = prefs.GetPreferences(session.UserId).SelectedCharacterIndex;
                var account = Finish(db.ReadTerminalBankBalanceAsync(session.UserId.UserId, slot))!;
                var identity = e.EnsureComponent<BankCharacterComponent>(body);
                identity.User = session.UserId.UserId;
                identity.Profile = account.Profile;
                identity.Slot = slot;
                server.PlayerMan.SetAttachedEntity(session, body);
                bank.SetConfirmedBankBalance(body, account.Balance);
            }
            Assert.That(bank.TryGetCharacter(owner, out _, out var character, out _), Is.True);
            employeeId = e.SpawnAttachedTo("ContractorIDCard", world.GridCoords);
            guestId = e.SpawnAttachedTo("ContractorIDCard", world.GridCoords);
            var access = e.GetComponent<AccessComponent>(employeeId);
            var ids = e.System<SharedIdCardSystem>();
            ids.TryChangeFullName(employeeId, character!.Name);
            access.Tags.Add("DLReservedStaff");
            access.Tags.Add("DLReservedManagement");
            Assert.That(hands.TryPickup(manager, employeeId), Is.True);
            staff = e.SpawnAttachedTo("PaymentTerminalReserved", world.GridCoords);
            executive = e.SpawnAttachedTo("PaymentTerminalReservedManager", world.GridCoords);
            receivables = e.GetComponent<PaymentTerminalComponent>(staff);
            treasury = e.GetComponent<PaymentTerminalComponent>(executive);
            before = Finish(db.ReadReservedBalanceAsync());
            Swipe(staff, customer, guestId);
            Act(staff, customer, "create");
            Assert.That(receivables.Owner, Is.EqualTo(Guid.Empty));
            Assert.That(receivables.Invoice, Is.Null);
            Swipe(staff, manager, employeeId);
            Swipe(executive, manager, employeeId);
            foreach (var job in new[] { "DLReservedGuard", "DLReservedWorker", "DLReservedDoctor" })
            {
                roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: job);
                Act(staff, manager, "create");
                Assert.That(receivables.Invoice, Is.Not.Null, job);
                Act(staff, manager, "cancel", receivables.Invoice!.Id);
                Act(executive, manager, "refresh");
                Assert.That(treasury.WithdrawalTokens, Is.Empty, job);
                roles.MindRemoveRole<JobRoleComponent>(mind.Owner);
            }
            roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: "DLReservedManager");
            ids.TryChangeFullName(employeeId, "Wrong Owner");
            Act(executive, manager, "create");
            Assert.That(treasury.Invoice, Is.Null);
            ids.TryChangeFullName(employeeId, character.Name);
            access.Tags.Remove("DLReservedManagement");
            Act(executive, manager, "refresh");
            Assert.That(treasury.WithdrawalTokens, Is.Empty);
            access.Tags.Add("DLReservedManagement");
            Act(executive, manager, "create", currency: "LC");
            Assert.That(treasury.Invoice, Is.Null);
            Act(executive, manager, "create");
            Assert.That(treasury.Invoice, Is.Not.Null);
            Act(executive, manager, "cancel", treasury.Invoice!.Id);
            Act(staff, manager, "create");
            Assert.That(receivables.WithdrawalTokens, Is.Empty);
            Swipe(staff, customer, guestId);
            Act(staff, customer, "pay", receivables.Invoice!.Id);
        });

        await PoolManager.WaitUntil(server, () => !receivables.Busy, 3600);
        await server.WaitAssertion(() =>
        {
            Assert.That(receivables.Status, Is.EqualTo("paid"));
            Assert.That(Finish(db.ReadReservedBalanceAsync()), Is.EqualTo(before + 40));
            Swipe(executive, customer, guestId);
            Act(executive, manager, "refresh");
            Assert.That(treasury.WithdrawalTokens.ContainsKey(customer), Is.False);
            request = treasury.WithdrawalTokens[manager];
            Act(executive, customer, "withdraw", request, "25");
            Act(staff, manager, "withdraw", request, "25");
            Assert.That(treasury.WithdrawalTokens[manager], Is.EqualTo(request));
            var hands = e.System<SharedHandsSystem>();
            var blocker = e.SpawnAttachedTo("Paper", world.GridCoords);
            Assert.That(hands.TryPickupAnyHand(manager, blocker), Is.True);
            Act(executive, manager, "withdraw", request, "25");
            Assert.That(treasury.Busy, Is.False);
            Assert.That(Finish(db.ReadReservedBalanceAsync()), Is.EqualTo(before + 40));
            Assert.That(hands.TryDrop(manager, blocker), Is.True);
            Act(executive, manager, "withdraw", treasury.WithdrawalTokens[manager], "-5");
            Assert.That(treasury.Busy, Is.False);
            // Pickup can fail even with a free hand. The terminal must reverse that debit before it unlocks.
            e.EnsureComponent<StunnedComponent>(manager);
            Act(executive, manager, "withdraw", treasury.WithdrawalTokens[manager], "25");
        });
        await PoolManager.WaitUntil(server, () => !treasury.Busy, 3600);
        await server.WaitAssertion(() =>
        {
            e.RemoveComponent<StunnedComponent>(manager);
            Assert.That(Finish(db.ReadReservedBalanceAsync()), Is.EqualTo(before + 40));
            Assert.That(e.System<SharedHandsSystem>().EnumerateHeld(manager), Is.EquivalentTo(new[] { employeeId }));
            Swipe(executive, manager, employeeId);
            request = treasury.WithdrawalTokens[manager];
            Act(executive, manager, "withdraw", request, "25");
            Act(executive, manager, "withdraw", request, "25");
        });
        await PoolManager.WaitUntil(server, () => !treasury.Busy, 3600);
        await server.WaitAssertion(() =>
        {
            Assert.That(Finish(db.ReadReservedBalanceAsync()), Is.EqualTo(before + 15));
            var cash = e.System<SharedHandsSystem>().EnumerateHeld(manager).Single(x => x != employeeId);
            Assert.That(e.GetComponent<StackComponent>(cash).Count, Is.EqualTo(25));
            Assert.That(e.GetComponent<MetaDataComponent>(cash).EntityPrototype!.ID, Is.EqualTo("SpaceCash"));
            Assert.That(e.System<SharedHandsSystem>().TryDrop(manager, cash), Is.True);
            Act(executive, manager, "withdraw", request, "10");
            Assert.That(treasury.Busy, Is.False);
            Assert.That(Finish(db.ReadReservedBalanceAsync()), Is.EqualTo(before + 15));
        });
        await pair.CleanReturnAsync();
    }
}
