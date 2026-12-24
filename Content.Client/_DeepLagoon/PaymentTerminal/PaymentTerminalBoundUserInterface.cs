using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared._DeepLagoon.PaymentTerminal;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._DeepLagoon.PaymentTerminal;

public sealed class PaymentTerminalWindow : FancyWindow
{
    public readonly Label Recipient = new(), Invoice = new(), Creator = new(), Paper = new();
    public readonly RichTextLabel Status = new();
    public readonly LineEdit Amount = new() { PlaceHolder = Loc.GetString("dl-terminal-amount") };
    public readonly OptionButton Currency = new(), Purpose = new();
    public readonly Button Create = new() { Text = Loc.GetString("dl-terminal-create") };
    public readonly Button Pay = new() { Text = Loc.GetString("dl-terminal-pay") };
    public readonly Button Cancel = new() { Text = Loc.GetString("dl-terminal-cancel") };
    public readonly Button Unbind = new() { Text = Loc.GetString("dl-terminal-unbind") };
    public readonly Label Treasury = new() { Visible = false };
    public readonly LineEdit Withdrawal = new() { PlaceHolder = Loc.GetString("dl-terminal-hotel-amount"), HorizontalExpand = true };
    public readonly Button Withdraw = new() { Text = Loc.GetString("dl-terminal-hotel-withdraw") };
    public readonly BoxContainer CashRow = new() { Visible = false, SeparationOverride = 8 };
    public static readonly string[] Currencies = ["spessos", "contrib", "ideas", "goida", "LC"];
    public static readonly string[] Purposes = ["service", "contract", "medical", "trade"];

    public PaymentTerminalWindow()
    {
        Title = Loc.GetString("dl-terminal-title");
        MinSize = new Vector2(410, 390);
        var content = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
        ContentsContainer.AddChild(content);
        content.AddChild(Recipient); content.AddChild(Creator); content.AddChild(Invoice);
        content.AddChild(new Label { Text = Loc.GetString("dl-terminal-purpose") });
        content.AddChild(Purpose);
        content.AddChild(new Label { Text = Loc.GetString("dl-terminal-currency") });
        content.AddChild(Currency); content.AddChild(Amount); content.AddChild(Create);
        content.AddChild(Pay); content.AddChild(Cancel); content.AddChild(Unbind);
        CashRow.AddChild(Withdrawal);
        CashRow.AddChild(Withdraw);
        content.AddChild(Treasury);
        content.AddChild(CashRow);
        content.AddChild(Paper); content.AddChild(Status);
        for (var i = 0; i < Currencies.Length; i++) Currency.AddItem(Loc.GetString("dl-terminal-currency-" + Currencies[i]), i);
        for (var i = 0; i < Purposes.Length; i++) Purpose.AddItem(Loc.GetString("dl-terminal-purpose-" + Purposes[i]), i);
        Currency.OnItemSelected += e => Currency.SelectId(e.Id);
        Purpose.OnItemSelected += e => Purpose.SelectId(e.Id);
    }
}

public sealed class PaymentTerminalBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private PaymentTerminalWindow? _window;
    private Guid _invoice;
    private Guid _withdrawalToken;
    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<PaymentTerminalWindow>();
        _window.Create.OnPressed += _ => SendMessage(new PaymentTerminalAction("create", amount: _window.Amount.Text,
            currency: PaymentTerminalWindow.Currencies[_window.Currency.SelectedId], purpose: PaymentTerminalWindow.Purposes[_window.Purpose.SelectedId]));
        _window.Pay.OnPressed += _ => SendMessage(new PaymentTerminalAction("pay", _invoice));
        _window.Cancel.OnPressed += _ => SendMessage(new PaymentTerminalAction("cancel", _invoice));
        _window.Unbind.OnPressed += _ => SendMessage(new PaymentTerminalAction("unbind"));
        _window.Withdraw.OnPressed += _ =>
        {
            if (_withdrawalToken == Guid.Empty)
                return;
            SendMessage(new PaymentTerminalAction("withdraw", _withdrawalToken, _window.Withdrawal.Text));
            _withdrawalToken = Guid.Empty;
            _window.Withdraw.Disabled = true;
            _window.Withdrawal.Text = "";
        };
        SendMessage(new PaymentTerminalAction("refresh"));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is not PaymentTerminalState state || _window == null) return;
        var previousInvoice = _invoice;
        _invoice = state.Invoice;
        _withdrawalToken = state.WithdrawalToken;
        var management = state.TreasuryBalance >= 0 || _withdrawalToken != Guid.Empty;
        _window.Treasury.Visible = management;
        _window.CashRow.Visible = management;
        _window.Treasury.Text = !management ? "" : state.TreasuryBalance < 0
            ? Loc.GetString("dl-terminal-hotel-loading")
            : Loc.GetString("dl-terminal-hotel-balance", ("balance", state.TreasuryBalance.ToString("N0")));
        _window.Withdraw.Disabled = state.Busy || _withdrawalToken == Guid.Empty || state.TreasuryBalance <= 0;
        _window.Withdrawal.Editable = !_window.Withdraw.Disabled;
        if (!management)
            _window.Withdrawal.Text = "";
        if (state.Invoice != Guid.Empty)
        {
            for (var i = 0; i < PaymentTerminalWindow.Currencies.Length; i++)
                if (PaymentTerminalWindow.Currencies[i] == state.Currency) _window.Currency.SelectId(i);
            for (var i = 0; i < PaymentTerminalWindow.Purposes.Length; i++)
                if (PaymentTerminalWindow.Purposes[i] == state.Purpose) _window.Purpose.SelectId(i);
            _window.Amount.Text = state.Amount;
        }
        else if (previousInvoice != Guid.Empty) _window.Amount.Text = "";
        _window.Recipient.Text = Loc.GetString("dl-terminal-recipient", ("recipient", state.Bound ? state.Recipient : Loc.GetString("dl-terminal-unbound")));
        _window.Creator.Text = state.Invoice == Guid.Empty ? "" : Loc.GetString("dl-terminal-creator", ("creator", state.Creator));
        _window.Invoice.Text = state.Invoice == Guid.Empty ? Loc.GetString("dl-terminal-no-invoice") :
            Loc.GetString("dl-terminal-invoice", ("amount", state.Amount), ("purpose", Loc.GetString("dl-terminal-purpose-" + state.Purpose)));
        _window.Paper.Text = Loc.GetString("dl-terminal-paper", ("paper", state.Paper), ("pending", state.PendingReceipts));
        _window.Create.Disabled = !state.CanCreate;
        _window.Cancel.Disabled = !state.CanCancel;
        _window.Pay.Disabled = !state.CanPay;
        _window.Unbind.Visible = state.Personal;
        _window.Unbind.Disabled = !state.CanUnbind;
        _window.Amount.Editable = state.CanCreate;
        _window.Purpose.Disabled = !state.CanCreate;
        _window.Currency.Disabled = !state.CanCreate || !state.Personal;
        if (!state.Personal) _window.Currency.SelectId(0);
        var hint = !state.Bound ? "dl-terminal-bind-hint" : state.Invoice != Guid.Empty && !state.CanPay && !state.Busy ? "dl-terminal-swipe-hint" : "dl-terminal-hint";
        var status = Loc.GetString(hint);
        if (state.Status.Length > 0) status += "\n" + Loc.GetString("dl-terminal-status-" + state.Status);
        if (state.Wallet.Length > 0) status += "\n" + Loc.GetString("dl-terminal-wallet", ("wallet", state.Wallet));
        _window.Status.SetMessage(status);
    }
}
