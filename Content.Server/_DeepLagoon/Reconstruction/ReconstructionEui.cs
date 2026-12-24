using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.Chat.Managers;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Administration;
using Content.Shared.Database;
using Content.Shared.Eui;
using Robust.Shared.Console;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Reconstruction;

[AdminCommand(AdminFlags.Reconstruction)]
public sealed class ReconstructionCommand : IConsoleCommand
{
    public string Command => "reconstruction";
    public string Description => "Реконструкция событий раунда";
    public string Help => "reconstruction [раунд|status]";
    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } p) return;
        var system = IoCManager.Resolve<IEntityManager>().System<ReconstructionSystem>();
        if (args is ["status"])
        {
            shell.WriteLine(system.RecordingStatus(p));
            return;
        }
        if (!system.Open(p, args.Length > 0 && int.TryParse(args[0], out var n) ? n : 0))
            shell.WriteError("Нужны права Logs и Reconstruction, либо окно уже открыто.");
    }
}

public sealed class ReconstructionEui(ReconstructionSystem system, int round, long at, Guid initial, int entity = 0) : BaseEui
{
    internal string Notice = "", Url = "";
    internal TimeSpan Next;
    internal byte[]? Sent;
    internal bool PendingFrame;
    public override void Opened() => system.Join(this, round, at, initial, entity);
    public override void Closed() => system.Leave(this);
    public override EuiStateBase GetNewState() => system.State(this);
    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);
        if (!IsShutDown && msg is TraceRequest q) system.Receive(this, q);
    }
}

public sealed partial class ReconstructionSystem
{
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private EuiManager _euis = default!;
    private readonly HashSet<ReconstructionEui> _room = new();
    private readonly Queue<ReconstructionEui> _spectatorFrames = new();
    private ReconstructionEui? _leader;
    private TraceFrame _frame = new();
    private TraceReader? _reader;
    private TraceRequest? _pending;
    private Guid _focus;
    private Task<Result>? _job;
    private Task? _prune;
    private EvidenceClip? _preview;
    private string _evidence = "";
    private int _epoch, _jobEpoch;
    private TimeSpan _playAt, _pruneAt, _auditAt;
    private bool _playing, _wasPaused;
    private TraceFrame[]? _previewFrames;
    private sealed record Result(TraceFrame? Frame = null, EvidenceClip? Preview = null, EvidenceLink? Link = null, string? Notice = null, TraceFrame[]? PreviewFrames = null);
    private void SetupReview()
    {
        _admins.OnPermsChanged += Changed;
        _evidence = _config.GetCVar(TraceCVars.Evidence);
    }
    private void StopReview()
    {
        _admins.OnPermsChanged -= Changed;
        foreach (var v in _room.ToArray()) v.Close();
    }
    private bool Allowed(ICommonSession p) => _admins.HasAdminFlag(p, AdminFlags.Logs) && _admins.HasAdminFlag(p, AdminFlags.Reconstruction);
    internal string RecordingStatus(ICommonSession player)
    {
        if (!Allowed(player)) return "Нет доступа";
        if (_archive is not { } journal) return "Запись не настроена.";
        var status = journal.Paused ? "Пауза · " + journal.Fault :
            _round<=0 ? "Ожидание раунда" : _initializing ? "Начальный сбор" : "Запись";
        var last = journal.LastCommitted;
        var age = last == 0 ? "нет данных" : $"{Math.Max(0, Now-last) / 1000} с назад";
        return $"{status} · раунд {_round} · объектов {_known.Count:N0} · слежение {_sampling.Count:N0}\n" +
            $"Страниц в очереди {journal.Backlog} · записей {journal.Written:N0} · последняя {age} · пауз {journal.Pauses} · потеряно при закрытии {journal.Lost}\n" +
            $"Объём при последней проверке {journal.Bytes/1e9:0.000} ГБ · подключено к просмотру {_room.Count}";
    }

