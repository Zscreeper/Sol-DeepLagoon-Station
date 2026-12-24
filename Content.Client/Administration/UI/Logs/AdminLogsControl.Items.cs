using System.Globalization;
using Content.Client.Administration.UI.CustomControls;
using Content.Shared.Administration.Logs;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client.Administration.UI.Logs;

public sealed partial class AdminLogsControl
{
    internal event Action? RefreshRequested;
    internal event Action<ItemLogRequest>? ItemRequested;
    internal event Action<int, long>? ItemReview;
    private float _debounce;
    private int _itemRevision;
    private bool _canReview;
    private ItemLogView _view;
    private int _entity, _offset;
    private long _pageAt;
    private readonly Stack<(ItemLogView View, int Entity, int Offset, string Time, long PageAt)> _back = new();

    private void SetupItemTabs()
    {
        GeneralTab.Disabled = true;
        GeneralTab.OnPressed += _ =>
        {
            _itemRevision++;
            GeneralPanel.Visible = true;
            ItemPanel.Visible = false;
            GeneralTab.Disabled = true;
            ItemsTab.Disabled = InventoryTab.Disabled = false;
            RefreshRequested?.Invoke();
        };
        ItemsTab.OnPressed += _ => OpenItem(0, false);
        InventoryTab.OnPressed += _ => OpenItem(0, true);
        ClearItems.OnPressed += _ =>
        {
            ItemSearch.Text = HolderFilter.Text = ContainerFilter.Text = ShipFilter.Text = "";
            StartTime.Text = EndTime.Text = "";
            OpenItem(0, IsInventory);
        };
        FindItems.OnPressed += _ => Find();
        ApplyItems.OnPressed += _ => Fetch();
        ItemSearch.OnTextEntered += _ => Find();
        foreach (var field in new[] { HolderFilter, ShipFilter, ContainerFilter, StartTime, EndTime })
            field.OnTextEntered += _ => Fetch();
        StartTime.ToolTip = "Начало истории событий по Москве. Для снимка используется поле «до».";
        EndTime.ToolTip = "Момент снимка или конец истории по Москве, например 23.12.2026 18:32:14.500";
        EarlierItems.OnPressed += _ => Fetch(Math.Max(0, _offset - 50), _pageAt);
        MoreItems.OnPressed += _ => Fetch(_offset + 50, _pageAt);
        ItemBack.OnPressed += _ =>
        {
            if (!_back.TryPop(out var previous)) return;
            EndTime.Text = previous.Time;
            _view = previous.View;
            _entity = previous.Entity;
            Fetch(previous.Offset, previous.PageAt);
        };
    }

    private bool IsInventory => _view is ItemLogView.Inventory or ItemLogView.Holders;

    internal void SetReview(bool allowed)
    {
        if (_canReview == allowed) return;
        _canReview = ReviewButton.Visible = allowed;
        if (ItemPanel.Visible) Fetch();
    }

    private void RoundChanged()
    {
        if (ItemPanel.Visible) OpenItem(0, IsInventory);
        else ScheduleLogs();
    }

    private void ScheduleLogs()
    {
        _debounce = 0.35f;
        NextButton.Disabled = true;
        LogStatus.Text = "Поиск…";
    }

