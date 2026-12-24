using System.Linq;
using System.Numerics;
using Content.Shared._DeepLagoon.Performance;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._DeepLagoon.Diagnostics;

public sealed partial class CleanupManagerEui
{
    private readonly OptionButton _category = new() { HorizontalExpand = true };
    private readonly Button _preview = new() { Text = "Обновить список" };
    private readonly Button _apply = new() { Text = "Очистить всё", Disabled = true };
    private readonly Button _undo = new() { Text = "Пробудить" };
    private readonly CheckBox _evacuate = new() { Text = "Эвакуировать пассажиров" };
    private readonly CheckBox _orphans = new() { Text = "Удалить бесхозные корабли" };
    private readonly Label _scope = Line("Выберите категорию", Accent);
    private readonly RichTextLabel _warning = Text();
    private readonly Button _showRows = new() { Text = "Показать список", ToggleMode = true };
    private readonly BoxContainer _drawer = Column(3);
    private readonly LineEdit _search = new() { PlaceHolder = "Название или прототип", HorizontalExpand = true };
    private readonly CheckBox _blocked = new() { Text = "Исключения" };
    private readonly Button _previous = new() { Text = "Назад" }, _next = new() { Text = "Далее" };
    private readonly Label _page = new();
    private readonly RichTextLabel _rows = Text(), _reasons = Text();
    private ScrollContainer _rowsScroll = default!;
    private DefaultWindow? _confirmation;
    private CleanupCategory? Category => _state is { } data && (uint)_category.SelectedId < (uint)data.Categories.Length
        ? data.Categories[_category.SelectedId] : null;

    private void BuildControls(BoxContainer main)
    {
        _drawer.Visible = false;
        _drawer.VerticalExpand = true;
        _drawer.SizeFlagsStretchRatio = .8f;
        var filter = Row();
        filter.AddChild(_search);
        _search.OnTextEntered += _ => RequestRows(0);
        var find = new Button { Text = "Найти" };
        find.OnPressed += _ => RequestRows(0);
        filter.AddChild(find);
        _blocked.OnToggled += _ => RequestRows(0);
        filter.AddChild(_blocked);
        _previous.OnPressed += _ => RequestRows((_state?.Page ?? 0) - 1);
        _next.OnPressed += _ => RequestRows((_state?.Page ?? 0) + 1);
        filter.AddChild(_previous);
        filter.AddChild(_page);
        filter.AddChild(_next);
        _drawer.AddChild(filter);
        var results = Column();
        results.AddChild(_reasons);
        results.AddChild(_rows);
        _rowsScroll = Scroll(results);
        _drawer.AddChild(_rowsScroll);
        _drawer.AddChild(Line("Поиск и страницы меняют только просмотр. Действие охватывает весь список.", Warning));
        main.AddChild(_drawer);

        // SelectId and Pressed update visuals only. Only user selections and
        // toggles should start a scan, never the first or a periodic state.
        _category.OnItemSelected += e =>
        {
            CloseConfirmation();
            _category.SelectId(e.Id);
            _evacuate.Pressed = _orphans.Pressed = false;
            UpdateActions();
            Preview();
        };
        _preview.OnPressed += _ => Preview();
        _evacuate.OnToggled += _ => Preview();
        _orphans.OnToggled += _ => Preview();
        _apply.OnPressed += _ => ApplyOrConfirm();
        _undo.OnPressed += _ =>
        {
            if (_state is { CanManage: true, CanUndo: true, Selected: { } selected })
                SendMessage(new CleanupRequest(CleanupAction.Undo) { Id = selected.Id });
        };
        _showRows.OnToggled += _ => DisplayRows();
        var options = Row();
        options.AddChild(_evacuate);
        options.AddChild(_orphans);
        main.AddChild(options);
        main.AddChild(_scope);
        main.AddChild(_warning);
        var commands = Row();
        commands.AddChild(_category);
        commands.AddChild(_preview);
        commands.AddChild(_showRows);
        commands.AddChild(_undo);
        commands.AddChild(_apply);
        main.AddChild(commands);
    }

    private void DisplayRows()
    {
        _drawer.Visible = _showRows.Pressed && !_showRows.Disabled;
        _showRows.Text = _drawer.Visible ? "Скрыть список" : "Показать список";
    }

    private void RequestRows(int page)
    {
        if (_state?.Selected is not { HasDetails: true } selected) return;
        var query = _search.Text.Trim();
        if (query.Length > 96)
        {
            Set(_status, "Введите до 96 символов для поиска.");
            return;
        }
        SendMessage(new CleanupRequest(CleanupAction.Page)
        {
            Id = selected.Id, Text = query, Blocked = _blocked.Pressed,
            Page = query != _state.Search || _blocked.Pressed != _state.Blocked ? 0 : Math.Max(0, page),
        });
    }