    private void Changed(AdminPermsChangedEventArgs e)
    {
        foreach (var v in _room.Where(v => v.Player == e.Player && !Allowed(v.Player)).ToArray()) v.Close();
    }
    public bool Open(ICommonSession player, int round = 0, long at = 0, Guid initial = default, int entity = 0)
    {
        if (!Allowed(player) || entity < 0 || at < 0) return false;
        if (_room.FirstOrDefault(v => v.Player == player) is { } existing)
        {
            if (existing != _leader || at == 0) return false;
            Receive(existing, new TraceRequest(TraceAction.Seek) { Round = round, At = at, Selected = entity });
            _focus = initial;
            return true;
        }
        _euis.OpenEui(new ReconstructionEui(this, round > 0 ? round : _ticker.RoundId, at, initial, entity), player);
        return true;
    }
    private void Audit(ReconstructionEui v, string action) =>
        _logs.Add(LogType.AdminCommands, LogImpact.High,
            $"{v.Player:actor} reconstruction {action} round={_frame.Round} time={_frame.At} map={_frame.Map} pos=({_frame.X},{_frame.Y}) radius={_frame.Radius} subject={_frame.Selected}");
    // Reliable frames for ten viewers can otherwise all be serialized on the same tick.
    // Send control changes immediately. A waiting spectator always receives the newest frame.
    private void DirtyRoom()
    {
        foreach (var view in _room)
        {
            if (view == _leader || _frame.Payload.Length == 0 || ReferenceEquals(view.Sent, _frame.Payload))
                view.StateDirty();
            else if (!view.PendingFrame)
            {
                view.PendingFrame = true;
                _spectatorFrames.Enqueue(view);
            }
        }
    }
    internal void Join(ReconstructionEui v, int round, long at, Guid initial, int entity)
    {
        if (!Allowed(v.Player)) { v.Close(); return; }
        _room.Add(v);
        if (_room.Count == 1)
        {
            _leader = v;
            _frame = new() { Round = round, At = at, Radius = 20, Status = _archive == null ? "Запись не настроена" : "Загрузка…" };
            _pending = new(TraceAction.Seek) { Round = round, At = at, Selected = entity, Radius = 20 };
            _focus = initial;
        }
        Audit(v, "open"); DirtyRoom();
    }
    private void Lead(ReconstructionEui? v)
    {
        _epoch++; _pending = null; _focus = default; _playing = false; _preview = null; _previewFrames = null;
        if (_leader != null) _leader.Url = "";
        _leader = v;
        _frame.Preview = false;
        DirtyRoom();
    }
    internal void Leave(ReconstructionEui v)
    {
        if (!_room.Remove(v)) return;
        Audit(v, "close");
        if (_leader == v) Lead(null);
        if (_room.Count == 0) { _reader = null; _frame = new(); }
        DirtyRoom();
    }
    internal TraceFrame State(ReconstructionEui v)
    {
        if (!Allowed(v.Player)) return new TraceFrame { Status = "Нет доступа" };
        var s = _frame.Copy();
        if (ReferenceEquals(s.Payload, v.Sent)) s.Payload = [];
        else v.Sent = s.Payload;
        s.Leader = _leader?.Player.Name ?? "";
        s.CanDrive = v == _leader; s.Playing = _playing;
        s.Viewers = string.Join(", ", _room.Where(x => x != _leader).Select(x => x.Player.Name));
        s.Notice = v.Notice; s.ShareUrl = s.CanDrive ? v.Url : "";
        if (_archive is { Paused: true }) s.Status = "Запись приостановлена · " + _archive.Fault;
        return s;
    }

