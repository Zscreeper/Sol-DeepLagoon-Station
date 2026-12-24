using Stopwatch = System.Diagnostics.Stopwatch;
using System.Linq;
using Content.Server._DeepLagoon.Performance;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.Cleanup;

/// <summary>One bounded world mutation at a time; snapshots belong to their requesting administrator.</summary>
public sealed partial class AdminCleanupSystem : EntitySystem
{
    [Dependency] private AdaptiveLoadSystem _adaptive = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IAdminLogManager _audit = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IGameTiming _clock = default!;

    public static readonly string[] ModeNames = ["aged", "cleanbots", "dead-npcs", "peaceful-npcs", "floor", "space", "grids", "park-ships", "sleep-paused"];
    public static readonly string[] RouteNames = ["civilian", "criminal", "tsfmc", "mmc", "pdv"];
    internal enum Mode { Aged, Cleanbots, DeadNpcs, PeacefulNpcs, Floor, Space, Grids, ParkShips, SleepPaused,
        SpaceCargo, StationFloor, ShipFloor, OtherFloor, CoreDrone, StrandedDrone, Asteroid, Depleted, Wreck, Fragment }
    internal enum Phase { Scanning, Ready, Applying, Undoing, Done, Stopped, Error }
    private const int MaximumOperations = 16;
    private const int MaximumSnapshot = 200000;
    private const int PageSize = 30;
    private static readonly TimeSpan SnapshotLifetime = TimeSpan.FromMinutes(5);
    private readonly Dictionary<string, Operation> _operations = new();
    private Operation? _running;
    private int _configurationVersion;
    private readonly HashSet<EntityUid> _manualKeep = [];

    internal bool IsManuallyKept(EntityUid grid) => _manualKeep.Contains(grid);

    internal sealed class Target
    {
        public required EntityUid Uid;
        public required MetaDataComponent Meta;
        public required string Label;
        public required string Prototype;
        public string State = "READY";
        public string Source = "";
        public string Route = "civilian";
        public Guid Owner;
        public Guid ShipIdentity;
        public EntityUid? Retirement;
        public bool QueuedForDeletion;
        public PhysicsComponent? Body;
        public float SleepTime;
        public int Moved;
        public bool DeleteOrphan, Early;
        public int Contents;
        public string Info = "";
        public object? Evidence;
        public Dictionary<EntityUid, string>? Evacuation;
        public bool Excluded;
    }

