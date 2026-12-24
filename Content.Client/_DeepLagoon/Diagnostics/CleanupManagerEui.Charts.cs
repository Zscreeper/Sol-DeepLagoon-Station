using System.Globalization;
using System.Numerics;
using Content.Shared._DeepLagoon.Performance;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._DeepLagoon.Diagnostics;

public sealed partial class CleanupManagerEui
{
    private static readonly Color Pvs = Color.FromHex("#B497FD");
    private static readonly Color Limit = Color.FromHex("#FF7C81");
    private static readonly Color StartMark = Color.FromHex("#72ADFF");
    private static readonly Color SubmitMark = Color.FromHex("#F7D479");
    private static readonly Color EndMark = Color.FromHex("#7EE592");
    private readonly List<PerformanceMonitorSample> _samples = new();
    private readonly Label _timeLeft = Line("—", Muted), _timeRight = Line("—", Muted);
    private readonly Label _cursor = Line("Наведите курсор на график");
    private readonly Label _msScale = Line("мс"), _tpsScale = Line("TPS", Accent);
    private readonly Label _startMark = Line("Начало", StartMark), _endMark = Line("Конец", EndMark);
    private readonly Label _submitMark = Line("В очереди", SubmitMark);
    private int _seconds = 600;
    private double _from, _to, _maxMs, _maxTps;
    private double? _cursorTime;
    private int _first;

    private static string Number(double? value) => value is { } n && double.IsFinite(n)
        ? n.ToString("0.##", CultureInfo.InvariantCulture) : "—";

