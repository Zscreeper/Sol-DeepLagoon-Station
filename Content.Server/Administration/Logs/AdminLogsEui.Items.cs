using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogsEui
{
    // Do not build several large inventory snapshots at once, even across admin windows.
    private static readonly SemaphoreSlim ArchiveReader = new(1, 1);
    private CancellationTokenSource? _itemsCancellation;

    private async void RequestItems(ItemLogRequest q)
    {
        if (!Enum.IsDefined(q.View) || q.Round <= 0 || q.Round > CurrentRoundId ||
            q.Entity < 0 || (q.View is ItemLogView.History or ItemLogView.Inventory && q.Entity == 0) ||
            q.From < 0 || q.At < 0 || q.At > 253402300799999 || q.From > 253402300799999 ||
            q.Offset is < 0 or > 1000000 ||
            new[] { q.Search, q.Player, q.Ship, q.Container }.Any(x => x == null || x.Length > 160))
            return;

        _itemsCancellation?.Cancel();
        _itemsCancellation?.Dispose();
        _itemsCancellation = new();
        var token = _itemsCancellation.Token;
        var root = _e.System<ReconstructionSystem>().Journal?.Root;
        ItemLogResult? result = null;
        try
        {
            _adminLogs.Add(LogType.AdminCommands, LogImpact.Low,
                $"{Player:actor} item logs {q.View} round={q.Round} entity={q.Entity} at={q.At}");
            if (root != null)
            {
                await ArchiveReader.WaitAsync(token);
                try
                {
                    result = await Task.Run(() => ItemLogReader.Read(root, q, token), token);
                }
                catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                {
                    _sawmill.Warning($"Item archive unavailable: {e.GetType().Name}");
                }
                finally { ArchiveReader.Release(); }
            }
            token.ThrowIfCancellationRequested();
            result ??= await Fallback(q, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception e)
        {
            _sawmill.Error($"Item log query failed: {e.GetType().Name}");
            result = new() { Status = "Не удалось прочитать историю. Повторите запрос." };
        }
        if (!token.IsCancellationRequested && CanRead)
        {
            result.Revision = q.Revision;
            SendMessage(result);
        }
    }

    private async Task<ItemLogResult> Fallback(ItemLogRequest q, CancellationToken token)
    {
        // Only existing log messages. Never infer ownership or build an inventory from text.
        // EntityStringRepresentation prints "Name (UID/nNetID, Prototype)". A bare number
        // also matches other UIDs, net IDs and stack counts in unrelated rows.
        var id = q.Entity;
        if (id == 0) int.TryParse(q.Search.TrimStart('#'), out id);
        var text = id > 0 ? $"({id}/n" : q.Search;
        var filter = new LogFilter
        {
            Round = q.Round, Search = text, CancellationToken = token,
            Types = [LogType.Pickup, LogType.Drop, LogType.Storage, LogType.Stripping, LogType.Throw,
                LogType.ThrowHit, LogType.Construction, LogType.InteractUsing, LogType.ItemConfigure],
            Before = q.At > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(q.At).UtcDateTime.AddMilliseconds(1) : null,
            After = q.From > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(q.From).UtcDateTime.AddTicks(-1) : null,
            Limit = ItemLogReader.PageSize + 1
        };
        var players = q.Player.Length == 0 ? null : (await _adminLogs.Round(q.Round)).Players
            .Where(p => p.LastSeenUserName.Contains(q.Player, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.UserId).ToArray();
        if (players is { Length: > 0 }) filter.AnyPlayers = players;
        filter.LogsSent = q.Offset;
        var logs = await Task.Run(() => _adminLogs.All(filter), token);
        return new()
        {
            Partial = true, More = logs.Count > ItemLogReader.PageSize, At = q.At,
            Status = "Архив недоступен · неполные совпадения обычных логов по тексту, без снимка инвентаря" +
                (q.Ship.Length + q.Container.Length > 0 || players is { Length: 0 } ? " · часть фильтров недоступна" : ""),
            Rows = logs.Take(ItemLogReader.PageSize).Select(log => new ItemLogRow(0,
                new DateTimeOffset(DateTime.SpecifyKind(log.Date, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
                $"{log.Type} · " + (log.Message.Length > 640 ? log.Message[..640] + "…" : log.Message))).ToArray()
        };
    }
}