    private void Preview()
    {
        CloseConfirmation();
        if (_state is not { CanManage: true, Active: null } || Category is not { } category) return;
        _apply.Disabled = _category.Disabled = _preview.Disabled = _orphans.Disabled = _evacuate.Disabled = true;
        SendMessage(new CleanupRequest(CleanupAction.Preview)
        {
            Id = category.Key, Evacuate = _evacuate.Pressed, Orphans = _orphans.Pressed,
        });
    }

    private void UpdateControls(CleanupManagerState data, CleanupManagerState? previous, bool changed)
    {
        var categoriesChanged = previous == null || !previous.Categories.SequenceEqual(data.Categories);
        if (categoriesChanged)
        {
            _category.Clear();
            foreach (var category in data.Categories) _category.AddItem(category.Name);
        }
        if (categoriesChanged || changed)
        {
            var index = Array.FindIndex(data.Categories, c => c.Key == data.Mode);
            if (data.Categories.Length > 0) _category.SelectId(Math.Max(0, index));
            _evacuate.Pressed = index >= 0 && data.EvacuateEnabled;
            _orphans.Pressed = index >= 0 && data.OrphansEnabled;
        }
        if (changed || previous?.Search != data.Search) _search.Text = data.Search;
        _blocked.Pressed = data.Blocked;
        _showRows.Disabled = data.Selected is not { HasDetails: true };
        if (_showRows.Disabled) _showRows.Pressed = false;
        DisplayRows();
        _previous.Disabled = data.Page <= 0;
        _next.Disabled = data.Page + 1 >= data.Pages;
        _page.Text = $"{data.Page + 1} / {Math.Max(1, data.Pages)}";
        if (changed || previous?.Search != data.Search || previous?.Blocked != data.Blocked || previous?.Page != data.Page)
            _rowsScroll.VScrollTarget = _rowsScroll.VScroll = 0;
        if (changed || previous == null || data.Blocked != previous.Blocked || data.Reasons != previous.Reasons)
        {
            _reasons.Visible = data.Blocked && data.Reasons.Length > 0;
            _reasons.SetMessage(data.Reasons);
        }
        if (data.Rows.Length == 0)
            _rows.SetMessage(EmptyRows(data));
        else if (changed || previous == null || !previous.Rows.SequenceEqual(data.Rows))
            _rows.SetMessage(string.Join("\n", data.Rows));
    }

    private static string EmptyRows(CleanupManagerState data)
    {
        if (data.Selected == null) return "Поиск объектов ещё не запускался.";
        if (data.Selected.Started == 0 && data.Selected.Id == data.Active?.Id) return "Сервер ищет объекты…";
        if (data.Search.Length > 0) return "По запросу нет совпадений. Измените или очистите строку поиска.";
        if (data.Blocked) return data.Reasons.Length == 0 ? "Нет исключений." : "Доступна только сводка причин.";
        if (data.Reasons.Length > 0 && data.Count == 0)
            return "Все найденные объекты защищены или исключены. Откройте «Исключения», чтобы увидеть причины.";
        return "В этой категории нет объектов для очистки.";
    }

    private bool MatchesPreview(CleanupManagerState data) =>
        data.Selected is { HasDetails: true } && Category?.Key == data.Mode &&
        data.EvacuateEnabled == _evacuate.Pressed && data.OrphansEnabled == _orphans.Pressed;

