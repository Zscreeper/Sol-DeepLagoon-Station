using System.Linq;
using Content.Shared._DeepLagoon.Performance;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._DeepLagoon.Diagnostics;

public sealed partial class CleanupManagerEui
{
    private readonly BoxContainer _history = Column();
    private readonly Button _back = new() { Text = "Назад" }, _forward = new() { Text = "Далее" };
    private readonly Button _myList = new() { Text = "Мой предпросмотр", Visible = false };
    private readonly Label _historyPage = Line("История раунда");
    private ScrollContainer _historyScroll = default!;
    private readonly RichTextLabel _settings = Text("Запрашиваем настройки…");
    private readonly LineEdit _keepId = new() { PlaceHolder = "Сетевой ID грида", HorizontalExpand = true };
    private readonly LineEdit _destinationId = new() { PlaceHolder = "Сетевой ID точки", HorizontalExpand = true };
    private readonly OptionButton _route = new();
    private readonly Button _keep = new() { Text = "Защитить грид", Disabled = true };
    private readonly Button _destination = new() { Text = "Назначить точку", Disabled = true };

    private void BuildHistory()
    {
        var box = Column();
        box.Margin = new Thickness(8);
        Tab("История", box);
        var tools = Row();
        tools.AddChild(_historyPage);
        _myList.OnPressed += _ => { if (_readyId != null) SelectOperation(_readyId); };
        tools.AddChild(_myList);
        _back.OnPressed += _ => HistoryPage((_state?.HistoryPage ?? 0) - 1);
        _forward.OnPressed += _ => HistoryPage((_state?.HistoryPage ?? 0) + 1);
        tools.AddChild(_back);
        tools.AddChild(_forward);
        box.AddChild(tools);
        _historyScroll = Scroll(_history);
        box.AddChild(_historyScroll);
    }

    private void HistoryPage(int page) =>
        SendMessage(new CleanupRequest(CleanupAction.History) { Page = Math.Max(0, page) });

    private void SelectOperation(string id)
    {
        CloseConfirmation();
        _tabs.CurrentTab = 0;
        _apply.Disabled = _undo.Disabled = true;
        SendMessage(new CleanupRequest(CleanupAction.Select) { Id = id });
    }

    private void UpdateHistory(CleanupManagerState data, CleanupManagerState? previous)
    {
        _myList.Visible = _readyId != null;
        _back.Disabled = data.HistoryPage <= 0;
        _forward.Disabled = data.HistoryPage + 1 >= data.HistoryPages;
        Set(_historyPage, $"Операции раунда  ·  {data.HistoryPage + 1} / {Math.Max(1, data.HistoryPages)}");
        if (previous?.HistoryPage != data.HistoryPage)
            _historyScroll.VScrollTarget = _historyScroll.VScroll = 0;
        if (previous != null && previous.History.SequenceEqual(data.History)) return;
        _history.RemoveAllChildren();
        if (data.History.Length == 0) _history.AddChild(Text("В этом раунде ещё нет ручных операций."));
        foreach (var item in data.History)
        {
            var entry = Column(2);
            var heading = Row();
            heading.AddChild(Line($"{item.Category}  ·  {item.Owner}  ·  {item.Phase}", Accent));
            var open = new Button { Text = item.HasDetails ? "Открыть" : "Сводка" };
            open.OnPressed += _ => SelectOperation(item.Id);
            heading.AddChild(open);
            entry.AddChild(heading);
            if (item.Started > 0) entry.AddChild(Line($"{Clock(item.Started)} — {Clock(item.Finished)} МСК  ·  {item.Progress}", Muted));
            else entry.AddChild(Text(item.Progress));
            if (item.Result.Length > 0) entry.AddChild(Text(item.Result));
            if (item.Comparison.Length > 0) entry.AddChild(Text(item.Comparison));
            _history.AddChild(entry);
        }
    }

    private void BuildSettings()
    {
        var settings = Column(10);
        settings.Margin = new Thickness(8);
        Tab("Защита и эвакуация", Scroll(settings));
        var refresh = new Button { Text = "Обновить настройки" };
        refresh.OnPressed += _ => SendMessage(new CleanupRequest(CleanupAction.Settings));
        settings.AddChild(refresh);
        settings.AddChild(Card("Действующая защита и точки эвакуации", _settings));
        var keep = Row();
        keep.AddChild(_keepId);
        keep.AddChild(_keep);
        settings.AddChild(Card("Защитить грид до конца раунда", keep));
        var route = Row();
        route.AddChild(_route);
        route.AddChild(_destinationId);
        route.AddChild(_destination);
        settings.AddChild(Card("Точка эвакуации для маршрута", route));
        settings.AddChild(Text("После изменения защиты или точки эвакуации заново сформируйте список очистки."));
        _route.OnItemSelected += e => _route.SelectId(e.Id);
        _keepId.OnTextChanged += _ => SettingsAccess();
        _destinationId.OnTextChanged += _ => SettingsAccess();
        _keep.OnPressed += _ =>
        {
            if (!_keep.Disabled && _state is { CanManage: true, Active: null })
                SendMessage(new CleanupRequest(CleanupAction.Keep) { Text = _keepId.Text.Trim() });
        };
        _destination.OnPressed += _ =>
        {
            if (!_destination.Disabled && _state is { CanManage: true, Active: null } data &&
                (uint)_route.SelectedId < (uint)data.Routes.Length)
                SendMessage(new CleanupRequest(CleanupAction.Destination)
                {
                    Route = data.Routes[_route.SelectedId], Text = _destinationId.Text.Trim(),
                });
        };
        SettingsAccess();
    }

    private void UpdateSettings(CleanupManagerState data, CleanupManagerState? previous)
    {
        if (previous == null || !previous.Routes.SequenceEqual(data.Routes))
        {
            _route.Clear();
            foreach (var route in data.Routes)
                _route.AddItem(route switch
                {
                    "civilian" => "Гражданские", "criminal" => "Преступники", _ => route.ToUpperInvariant(),
                });
            if (data.Routes.Length > 0) _route.SelectId(0);
        }
        if (previous?.Settings != data.Settings)
            _settings.SetMessage(data.Settings.Length > 0 ? data.Settings : "Ожидание настроек сервера…");
        SettingsAccess();
    }

    private void SettingsAccess()
    {
        var enabled = _state is { CanManage: true, Active: null };
        _keepId.Editable = _destinationId.Editable = enabled;
        _route.Disabled = !enabled || _state?.Routes.Length == 0;
        _keep.Disabled = !enabled || _keepId.Text.Trim().Length is 0 or > 96;
        _destination.Disabled = _route.Disabled || _destinationId.Text.Trim().Length is 0 or > 96;
    }
}
