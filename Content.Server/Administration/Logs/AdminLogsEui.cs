using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.Eui;
using Microsoft.Extensions.ObjectPool;
using Robust.Shared.Configuration;
using Robust.Shared.Utility;
using static Content.Shared.Administration.Logs.AdminLogsEuiMsg;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogsEui : BaseEui
{
    [Dependency] private IAdminLogManager _adminLogs = default!;
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private IEntityManager _e = default!;

    private readonly ISawmill _sawmill;

    private int _clientBatchSize;
    private bool _isLoading = true;
    private readonly Dictionary<Guid, string> _players = new();
    private int _roundLogs;
    private CancellationTokenSource _logSendCancellation = new();
    private LogFilter _filter;

    private readonly DefaultObjectPool<List<SharedAdminLog>> _adminLogListPool =
        new(new ListPolicy<SharedAdminLog>());

    public AdminLogsEui()
    {
        IoCManager.InjectDependencies(this);

        _sawmill = _logManager.GetSawmill(AdminLogManager.SawmillId);

        _configuration.OnValueChanged(CCVars.AdminLogsClientBatchSize, ClientBatchSizeChanged, true);

        _filter = new LogFilter
        {
            CancellationToken = _logSendCancellation.Token,
            Limit = _clientBatchSize
        };
    }

    public int InitialEntity { get; init; }
    public bool InitialInventory { get; init; }
    private int _revision, _playerRound;
    private bool _sending;
    private bool CanRead => !IsShutDown && _adminManager.HasAdminFlag(Player, AdminFlags.Logs);
    public Guid? InitialPlayer { get; init; }

    private int CurrentRoundId => _e.System<GameTicker>().RoundId;

    public override async void Opened()
    {
        base.Opened();

        _adminManager.OnPermsChanged += OnPermsChanged;

        if (!CanRead) { Close(); return; }
        try
        {
            await LoadFromDb(CurrentRoundId);
        }
        catch (Exception ex)
        {
            _sawmill.Warning($"Admin log round unavailable: {ex.GetType().Name}");
            if (!CanRead) return;
            _isLoading = false;
            StateDirty();
        }
    }

    private void ClientBatchSizeChanged(int value)
    {
        _clientBatchSize = value;
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player != Player) return;
        if (!CanRead) Close();
        else StateDirty();
    }

    public override EuiStateBase GetNewState()
    {
        if (_isLoading || !CanRead)
        {
            return new AdminLogsEuiState(CurrentRoundId, new Dictionary<Guid, string>(), 0)
            {
                IsLoading = true
            };
        }

        var state = new AdminLogsEuiState(CurrentRoundId, _players, _roundLogs)
        {
            InitialPlayer = InitialPlayer, InitialEntity = InitialEntity, InitialInventory = InitialInventory,
            PlayerRound = _playerRound, CanReview = _adminManager.HasAdminFlag(Player, AdminFlags.Reconstruction)
        };

        return state;
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        if (!CanRead)
        {
            return;
        }

        switch (msg)
        {
            case ItemLogRequest items:
                RequestItems(items);
                break;
            case ReviewLog review:
                _e.System<ReconstructionSystem>().Open(Player, review.Round, review.At, review.Player, review.Entity);
                break;
            case LogsRequest request:
            {
                if (request.Search?.Length > 512 || request.RoundId is <= 0 || request.RoundId > CurrentRoundId) return;
                _sawmill.Info($"Admin logs requested by {Player.Name} ({Player.UserId}) for round {request.RoundId ?? CurrentRoundId}");
                _revision = request.Revision;
                _logSendCancellation.Cancel();
                _logSendCancellation.Dispose();
                _logSendCancellation = new CancellationTokenSource();
                _filter = new LogFilter
                {
                    CancellationToken = _logSendCancellation.Token,
                    Round = request.RoundId,
                    Search = request.Search,
                    Types = request.Types,
                    Impacts = request.Impacts,
                    Before = request.Before,
                    After = request.After,
                    IncludePlayers = request.IncludePlayers,
                    AnyPlayers = request.AnyPlayers,
                    AllPlayers = request.AllPlayers,
                    IncludeNonPlayers = request.IncludeNonPlayers,
                    LastLogId = null,
                    Limit = _clientBatchSize
                };

                _filter.Round ??= CurrentRoundId;
                SendLogs(true);
                break;
            }
            case NextLogsRequest next when next.Revision == _revision && !_sending && _filter.Round != null:
                _sawmill.Info($"Next admin log page requested by {Player.Name} ({Player.UserId})");
                SendLogs(false);
                break;
        }
    }

    public void SetLogFilter(string? search = null, bool invertTypes = false, HashSet<LogType>? types = null)
    {
        var message = new SetLogFilter(
            search,
            invertTypes,
            types);

        SendMessage(message);
    }

    private async void SendLogs(bool replace)
    {
        var filter = _filter;
        var token = filter.CancellationToken;
        var revision = _revision;
        _sending = true;
        List<SharedAdminLog>? logs = null;
        try
        {
            if (replace && filter.Round is { } round && round != _playerRound)
            {
                await LoadFromDb(round, token);
                // The old round's player IDs cannot be used to filter the new one.
                if (filter.IncludePlayers && filter.AnyPlayers != null) filter.AnyPlayers = _players.Keys.ToArray();
            }
            token.ThrowIfCancellationRequested();
            logs = await Task.Run(() => _adminLogs.All(filter, _adminLogListPool.Get), token);
            if (token.IsCancellationRequested || !CanRead) return;
            if (logs.Count != 0)
            {
                filter.LogsSent += logs.Count;
                filter.LastLogId = logs[^1].Id;
            }

            SendMessage(new NewLogs(logs, replace, logs.Count >= filter.Limit) { Revision = revision });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _sawmill.Error($"Admin log query failed: {ex.GetType().Name}");
            if (!token.IsCancellationRequested && CanRead)
                SendMessage(new NewLogs([], replace, false) { Revision = revision, Error = "Не удалось загрузить логи" });
        }
        finally
        {
            if (logs != null) _adminLogListPool.Return(logs);
            if (!token.IsCancellationRequested) _sending = false;
        }
    }

    public override void Closed()
    {
        base.Closed();

        _configuration.UnsubValueChanged(CCVars.AdminLogsClientBatchSize, ClientBatchSizeChanged);
        _adminManager.OnPermsChanged -= OnPermsChanged;
        _itemsCancellation?.Cancel();
        _itemsCancellation?.Dispose();

        _logSendCancellation.Cancel();
        _logSendCancellation.Dispose();
    }

    private async Task LoadFromDb(int roundId, CancellationToken token = default)
    {
        _isLoading = _playerRound == 0;

        var players = _adminLogs.LogPlayers(roundId);
        var count = _adminLogs.CountLogs(roundId);
        await Task.WhenAll(players, count);

        if (token.IsCancellationRequested || !CanRead) return;
        _playerRound = roundId;

        _players.Clear();

        foreach (var (id, name) in await players)
        {
            _players.Add(id, name);
        }

        _roundLogs = await count;

        _isLoading = false;
        StateDirty();
    }
}