    internal void Receive(ReconstructionEui v, TraceRequest q)
    {
        if (!Allowed(v.Player)) { v.Close(); return; }
        if (!_room.Contains(v) || q.Query == null || q.Query.Length > 160 || !float.IsFinite(q.X) || !float.IsFinite(q.Y) ||
            Math.Abs(q.X) > 10000000 || Math.Abs(q.Y) > 10000000 || !Enum.IsDefined(q.Action)) return;
        if (_clock.RealTime < v.Next && q.Action is TraceAction.Search or TraceAction.History or TraceAction.Chain or TraceAction.Area or TraceAction.More or TraceAction.Preview or TraceAction.Revoke) return;
        v.Next = _clock.RealTime + TimeSpan.FromMilliseconds(300);
        if (q.Action == TraceAction.Take && _leader == null) { Lead(v); Audit(v, "take"); return; }
        if (v != _leader) return;
        if (q.Action == TraceAction.Pass)
        {
            var next = _room.FirstOrDefault(x => x != v && x.Player.Name == q.Query && Allowed(x.Player));
            if (next != null) { Audit(v, "pass " + next.Player.Name); Lead(next); }
            return;
        }
        if (q.Action is TraceAction.Play or TraceAction.Pause)
        {
            _playing = q.Action == TraceAction.Play; _playAt = _clock.RealTime; DirtyRoom(); return;
        }
        _playing = false;
        if (_previewFrames != null && q.Action == TraceAction.Seek && q.Round == _frame.Round &&
            q.Selected == _frame.Selected && q.X == _frame.X && q.Y == _frame.Y && q.Radius == _frame.Radius && q.Map == _frame.Map)
        {
            var at = q.At == 0 ? _frame.End : Math.Clamp(q.At, _frame.Start, _frame.End);
            _frame = _previewFrames.First(f => f.At >= at);
            DirtyRoom();
            return;
        }
        if (_archive == null) { v.Notice = "Не настроен каталог реконструкции."; v.StateDirty(); return; }
        if (q.Action is TraceAction.Share or TraceAction.Revoke or TraceAction.Preview)
        {
            if (_job != null || _pending != null)
            { v.Notice = "Дождитесь загрузки кадра."; v.StateDirty(); return; }
            if (q.Action == TraceAction.Share && (_preview == null || q.Hours is < 1 or > 168)) return;
            if (q.Action == TraceAction.Preview)
            {
                q = Current(TraceAction.Preview, _frame.At, q.Seconds);
                _preview = null; _previewFrames = null; _frame.Preview = false;
            }
            if (q.Action == TraceAction.Revoke && q.Query.StartsWith(TraceEvidence.Prefix, StringComparison.Ordinal))
                q.Query = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(q.Query[TraceEvidence.Prefix.Length..])));
        }
        else
        {
            _preview = null; _previewFrames = null; _frame.Preview = false;
            if (q.Round <= 0) q.Round = _ticker.RoundId;
            q.Radius = Math.Clamp(q.Radius, 4, 100);
            if (q.At < 0 || q.Map < 0 || q.Selected < 0) return;
        }
        if (_clock.RealTime >= _auditAt || q.Action != TraceAction.Seek)
        {
            Audit(v, $"{q.Action} requestedRound={q.Round} at={q.At} id={q.Selected} duration={q.Seconds} hours={q.Hours}");
            _auditAt = _clock.RealTime + TimeSpan.FromSeconds(2);
        }
        _pending = q; _focus = default; v.Notice = "Загрузка…"; v.StateDirty();
    }
    private TraceRequest Current(TraceAction action, long at, int seconds = 30) =>
        new(action)
        {
            At = at, Round = _frame.Round, Map = _frame.Map, Selected = _frame.Selected,
            X = _frame.X, Y = _frame.Y, Radius = _frame.Radius, Seconds = seconds
        };

    private void ReviewUpdate()
    {
        for (var i = 0; i < 2 && _spectatorFrames.TryDequeue(out var spectator); i++)
        {
            spectator.PendingFrame = false;
            if (_room.Contains(spectator) && !ReferenceEquals(spectator.Sent, _frame.Payload))
                spectator.StateDirty();
        }
        var paused = _archive is { Paused: true };
        if (_wasPaused != paused)
        {
            _wasPaused = paused;
            DirtyRoom();
            if (_archive is { } journal)
            {
                var cause = string.IsNullOrEmpty(journal.Fault) ? "буфер заполнен" : journal.Fault;
                var text = paused ? $"Запись реконструкции приостановлена · {cause}." :
                    "Запись реконструкции восстановлена. В истории отмечен пропуск.";
                foreach (var admin in _admins.ActiveAdmins)
                {
                    if (Allowed(admin)) _chat.SendAdminAnnouncementMessage(admin, text);
                }
            }
        }
        if (_evidence.Length != 0 && _clock.RealTime >= _pruneAt && (_prune == null || _prune.IsCompleted))
        {
            _pruneAt = _clock.RealTime + TimeSpan.FromMinutes(5);
            _prune = Task.Run(() => TraceEvidence.Prune(_evidence, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        }
        if (_job is { IsCompleted: true } job)
        {
            _job = null;
            if (_jobEpoch == _epoch && _leader is { } owner && Allowed(owner.Player))
            {
                if (job.IsCompletedSuccessfully)
                {
                    var r = job.GetAwaiter().GetResult();
                    if (r.Frame != null) _frame = r.Frame;
                    if (r.Preview != null && _pending == null)
                    {
                        _preview = r.Preview; _previewFrames = r.PreviewFrames;
                        var first = _preview.Frames[0];
                        owner.Notice = $"Предпросмотр · {_preview.Frames.Length} с · {first.Markers.Length} объектов в начале · {_preview.Frames.Sum(f => f.Events.Length)} событий · включает тексты и инвентарь.";
                        _frame = _previewFrames![0];
                    }
                    else owner.Notice = r.Notice ?? "";
                    if (r.Link != null)
                    {
                        owner.Url = r.Link.Url;
                        owner.Notice = "Ссылка готова. Для отзыва вставьте её в поле поиска.";
                        Audit(owner, $"shared id={r.Link.Id} expires={r.Link.Expires}");
                        _preview = null; _previewFrames = null; _frame.Preview = false;
                    }
                    if (r.Notice == "Ссылка отозвана.") owner.Url = "";
                }
                else
                {
                    _playing = false;
                    owner.Notice = job.Exception?.GetBaseException() is InvalidDataException err ? err.Message :
                        "Интервал недоступен. Проверьте номер раунда и архив.";
                    Log.Warning($"Reconstruction read failed: {job.Exception?.GetBaseException().GetType().Name}");
                }
                DirtyRoom();
            }
            else if (job.IsCompletedSuccessfully && job.GetAwaiter().GetResult().Link is { } orphan)
                _ = Task.Run(() => TraceEvidence.Revoke(_evidence, orphan.Id));
            else _ = job.Exception;
        }
        if (_leader == null || _job != null || _archive == null) return;
        if (_playing && _clock.RealTime >= _playAt)
        {
            _playAt = _clock.RealTime + TimeSpan.FromSeconds(1);
            if (_frame.At >= _frame.End)
            {
                if (_preview == null && _frame.Round == _ticker.RoundId && Enabled)
                {
                    _playAt = _clock.RealTime + TimeSpan.FromSeconds(5);
                    _pending = Current(TraceAction.Seek, 0);
                }
                else { _playing = false; DirtyRoom(); }
            }
            else if (_preview != null)
            {
                _frame = _previewFrames!.First(f => f.At > _frame.At); DirtyRoom();
            }
            else _pending = Current(TraceAction.Seek, Math.Min(_frame.At + 1000, _frame.End));
        }
        if (_pending is not { } q) return;
        _pending = null;
        var reader = _reader ??= new TraceReader(_archive.Root);
        var focus = _focus; _focus = default;
        var clip = _preview;
        _jobEpoch = _epoch;
        _job = Task.Run(() =>
        {
            if (q.Action == TraceAction.Preview)
            {
                var preview = reader.Prepare(q);
                var frames = preview.Frames.Select(f => PackPreview(preview, f)).ToArray();
                return new Result(Preview: preview, PreviewFrames: frames);
            }
            if (q.Action == TraceAction.Share && clip != null)
            {
                if (!Path.IsPathFullyQualified(_evidence) || !Directory.Exists(_evidence) || !TraceArchive.HasSpace(_evidence))
                    throw new InvalidDataException("Каталог публикации недоступен или достигнут резерв диска 15%.");
                return new Result(Link: TraceEvidence.Publish(_evidence, clip, q.Hours, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            }
            if (q.Action == TraceAction.Revoke)
            {
                TraceEvidence.Revoke(_evidence, q.Query);
                return new Result(Notice: "Ссылка отозвана.");
            }
            var frame = reader.Read(q, focus);
            frame.Payload = TracePacket.Pack(frame);
            while (frame.Payload.Length > 256 * 1024 && frame.Markers.Length > 0)
            {
                frame.Truncated = true;
                Array.Resize(ref frame.Markers, frame.Markers.Length / 2);
                frame.Payload = TracePacket.Pack(frame);
            }
            return new Result(frame);
        });
    }
    private static TraceFrame PackPreview(EvidenceClip clip, EvidenceFrame f)
    {
        var items = f.Inventory.SelectMany(p => p.Value.Select(line => $"#{p.Key} · {line}")).ToArray();
        var frame = new TraceFrame
        {
            Round = clip.Round, Preview = true, Start = clip.Frames[0].At, End = clip.Frames[^1].At, At = f.At,
            Markers = f.Markers, Events = f.Events, Inventory = items, Map = f.Map, X = f.X, Y = f.Y, Radius = f.Radius,
            Selection = "Публикуемый фрагмент", Status = "Предпросмотр"
        };
        frame.Payload = TracePacket.Pack(frame);
        if (frame.Payload.Length > 256 * 1024 || items.Length > 1000 || f.Events.Length > 2000)
            throw new InvalidDataException("Кадр слишком велик для предпросмотра. Уменьшите область.");
        return frame;
    }
}