    private static string Clock(double seconds) => seconds is > 0 and < 253402290000
        ? DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000)).ToOffset(TimeSpan.FromHours(3))
            .ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "—";

    private ScrollContainer BuildCharts()
    {
        var charts = Column(4);
        var tools = Row();
        var range = new OptionButton { ToolTip = "Период обоих графиков" };
        foreach (var minutes in new[] { 2, 10, 30, 60 }) range.AddItem($"{minutes} мин", minutes * 60);
        range.SelectId(_seconds);
        range.OnItemSelected += e =>
        {
            _seconds = e.Id;
            range.SelectId(_seconds);
            _cursorTime = null;
            RefreshCharts();
        };
        tools.AddChild(range);
        tools.AddChild(_startMark);
        tools.AddChild(_submitMark);
        tools.AddChild(_endMark);
        charts.AddChild(tools);
        var legend = Row();
        legend.AddChild(_msScale);
        legend.AddChild(Line("Тик"));
        legend.AddChild(Line("Физика", Warning));
        legend.AddChild(Line("PVS", Pvs));
        legend.AddChild(Line("Лимит", Limit));
        charts.AddChild(legend);
        var phases = new Timeline(this, false);
        var tps = new Timeline(this, true);
        charts.AddChild(phases);
        charts.AddChild(_tpsScale);
        charts.AddChild(tps);
        var axis = Row();
        _timeRight.Align = Label.AlignMode.Right;
        axis.AddChild(_timeLeft);
        axis.AddChild(_timeRight);
        charts.AddChild(axis);
        charts.AddChild(_cursor);
        var scroll = Scroll(charts);
        scroll.OnResized += () =>
        {
            var height = Math.Max(170, scroll.Height - 165);
            phases.SetHeight = height * .60f;
            tps.SetHeight = height * .40f;
        };
        return scroll;
    }

    private void UpdateCharts(CleanupManagerState data)
    {
        foreach (var sample in data.Samples)
            if (double.IsFinite(sample.Time) && (_samples.Count == 0 || _samples[^1].Time < sample.Time))
                _samples.Add(sample);
        _to = Math.Max(data.Now, _samples.Count > 0 ? _samples[^1].Time : 0);
        var trim = 0;
        while (trim < _samples.Count && _samples[trim].Time < _to - 3600) trim++;
        if (trim > 0) _samples.RemoveRange(0, trim);
        var latest = _samples.Count == 0 ? null : _samples[^1];
        Set(_online, data.Online.ToString());
        Set(_tps, Number(latest?.Tps));
        Set(_tick, Number(latest?.TickMs));
        Set(_physics, Number(latest?.PhysicsMs));
        var age = latest is { SummaryAgeSeconds: >= 0 } ? latest.SummaryAgeSeconds + _to - latest.Time : -1;
        Set(_age, age >= 0 ? $"{age:0} с" : "Нет данных");
        _age.FontColorOverride = latest == null || age < 0 || age > Math.Max(10, 2.5 * latest.SummaryWindowSeconds) ? Warning : Accent;
        _age.ToolTip = latest == null ? "Ожидание первой выборки" :
            $"Последняя выборка {Clock(latest.Time)} МСК  ·  окно измерения фаз {latest.SummaryWindowSeconds:0.#} с";
        _tick.FontColorOverride = data.TickBudgetMs > 0 && latest?.TickMs > data.TickBudgetMs ? Limit : Color.White;
        RefreshCharts();
    }

    private CleanupSummary? Marked => _state?.Selected ?? _state?.Active;
    private double StartTime => Marked?.Started ?? 0;

    private void RefreshCharts()
    {
        _from = _to - _seconds;
        _first = 0;
        while (_first < _samples.Count && _samples[_first].Time < _from) _first++;
        var budget = _state?.TickBudgetMs ?? 0;
        _maxMs = Math.Max(1, budget);
        _maxTps = budget > 0 ? 1000 / budget : 1;
        for (var i = _first; i < _samples.Count; i++)
        {
            var p = _samples[i];
            _maxMs = Math.Max(_maxMs, Math.Max(p.TickMs ?? 0, Math.Max(p.PhysicsMs ?? 0, p.GameStateMs ?? 0)));
            _maxTps = Math.Max(_maxTps, p.Tps);
        }
        _maxMs = Math.Ceiling(_maxMs);
        _maxTps = Math.Ceiling(_maxTps);
        Set(_msScale, $"0–{_maxMs:0} мс");
        Set(_tpsScale, $"TPS  ·  0–{_maxTps:0}");
        Set(_timeLeft, Clock(_from) + " МСК");
        Set(_timeRight, Clock(_to));
        Set(_startMark, "Начало  " + Clock(StartTime));
        _submitMark.Visible = Marked is { Submitted: > 0 } job && (job.Finished <= 0 || job.Finished > job.Submitted);
        Set(_submitMark, "В очереди  " + Clock(Marked?.Submitted ?? 0));
        Set(_endMark, "Конец  " + Clock(Marked?.Finished ?? 0));
        if (_cursorTime < _from) _cursorTime = null;
        ReadCursor(_cursorTime);
    }

    private void ReadCursor(double? at)
    {
        _cursorTime = at;
        if (_first >= _samples.Count)
        {
            Set(_cursor, "За этот период нет измерений.");
            return;
        }
        // Both traces and the readout snap to the very same measured instant.
        var left = _first;
        var right = _samples.Count - 1;
        var target = at ?? _to;
        while (left < right)
        {
            var middle = (left + right) / 2;
            if (_samples[middle].Time < target) left = middle + 1;
            else right = middle;
        }
        if (left > _first && target - _samples[left - 1].Time < _samples[left].Time - target) left--;
        var sample = _samples[left];
        if (at != null) _cursorTime = sample.Time;
        Set(_cursor, $"{Clock(sample.Time)}   TPS {Number(sample.Tps)}   Тик {Number(sample.TickMs)}   " +
            $"Физика {Number(sample.PhysicsMs)}   PVS {Number(sample.GameStateMs)}   Лимит {Number(_state?.TickBudgetMs)} мс");
    }

    private sealed class Timeline : Control
    {
        private static readonly Color Background = Color.FromHex("#101923");
        private static readonly Color Grid = Color.FromHex("#2A3948");
        private readonly CleanupManagerEui _view;
        private readonly bool _tps;

        public Timeline(CleanupManagerEui view, bool tps)
        {
            _view = view;
            _tps = tps;
            MouseFilter = MouseFilterMode.Stop;
            HorizontalExpand = true;
            SetHeight = tps ? 80 : 130;
            OnMouseExited += _ => view.ReadCursor(null);
        }

        protected override void MouseMove(GUIMouseMoveEventArgs args)
        {
            base.MouseMove(args);
            _view.ReadCursor(_view._from + Math.Clamp(args.RelativePosition.X / Math.Max(1, Width), 0, 1) * _view._seconds);
        }

        private float X(double time) => (float)((time - _view._from) / _view._seconds * (PixelWidth - 1));
        private float Y(double value) => PixelHeight - 2 -
            (float)Math.Clamp(value / (_tps ? _view._maxTps : _view._maxMs), 0, 1) * (PixelHeight - 4);

        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);
            if (PixelWidth < 2 || PixelHeight < 5) return;
            handle.DrawRect(PixelSizeBox, Background);
            for (var i = 1; i < 4; i++)
            {
                var x = PixelWidth * i / 4f;
                var y = PixelHeight * i / 4f;
                handle.DrawLine(new Vector2(0, y), new Vector2(PixelWidth, y), Grid);
                handle.DrawLine(new Vector2(x, 0), new Vector2(x, PixelHeight), Grid);
            }
            if (_tps)
                Trace(handle, Accent, p => p.Tps);
            else
            {
                if (_view._state is { TickBudgetMs: > 0 } state)
                {
                    var y = Y(state.TickBudgetMs);
                    handle.DrawLine(new Vector2(0, y), new Vector2(PixelWidth, y), Limit);
                }
                Trace(handle, Color.White, p => p.TickMs);
                Trace(handle, Warning, p => p.PhysicsMs);
                Trace(handle, Pvs, p => p.GameStateMs);
            }
            Mark(handle, _view.StartTime, StartMark);
            if (_view._submitMark.Visible)
                Mark(handle, _view.Marked?.Submitted ?? 0, SubmitMark);
            Mark(handle, _view.Marked?.Finished ?? 0, EndMark);
            if (_view._cursorTime is { } cursor) Mark(handle, cursor, Color.White);
        }

        private void Mark(DrawingHandleScreen handle, double time, Color color)
        {
            if (time <= 0 || time < _view._from || time > _view._to) return;
            var x = X(time);
            handle.DrawLine(new Vector2(x, 0), new Vector2(x, PixelHeight), color);
        }

        private void Trace(DrawingHandleScreen handle, Color color, Func<PerformanceMonitorSample, double?> select)
        {
            Vector2? previous = null;
            var last = 0d;
            for (var i = _view._first; i < _view._samples.Count; i++)
            {
                var sample = _view._samples[i];
                if (select(sample) is not { } value || !double.IsFinite(value)) { previous = null; continue; }
                var point = new Vector2(X(sample.Time), Y(value));
                if (previous is { } from && sample.Time - last <= Math.Max(3, sample.WindowSeconds * 2.5))
                    handle.DrawLine(from, point, color);
                else
                    handle.DrawCircle(point, 1.5f, color);
                last = sample.Time;
                previous = point;
            }
        }
    }
}
