using Content.Shared._NF.Bank.Components;
using Content.Shared.Radio;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._DeepLagoon.PaymentTerminal;

public enum ReservedTerminalMode : byte { None, Staff, Manager }

[RegisterComponent]
public sealed partial class PaymentTerminalComponent : Component
{
    [DataField] public SectorBankAccount Account = SectorBankAccount.Invalid;
    [DataField] public ReservedTerminalMode Hotel;
    public bool Personal => Account == SectorBankAccount.Invalid && Hotel == ReservedTerminalMode.None;
    public readonly Dictionary<EntityUid, Guid> WithdrawalTokens = new();
    [DataField] public ProtoId<RadioChannelPrototype>? RadioChannel;
    [DataField] public Guid Owner;
    [DataField] public int OwnerSlot, OwnerProfile;
    [DataField] public string OwnerName = "";
    [DataField] public bool OwnerBankRestricted;
    [DataField] public TerminalInvoice? Invoice;
    [DataField] public List<TerminalReceipt> Receipts = new();
    [DataField] public Guid LastCompleted;
    public const int PaperCapacity = 20, ReceiptCapacity = 100;
    public Container Paper = default!;
    public bool Busy;
    public string Status = "";
    public readonly Dictionary<EntityUid, TerminalAuthorization> Authorizations = new();
}

[DataDefinition]
public sealed partial class TerminalInvoice
{
    [DataField] public Guid Id;
    [DataField] public Guid Creator;
    [DataField] public int CreatorProfile;
    [DataField] public string CreatorName = "", Purpose = "service", Currency = "spessos", RecipientAddress = "";
    [DataField] public long Units;
}

[DataDefinition]
public sealed partial class TerminalReceipt
{
    [DataField] public Guid Invoice;
    [DataField] public string Text = "";
}

public sealed record TerminalAuthorization(Guid Invoice, Guid User, int Profile);
