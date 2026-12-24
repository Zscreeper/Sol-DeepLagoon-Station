using System.Linq;
using Content.Server._DeepLagoon.Diagnostics;
using Content.Server._DeepLagoon.LostFound;
using Content.Server.Botany.Systems;
using Content.Server._DeepLagoon.Performance;
using Content.Shared._DeepLagoon.Performance;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AdminCleanupSystem
{
    private static readonly CleanupCategory[] Buttons = Categories.Values.ToArray();
    private static int PagesFor(int count) => Math.Max(1, (count + PageSize - 1) / PageSize);

    private int ValidSeconds(Operation job) => job.Phase == Phase.Ready &&
        job.Round == _ticker.RoundId && job.ConfigurationVersion == _configurationVersion
        ? Math.Max(0, (int) Math.Ceiling((job.PreparedAt + SnapshotLifetime - _clock.RealTime).TotalSeconds)) : 0;

    private CleanupSummary Summary(Operation job)
    {
        var phase = job.Phase switch
        {
            Phase.Scanning => "Поиск",
            Phase.Ready => ValidSeconds(job) > 0 ? "Список готов" : "Обновите список",
            Phase.Applying => "Применение",
            Phase.Undoing => "Пробуждение",
            Phase.Done when job.Pending.Count > 0 => "Ожидает удаления",
            Phase.Done => "Завершено",
            Phase.Stopped => "Остановлено",
            _ => "Ошибка",
        };
        var name = Categories.TryGetValue(job.Mode, out var category) ? category.Name : ModeKey(job.Mode);
        var progress = job.GridPreparation != null ? $"Проверка защиты и пассажиров · {job.PreparationIndex}"
            : job.Phase == Phase.Scanning && job.Cargo is { } cargo
            ? $"Проверено {job.ScanIndex}/{job.Total} · на гриде осмотрено {cargo.Visited}"
            : job.Phase == Phase.Scanning ? $"Проверено {job.ScanIndex}/{job.Total}" :
            job.Phase == Phase.Ready ? $"Подходит {job.Eligible} из {job.ScanIndex}" :
            $"Обработано {job.ApplyIndex}/{job.Targets.Count}";
        var result = $"Удалено {job.Deleted + job.Confirmed} · в очереди {job.Pending.Count} · пропущено {job.Skipped}";
        if (job.Mode is Mode.Grids or Mode.ParkShips) result += $" · припарковано {job.Parked} · эвакуировано {job.Moved}";
        if (job.Mode == Mode.SleepPaused) result = $"Усыплено {job.Slept} · пробуждено {job.Restored} · пропущено {job.Skipped}";
        if (job.Phase is Phase.Scanning or Phase.Ready) result = $"Найдено {job.Eligible} · исключено {job.Excluded.Values.Sum()}";
        if (job.Phase is Phase.Error or Phase.Stopped) result += " · " + job.Detail;
        if (job.SkippedReasons.Count > 0) result += "\n" + Reasons(job.SkippedReasons);
        var comparison = job.Started <= 0 ? "" : job.Finished <= 0 ? "Ожидается завершение" : Comparison(job.Before, job.After);
        return new(job.Id, name, job.Owner?.Name ?? "Сервер", phase, progress, result, comparison,
            job.Started, job.Submitted, job.Finished, true);
    }

    private static string Reasons(Dictionary<string, int> reasons) => string.Join(" · ",
        reasons.OrderByDescending(row => row.Value).Take(16).Select(row => $"{Translate(row.Key)} ×{row.Value}"));

    private static string Translate(string reason) => reason switch
    {
        "player_or_offline_character" => "персонаж игрока",
        "carried_or_attached_npc" => "NPC в руках, хранилище или закреплён",
        "pet_or_owned_npc" => "питомец или NPC с владельцем",
        "towed_npc" => "NPC на буксировке",
        "cargo_protected" => "груз под защитой при разборе или возврате",
        "changed_during_scan" => "изменилось во время поиска",
        "explicit_map_protection" or "cleanup_immune" => "защита от очистки",
        "missing_or_identity_changed" or "missing_or_retiring" => "уже исчез или заменён",
        "nonempty_bag_or_crate" => "непустой контейнер",
        "age_not_due" => "срок ещё не истёк",
        "near_observer" => "наблюдатель рядом",
        "mob_in_subtree" or "player_or_grid_in_subtree" => "защищённое содержимое",
        "administrator_or_map_exclusion" => "защита администратора или карты",
        "frozen_parking_or_isolation" => "пауза, парковка или изоляция",
        "retiring" => "уже в очереди удаления",
        "not_a_loose_floor_object" => "не лежит свободно на полу",
        "hostile_faction" or "hostile_to_players" => "враждебная фракция",
        "unknown_faction" => "фракция неизвестна",
        "living_mob" => "живой персонаж",
        "protected_paused_body" or "not_an_unchanged_paused_body" => "физическое тело под защитой",
        "KEEP: administrator_exclusion" => "защита администратора",
        "KEEP: station" or "KEEP: station_member" => "станция",
        "BLOCKED: unknown_grid_provenance" => "происхождение грида неизвестно",
        "BLOCKED: FTL_or_repair" => "прыжок или ремонт",
        "BLOCKED: missing_or_retiring" => "грид исчез или уже удаляется",
        "READY" => "готово",
        "DELETED" or "REMOVED" => "удалено",
        "SLEPT" => "усыплено",
        "RESTORED" => "пробуждено",
        "DELETE QUEUED" => "в очереди",
        "PARKED" => "припарковано",
        "EVACUATING" => "эвакуация",
        _ => reason.Replace("READY DELETE ORPHAN", "Удалить бесхозный").Replace("READY PARK", "Припарковать")
            .Replace("READY |", "Удалить |").Replace("occupants=", "на борту ").Replace("route=", "маршрут ")
            .Replace("BLOCKED: ", "Заблокировано · ").Replace("KEEP: ", "Защита · ").Replace("SKIP: ", "Пропуск · "),
    };

    private string[] QueueLines()
    {
        var lines = new List<string>();
        var loose = EntityManager.System<LooseItemCleanupSystem>();
        lines.Add($"Космос {loose.SpaceScheduled} · полных {loose.LoadedScheduled} · без тяги {_age.StrandedDroneCount}");
        lines.Add($"Материалы в покое {EntityManager.System<MaterialSleepSystem>().RestingCount} · бюджет {_deletion.GrantedBudgetMs:F2} мс");
        lines.Add($"Груз в обработке {_deletion.CargoInTransit} · возвращено {_deletion.CargoReturned} · под защитой после неудачного возврата {_cargoProtection.FailedReturnCount}");
        foreach (var uid in _cargoProtection.FailedReturns().Take(5))
        {
            var coordinates = _transform.ToMapCoordinates(Transform(uid).Coordinates);
            lines.Add($"Под защитой · {GetNetEntity(uid)} {Name(uid)} · карта {coordinates.MapId} · {coordinates.X:F0}, {coordinates.Y:F0}");
        }
        foreach (var queue in _deletion.GetQueueMetrics())
        {
            var name = queue.Kind switch
            {
                RetirementClass.SmallGridOrDrone => "Гриды и дроны",
                RetirementClass.SpaceOriginal => "SpaceChunks",
                RetirementClass.Arrival => "Прибытия",
                RetirementClass.LargeMap => "Большие карты",
                RetirementClass.EmptyStage => "Пустые карты",
                _ => "Остальные",
            };
            var blocker = queue.BlockReasons.OrderByDescending(p => p.Value).FirstOrDefault();
            lines.Add($"{name} · {queue.Pending} · макс. {queue.OldestSeconds:F0} с · p95 {queue.WaitP95Seconds:F0} с" +
                (queue.Deferred > 0 ? $" · отложено {queue.Deferred}" : "") +
                (queue.Pending > 0 && blocker.Value > 0 ? $" · частая причина: {blocker.Key}" : ""));
        }
        return lines.ToArray();
    }

    private TimeSpan _nextServices;
    private string _services = "";

    private string ServiceMetrics()
    {
        if (_clock.RealTime < _nextServices) return _services;
        _nextServices = _clock.RealTime + TimeSpan.FromSeconds(1);
        var bot = EntityManager.System<LostFoundBotSystem>();
        var office = EntityManager.System<LostFoundStorageSystem>();
        var plants = EntityManager.System<HarvestLimitSystem>().GetMetrics(5);
        var lines = new List<string>
        {
            $"Уборщик · {bot.Status}",
            $"Ждут уборки {bot.Waiting} · собрано {office.Collected} · выдано {office.Returned} · просрочено {office.Expired}",
            $"Гидропоника · на полу {plants.Loose} · лимит на грид {plants.Limit}",
            $"Живых растений {plants.LivePlants} · обработка за 10 с {plants.GrowthMilliseconds:F2} мс",
            $"Частичных сборов {plants.Partial} · заблокировано {plants.Blocked}",
        };
        foreach (var row in plants.Grids)
            lines.Add($"Грид {GetNetEntity(row.Grid)} · на полу {row.Loose}/{plants.Limit} · растений {row.LivePlants} · осталось собрать {row.Remaining}");
        return _services = string.Join("\n", lines);
    }

    internal CleanupManagerState ManagerState(CleanupManagerEui viewer)
    {
        var player = viewer.Player;
        if (!CanViewManager(player)) return new();
        var active = _running ?? _operations.Values.FirstOrDefault(j => j.Pending.Count > 0);
        if (viewer.Settings != "" && viewer.SettingsVersion != _configurationVersion) ReadSettings(viewer);
        var state = new CleanupManagerState
        {
            Round = _ticker.RoundId, CanManage = CanUse(player), Message = viewer.Message,
            Online = _players.PlayerCount, TickBudgetMs = 1000d / Math.Max(1, (int) _clock.TickRate),
            Now = _monitor.CleanupTime, Categories = Buttons, Routes = RouteNames, Settings = viewer.Settings,
            Samples = _monitor.CleanupSamples.Where(s => s.Time > viewer.LastSample).ToArray(),
            Active = active == null ? null : Summary(active), CanStop = CanUse(player) && _running != null,
            Queues = QueueLines(),
            Services = ServiceMetrics(),
            HistoryPages = PagesFor(_archive.Count + _operations.Count),
        };
        if (state.Samples.Length > 0) viewer.LastSample = state.Samples[^1].Time;
        state.HistoryPage = viewer.HistoryPage = Math.Min(viewer.HistoryPage, state.HistoryPages - 1);
        state.History = _operations.Values.OrderByDescending(j => j.Created).Select(Summary)
            .Concat(Enumerable.Range(0, _archive.Count).Select(i => _archive[^(i + 1)]))
            .Skip(state.HistoryPage * PageSize).Take(PageSize).ToArray();
        if (!_operations.TryGetValue(viewer.Selected, out var job))
        {
            if (viewer.Selected != "") state.Selected = _archive.FirstOrDefault(s => s.Id == viewer.Selected);
            return state;
        }
        state.Selected = Summary(job);
        state.Mode = ModeKey(job.Mode);
        state.ValidSeconds = ValidSeconds(job);
        state.RequiresConfirmation = Categories.TryGetValue(job.Mode, out var category) && category.Confirm;
        var own = state.CanManage && job.Owner == player && active == null;
        state.CanApply = own && job.Manager && state.ValidSeconds > 0 && job.Eligible > 0;
        state.CanUndo = own && job.Sleeping.Count > 0;
        state.Count = job.Eligible;
        state.Early = job.Early;
        state.Containers = job.Containers;
        state.Contents = job.Contents;
        state.Passengers = job.PassengerCount;
        state.Orphans = job.OrphanCount;
        if (job.Phase == Phase.Ready && job.Risks.Count > 0)
            state.Risks = job.Risks.Take(60).Concat(job.Risks.Count > 60 ?
                new[] { $"Ещё {job.Risks.Count - 60} гридов в списке кандидатов" } : Array.Empty<string>()).ToArray();
        state.EvacuateEnabled = job.Evacuate;
        state.OrphansEnabled = job.Orphans;
        state.Reasons = Reasons(job.Excluded);
        if (job.SkippedReasons.Count > 0) state.Reasons += "\nПропущено: " + Reasons(job.SkippedReasons);
        FillPage(viewer, job, state);
        return state;
    }

    private static void FillPage(CleanupManagerEui viewer, Operation job, CleanupManagerState state)
    {
        state.Search = viewer.Search;
        state.Blocked = viewer.Blocked;
        var filter = (job.Id, viewer.Search, viewer.Blocked, job.Targets.Count, job.Skipped);
        if (viewer.Filter != filter)
        {
            var start = viewer.Filter.Id == job.Id && viewer.Filter.Query == viewer.Search &&
                viewer.Filter.Blocked == viewer.Blocked && viewer.Filter.Skipped == job.Skipped &&
                job.Targets.Count >= viewer.Filter.Count ? viewer.Filter.Count : 0;
            if (start == 0) viewer.Matches.Clear();
            for (var i = start; i < job.Targets.Count; i++)
            {
                var t = job.Targets[i];
                if (viewer.Blocked != (t.Excluded || t.State.StartsWith("SKIP"))) continue;
                if (viewer.Search != "" && !t.Label.Contains(viewer.Search, StringComparison.OrdinalIgnoreCase) &&
                    !t.Prototype.Contains(viewer.Search, StringComparison.OrdinalIgnoreCase) &&
                    !t.Info.Contains(viewer.Search, StringComparison.OrdinalIgnoreCase)) continue;
                viewer.Matches.Add(i);
            }
            viewer.Filter = filter;
        }
        state.Pages = PagesFor(viewer.Matches.Count);
        state.Page = viewer.Page = Math.Min(viewer.Page, state.Pages - 1);
        state.Rows = viewer.Matches.Skip(state.Page * PageSize).Take(PageSize).Select(i =>
        {
            var t = job.Targets[i];
            return $"{t.Label} · {t.Prototype} · {Translate(t.State)}" + (t.Early ? " · досрочно" : "") +
                (t.Contents > 0 ? $" · вложено {t.Contents}" : "") + (t.Info == "" ? "" : " · " + t.Info);
        }).ToArray();
    }
}