    internal void BeginSearch()
    {
        _debounce = 0;
        NextButton.Disabled = true;
        LogStatus.Text = "Загрузка…";
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_debounce <= 0) return;
        _debounce -= args.DeltaSeconds;
        if (_debounce <= 0 && GeneralPanel.Visible) RefreshRequested?.Invoke();
    }

    internal void OpenItem(int id, bool inventory)
    {
        _debounce = 0;
        _back.Clear();
        GeneralPanel.Visible = false;
        ItemPanel.Visible = true;
        GeneralTab.Disabled = false;
        _entity = id;
        _view = inventory ? id == 0 ? ItemLogView.Holders : ItemLogView.Inventory
                          : id == 0 ? ItemLogView.Items : ItemLogView.History;
        if (id > 0) ItemSearch.Text = $"#{id}";
        Fetch();
    }

    private void Find() => OpenItem(0, IsInventory);

    private void Navigate(int id, bool inventory, long at = 0)
    {
        _back.Push((_view, _entity, _offset, EndTime.Text, _pageAt));
        if (at > 0) EndTime.Text = Moscow(at);
        _entity = id;
        _view = inventory ? ItemLogView.Inventory : ItemLogView.History;
        Fetch();
    }

    private static string Moscow(long at) =>
        DateTimeOffset.FromUnixTimeMilliseconds(at).AddHours(3).ToString("dd.MM.yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture);

    internal static bool ParseTime(string text, out long at)
    {
        at = 0;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateTime.TryParseExact(text.Trim(), new[] { "dd.MM.yyyy HH:mm:ss.fff", "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || time.Year < 1971) return false;
        at = new DateTimeOffset(time, TimeSpan.FromHours(3)).ToUnixTimeMilliseconds();
        return true;
    }

    private void Fetch(int offset = 0, long pageAt = 0)
    {
        _itemRevision++;
        ItemsTab.Disabled = !IsInventory && _entity == 0;
        InventoryTab.Disabled = IsInventory && _entity == 0;
        ItemSearch.PlaceHolder = IsInventory ? "Персонаж, логин, контейнер или #UID" : "Название, прототип или #UID";
        ItemBack.Disabled = _back.Count == 0;
        StartTime.Editable = _view == ItemLogView.History;
        EarlierItems.Disabled = MoreItems.Disabled = true;
        ItemRows.RemoveAllChildren();
        ItemScroll.VScroll = ItemScroll.VScrollTarget = 0;
        ItemPage.Text = "";
        if (!ParseTime(_view == ItemLogView.History ? StartTime.Text : "", out var from) || !ParseTime(EndTime.Text, out var at) ||
            (_view == ItemLogView.History && at > 0 && from > at))
        {
            ItemStatus.Text = "Проверьте интервал. Формат МСК — дд.мм.гггг чч:мм:сс";
            return;
        }
        foreach (var field in new[] { ItemSearch, HolderFilter, ShipFilter, ContainerFilter })
        {
            if (field.Text.Length <= 160) continue;
            ItemStatus.Text = "В каждом поле допускается до 160 символов.";
            return;
        }
        ItemStatus.Text = "Чтение архива…";
        _offset = offset;
        ItemRequested?.Invoke(new ItemLogRequest
        {
            Revision = _itemRevision, Round = SelectedRoundId, View = _view, Entity = _entity,
            Search = ItemSearch.Text.Trim(), Player = HolderFilter.Text.Trim(), Ship = ShipFilter.Text.Trim(),
            Container = ContainerFilter.Text.Trim(), At = pageAt > 0 ? pageAt : at,
            From = _view == ItemLogView.History ? from : 0, Offset = offset
        });
    }

    internal void ShowItemResult(ItemLogResult result)
    {
        if (result.Revision != _itemRevision || !ItemPanel.Visible) return;
        _pageAt = result.At;
        ItemStatus.ToolTip = ItemStatus.Text = result.Status;
        if (result.Partial && result.Rows.Length == 0)
            ItemRows.AddChild(new Label { Text = "В обычных логах совпадений нет." });
        EarlierItems.Disabled = _offset == 0;
        MoreItems.Disabled = !result.More;
        ItemPage.Text = $"Стр. {_offset / 50 + 1}";
        foreach (var row in result.Rows)
        {
            var line = new BoxContainer { HorizontalExpand = true };
            void Add(string caption, Action action)
            {
                var button = new Button { Text = caption };
                button.OnPressed += _ => action();
                line.AddChild(button);
            }
            if (_view == ItemLogView.History || result.Partial)
                line.AddChild(new Label { Text = Moscow(row.At) });
            var label = new RichTextLabel { HorizontalExpand = true };
            label.SetMessage(row.Text);
            line.AddChild(label);
            if (row.Entity > 0)
            {
                if (_view != ItemLogView.History || _entity != row.Entity)
                    Add("История", () => Navigate(row.Entity, false));
                Add("Инвентарь", () => Navigate(row.Entity, true, _view == ItemLogView.History ? row.At : _pageAt));
                if (row.Related > 0 && row.Related != row.Entity)
                    Add($"#{row.Related}", () => Navigate(row.Related, true, row.At));
                if (_canReview)
                    Add("Карта", () => ItemReview?.Invoke(row.Entity, _view == ItemLogView.History ? row.At : _pageAt));
            }
            ItemRows.AddChild(line);
            ItemRows.AddChild(new HSeparator());
        }
    }
}
