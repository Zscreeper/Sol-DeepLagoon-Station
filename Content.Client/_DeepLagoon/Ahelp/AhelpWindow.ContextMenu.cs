using System.Linq;
using Content.Client.Administration.UI;
using Content.Shared.Administration;
using Content.Shared._DeepLagoon.Ahelp;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Console;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Client._DeepLagoon.Ahelp;

public sealed partial class AhelpWindow
{
    private Popup? _messageContext;
    private Guid _contextPlayer;
    private string _contextConversation = "";
    private readonly Dictionary<string, Button> _contextNavigation = new();
    private readonly Dictionary<Button, ConfirmationData> _contextConfirmations = new();

    private bool IsContextPlayer(Guid player) => player != Guid.Empty && player == _contextPlayer &&
        _contextConversation == ConversationKey && _isAdmin && _admin.HasFlag(AdminFlags.Adminhelp);

    private void OpenMessageContext(long id)
    {
        if (!_lines.TryGetValue(id, out var line)) return;
        CloseMessageContext();
        _contextPlayer = line.Author;
        _contextConversation = ConversationKey;
        var popup = new Popup { MinWidth = 230 };
        _messageContext = popup;
        var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 3 };
        popup.AddChild(Panel("#292929", column, 7));
        column.AddChild(WrappedText(line.AuthorName));
        var controls = new List<Button>();
        bool Current() => !_disposed && _contextConversation == ConversationKey &&
            _lines.TryGetValue(id, out var current) && current.Author == line.Author;
        Button Add(string title, Func<bool> allowed, Action action, bool confirmation = false)
        {
            var control = new Button { Text = title, HorizontalExpand = true, Disabled = !allowed() };
            controls.Add(control);
            control.OnPressed += _ =>
            {
                if (!Current() || !allowed()) { CloseMessageContext(); return; }
                if (confirmation && !AdminUIHelpers.TryConfirm(control, _contextConfirmations)) return;
                action();
                CloseMessageContext();
            };
            column.AddChild(control);
            return control;
        }
        Add("Копировать текст", () => line.Text.Length > 0, () => IoCManager.Resolve<IClipboardManager>().SetText(line.Text));
        var target = line.Author;
        bool Admin() => IsContextPlayer(target);
        bool Flag(AdminFlags flag) => Admin() && _admin.HasFlag(flag);
        if (_isAdmin && target != Guid.Empty)
        {
            column.AddChild(new Label { Text = "Действия игрока" });
            Add(_pinned.Contains(target) ? "Открепить игрока" : "Закрепить игрока", Admin, () =>
            {
                if (!_pinned.Add(target)) _pinned.Remove(target);
                Render();
            });
            Add("Следовать", () => Admin() && _admin.CanCommand("followuser"),
                () => _console.ExecuteCommand($"followuser \"{target}\""));
            foreach (var (kind, title) in new[] { ("ship", "К кораблю"), ("body", "К телу"), ("ghost", "К призраку") })
            {
                var button = Add(title, () => Flag(AdminFlags.Admin) &&
                    _contextNavigation.TryGetValue(kind, out var current) && current.ToolTip == "",
                    () => _network.SendTeleport(new AhelpTeleportRequest(target, kind)));
                button.ToolTip = "Проверка цели телепортации…";
                _contextNavigation[kind] = button;
            }
            foreach (var (action, title, flag) in new[]
            {
                ("vv", "VV игрока", AdminFlags.VarEdit),
                ("time", "Перенос времён", AdminFlags.Moderator),
                ("logs", "Логи игрока", AdminFlags.Logs),
                ("trace", "Реконструкция", AdminFlags.Reconstruction),
            })
                Add(title, () => Flag(flag), () => _network.SendPlayerAction(new AhelpPlayerActionRequest(target, action)));
            Add("Заметки", () => Flag(AdminFlags.ViewNotes), () => _console.ExecuteCommand($"adminnotes \"{target}\""));
            Add("Баны", () => Flag(AdminFlags.Ban), () => _console.ExecuteCommand($"banlist \"{target}\""));
            Add("Бан", () => Flag(AdminFlags.Ban), () => _console.ExecuteCommand($"banpanel \"{target}\""));
            foreach (var (command, title) in new[] { ("kick", "Кик"), ("respawn", "Респавн") })
                Add(title, () => Admin() && _admin.CanCommand(command) && _players.TryGetSessionById(new NetUserId(target), out _), () =>
                {
                    if (_players.TryGetSessionById(new NetUserId(target), out var player))
                        _console.ExecuteCommand($"{command} \"{CommandParsing.Escape(player.Name)}\"");
                }, confirmation: true);
            if (Flag(AdminFlags.Admin)) _network.SendTeleport(new AhelpTeleportRequest(target));
        }
        popup.OnPopupHide += () =>
        {
            foreach (var control in controls) AdminUIHelpers.RemoveConfirm(control, _contextConfirmations);
            if (_messageContext == popup) { _messageContext = null; _contextNavigation.Clear(); }
            // Popup still has to remove itself from the modal root after this callback.
            UserInterfaceManager.DeferAction(popup.Dispose);
        };
        popup.OpenAtMouse();
    }

    private void UpdateContextNavigation(AhelpTeleportState state)
    {
        if (!IsContextPlayer(state.Player)) return;
        if (state.Result.Length > 0) _status.Text = state.Result;
        if (_messageContext == null) return;
        foreach (var (kind, error) in new[] { ("ship", state.ShipError), ("body", state.BodyError), ("ghost", state.GhostError) })
            if (_contextNavigation.TryGetValue(kind, out var button))
            {
                button.ToolTip = error;
                button.Disabled = !_admin.HasFlag(AdminFlags.Admin) || error.Length > 0;
            }
    }

    private void CloseMessageContext()
    {
        var popup = _messageContext;
        _messageContext = null;
        _contextNavigation.Clear();
        popup?.Close();
    }
}
