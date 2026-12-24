using System.Text;
using Content.Client.UserInterface.Controls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed class LagoonLoginWindow : FancyWindow
{
    private readonly LineEdit _login = new() { IsValid = s => s.Length <= 32 && !s.Contains('\0') };
    private readonly MaskedEdit _password = new();
    private readonly MaskedEdit _confirm = new();
    private readonly MaskedEdit _code = new();
    private readonly CheckBox _showPassword = new();
    private readonly CheckBox _remember = new();
    private readonly Label _error = new();
    private readonly string _action;
    private readonly bool _trade;
    public Action<byte[]>? Submit;

    public LagoonLoginWindow(int site, string action, string wallet = "", bool canRemember = true)
    {
        _action = action;
        _trade = site == 17;
        var address = site switch
        {
            12 => "twinker.dl",
            13 => "deeptube.dl",
            14 => "breddit.dl",
            17 => "deeptrade.dl",
            _ => "dlchat.dl",
        };

        Title = address + "  ·  " + Loc.GetString("dl-sites-" + action);
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, MinWidth = 390 };
        ContentsContainer.AddChild(box);
        void Row(string key, LineEdit field)
        {
            box.AddChild(new Label { Text = Loc.GetString("dl-sites-" + key) });
            box.AddChild(field);
            field.OnTextEntered += _ => Send();
        }

        box.AddChild(new Label { Text = Loc.GetString("dl-sites-warning") });
        if (_trade)
        {
            if (wallet.Length > 0)
                box.AddChild(new Label { Text = Loc.GetString("dl-sites-wallet") + " · " + wallet });
            if (action == "change")
                Row("current-password", _code);
        }
        else
        {
            Row("username", _login);
            if (action == "reset")
                Row("code", _code);
        }
        Row(action == "login" ? "password" : _trade ? "wallet-password" : "new-password", _password);
        if (action != "login")
            Row("confirm", _confirm);
        _showPassword.Text = Loc.GetString("dl-sites-show-password");
        _showPassword.OnToggled += args =>
        {
            _password.ShowPassword(args.Pressed);
            if (_trade && _action == "change")
                _code.ShowPassword(args.Pressed);
            if (_action != "login")
                _confirm.ShowPassword(args.Pressed);
        };
        box.AddChild(_showPassword);
        if (!_trade && canRemember)
        {
            _remember.Text = Loc.GetString("dl-sites-remember");
            box.AddChild(_remember);
            box.AddChild(new Label { Text = Loc.GetString("dl-sites-shared") });
        }
        box.AddChild(_error);
        var button = new Button { Text = Loc.GetString("dl-sites-" + action) };
        button.OnPressed += _ => Send();
        box.AddChild(button);
        OnClose += ClearSecrets;
    }

    public void FocusLogin()
    {
        if (!_trade)
            _login.GrabKeyboardFocus();
        else if (_action == "change")
            _code.GrabKeyboardFocus();
        else
            _password.GrabKeyboardFocus();
    }

    private void Send()
    {
        if (Submit == null)
            return;
        if (_trade && (_password.Value.Length is < 6 or > 128 ||
            _action == "change" && _code.Value.Length is < 6 or > 128))
        {
            _error.Text = Loc.GetString("dl-sites-wallet-length");
            return;
        }
        if (!_trade && _login.Text.Trim().Length < 3 || _password.Value.Length == 0 ||
            _action == "reset" && _code.Value.Trim().Length == 0)
        {
            _error.Text = Loc.GetString("dl-sites-required");
            return;
        }
        if (_action != "login" && _password.Value != _confirm.Value)
        {
            _error.Text = Loc.GetString("dl-sites-mismatch");
            return;
        }

        var bytes = Encoding.UTF8.GetBytes((_remember.Pressed ? "1" : "0") + "\0" + _login.Text +
            "\0" + _password.Value + "\0" + (_trade ? _code.Value : _code.Value.Trim()));
        Submit(bytes);
        Submit = null;
        Close();
    }

    private void ClearSecrets()
    {
        Submit = null;
        _password.ClearSecret();
        _code.ClearSecret();
        _confirm.ClearSecret();
        _showPassword.Pressed = false;
    }

    // The mask uses one bullet per Unicode scalar. A cursor can never split
    // a surrogate pair in a password, even when replacing a selection.
    internal static (string Value, int Length, int Cursor) EditSecret(string previous,
        string text, int cursor, int selected)
    {
        var offsets = new List<int> { 0 };
        foreach (var rune in previous.EnumerateRunes())
            offsets.Add(offsets[^1] + rune.Utf16SequenceLength);
        var length = offsets.Count - 1;
        var start = Math.Max(0, cursor - Math.Max(0, text.Length - length + selected));
        var tail = length - (text.Length - cursor);
        if (tail < start || tail > length)
            return (previous, length, Math.Min(cursor, length));
        var inserted = text[start..cursor];
        var count = 0;
        foreach (var rune in inserted.EnumerateRunes())
            count++;
        if (start + count + length - tail > 128)
            return (previous, length, start);
        return (previous[..offsets[start]] + inserted + previous[offsets[tail]..],
            start + count + length - tail, start + count);
    }

    // A masked position counts Unicode scalars, a visible position counts UTF-16
    // code units. Preserve both ends of a selection when changing display mode.
    internal static (string Text, int Cursor, int Anchor) DisplaySecret(string value, bool show, int cursor, int anchor)
    {
        var scalars = 0;
        var units = 0;
        var mappedCursor = 0;
        var mappedAnchor = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            scalars++;
            units += rune.Utf16SequenceLength;
            var from = show ? scalars : units;
            var to = show ? units : scalars;
            if (from <= cursor)
                mappedCursor = to;
            if (from <= anchor)
                mappedAnchor = to;
        }

        return (show ? value : new string('•', scalars), mappedCursor, mappedAnchor);
    }

    // Only the native input can reveal a password. Do not copy it to the
    // clipboard or send it to the WebView, even while the text is visible.
    private sealed class MaskedEdit : LineEdit
    {
        public string Value { get; private set; } = "";
        private int _selected;
        private bool _revealed;
        private bool _closed;

        public void ShowPassword(bool show)
        {
            if (_revealed == show || _closed)
                return;
            var display = DisplaySecret(Value, show, CursorPosition, SelectionStart);
            _revealed = show;
            Text = display.Text;
            CursorPosition = display.Cursor;
            SelectionStart = display.Anchor;
            _selected = 0;
        }

        public MaskedEdit()
        {
            IsValid = text =>
            {
                var accepted = !_closed && text.Length <= 256 && !text.Contains('\0');
                if (accepted && _revealed)
                {
                    var count = 0;
                    foreach (var _ in text.EnumerateRunes())
                        count++;
                    accepted = count <= 128;
                }
                _selected = accepted ? SelectionUpper - SelectionLower : 0;
                return accepted;
            };
            OnTextChanged += args =>
            {
                if (_revealed)
                {
                    Value = args.Text;
                    _selected = 0;
                    return;
                }
                var edit = EditSecret(Value, args.Text, CursorPosition, _selected);
                Value = edit.Value;
                Text = new string('•', edit.Length);
                CursorPosition = edit.Cursor;
                _selected = 0;
            };
        }

        // LineEdit draws uncommitted IME composition directly, without
        // OnTextChanged. Only accept the final committed text in secret fields.
        protected override void TextEditing(GUITextEditingEventArgs args) { }

        protected override void KeyBindDown(GUIBoundKeyEventArgs args)
        {
            if (args.Function == EngineKeyFunctions.TextCopy || args.Function == EngineKeyFunctions.TextCut)
            {
                args.Handle();
                return;
            }
            base.KeyBindDown(args);
        }

        public void ClearSecret()
        {
            Text = Value = "";
            _revealed = false;
            _closed = true;
        }
    }
}
