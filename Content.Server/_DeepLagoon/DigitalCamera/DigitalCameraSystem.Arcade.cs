using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Arcade.BlockGame;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Arcade;
using Robust.Shared.Network;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private static readonly TimeSpan ArcadeReconnectWindow = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan ArcadeFrameInterval = TimeSpan.FromMilliseconds(83);
    private static readonly TimeSpan ArcadeStartInterval = TimeSpan.FromSeconds(1);
    private readonly Dictionary<NetUserId, UiSession> _arcadePlayers = new();

    private sealed partial class UiSession
    {
        public LagoonArcadeRound? Arcade;
        public readonly BrowserRateLimit ArcadeRate = new();
        public TimeSpan NextArcadeStart;
    }

    private sealed class LagoonArcadeRound
    {
        public readonly int Id;
        public readonly string Attempt = Guid.NewGuid().ToString("N");
        public readonly BlockGame Game;
        public bool Paused;
        public string Reason = "";
        public TimeSpan? ReconnectUntil;
        public TimeSpan NextFrame;
        public uint SentRevision;
        public bool Dirty = true;
        public bool Submitted;
        public volatile bool Invalidated;
        public (SiteActor Actor, int Score)? Result;

        public LagoonArcadeRound(int id, Func<SiteActor> actor)
        {
            Id = id;
            Game = new BlockGame(score => Result ??= (actor(), score));
        }

        public void Pause(string reason)
        {
            if (Result != null || Paused && Reason == reason)
                return;
            Game.PauseAndReleaseInputs();
            Paused = true;
            Reason = reason;
            Dirty = true;
        }

        public void Resume()
        {
            if (Result != null || !Paused)
                return;
            Game.ProcessInput(BlockGamePlayerAction.Unpause);
            Paused = false;
            Reason = "";
            Dirty = true;
        }

        public object Frame()
        {
            var (field, next, held, points, level) = Game.Snapshot();
            return new
            {
                round = Id,
                published = Submitted,
                status = Result != null ? "finished" : Paused ? "paused" : "running",
                reason = Reason,
                points = Result?.Score ?? points,
                level,
                field = field.Select(Block).ToArray(),
                next = next.Select(Block).ToArray(),
                held = held.Select(Block).ToArray(),
            };
        }

        private static int[] Block(BlockGameBlock block) =>
            [block.Position.X, block.Position.Y, (int) block.GameBlockColor];
    }

    private async Task HandleArcade(EntityUid device, UiSession session, SiteRequest cmd)
    {
        var now = _timing.RealTime;
        ExpireArcade(session, now);
        var round = session.Arcade;
        switch (cmd.Action)
        {
            case "state":
                ReplySite(device, session, cmd.Request, new { ok = true, frame = round?.Frame() });
                return;

            case "start":
                var user = session.Player.UserId;
                if (now < session.NextArcadeStart || _arcadePlayers.TryGetValue(user, out var playing) && playing != session)
                    throw new ArgumentException("busy");

                session.NextArcadeStart = now + ArcadeStartInterval;
                var previous = round?.Id;
                DropArcade(session);
                var id = Random.Shared.Next(1, int.MaxValue);
                while (id == previous)
                    id = Random.Shared.Next(1, int.MaxValue);

                round = new LagoonArcadeRound(id, () => CurrentActor(session));
                session.Arcade = round;
                _arcadePlayers.Add(user, session);
                round.Game.StartGame();
                round.Dirty = false;
                round.SentRevision = round.Game.Revision;
                round.NextFrame = now + ArcadeFrameInterval;
                ReplySite(device, session, cmd.Request, new { ok = true, frame = round.Frame() });
                return;

            case "submit":
                if (round == null || round.Id != cmd.Id || round.Result is not { } result)
                    throw new ArgumentException("not_found");

                var store = Sites;
                var response = await store.Run(() =>
                {
                    if (round.Invalidated)
                        throw new ArgumentException("not_found");
                    return store.ArcadeSubmit(result.Actor, round.Attempt, result.Score, cmd.Text);
                });
                // Do not reopen the alias form when a completed attempt is revisited.
                // The store still handles retries if the original response was lost.
                round.Submitted = true;
                ReplySite(device, session, cmd.Request, response);
                return;
        }

        throw new ArgumentException("invalid_action");
    }

    private void ArcadeCoverageChanged(EntityUid device, UiSession session, bool connected)
    {
        var now = _timing.RealTime;
        ExpireArcade(session, now);
        if (session.Arcade is not { } round)
            return;

        if (connected)
        {
            round.ReconnectUntil = null;
            round.Dirty = true;
            return;
        }

        round.ReconnectUntil = now + ArcadeReconnectWindow;
        round.Pause("offline");
    }

    private void ExpireArcade(UiSession session, TimeSpan now)
    {
        if (session.Arcade?.ReconnectUntil is { } deadline && now >= deadline)
            DropArcade(session);
    }

    private void DropArcade(UiSession session)
    {
        if (session.Arcade is not { } round)
            return;
        round.Invalidated = true;
        session.Arcade = null;
        _arcadePlayers.Remove(session.Player.UserId);
    }

    private void UpdateArcade(EntityUid device, UiSession session, float frameTime)
    {
        var now = _timing.RealTime;
        ExpireArcade(session, now);
        if (session.Arcade is not { } round || !session.NetworkConnected)
            return;

        if (!round.Paused && round.Result == null)
        {
            round.Game.GameTick(Math.Min(frameTime, 0.1f));
            round.Dirty |= round.Result != null;
        }

        if (now >= round.NextFrame && (round.Dirty || round.SentRevision != round.Game.Revision))
        {
            round.NextFrame = now + ArcadeFrameInterval;
            round.Dirty = false;
            round.SentRevision = round.Game.Revision;
            _ui.ServerSendUiMessage(device, UiKey,
                new LagoonArcadeFrame(JsonSerializer.Serialize(round.Frame(), SiteJson)), session.Actor);
        }
    }

    private void ArcadeInput(EntityUid device, UiSession session, int round, string action)
    {
        var now = _timing.RealTime;
        ExpireArcade(session, now);
        if (session.Arcade is not { } active || active.Id != round && !(round == 0 && action == "close"))
            return;

        if (action == "close")
        {
            DropArcade(session);
            return;
        }

        if (action == "pause")
        {
            active.Pause(session.NetworkConnected ? "manual" : "offline");
            return;
        }

        if (!session.NetworkConnected || active.Result != null)
            return;

        if (action == "resume")
        {
            active.Resume();
            return;
        }

        if (active.Paused)
            return;

        var command = action switch
        {
            "left" => BlockGamePlayerAction.StartLeft,
            "leftup" => BlockGamePlayerAction.EndLeft,
            "right" => BlockGamePlayerAction.StartRight,
            "rightup" => BlockGamePlayerAction.EndRight,
            "down" => BlockGamePlayerAction.SoftdropStart,
            "downup" => BlockGamePlayerAction.SoftdropEnd,
            "rotate" => BlockGamePlayerAction.Rotate,
            "drop" => BlockGamePlayerAction.Harddrop,
            _ => (BlockGamePlayerAction?) null,
        };
        if (command == null)
            return;
        active.Game.ProcessInput(command.Value);
        active.Dirty |= active.Result != null;
    }
}
