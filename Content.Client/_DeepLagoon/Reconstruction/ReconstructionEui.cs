using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using Content.Client.Eui;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._DeepLagoon.Reconstruction;

public sealed partial class ReconstructionEui : BaseEui
{
    private readonly DefaultWindow _window = new() { Title = "Реконструкция событий", MinWidth = 860, MinHeight = 590, SetSize = new Vector2(1140, 780) };
    private readonly TraceMap _map = new() { HorizontalExpand = true, VerticalExpand = true, MinHeight = 210 };
    private readonly TraceTimeline _time = new() { HorizontalExpand = true, MinHeight = 68 };
    private readonly LineEdit _round = new() { MinWidth = 60, SetWidth = 70, PlaceHolder = "Раунд" };
    private readonly LineEdit _query = new() { HorizontalExpand = true, PlaceHolder = "Имя, логин, название или #ID" };
    private readonly LineEdit _seconds = new() { SetWidth = 48, Text = "30" }, _hours = new() { SetWidth = 48, Text = "24" };
    private readonly LineEdit _url = new() { Editable = false, HorizontalExpand = true, PlaceHolder = "Ссылка на фрагмент для участников Discord" };
    private readonly Label _clock = new(), _seat = new(), _title = new(), _hint = new(), _status = new();
    private readonly BoxContainer _feed = Column(2), _inventory = Column(2);
    private readonly List<Button> _drive = new();
    private readonly BoxContainer _links = Row();
    private readonly Button _take, _share, _play;
    private TraceFrame _data = new();
    private int _page;
    private TraceRow[] _rows = [];
    private readonly RichTextLabel _detail = new() { HorizontalExpand = true };
    private static BoxContainer Column(int gap = 5) => new() { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true, SeparationOverride = gap };
    private static BoxContainer Row(params Control[] controls)
    {
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, HorizontalExpand = true, SeparationOverride = 5 };
        foreach (var c in controls) box.AddChild(c);
        return box;
    }
    private static ScrollContainer Scroll(Control body)
    {
        var s = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, HorizontalExpand = true };
        s.AddChild(body); return s;
    }
    private Button Btn(string label, Action click, bool restricted = true)
    {
        var b = new Button { Text = label };
        b.OnPressed += _ => click();
        if (restricted) _drive.Add(b);
        return b;
    }
    public ReconstructionEui()
    {
        var root = Column(6); root.VerticalExpand = true; _window.Contents.AddChild(root);
        _take = Btn("Управлять", () => Send(TraceAction.Take), false);
        root.AddChild(Row(new Label { Text = "Раунд" }, _round, Btn("Открыть", OpenRound), _query,
            Btn("Найти", () => Send(TraceAction.Search)), Btn("История", () => Send(TraceAction.History)),
            Btn("Ранее", () => Send(TraceAction.More)), Btn("К объекту", () => Send(TraceAction.Follow))));
        root.AddChild(Row(_seat, _take, Btn("Передать по логину", () => Send(TraceAction.Pass)), _status));
        _query.OnTextEntered += _ => Send(TraceAction.Search);
        _round.OnTextEntered += _ => OpenRound();
        var left = Column();
        left.VerticalExpand = true;
        left.AddChild(_map);
        left.AddChild(_time);
        _play = Btn("▶", () => Send(_data.Playing ? TraceAction.Pause : TraceAction.Play));
        left.AddChild(Row(Btn("−60", () => Step(-60)), Btn("−1", () => Step(-1)), _play, Btn("+1", () => Step(1)),
            Btn("+60", () => Step(60)), Btn("К концу", () => Seek(0)), _clock));
        var right = Column();
        right.SetWidth = 360; right.HorizontalExpand = false; right.VerticalExpand = true;
        right.AddChild(_title); right.AddChild(Scroll(_inventory));
        right.AddChild(Row(new Label { Text = "События" }, Btn("◀", () => Page(-1), false), Btn("▶", () => Page(1), false),
            Btn("В области", () => Send(TraceAction.Area))));
        right.AddChild(Scroll(_feed));
        right.AddChild(_links);
        var detail = Scroll(_detail); detail.MaxHeight = 120; right.AddChild(detail);
        var body = Row(left, right); body.VerticalExpand = true; root.AddChild(body);
        _share = Btn("Создать ссылку", () => Send(TraceAction.Share));
        root.AddChild(Row(new Label { Text = "Последние" }, _seconds, new Label { Text = "с · радиус до 24 м" },
            Btn("Предпросмотр", () => Send(TraceAction.Preview)), Btn("К раунду", () => Send(TraceAction.Return)), new Label { Text = "Срок, ч" }, _hours, _share,
            Btn("Отозвать по ссылке", () => Send(TraceAction.Revoke))));
        root.AddChild(_url); root.AddChild(_hint);
        _map.Selected += id => Select(id);
        _map.Centered += (x, y) => { var q = Request(); q.X = x; q.Y = y; Put(q); };
        _map.Zoom += radius => { var q = Request(); q.Radius = radius; Put(q); };
        _time.Seek += Seek;
        _window.OnClose += Closing;
    }
    public override void Opened() => _window.OpenCentered();
    public override void Closed() { _window.OnClose -= Closing; _window.Close(); }
    private void Closing() => SendMessage(new CloseEuiMessage());
    private TraceRequest Request(TraceAction action = TraceAction.Seek) => new(action)
    {
        Round = _data.Round, At = _data.At, Map = _data.Map, X = _data.X, Y = _data.Y, Radius = _data.Radius,
        Selected = _data.Selected, Query = _query.Text.Trim(),
        Seconds = int.TryParse(_seconds.Text, out var s) ? s : 0, Hours = int.TryParse(_hours.Text, out var h) ? h : 0,
    };
    private void Put(TraceRequest q)
    {
        if (!_data.CanDrive && q.Action != TraceAction.Take) return;
        SendMessage(q);
    }
    private void Send(TraceAction action)
    {
        var q = Request(action);
        if (action == TraceAction.Revoke && q.Query.Length == 0) q.Query = _url.Text;
        if (action == TraceAction.Share && q.Hours is < 1 or > 168) { _hint.Text = "Укажите срок от 1 до 168 часов."; return; }
        Put(q);
    }
    private void OpenRound()
    {
        if (int.TryParse(_round.Text, out var n) && n > 0) Put(new(TraceAction.Seek) { Round = n, Radius = 20 });
    }
    private void Step(int seconds) => Seek(Math.Clamp(_data.At + seconds * 1000L, _data.Start, _data.End));
    private void Seek(long at) { var q = Request(); q.At = at; Put(q); }
    private void Select(int id)
    {
        var q = Request(TraceAction.Follow); q.Selected = id; Put(q);
    }
    private static string Time(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).AddHours(3).ToString("dd.MM HH:mm:ss");
    private static string Short(string text, int max = 42) => text.Length > max ? text[..max] + "…" : text;
    private void Unpack(TraceFrame frame)
    {
        if (frame.Payload.Length == 0)
        {
            frame.Markers = _data.Markers;
            frame.Events = _data.Events;
            frame.Inventory = _data.Inventory;
            frame.InventoryIds = _data.InventoryIds;
            return;
        }

        using var buffer = new MemoryStream(frame.Payload);
        using var stream = new DeflateStream(buffer, CompressionMode.Decompress);
        using var r = new BinaryReader(stream);
        frame.Markers = new TraceMarker[r.ReadInt32()];
        for (var i = 0; i < frame.Markers.Length; i++)
            frame.Markers[i] = new(r.ReadInt32(), (TraceShape)r.ReadByte(), r.ReadSingle(), r.ReadSingle(),
                r.ReadSingle(), r.ReadString(), r.ReadInt32(), r.ReadInt32());
        frame.Events = new TraceRow[r.ReadInt32()];
        for (var i = 0; i < frame.Events.Length; i++)
            frame.Events[i] = new(r.ReadInt64(), r.ReadUInt32(), (TraceKind)r.ReadByte(), r.ReadInt32(),
                r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadSingle(), r.ReadSingle(),
                r.ReadSingle(), r.ReadSingle(), r.ReadString(), r.ReadInt64(), r.ReadInt64());
        frame.Inventory = new string[r.ReadInt32()];
        frame.InventoryIds = new int[frame.Inventory.Length];
        for (var i = 0; i < frame.Inventory.Length; i++)
        {
            frame.Inventory[i] = r.ReadString();
            frame.InventoryIds[i] = r.ReadInt32();
        }
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not TraceFrame f) return;
        Unpack(f);
        var reuse = ReferenceEquals(_data.Events, f.Events) && _data.CanDrive == f.CanDrive;
        if (_data.Round != f.Round) _round.Text = f.Round.ToString();
        _data = f; _map.Frame = f; _time.Frame = f;
        _clock.Text = $"{Time(f.At)} МСК";
        _status.Text = $"Карта {f.Map} · {f.Radius} м · {f.Status}";
        _seat.Text = f.CanDrive ? $"Вы ведущий · {Short(f.Viewers, 30)}" : f.Leader.Length == 0 ? "Управление свободно" : $"Ведущий {f.Leader} · просмотр";
        _seat.ToolTip = f.Viewers;
        _take.Visible = f.Leader.Length == 0;
        foreach (var b in _drive) b.Disabled = !f.CanDrive;
        _share.Disabled = !f.CanDrive || !f.Preview;
        _play.Text = f.Playing ? "Ⅱ" : "▶";
        _url.Text = f.ShareUrl;
        _hint.Text = Short((f.Truncated ? "Часть данных скрыта. Приблизьте карту. " : "") + f.Notice, 116);
        _hint.ToolTip = f.Notice;
        _title.Text = f.Selected == 0 && !f.Preview ? "Выберите объект на карте" : Short(f.Selection);
        _title.ToolTip = f.Selection;
        if (_data.Preview || !f.CanDrive) _links.RemoveAllChildren();
        if (reuse) return;
        _inventory.RemoveAllChildren();
        for (var i = 0; i < f.Inventory.Length; i++)
        {
            var id = i < f.InventoryIds.Length ? f.InventoryIds[i] : 0;
            var b = Btn(Short(f.Inventory[i]), () => Select(id), false);
            b.ToolTip = f.Inventory[i]; b.Disabled = id == 0 || !f.CanDrive; _inventory.AddChild(b);
        }
        _rows = f.Events.Where(e => e.Kind != TraceKind.Move).ToArray();
        _page = 0; Page(0);
    }
    private void Related(TraceRow row)
    {
        _links.RemoveAllChildren();
        if (!_data.CanDrive || _data.Preview) return;
        void Link(string label, long id)
        {
            if (id <= 0) return;
            var button = Btn(label, () =>
            {
                var query = Request(TraceAction.Chain);
                query.Link = id;
                Put(query);
            }, false);
            button.ToolTip = $"Связанные события #{id}";
            _links.AddChild(button);
        }
        foreach (var id in new[] { row.Actor, row.Subject, row.Target, row.Source }.Where(x => x > 0).Distinct())
            _links.AddChild(Btn($"#{id}", () => Select(id), false));
        Link("Цепь", row.Link);
        Link("Группа", row.Related);
    }
    private void Page(int step)
    {
        _page = Math.Clamp(_page + step, 0, Math.Max(0, (_rows.Length - 1) / 18));
        _feed.RemoveAllChildren();
        foreach (var row in _rows.Skip(_page * 18).Take(18))
        {
            var text = $"{Time(row.Time)} · {Title(row.Kind)}   #{row.Subject}" + (row.Actor > 0 ? $" от #{row.Actor}" : "") +
                (row.Target > 0 ? $" → #{row.Target}" : "") + (row.Source > 0 ? $" · источник #{row.Source}" : "") +
                $" · тик {row.Tick}" + (row.Link != 0 ? $" · связь {row.Link}/{row.Related}" : "") + "\n" + row.Text;
            var b = Btn(Short($"{Time(row.Time)[6..]} {Title(row.Kind)} {row.Text}", 39), () =>
            {
                _detail.SetMessage(text);
                Related(row);
                if (!_data.CanDrive || _data.Preview) return;
                var q = Request(); q.At = row.Time; q.Selected = row.Subject != 0 ? row.Subject : row.Actor;
                if (row.Map != 0 && row.Kind is not (TraceKind.Spawn or TraceKind.Relocate or TraceKind.Grid))
                { q.Map = row.Map; q.X = row.X; q.Y = row.Y; }
                else q.Action = TraceAction.Follow;
                Put(q);
            }, false);
            b.ToolTip = Short(text, 1024); _feed.AddChild(b);
        }
    }
    private static string Title(TraceKind kind) => kind switch
    {
        TraceKind.Shot => "Выстрел",
        TraceKind.ShotAttempt => "Команда огня",
        TraceKind.ShotDenied => "Отказ",
        TraceKind.FlightSegment => "Путь снаряда по точкам", TraceKind.Projectile => "Снаряд",
        TraceKind.Ray => "Луч",
        TraceKind.Impact => "Попадание",
        TraceKind.ShotEnd => "Итог",
        TraceKind.Turn => "Манёвр",
        TraceKind.Pierce => "Пробитие",
        TraceKind.Reflect => "Отражение",
        TraceKind.Explosion => "Взрыв",
        TraceKind.BlastHit => "Поражение",
        TraceKind.Damage => "Урон",
        TraceKind.Pickup => "Взял",
        TraceKind.Drop => "Бросил",
        TraceKind.Insert => "Поместил",
        TraceKind.Remove => "Извлёк",
        TraceKind.Stack => "Стопка",
        TraceKind.Split => "Разделение",
        TraceKind.Merge => "Объединение",
        TraceKind.Craft => "Производство",
        TraceKind.Consume => "Расход",
        TraceKind.Ammo => "Боезапас",
        TraceKind.Open => "Открытие",
        TraceKind.Close => "Закрытие",
        TraceKind.Refusal => "Отказ",
        TraceKind.Action => "Действие",
        TraceKind.Chat => "Чат",
        TraceKind.Document => "Документ",
        TraceKind.Announcement => "Объявление",
        TraceKind.Market => "Рынок",
        TraceKind.Order => "Заказ",
        TraceKind.Dispense => "Выдача",
        TraceKind.Payment => "Оплата",
        TraceKind.Refund => "Возврат",
        TraceKind.Store => "Хранение",
        TraceKind.Restore => "Загрузка",
        TraceKind.Transfer => "Передача",
        TraceKind.Spawn => "Объект",
        TraceKind.End => "Удаление",
        TraceKind.Grid => "Грид",
        TraceKind.Door => "Дверь",
        TraceKind.Origin => "Источник",
        TraceKind.Alias => "Восстановление",
        TraceKind.Relocate => "Перемещение",
        TraceKind.Detach => "Выход",
        TraceKind.Attach => "Управление",
        TraceKind.Gap => "Пробел",
        TraceKind.Resume => "Возобновление",
        _ => "Событие"
    };
}