    internal sealed class Operation
    {
        public readonly string Id = Guid.NewGuid().ToString("N")[..10];
        public required Mode Mode;
        public required int Round;
        public required int ConfigurationVersion;
        public required ICommonSession? Owner;
        public required TimeSpan Created;
        public Phase Phase = Phase.Scanning;
        public string Detail = "";
        public IEnumerator<EntityUid>? Cursor;
        public HashSet<EntityUid> Changed = [];
        public int Total, Candidates;
        public bool Prepared;
        public IEnumerator<bool>? GridPreparation;
        public int PreparationIndex;
        public Dictionary<EntityUid, HashSet<EntityUid>> Aboard = [];
        public HashSet<EntityUid> Nested = [];
        public GridCargoScan? Cargo;
        public void ReleaseScan()
        {
            Cursor?.Dispose();
            Cursor = null;
            GridPreparation?.Dispose();
            GridPreparation = null;
            Aboard = [];
            Nested = [];
            Changed = [];
            Cargo = null;
        }
        public readonly List<Target> Targets = [];
        public readonly Dictionary<string, int> Excluded = [];
        public readonly Dictionary<string, int> SkippedReasons = [];
        public readonly Dictionary<EntityUid, string> KeptGrids = [];
        public readonly HashSet<string> KeptSources = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<EntityUid, Target> Sleeping = [];
        public readonly Dictionary<string, EntityUid> Destinations = [];
        public readonly Dictionary<string, EntityUid> DestinationGrids = [];
        public readonly Dictionary<string, EntityUid> DestinationStations = [];
        public bool GridCatalogLoaded;
        public readonly Queue<EntityUid> Passengers = [];
        public int ScanIndex, ApplyIndex, Deleted, Skipped, Slept, Restored, Parked, Moved;
        public TimeSpan PreparedAt, NextSlice, GridStarted;
        public Target? CurrentGrid;
        public int EvacuationPasses;
        public bool Manager, Evacuate, Orphans;
        public int Eligible, Early, Containers, Contents, PassengerCount, OrphanCount, Confirmed;
        public readonly HashSet<Target> Pending = [];
        public readonly List<string> Risks = [];
        public double Started, Submitted, Finished;
        public string Before = "", After = "";
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ResetOperations());
        UpdatesAfter.Add(typeof(AdaptiveLoadSystem));
        InitializeIndex();
        InitializeGridProtection();
        InitializeManager();
    }

    public override void Shutdown()
    {
        EntityManager.ComponentAdded -= OnIndexedAdd;
        EntityManager.ComponentRemoved -= OnIndexedRemove;
        ShutdownManager();
        ResetOperations();
        base.Shutdown();
    }

    private void ResetOperations()
    {
        if (_running is { } job) Stop(job, "Смена раунда или остановка системы");
        ResetManager();
        _operations.Clear(); _manualKeep.Clear(); _destinationOverrides.Clear();
        _initialGrids.Clear(); _initialSources.Clear(); _configurationVersion++;
    }

    internal bool CanUse(ICommonSession? player) => player == null || _admins.HasAdminFlag(player, AdminFlags.Server);

    internal string Execute(ICommonSession? player, string[] args)
    {
        if (!CanUse(player)) throw new InvalidOperationException("Нужны активные права Server.");
        if (args.Length == 0) throw new ArgumentException("Укажите действие.");
        switch (args[0])
        {
            case "preview" when args.Length == 2:
                return Status(Preview(player, ParseMode(args[1])));
            case "destinations" when args.Length == 1:
                return DescribeDestinations();
            case "destination" when args.Length == 3:
                EnsureIdle();
                SetDestination(args[1], ParseEntity(args[2]));
                Audit(player, $"destination {args[1]} {args[2]}");
                return DescribeDestinations();
            case "keep" when args.Length == 2:
                EnsureIdle();
                var grid = ParseEntity(args[1]);
                if (!HasComp<MapGridComponent>(grid)) throw new ArgumentException("Нужен сетевой ID грида.");
                _manualKeep.Add(grid); _configurationVersion++;
                Audit(player, $"keep {ToPrettyString(grid)}");
                return "Грид сохранён до конца раунда. Предыдущие списки нужно сформировать заново.";
        }
        if (args.Length < 2 || !_operations.TryGetValue(args[1], out var operation)) throw new ArgumentException("Неизвестный ID операции.");
        switch (args[0])
        {
            case "status" when args.Length == 2: return Status(operation);
            case "list" or "blocked" when args.Length is 2 or 3:
                var offset = args.Length == 3 && int.TryParse(args[2], out var parsed) ? parsed : args.Length == 2 ? 0 : -1;
                if (offset < 0) throw new ArgumentException("offset должен быть неотрицательным целым числом.");
                return List(operation, offset, args[0] == "blocked");
            case "apply" when args.Length == 2:
                if (operation.Manager) throw new InvalidOperationException("Примените этот список в окне ручной очистки.");
                EnsureOwner(operation, player); Apply(operation); return Status(operation);
            case "undo" when args.Length == 2:
                EnsureOwner(operation, player); Undo(operation); return Status(operation);
            case "stop" when args.Length == 2:
                Audit(player, $"stop {operation.Id}"); Stop(operation, "Остановлено администратором; выполненные действия сохранены"); return Status(operation);
            default: throw new ArgumentException("Неизвестное действие или неверное число аргументов.");
        }
    }

    internal static Mode ParseMode(string name)
    {
        var index = Array.IndexOf(ModeNames, name);
        if (index < 0) throw new ArgumentException("Режим: " + string.Join(", ", ModeNames));
        return (Mode)index;
    }

    private EntityUid ParseEntity(string text)
    {
        if (text.StartsWith('n')) text = text[1..];
        if (!int.TryParse(text, out var value) || value <= 0 || !TryGetEntity(new NetEntity(value), out var entity) || entity is not { } uid || TerminatingOrDeleted(uid))
            throw new ArgumentException("Ожидается существующий сетевой ID сущности, например n12345.");
        return uid;
    }

    private void EnsureIdle()
    {
        if (_running != null || _operations.Values.Any(j => PendingDeletions(j) > 0))
            throw new InvalidOperationException("Другая очистка ещё выполняется; дождитесь завершения или используйте stop.");
    }

    private void EnsureOwner(Operation job, ICommonSession? player)
    {
        if (job.Owner?.UserId != player?.UserId) throw new InvalidOperationException("Применить список может только создавший его администратор.");
    }

    internal Operation Preview(ICommonSession? owner, Mode mode) => CreatePreview(owner, mode, false, false, false);

    internal Operation PreviewManager(ICommonSession? owner, Mode mode, bool evacuate = false, bool orphans = false)
        => CreatePreview(owner, mode, true, evacuate, orphans);

    private Operation CreatePreview(ICommonSession? owner, Mode mode, bool manager, bool evacuate, bool orphans)
    {
        if (!CanUse(owner)) throw new InvalidOperationException("Нужны активные права Server.");
        EnsureIdle(); RequireRound();
        foreach (var old in _operations.Values.Where(j => j.Phase is not (Phase.Scanning or Phase.Applying or Phase.Undoing) && j.Sleeping.Count == 0 && j.Pending.Count == 0).OrderBy(j => j.Created).ToArray())
        {
            if (_operations.Count < MaximumOperations) break;
            Archive(old);
            _operations.Remove(old.Id);
        }
        if (_operations.Count >= MaximumOperations) throw new InvalidOperationException("Достигнут лимит списков; завершите undo оставшихся операций усыпления.");
        var job = new Operation { Manager = manager, Evacuate = evacuate, Orphans = orphans, Mode = mode, Owner = owner, Round = _ticker.RoundId, ConfigurationVersion = _configurationVersion, Created = _clock.RealTime };
        Snapshot(job);
        _operations.Add(job.Id, job); _running = job;
        Audit(job, "preview"); return job;
    }

    private void RequireRound()
    {
        if (_ticker.RunLevel != GameRunLevel.InRound) throw new InvalidOperationException("Очистка доступна только в идущем раунде.");
    }

    private void Validate(Operation job, bool requireConfiguration = true)
    {
        RequireRound();
        if (job.Round != _ticker.RoundId || requireConfiguration && job.ConfigurationVersion != _configurationVersion) throw new InvalidOperationException("Раунд или исключения изменились; сформируйте новый preview.");
        if (!CanUse(job.Owner) || job.Owner?.Status is Robust.Shared.Enums.SessionStatus.Disconnected or Robust.Shared.Enums.SessionStatus.Zombie)
            throw new InvalidOperationException("Создавший операцию администратор отключился или потерял права Server.");
    }

    internal void Apply(Operation job)
    {
        EnsureIdle(); Validate(job);
        if (job.Phase != Phase.Ready || _clock.RealTime - job.PreparedAt > SnapshotLifetime) throw new InvalidOperationException("Нужен готовый preview не старше 5 минут.");
        BeginMeasurement(job);
        job.Phase = Phase.Applying; job.ApplyIndex = 0; _running = job;
        Audit(job, "apply");
    }

    private void Undo(Operation job)
    {
        EnsureIdle(); Validate(job, false);
        if (job.Mode != Mode.SleepPaused || job.Sleeping.Count == 0) throw new InvalidOperationException("undo доступен только для неизменившихся объектов sleep-paused.");
        BeginMeasurement(job);
        job.Targets.Clear(); job.Targets.AddRange(job.Sleeping.Values); job.ApplyIndex = 0; job.Phase = Phase.Undoing; _running = job;
        Audit(job, "undo");
    }

    private void Stop(Operation job, string reason)
    {
        job.ReleaseScan();
        job.Phase = Phase.Stopped; job.Detail = reason;
        if (_running == job) _running = null;
        job.CurrentGrid = null; job.Passengers.Clear();
        Audit(job, "stop");
    }

    public override void Update(float frameTime)
    {
        UpdateManager();
        if (_running is not { } job || _clock.RealTime < job.NextSlice) return;
        try
        {
            Validate(job, job.Phase != Phase.Undoing);
            using var slice = _adaptive.BackgroundWork.Acquire(AdaptiveWorkKind.CleanupManager, .001);
            if (!slice.Granted) return;
            if (job.Phase == Phase.Scanning && !job.Prepared)
            {
                RefreshPlayerProtection();
                if (job.Mode is Mode.Grids or Mode.ParkShips) job.GridPreparation = PrepareGrids(job);
                if (job.Mode >= Mode.SpaceCargo) _deletion.CopyManagerProtection(_managerProtected);
                job.Prepared = true;
                if (Stopwatch.GetTimestamp() >= slice.Deadline) return;
            }

            // Preview data can only exclude. Recheck live protection on every
            // destructive slice. Always allow one step on a granted turn.
            if (job.Phase != Phase.Scanning && job.Mode < Mode.SpaceCargo) RefreshPlayerProtection();
            var changed = 0;
            for (var step = 0; step < 512 && changed < 8 &&
                (step == 0 || Stopwatch.GetTimestamp() < slice.Deadline); step++)
            {
                if (job.Phase == Phase.Scanning)
                {
                    if (job.GridPreparation is { } preparation)
                    {
                        if (preparation.MoveNext())
                        {
                            job.PreparationIndex++;
                            continue;
                        }
                        preparation.Dispose();
                        job.GridPreparation = null;
                    }
                    if (job.Cargo == null)
                    {
                        if (!job.Cursor!.MoveNext())
                        {
                            job.ReleaseScan();
                            job.Phase = Phase.Ready; job.PreparedAt = _clock.RealTime; _running = null;
                            Audit(job, "preview ready"); return;
                        }
                        job.ScanIndex++;
                        if (!Candidate(job, job.Cursor.Current)) continue;
                        if (++job.Candidates > MaximumSnapshot)
                            throw new InvalidOperationException($"Больше {MaximumSnapshot} кандидатов. Очистка не запущена.");
                    }
                    var uid = job.Cursor!.Current;
                    if (!StepCargo(job, uid, slice.Deadline)) return;
                    var previous = job.Targets.Count;
                    Inspect(job, uid);
                    job.Cargo = null;
                    if (job.Targets.Count > previous) RecordCandidate(job, job.Targets[^1]);
                }
                else if (job.Mode is Mode.Grids or Mode.ParkShips)
                {
                    StepGrid(job); break;
                }
                else
                {
                    if (job.ApplyIndex >= job.Targets.Count) { Complete(job); return; }
                    var target = job.Targets[job.ApplyIndex];
                    if (!StepCargo(job, target.Uid, slice.Deadline)) return;
                    job.ApplyIndex++;
                    if (ApplyEntity(job, target)) changed++;
                    job.Cargo = null;
                    if (target.Retirement != null || target.QueuedForDeletion) job.Pending.Add(target);
                }
            }
            if (changed > 0 || job.Phase == Phase.Applying && job.Mode is Mode.Grids or Mode.ParkShips)
                job.NextSlice = _clock.RealTime + TimeSpan.FromMilliseconds(250);
        }
        catch (Exception ex)
        {
            job.ReleaseScan();
            job.Phase = Phase.Error; job.Detail = ex.Message; _running = null;
            job.CurrentGrid = null; job.Passengers.Clear();
            Log.Error($"Cleanup {job.Id}: {ex}"); Audit(job, "error");
        }
    }

    private void Complete(Operation job)
    {
        job.Phase = Phase.Done; job.Detail = "Обработка завершена; проверьте blocked/skipped и pending."; _running = null; Audit(job, "done");
    }

    private static void Count(Dictionary<string, int> counts, string reason) => counts[reason] = counts.GetValueOrDefault(reason) + 1;
    private void Skip(Operation job, Target target, string reason)
    {
        target.State = "SKIP: " + reason; job.Skipped++; Count(job.SkippedReasons, reason);
    }

    private int PendingDeletions(Operation job)
    {
        if (job.Pending.Count > 0) CheckPending(job);
        return job.Pending.Count;
    }
    internal string Status(Operation job)
    {
        if (job.Pending.Count > 0) CheckPending(job);
        return $"{job.Id}: {ModeKey(job.Mode)} round={job.Round} state={job.Phase}; scanned={job.ScanIndex}; selected={job.Targets.Count(t => !t.State.StartsWith("KEEP") && !t.State.StartsWith("BLOCKED"))}; " +
            $"deleted={job.Deleted + job.Targets.Count(t => t.State == "DELETED")}; pending={PendingDeletions(job)}; parked={job.Parked}; moved={job.Moved}; slept={job.Slept}; restored={job.Restored}; skipped={job.Skipped}; remaining={Math.Max(0, job.Phase == Phase.Scanning ? job.Total - job.ScanIndex : job.Targets.Count - job.ApplyIndex)}\n" +
            $"{job.Detail}\nИсключено: {string.Join("; ", job.Excluded.Select(p => $"{p.Key}={p.Value}"))}\n" +
            $"Пропущено при применении: {string.Join("; ", job.SkippedReasons.Select(p => $"{p.Key}={p.Value}"))}\n" +
            (job.Phase == Phase.Ready ? $"Список готов на 5 минут. Запуск: dlcleanup apply {job.Id}" : "");
    }

    private string List(Operation job, int offset, bool blocked)
    {
        var rows = job.Targets.Where(t => blocked == (t.State.StartsWith("KEEP") || t.State.StartsWith("BLOCKED") || t.State.StartsWith("SKIP"))).ToArray();
        return $"{job.Id}: rows={rows.Length}; offset={offset}\n" + string.Join("\n", rows.Skip(offset).Take(PageSize).Select(t => $"{t.Label} | {t.Prototype} | {t.State}" + (t.Source.Length > 0 ? $" | {t.Source}" : "")));
    }

    private void Audit(ICommonSession? actor, string action) => _audit.Add(LogType.AdminCommands, LogImpact.High,
        $"{actor?.Name ?? "SERVER"} ({actor?.UserId.ToString() ?? "console"}) dlcleanup {action}");
    private void Audit(Operation job, string action)
    {
        if (job.Phase is Phase.Done or Phase.Stopped or Phase.Error) EndSubmission(job);
        Audit(job.Owner,
        $"{action} operation={job.Id} mode={ModeKey(job.Mode)} round={job.Round} state={job.Phase} deleted={job.Deleted} parked={job.Parked} moved={job.Moved} slept={job.Slept} restored={job.Restored} skipped={job.Skipped} {job.Detail}");
    }
}
