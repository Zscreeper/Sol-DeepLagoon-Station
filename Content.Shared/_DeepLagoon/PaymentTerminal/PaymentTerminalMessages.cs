using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.PaymentTerminal;

[Serializable, NetSerializable]
public enum PaymentTerminalUiKey : byte { Key }

[Serializable, NetSerializable]
public sealed class PaymentTerminalAction(string action, Guid invoice = default, string amount = "",
    string currency = "spessos", string purpose = "service") : BoundUserInterfaceMessage
{
    public readonly string Action = action;
    public readonly Guid Invoice = invoice;
    public readonly string Amount = amount, Currency = currency, Purpose = purpose;
}

[Serializable, NetSerializable]
public sealed class PaymentTerminalState : BoundUserInterfaceMessage
{
    public string Recipient = "", Creator = "", Amount = "", Currency = "spessos", Purpose = "service", Wallet = "", Status = "";
    public Guid Invoice;
    // Only sent to the authorized manager on the management terminal.
    public Guid WithdrawalToken;
    public long TreasuryBalance = -1;
    public bool Personal, Bound, Busy, CanCreate, CanCancel, CanUnbind, CanPay;
    public int Paper, PendingReceipts;
}
