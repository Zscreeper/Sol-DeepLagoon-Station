using Content.Server.Administration.Logs;
using Content.Server.Database;
using Content.Shared._DeepLagoon.Economy;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;

namespace Content.Server._DeepLagoon.Exchange;

public sealed partial class ExchangeSystem
{
    [Dependency] private ISharedAdminLogManager _adminLogs = default!;

    internal void LogTransfer(CommittedExchangeTransfer? transfer, EntityUid device, string source)
    {
        if (transfer == null)
            return;

        var initiator = new AdminLogAccount(transfer.Initiator, transfer.InitiatorName);
        var sender = new AdminLogAccount(transfer.Sender, transfer.SenderName);
        var recipient = new AdminLogAccount(transfer.Recipient, transfer.RecipientName);
        var amount = TradeCurrency.Format(transfer.Units, transfer.Asset);
        // Match the ID printed on terminal receipts and shown by DeepTrade.
        var operation = transfer.Operation.ToString("N");
        _adminLogs.Add(LogType.ExchangeTransfer, LogImpact.Medium,
            $"{source} ({ToPrettyString(device):device}) — {initiator} перевёл {amount} ({transfer.Asset:asset}) с кошелька {transfer.SenderAddress:senderAddress} владельца {sender} на кошелёк {transfer.RecipientAddress:recipientAddress} владельца {recipient}. ID операции {operation}.");
    }
}
