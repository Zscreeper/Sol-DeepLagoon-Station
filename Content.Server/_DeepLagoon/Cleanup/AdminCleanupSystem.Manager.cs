using System.Linq;
using Content.Server._DeepLagoon.Diagnostics;
using Content.Server.Administration;
using Content.Server.EUI;
using Content.Shared._DeepLagoon.Performance;
using Content.Shared.Administration;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AdminCleanupSystem
{
    [Dependency] private EuiManager _euis = default!;
    [Dependency] private PerformanceMonitorSystem _monitor = default!;
    private readonly HashSet<CleanupManagerEui> _managers = [];
    private readonly List<CleanupSummary> _archive = [];
    private TimeSpan _refreshAt;
    private static readonly Dictionary<Mode, CleanupCategory> Categories = new()
    {
        [Mode.SpaceCargo] = new("space-cargo", "Космос", false),
        [Mode.StationFloor] = new("station-floor", "Пол станций", false),
        [Mode.ShipFloor] = new("ship-floor", "Пол шаттлов", false),
        [Mode.OtherFloor] = new("other-floor", "Пол прочих гридов", false),
        [Mode.CoreDrone] = new("drone-core", "Дроны без ядра", true),
        [Mode.StrandedDrone] = new("drone-thrust", "Дроны без тяги", true),
        [Mode.Asteroid] = new("asteroids", "Астероиды", true),
        [Mode.Depleted] = new("depleted", "Выработанные", true),
        [Mode.Wreck] = new("wrecks", "Обломки кораблей", true),
        [Mode.Fragment] = new("fragments", "Мелкие фрагменты", true),
        [Mode.Aged] = new("aged", "Старый мусор", false),
        [Mode.DeadNpcs] = new("dead-npcs", "Мёртвые NPC", false),
        [Mode.PeacefulNpcs] = new("peaceful-npcs", "Мирные NPC", false),
        [Mode.Cleanbots] = new("cleanbots", "Уборочные боты", false),
        [Mode.Grids] = new("grids", "Прочие гриды", true),
        [Mode.ParkShips] = new("park-ships", "Парковка", true),
        [Mode.SleepPaused] = new("sleep-paused", "Усыпление на паузе", false),
    };

    private static string ModeKey(Mode mode) => mode < Mode.SpaceCargo ? ModeNames[(int)mode] : Categories[mode].Key;

    private void InitializeManager() => _admins.OnPermsChanged += ManagerPermissionsChanged;

    private void ShutdownManager()
    {
        _admins.OnPermsChanged -= ManagerPermissionsChanged;
        foreach (var viewer in _managers.ToArray()) viewer.Close();
    }

    private void ResetManager()
    {
        _archive.Clear();
        _waitingComparisons.Clear();
        foreach (var viewer in _managers)
        {
            viewer.Select("");
            viewer.Settings = viewer.Message = "";
            viewer.LastSample = viewer.HistoryPage = 0;
            viewer.StateDirty();
        }
    }

    internal bool CanViewManager(ICommonSession player) => CanUse(player) || _monitor.CanRead(player);

    internal bool OpenManager(ICommonSession player)
    {
        if (!CanViewManager(player)) return false;
        foreach (var old in _managers.Where(v => v.Player == player).ToArray()) old.Close();
        _euis.OpenEui(new CleanupManagerEui(this), player);
        return true;
    }

    internal void SubscribeManager(CleanupManagerEui viewer)
    {
        _managers.Add(viewer);
        _monitor.WatchCleanup(true);
        var latest = _operations.Values.Where(j => j.Owner == viewer.Player).MaxBy(j => j.Created);
        viewer.Select((_running ?? latest)?.Id ?? "");
        viewer.StateDirty();
    }

    internal void UnsubscribeManager(CleanupManagerEui viewer)
    {
        _managers.Remove(viewer);
        RefreshSampling();
    }

    private void ManagerPermissionsChanged(AdminPermsChangedEventArgs args)
    {
        if (_running is { } job && job.Owner == args.Player && !CanUse(args.Player))
            Stop(job, "Администратор потерял права Server.");
        foreach (var viewer in _managers.Where(v => v.Player == args.Player).ToArray())
        {
            if (!CanViewManager(viewer.Player)) viewer.Close();
            else viewer.StateDirty();
        }
    }

    private void UpdateManager()
    {
        if (_clock.RealTime < _refreshAt) return;
        _refreshAt = _clock.RealTime + TimeSpan.FromSeconds(1);
        UpdateMeasurements();
        foreach (var viewer in _managers) viewer.StateDirty();
    }

    private void RefreshSampling() => _monitor.WatchCleanup(_managers.Count > 0 || _waitingComparisons.Count > 0 ||
        _operations.Values.Any(job => job.Started > 0 && job.After == ""));

    internal void HandleManager(CleanupManagerEui viewer, CleanupRequest request)
    {
        var player = viewer.Player;
        if (!CanViewManager(player)) throw new InvalidOperationException("Нет доступа.");
        if (request.Id is not { Length: <= 48 } || request.Text is not { Length: <= 96 } ||
            request.Route is not { Length: <= 24 } || request.Page is < 0 or > 100000)
            throw new ArgumentException("Некорректный запрос.");
        _operations.TryGetValue(request.Id, out var job);
        switch (request.Action)
        {
            case CleanupAction.Settings:
                ReadSettings(viewer);
                return;
            case CleanupAction.History:
                viewer.HistoryPage = request.Page;
                return;
            case CleanupAction.Select:
                if (job == null && !_archive.Any(row => row.Id == request.Id))
                    throw new InvalidOperationException("Операция недоступна.");
                viewer.Select(request.Id);
                return;
            case CleanupAction.Page:
                if (job == null || viewer.Selected != job.Id) return;
                viewer.Page = request.Page;
                viewer.Search = request.Text.Trim();
                viewer.Blocked = request.Blocked;
                return;
        }

        if (!CanUse(player)) throw new InvalidOperationException("Только просмотр. Для управления нужны права Server.");
        switch (request.Action)
        {
            case CleanupAction.Preview:
                var category = Categories.SingleOrDefault(pair => pair.Value.Key == request.Id);
                if (category.Value == null || request.Orphans && category.Key != Mode.ParkShips ||
                    request.Evacuate && category.Key is not (Mode.Grids or Mode.ParkShips))
                    throw new ArgumentException("Неизвестная категория или недопустимый режим.");
                var created = PreviewManager(player, category.Key, request.Evacuate, request.Orphans);
                viewer.Select(created.Id);
                viewer.HistoryPage = 0;
                break;
            case CleanupAction.Apply when job != null:
                if (viewer.Selected != job.Id || job.Owner != player || !job.Manager || !Categories.TryGetValue(job.Mode, out var mode) ||
                    job.Evacuate != request.Evacuate || job.Orphans != request.Orphans || mode.Confirm && !request.Confirm ||
                    job.Eligible == 0)
                    throw new InvalidOperationException("Необходим собственный готовый список и подтверждение выбранных действий.");
                Apply(job);
                break;
            case CleanupAction.Stop when job != null && job == _running:
                Audit(player, $"stop {job.Id}");
                Stop(job, $"Остановлено администратором {player.Name}. Выполненные действия сохранены.");
                break;
            case CleanupAction.Undo when job != null && viewer.Selected == job.Id && job.Owner == player:
                Undo(job);
                break;
            case CleanupAction.Keep or CleanupAction.Destination:
                RequireRound();
                viewer.Message = request.Action == CleanupAction.Keep
                    ? Execute(player, ["keep", request.Text.Trim()])
                    : SetManagerDestination(player, request.Route, request.Text.Trim());
                ReadSettings(viewer);
                break;
            default:
                throw new InvalidOperationException("Операция изменилась или недоступна. Обновите список.");
        }

        foreach (var other in _managers) other.StateDirty();
    }

    private string SetManagerDestination(ICommonSession player, string route, string id)
    {
        EnsureIdle();
        SetDestination(route, ParseEntity(id));
        Audit(player, $"destination {route} {id}");
        return "Точка эвакуации сохранена. Обновите прежние списки.";
    }

    private void ReadSettings(CleanupManagerEui viewer)
    {
        viewer.SettingsVersion = _configurationVersion;
        viewer.Settings = "Защита до конца раунда: " +
            string.Join(", ", _manualKeep.Where(Exists).Select(uid => $"{GetNetEntity(uid)} {Name(uid)}")) +
            "\n" + DescribeDestinations();
    }

    private static void RecordCandidate(Operation job, Target target)
    {
        target.Excluded = target.State.StartsWith("BLOCKED") || target.State.StartsWith("KEEP");
        if (target.Excluded) return;
        job.Eligible++;
        if (target.Early) job.Early++;
        if (target.Contents > 0) job.Containers++;
        job.Contents += target.Contents;
        job.PassengerCount += target.Evacuation?.Count ?? 0;
        if (target.DeleteOrphan) job.OrphanCount++;
        if (target.DeleteOrphan || target.Evacuation?.Count > 0)
            job.Risks.Add($"{target.Label} · {(target.DeleteOrphan ? "удаление бесхозного" : "эвакуация")} · {target.Info}");
    }
}
