#if DEEPLAGOON_ACTIVITY_MONITOR
using Content.Server.GameTicking;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Robust.Server.Diagnostics;
using Robust.Server.Player;
using Robust.Shared.ContentPack;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Administration;

/// <summary>Report session transitions independently from role spawns and lobby state.</summary>
public sealed partial class ControlActivitySystem : EntitySystem
{
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private IServerNetManager _network = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private GameTicker _ticker = default!;
    private readonly Dictionary<Guid, string> _states = new();
    private ServerActivityMonitor? _monitor;
    private long _nextStatus;

    public override void Initialize()
    {
        base.Initialize();
        if (_resources.UserData.RootDir is not { } root || _network is not NetManager)
            return;
        _monitor = new ServerActivityMonitor(_network, root);
        _players.PlayerStatusChanged += StatusChanged;
    }

    private void StatusChanged(object? sender, SessionStatusEventArgs args)
    {
        var uid = args.Session.UserId.UserId;
        if (args.NewStatus == SessionStatus.Connected)
            _monitor?.Connection(uid, true);
        else if (args.NewStatus == SessionStatus.Disconnected)
        {
            _states.Remove(uid);
            _monitor?.Connection(uid, false);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_monitor == null)
            return;
        try
        {
            _monitor.Update(_ticker.RoundId);
        }
        catch (Exception e)
        {
            Log.Error($"Control observation unavailable ({e.GetType().Name}), retrying.");
            return;
        }

        var now = Environment.TickCount64;
        if (now < _nextStatus)
            return;
        _nextStatus = now + 500;
        foreach (var id in _states.Keys)
            if (!_monitor.Users.ContainsKey(id))
                _states.Remove(id);

        foreach (var id in _monitor.Users.Keys)
        {
            var user = new NetUserId(id);
            if (!_players.TryGetSessionById(user, out var session))
                continue;
            var status = session.Status != SessionStatus.InGame ? "loading"
                : session.AttachedEntity is { } entity
                    ? HasComp<GhostComponent>(entity) ? "observer" : "attached"
                    : _ticker.PlayerGameStatuses.GetValueOrDefault(user) == PlayerGameStatus.JoinedGame
                        ? "unattached" : "lobby";
            if (_states.GetValueOrDefault(id) == status)
                continue;
            _states[id] = status;
            _monitor.Status(id, status);
        }
    }

    public override void Shutdown()
    {
        _players.PlayerStatusChanged -= StatusChanged;
        _monitor?.Dispose();
        _monitor = null;
        base.Shutdown();
    }
}
#endif
