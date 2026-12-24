using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;

namespace Content.Tests.Server;

public sealed partial class ExchangeBankTests
{
    private async Task<TerminalPaymentRequest> ReservedInvoice()
    {
        await using var db = new SqliteServerDbContext(_options);
        var payer = await ExchangeOperations.Read(db, _user, 0, 0);
        return new TerminalPaymentRequest(Guid.NewGuid(), _user, 0, payer.ProfileId,
            Guid.Empty, 0, 0, ExchangeOperations.ReservedHotel, "spessos", 500, "Staff", "Reserved", "service");
    }

    private async Task<TerminalPaymentResult> PayReserved(TerminalPaymentRequest request)
    {
        await using var db = new SqliteServerDbContext(_options);
        return await ExchangeOperations.PayTerminal(db, request);
    }

    private async Task<bool> ReservedCash(ReservedWithdrawal request, bool refund = false)
    {
        await using var db = new SqliteServerDbContext(_options);
        return await ExchangeOperations.ReservedCash(db, request, refund);
    }

    private async Task<long> ReservedBalance()
    {
        await using var db = new SqliteServerDbContext(_options);
        return await ExchangeOperations.ReadReservedBalance(db);
    }

    [Test]
    public async Task ReservedTreasuryPersistsCreditsAndDeduplicatesPaymentRetries()
    {
        Assert.That(await ReservedBalance(), Is.Zero);
        var first = await ReservedInvoice();
        var second = first with { Invoice = Guid.NewGuid(), Units = 250, Creator = "Manager" };
        await Task.WhenAll(Task.Run(() => PayReserved(first)), Task.Run(() => PayReserved(second)),
            Task.Run(() => PayReserved(first)));
        Assert.That(await ReservedBalance(), Is.EqualTo(750));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await PayReserved(first with { Units = 600 }))!.Message, Is.EqualTo("invoice_changed"));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await PayReserved(first with { Invoice = Guid.NewGuid(), Currency = "LC" }))!.Message, Is.EqualTo("invalid_invoice"));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await PayReserved(first with { Invoice = Guid.NewGuid(), Units = 800000 }))!.Message, Is.EqualTo("insufficient_funds"));
        Assert.That(await ReservedBalance(), Is.EqualTo(750));
        await using var read = new SqliteServerDbContext(_options);
        Assert.That((await ExchangeOperations.Read(read, _user, 0, 0)).Bank, Is.EqualTo(799250));
        Assert.That(await read.BankFinancialOperations.CountAsync(t => t.Kind == "terminal_payment"), Is.EqualTo(2));
    }

    [Test]
    public async Task ReservedTreasurySerializesWithdrawalsAndRefundsFailedDeliveryOnce()
    {
        var invoice = await ReservedInvoice();
        await PayReserved(invoice);
        var cash = new ReservedWithdrawal(Guid.NewGuid(), _user, 0, invoice.SenderProfile, 400);
        var debits = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => ReservedCash(cash))));
        Assert.That(debits.Count(x => x), Is.EqualTo(1));
        Assert.That(await ReservedBalance(), Is.EqualTo(100));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ReservedCash(cash with { Amount = 75 }))!.Message, Is.EqualTo("invoice_changed"));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ReservedCash(cash with { Operation = Guid.NewGuid() }))!.Message, Is.EqualTo("insufficient_funds"));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ReservedCash(cash with { Operation = Guid.NewGuid(), Profile = -1 }))!.Message, Is.EqualTo("character_changed"));
        foreach (var amount in new[] { -1, 0, 1000000001 })
        {
            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await ReservedCash(cash with { Amount = amount }))!.Message, Is.EqualTo("invalid_invoice"));
        }
        Assert.That(await ReservedBalance(), Is.EqualTo(100));
        var refunds = await Task.WhenAll(Task.Run(() => ReservedCash(cash, true)), Task.Run(() => ReservedCash(cash, true)));
        Assert.That(refunds.Count(x => x), Is.EqualTo(1));
        Assert.That(await ReservedCash(cash), Is.False);
        Assert.That(await ReservedCash(cash with { Operation = Guid.NewGuid() }, true), Is.False);
        Assert.That(await ReservedBalance(), Is.EqualTo(500));

        async Task<bool> CompetingDebit()
        {
            try { return await ReservedCash(cash with { Operation = Guid.NewGuid() }); }
            catch (InvalidOperationException e) when (e.Message == "insufficient_funds") { return false; }
        }
        var competing = await Task.WhenAll(Task.Run(CompetingDebit), Task.Run(CompetingDebit));
        Assert.That(competing.Count(x => x), Is.EqualTo(1));
        Assert.That(await ReservedBalance(), Is.EqualTo(100));
        await using var read = new SqliteServerDbContext(_options);
        Assert.That((await ExchangeOperations.Read(read, _user, 0, 0)).Bank, Is.EqualTo(799500));
    }
}