    private void UpdateActions()
    {
        var state = _state;
        var key = Category?.Key;
        _evacuate.Visible = key is "grids" or "park-ships";
        _orphans.Visible = key == "park-ships";
        _preview.Disabled = _evacuate.Disabled = _orphans.Disabled =
            state is not { CanManage: true, Active: null } || key == null;
        _category.Disabled = _preview.Disabled;
        _apply.Disabled = state is not { CanManage: true, CanApply: true, Active: null, Count: > 0 } ||
            !MatchesPreview(state) || _confirmation != null;
        _undo.Visible = state is { CanManage: true, CanUndo: true } && MatchesPreview(state);
        _undo.Disabled = !_undo.Visible || state?.Active != null;
        _showRows.Disabled = state?.Selected is not { HasDetails: true };
        var verb = key switch { "sleep-paused" => "Усыпить", "park-ships" => "Припарковать", _ => "Очистить" };
        if (key == "park-ships" && _orphans.Pressed) verb = "Применить";
        _apply.Text = state != null && MatchesPreview(state) ? $"{verb} всё ({state.Count})" : verb + " всё";
        _warning.Visible = false;
        if (state?.Selected is not { } selected)
        {
            Set(_scope, state?.CanManage == true ? "Поиск ещё не запускался. Выберите категорию для предпросмотра." : "Операции доступны в истории.");
            return;
        }
        var expiry = state.ValidSeconds > 0 ? $"  ·  ещё {state.ValidSeconds / 60}:{state.ValidSeconds % 60:00}" : "";
        Set(_scope, $"{selected.Category}  ·  {selected.Phase}  ·  {selected.Progress}" +
            (state.Early > 0 ? $"  ·  досрочно {state.Early}" : "") + expiry);
        var warnings = new List<string>();
        if (state.ValidSeconds > 0 && state.Mode is "station-floor" or "floor" or "aged")
            warnings.Add("Вещи на полу удалятся напрямую, минуя бюро находок. Уже сданные находки сохранятся.");
        if (state.ValidSeconds > 0 && state.Containers > 0)
            warnings.Add($"Вместе с контейнерами ({state.Containers}) будут удалены вложенные предметы ({state.Contents}).");
        if (state.EvacuateEnabled) warnings.Add($"Эвакуация пассажиров ({state.Passengers}).");
        if (state.OrphansEnabled) warnings.Add($"Удаление бесхозных кораблей ({state.Orphans}).");
        if (state.CanManage && selected.HasDetails && !MatchesPreview(state)) warnings.Add("Для новых параметров обновите список.");
        _warning.Visible = warnings.Count > 0;
        if (_warning.Visible) _warning.SetMessage("Внимание! " + string.Join(" ", warnings), Warning);
    }

    private void CloseConfirmation()
    {
        _confirmation?.Close();
        _confirmation = null;
    }

    private void ApplyOrConfirm()
    {
        if (_apply.Disabled || _state is not { Selected: { } selected } state || !MatchesPreview(state)) return;
        if (!state.RequiresConfirmation && Category?.Confirm != true && !state.EvacuateEnabled && !state.OrphansEnabled)
        {
            Apply(selected.Id, false);
            return;
        }
        var dialog = new DefaultWindow { Title = "Подтверждение операции",
            SetSize = state.Risks.Length > 0 ? new Vector2(630, 460) : new Vector2(510, 325),
            MinWidth = 460, MinHeight = 260 };
        _confirmation = dialog;
        _apply.Disabled = true;
        var body = Column(8);
        body.Margin = new Thickness(8);
        dialog.Contents.AddChild(body);
        var notice = Column();
        notice.AddChild(Text($"{selected.Category}  ·  {selected.Owner}\nБудет обработан весь список ({state.Count}), включая скрытые поиском объекты."));
        if (_warning.Visible) notice.AddChild(Text(_warning.Text ?? ""));
        if (state.Risks.Length > 0)
            notice.AddChild(Card("Гриды и последствия операции", Text(string.Join("\n", state.Risks))));
        body.AddChild(Scroll(notice));
        var confirm = new Button { Text = "Подтвердить", HorizontalExpand = true };
        var checks = new List<CheckBox>();
        void Require(string title)
        {
            var check = new CheckBox { Text = title };
            check.OnToggled += _ => confirm.Disabled = checks.Any(c => !c.Pressed);
            checks.Add(check);
            body.AddChild(check);
            confirm.Disabled = true;
        }
        if (state.EvacuateEnabled) Require($"Подтверждаю эвакуацию пассажиров ({state.Passengers})");
        if (state.OrphansEnabled) Require($"Подтверждаю удаление бесхозных кораблей ({state.Orphans})");
        var actions = Row();
        var cancel = new Button { Text = "Отмена", HorizontalExpand = true };
        cancel.OnPressed += _ => dialog.Close();
        confirm.OnPressed += _ =>
        {
            if (_confirmation != dialog || checks.Any(c => !c.Pressed)) return;
            dialog.Close();
            Apply(selected.Id, true);
        };
        actions.AddChild(cancel);
        actions.AddChild(confirm);
        body.AddChild(actions);
        dialog.OnClose += () => { _confirmation = null; UpdateActions(); };
        dialog.OpenCentered();
    }

    private void Apply(string id, bool confirmed)
    {
        if (_apply.Disabled || _state is not { CanManage: true, CanApply: true } state ||
            state.Selected?.Id != id || !MatchesPreview(state)) return;
        _apply.Disabled = true;
        SendMessage(new CleanupRequest(CleanupAction.Apply)
        {
            Id = id, Evacuate = state.EvacuateEnabled, Orphans = state.OrphansEnabled, Confirm = confirmed,
        });
    }
}
