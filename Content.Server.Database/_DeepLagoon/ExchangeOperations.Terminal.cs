using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

public sealed record TerminalPaymentRequest(Guid Invoice, Guid Sender, int SenderSlot, int SenderProfile,
    Guid Recipient, int RecipientSlot, int RecipientProfile, string Organization, string Currency, long Units,
    string Creator, string RecipientName, string Purpose, string SenderAddress = "", Guid? WalletVersion = null,
    string RecipientAddress = "", Guid BudgetEpoch = default);
public sealed record TerminalPaymentResult(TerminalPaymentRequest Request, long SenderBalance,
    long RecipientBalance, string PayerName, DateTime At)
{
    // Only the call that committed a transfer receives this. Never replay it from a receipt.
    [System.Text.Json.Serialization.JsonIgnore]
    public CommittedExchangeTransfer? Transfer { get; init; }
}

public static partial class ExchangeOperations
{
    /// <summary>The invoice receipt and both sides of a personal payment commit in the same transaction.</summary>
    public static async Task<TerminalPaymentResult> PayTerminal(ServerDbContext db, TerminalPaymentRequest request,
        CancellationToken cancel = default)
    {
        if (request.Invoice == Guid.Empty || request.Sender == Guid.Empty || request.Units is < 1 or > 1000000000 ||
            request.Currency is not ("spessos" or "LC" or "contrib" or "ideas" or "goida") ||
            request.Organization.Length > 0 && (request.Currency != "spessos" ||
                request.Organization is not ("Frontier" or "Nfsd" or "Medical" or "Mieyo" or "BlackMarket" or ReservedHotel)))
            throw new InvalidOperationException("invalid_invoice");

        await using var tx = await db.Database.BeginTransactionAsync(cancel);
        // Same lock order as exchange operations; also serializes two different payers of one invoice.
        await LockMarket(db, cancel);
        foreach (var user in new[] { request.Sender, request.Recipient }.Where(u => u != Guid.Empty).Distinct().OrderBy(u => u))
            await AccountCurrencyOperations.LockAccount(db, user, cancel);
        var key = "terminal:payment:" + request.Invoice.ToString("N");
        var previous = await db.LagoonEconomyRecords.SingleOrDefaultAsync(r => r.Id == key, cancel);
        if (previous != null)
        {
            var paid = JsonSerializer.Deserialize<TerminalPaymentResult>(previous.Data)!;
            var expected = paid.Request;
            // A second customer cannot pay an already paid invoice, even with a different currency wallet.
            if (expected.Recipient != request.Recipient || expected.RecipientSlot != request.RecipientSlot ||
                expected.RecipientProfile != request.RecipientProfile || expected.Organization != request.Organization ||
                expected.Currency != request.Currency || expected.Units != request.Units ||
                expected.RecipientAddress != request.RecipientAddress || expected.Purpose != request.Purpose)
                throw new InvalidOperationException("invoice_changed");
            return paid;
        }

        var from = await db.Profile.SingleOrDefaultAsync(p => p.Preference.UserId == request.Sender && p.Slot == request.SenderSlot, cancel);
        if (from?.Id != request.SenderProfile) throw new InvalidOperationException("character_changed");
        Profile? to = null;
        if (request.Organization.Length == 0)
        {
            if (request.Recipient == Guid.Empty || request.Recipient == request.Sender)
                throw new InvalidOperationException("self_transfer");
            to = await db.Profile.SingleOrDefaultAsync(p => p.Preference.UserId == request.Recipient && p.Slot == request.RecipientSlot, cancel);
            if (to?.Id != request.RecipientProfile) throw new InvalidOperationException("recipient_changed");
        }

        CommittedExchangeTransfer? transfer = null;
        long senderBalance, recipientBalance = 0;
        if (request.Currency == "spessos")
        {
            if (from.BankBalance < request.Units) throw new InvalidOperationException("insufficient_funds");
            from.BankBalance -= request.Units;
            senderBalance = from.BankBalance;
            if (to != null) recipientBalance = to.BankBalance = checked(to.BankBalance + request.Units);
            if (request.Organization == ReservedHotel)
                recipientBalance = await ChangeReservedBalance(db, request.Units, cancel);
            BankFinancialOperation.Record(db, request.Sender, from, request.Units, "terminal_payment",
                recipientId: to == null ? null : request.Recipient, recipient: to);
        }
        else if (request.Currency == "LC")
        {
            var sender = await db.Preference.SingleAsync(p => p.UserId == request.Sender, cancel);
            var recipient = await db.Preference.SingleAsync(p => p.UserId == request.Recipient, cancel);
            if (sender.LagoonCoins < request.Units) throw new InvalidOperationException("insufficient_funds");
            sender.LagoonCoins -= request.Units;
            recipient.LagoonCoins = checked(recipient.LagoonCoins + request.Units);
            senderBalance = sender.LagoonCoins;
            recipientBalance = recipient.LagoonCoins;
            foreach (var (wallet, delta) in new[] { (sender, -request.Units), (recipient, request.Units) })
                db.LagoonCoinOperations.Add(new()
                {
                    UserId = wallet.UserId, OperationId = key, Amount = delta, ActorId = request.Sender,
                    Reason = "Терминал: " + request.Purpose, CreatedAt = DateTime.UtcNow,
                    BalanceAfter = wallet.LagoonCoins, WebhookDelivered = false,
                });
        }
        else
        {
            if (request.SenderAddress.Length == 0 || request.RecipientAddress.Length == 0 || request.WalletVersion == null)
                throw new InvalidOperationException("wallet_locked");
            var (owner, target) = await Recipient(db, request.RecipientAddress, cancel);
            if (owner.User != request.Recipient || target.Id != request.RecipientProfile)
                throw new InvalidOperationException("recipient_changed");
            if (request.SenderAddress == request.RecipientAddress) throw new InvalidOperationException("self_transfer");
            await CheckWalletVersion(db, request.SenderAddress, request.WalletVersion, cancel);
            var (senderRow, wallet) = await Wallet(db, request.Sender, from.Id, cancel, request.SenderAddress);
            var (recipientRow, destination) = await Wallet(db, request.Recipient, to!.Id, cancel, request.RecipientAddress);
            var before = wallet.GetValueOrDefault(request.Currency);
            var targetBefore = destination.GetValueOrDefault(request.Currency);
            if (before < request.Units) throw new InvalidOperationException("insufficient_funds");
            senderBalance = wallet[request.Currency] = before - request.Units;
            recipientBalance = destination[request.Currency] = checked(targetBefore + request.Units);
            senderRow.Data = JsonSerializer.Serialize(wallet);
            recipientRow.Data = JsonSerializer.Serialize(destination);
            var (senderOwner, senderProfile) = await Recipient(db, request.SenderAddress, cancel);
            transfer = new(request.Invoice, request.Sender, from.CharacterName, senderOwner.User, senderProfile.CharacterName,
                request.SenderAddress, owner.User, target.CharacterName, request.RecipientAddress, request.Currency, request.Units);
            Audit(db, request.Sender, from, "terminal_crypto_payment", 0,
                new(request.Invoice, request.Currency, request.Units, request.SenderAddress, before, senderBalance,
                    RecipientAddress: request.RecipientAddress, RecipientBefore: targetBefore, RecipientAfter: recipientBalance,
                    WalletCharacter: senderProfile.CharacterName),
                request.Recipient, to);
        }

        var result = new TerminalPaymentResult(request, senderBalance, recipientBalance, from.CharacterName, DateTime.UtcNow);
        db.LagoonEconomyRecords.Add(new() { Id = key, UserId = request.Sender, Data = JsonSerializer.Serialize(result) });
        await db.SaveChangesAsync(cancel);
        await tx.CommitAsync(cancel);
        return result with { Transfer = transfer };
    }
}
