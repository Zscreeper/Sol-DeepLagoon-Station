using Stopwatch = System.Diagnostics.Stopwatch;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.Server.Administration.Logs;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Events;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Database;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Item;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Content.Shared.Tag;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Map.Enumerators;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.Reconstruction;

[CVarDefs]
public sealed class TraceCVars
{
    // Empty disables collection. Never fall back to the game volume when the archive mount is absent.
    public static readonly CVarDef<string> Directory = CVarDef.Create("reconstruction.directory", "", CVar.SERVERONLY);
    public static readonly CVarDef<string> Evidence = CVarDef.Create("reconstruction.evidence", "", CVar.SERVERONLY);
}

public sealed partial class ReconstructionSystem : SharedReconstructionSystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _clock = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private ItemHistorySystem _items = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IAdminLogManager _logs = default!;

    private TraceArchive? _archive;
    private readonly Dictionary<EntityUid, TraceShape> _known = new();
    private readonly Dictionary<EntityUid, Pose> _poses = new();
    private readonly Queue<EntityUid> _paths = new();
    private readonly HashSet<EntityUid> _sampling = new();
    private readonly Queue<EntityUid> _pendingGrids = new();
    private GridTileEnumerator _tiles;
    private EntityUid _scanning;
    private int _round, _highest, _scan, _ceiling, _sampleWork;
    private long _origin, _link;
    private TimeSpan _nextFlush, _nextRetry;
    private bool _initializing;
    private readonly record struct Pose(int Map, int Grid, float X, float Y, float Angle);
    private long Now => _origin + (long)_clock.RealTime.TotalMilliseconds;
    public override bool Enabled => _round > 0 && _archive is { Paused: false };
    public override long NewLink() => ++_link;

    public override void Initialize()
    {
        base.Initialize();
        SetupReview();
        RegisterCapture();
        var directory = _config.GetCVar(TraceCVars.Directory);
        if (string.IsNullOrWhiteSpace(directory)) return;
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
        {
            Log.Error("Архив реконструкции недоступен. Проверьте подключение HDD и каталог.");
            return;
        }
        StartRecording(directory, 0);
    }

    public void StartRecording(string directory, int round, Func<bool>? reserveCheck = null)
    {
        if (_archive != null) throw new InvalidOperationException("Recording already configured.");
        _archive = new TraceArchive(directory, reserveCheck: reserveCheck);
        _origin = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (long)_clock.RealTime.TotalMilliseconds;
        if (round > 0) Begin(round);
    }
    public void StopRecording()
    {
        Finish();
        _archive?.Complete();
        _archive = null;
    }
    public TraceArchive? Journal => _archive;

    private void RegisterCapture()
    {
        EntityManager.EntityInitialized += OnInitialized;
        EntityManager.EntityDeleted += OnDeleted;
        if (_logs is AdminLogManager manager) manager.Recorded += OnAdmin;
        SubscribeLocalEvent<RoundStartingEvent>(ev => Begin(ev.Id));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Finish());
        SubscribeLocalEvent<PlayerAttachedEvent>(ev => Attach(ev.Entity, ev.Player));
        SubscribeLocalEvent<PlayerDetachedEvent>(ev =>
        {
            if (!Enabled) return;
            Record(TraceKind.Detach, subject: ev.Entity, user: ev.Player.UserId.UserId);
            if (_known.GetValueOrDefault(ev.Entity) == TraceShape.Person) Identify(ev.Entity, TraceShape.Body);
        });
        SubscribeLocalEvent<DoorComponent, DoorStateChangedEvent>((uid, _, ev) =>
        {
            if (Enabled) { Observe(uid); Record(TraceKind.Door, subject: uid, count: (int)ev.State); }
        });
        SubscribeLocalEvent<MobStateChangedEvent>(ev =>
        {
            var uid = ev.Target;
            if (!Enabled || !_known.TryGetValue(uid, out var shape)) return;
            if (shape == TraceShape.Person && ev.NewMobState == MobState.Dead) Identify(uid, TraceShape.Body);
            if (shape == TraceShape.Body && ev.NewMobState != MobState.Dead && HasComp<ActorComponent>(uid))
                Identify(uid, TraceShape.Person);
        });
        SubscribeLocalEvent<TileChangedEvent>(OnTiles);
        SubscribeLocalEvent<EntParentChangedMessage>(OnParent);
        SubscribeLocalEvent<PhysicsWakeEvent>(OnWake);
        SubscribeLocalEvent<PhysicsSleepEvent>(OnSleep);
    }
    public override void Shutdown()
    {
        EntityManager.EntityInitialized -= OnInitialized;
        EntityManager.EntityDeleted -= OnDeleted;
        if (_logs is AdminLogManager manager) manager.Recorded -= OnAdmin;
        StopReview();
        Finish();
        _archive?.Complete();
        base.Shutdown();
    }

    private void Begin(int round)
    {
        Finish();
        if (_archive == null) return;
        _round = round;
        StartScan();
    }
    private void StartScan()
    {
        _known.Clear(); _poses.Clear(); _paths.Clear(); _sampling.Clear(); _pendingGrids.Clear();
        _scanning = default;
        _scan = 1; _ceiling = _highest;
        _initializing = true;
    }
    private void Finish()
    {
        _round = 0;
        _archive?.Flush();
        _known.Clear(); _poses.Clear(); _sampling.Clear(); _paths.Clear(); _pendingGrids.Clear();
    }

    private void Emit(in TraceFact fact) => _archive?.TryWrite(_round, fact);
    private void OnAdmin(int round, int id, LogType type, System.Text.Json.JsonDocument json)
    {
        if (Enabled && round == _round && type is LogType.Pickup or LogType.Drop or LogType.BulletHit or LogType.Storage
            or LogType.HitScanHit or LogType.Throw or LogType.ThrowHit or LogType.ShipgunFired or LogType.ExplosionHit
            or LogType.Construction or LogType.ShuttleImpact or LogType.Teleport or LogType.ATMUsage or LogType.ShipYardUsage)
        {
            // Link the structured actor / target fields. Never parse formatted messages or copy arbitrary payloads.
            var actor = 0; var subject = 0; var target = 0;
            foreach (var field in json.RootElement.EnumerateObject())
            {
                if (field.Value.ValueKind != System.Text.Json.JsonValueKind.Object ||
                    !field.Value.TryGetProperty("id", out var token) || token.ValueKind != System.Text.Json.JsonValueKind.Number ||
                    !token.TryGetInt32(out var entity) || entity <= 0) continue;
                if (field.NameEquals("actor") || field.NameEquals("user") || field.NameEquals("player")) actor = entity;
                else if (subject == 0) subject = entity;
                else if (target == 0) target = entity;
            }
            Emit(new(Now, _clock.CurTick.Value, TraceKind.Log, actor, subject, target, Count: id, Value: (int)type));
        }
    }
    public override void Record(TraceKind kind, EntityUid? actor = null, EntityUid? subject = null, EntityUid? target = null,
        EntityUid? source = null, string? detail = null, int count = 0, float value = 0, long link = 0,
        MapCoordinates? from = null, MapCoordinates? to = null, long related = 0, Guid? user = null)
    {
        if (!Enabled) return;
        var origin = subject ?? actor ?? target;
        if (kind != TraceKind.Store && origin is { } uid &&
            (_items.IsStaging(uid) || (from == null && TryComp(uid, out TransformComponent? place) && place.MapID == MapId.Nullspace))) return;
        if (actor is { } a) ObserveParticipant(a);
        if (subject is { } s && !_known.ContainsKey(s) && kind is not (TraceKind.Store or TraceKind.End))
            ObserveParticipant(s);
        if (target is { } t && kind != TraceKind.Alias) ObserveParticipant(t);
        if (source is { } weapon) ObserveParticipant(weapon);
        var at = from;
        if (at == null && origin is { } obj && TryComp(obj, out TransformComponent? transform))
            at = _transform.GetMapCoordinates(obj, transform);
        if (at == null && actor is { } fallback && TryComp(fallback, out TransformComponent? other))
            at = _transform.GetMapCoordinates(fallback, other);
        var p = at.GetValueOrDefault();
        var end = to ?? p;
        Emit(new(Now, _clock.CurTick.Value, kind, (int)actor.GetValueOrDefault(), (int)subject.GetValueOrDefault(),
            (int)target.GetValueOrDefault(), (int)source.GetValueOrDefault(), (int)p.MapId, p.X, p.Y, end.X, end.Y,
            count, value, link, related, detail is { Length: > 65536 } ? detail[..65536] : detail, user.GetValueOrDefault()));
    }

    private void ObserveParticipant(EntityUid uid)
    {
        if (!uid.Valid || _known.ContainsKey(uid) || !TryComp(uid, out TransformComponent? xform) ||
            xform.MapID == MapId.Nullspace || TerminatingOrDeleted(uid) || HasComp<ProjectileComponent>(uid) || _items.IsStaging(uid)) return;
        Observe(uid);
        if (!_known.ContainsKey(uid) && !HasComp<MapComponent>(uid))
            Identify(uid, HasComp<MobStateComponent>(uid) ? TraceShape.Npc : TraceShape.Equipment);
    }
    private void OnInitialized(Entity<MetaDataComponent> ent)
    {
        _highest = Math.Max(_highest, (int)ent.Owner);
        if (Enabled) Observe(ent.Owner);
    }
    private void OnDeleted(Entity<MetaDataComponent> ent)
    {
        if (_round == 0 || !_known.Remove(ent.Owner)) return;
        _poses.Remove(ent.Owner); _sampling.Remove(ent.Owner);
        if (Enabled) Emit(new(Now, _clock.CurTick.Value, TraceKind.End, Subject: (int)ent.Owner));
    }
    private void Attach(EntityUid uid, ICommonSession player)
    {
        if (!Enabled || _items.IsStaging(uid)) return;
        Identify(uid, HasComp<GhostComponent>(uid) ? TraceShape.Ghost : TraceShape.Person);
        Record(TraceKind.Attach, subject: uid, detail: player.Name, user: player.UserId.UserId);
    }
    public override void Observe(EntityUid uid)
    {
        if (!Enabled || _known.ContainsKey(uid) || !TryComp(uid, out TransformComponent? x) ||
            x.MapID == MapId.Nullspace || TerminatingOrDeleted(uid) || HasComp<ProjectileComponent>(uid)) return;
        TraceShape kind;
        if (HasComp<MapGridComponent>(uid)) kind = TraceShape.Grid;
        else if (HasComp<ActorComponent>(uid)) kind = HasComp<GhostComponent>(uid) ? TraceShape.Ghost : TraceShape.Person;
        else if (HasComp<ItemComponent>(uid)) kind = TraceShape.Item;
        else if (HasComp<DoorComponent>(uid)) kind = TraceShape.Door;
        else if (HasComp<MobStateComponent>(uid)) return;
        else if (HasComp<UserInterfaceComponent>(uid)) kind = TraceShape.Equipment;
        else if (TryComp<PhysicsComponent>(uid, out var body) && body.CanCollide && !HasComp<MapComponent>(uid))
            kind = _tags.HasTag(uid, "Window") ? TraceShape.Window : _tags.HasTag(uid, "Wall") ? TraceShape.Wall : TraceShape.Obstacle;
        else return;
        if (_items.IsStaging(uid)) return;
        Identify(uid, kind);
        if (TryComp<ActorComponent>(uid, out var actor))
            Record(TraceKind.Attach, subject: uid, detail: actor.PlayerSession.Name, user: actor.PlayerSession.UserId.UserId);
    }

    private void Identify(EntityUid uid, TraceShape kind)
    {
        if (!TryComp(uid, out TransformComponent? x) || !TryComp(uid, out MetaDataComponent? meta)) return;
        if (kind == TraceShape.Person && TryComp<MobStateComponent>(uid, out var mob) && mob.CurrentState == MobState.Dead)
            kind = TraceShape.Body;
        var first = _known.TryAdd(uid, kind);
        _known[uid] = kind;
        var pose = Position(uid, x);
        var door = TryComp<DoorComponent>(uid, out var d) ? (int)d.State : 0;
        var name = meta.EntityName;
        if (name.Length > 128) name = name[..128];
        Emit(new(Now, _clock.CurTick.Value, kind == TraceShape.Grid ? TraceKind.Grid : TraceKind.Spawn,
            Subject: (int)uid, Target: pose.Grid, Source: door, Map: pose.Map, X: pose.X, Y: pose.Y, Count: (int)kind, Value: pose.Angle, Detail: name) { Prototype = meta.EntityPrototype?.ID });
        if (kind is TraceShape.Person or TraceShape.Body or TraceShape.Ghost or TraceShape.Grid or TraceShape.Npc)
        {
            if (_sampling.Add(uid)) _paths.Enqueue(uid);
            _poses[uid] = pose;
        }
        if (!first) return;
        if (kind == TraceShape.Grid) _pendingGrids.Enqueue(uid);
        else if (kind is not (TraceShape.Wall or TraceShape.Window)) _items.CaptureState(uid);
    }
    private Pose Position(EntityUid uid, TransformComponent x)
    {
        var grid = x.GridUid;
        if (grid != null && grid != uid && grid == x.ParentUid)
            return new((int)x.MapID, (int)grid.Value, x.LocalPosition.X, x.LocalPosition.Y, (float)x.LocalRotation.Theta);
        var p = _transform.GetWorldPosition(x);
        return new((int)x.MapID, 0, p.X, p.Y, (float)_transform.GetWorldRotation(uid).Theta);
    }
    private void Moved(EntityUid uid, bool path)
    {
        if (!TryComp(uid, out TransformComponent? x) || x.MapID == MapId.Nullspace || _items.IsStaging(uid)) return;
        var pose = Position(uid, x);
        if (path && _poses.TryGetValue(uid, out var old) && old == pose) return;
        if (_sampling.Contains(uid)) _poses[uid] = pose;
        Emit(new(Now, _clock.CurTick.Value, path ? TraceKind.Move : TraceKind.Relocate,
            Subject: (int)uid, Target: pose.Grid, Map: pose.Map, X: pose.X, Y: pose.Y, Value: pose.Angle));
    }
    private void OnParent(ref EntParentChangedMessage ev)
    {
        if (!Enabled) return;
        if (!_known.ContainsKey(ev.Entity))
        {
            // Some factories initialize in nullspace and publish the item afterwards.
            // Avoid observing components before initialization or in a parking staging map.
            if (ev.OldMapId == null && ev.Transform.MapID != MapId.Nullspace &&
                TryComp(ev.Entity, out MetaDataComponent? meta) && meta.EntityLifeStage >= EntityLifeStage.Initialized)
                Observe(ev.Entity);
            return;
        }
        if (ev.Transform.MapID == MapId.Nullspace || _items.IsStaging(ev.Entity))
        {
            _poses.Remove(ev.Entity);
            Emit(new(Now, _clock.CurTick.Value, TraceKind.Relocate, Subject: (int)ev.Entity));
            return;
        }
        Moved(ev.Entity, false);
    }
    private void OnWake(ref PhysicsWakeEvent ev) => MotionBoundary(ev.Entity);
    private void OnSleep(ref PhysicsSleepEvent ev) => MotionBoundary(ev.Entity);
    private void MotionBoundary(EntityUid uid)
    {
        if (Enabled && _known.TryGetValue(uid, out var kind) && kind is TraceShape.Item or TraceShape.Obstacle or TraceShape.Equipment)
            Moved(uid, false);
    }
    private void OnTiles(ref TileChangedEvent ev)
    {
        if (!Enabled || !_known.ContainsKey(ev.Entity.Owner)) return;
        foreach (var c in ev.Changes)
        {
            if (!c.EmptyChanged) continue;
            Emit(new(Now, _clock.CurTick.Value, TraceKind.Floor, Subject: (int)ev.Entity.Owner,
                X: c.GridIndices.X, Y: c.GridIndices.Y, Count: c.NewTile.IsEmpty ? 0 : 1));
        }
    }

    private void Baseline()
    {
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < 4096 && Enabled && _archive!.Backlog < 40; i++)
        {
            if ((i & 31) == 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= .08) return;
            if (!_scanning.Valid && _pendingGrids.TryDequeue(out var grid))
            {
                if (!TryComp<MapGridComponent>(grid, out var map)) continue;
                _tiles = _map.GetAllTiles(grid, map); _scanning = grid;
            }
            if (_scanning.Valid)
            {
                if (!_known.ContainsKey(_scanning)) { _scanning = default; continue; }
                try
                {
                    if (_tiles.MoveNext(out var tile))
                    {
                        var v = tile.Value.GridIndices;
                        Emit(new(Now, _clock.CurTick.Value, TraceKind.Floor, Subject: (int)_scanning, X: v.X, Y: v.Y, Count: 1));
                        continue;
                    }
                }
                catch (InvalidOperationException) { _pendingGrids.Enqueue(_scanning); }
                _scanning = default; continue;
            }
            if (_scan <= _ceiling) { Observe(new EntityUid(_scan++)); continue; }
            if (_initializing)
            {
                Emit(new(Now, _clock.CurTick.Value, TraceKind.Checkpoint, Detail: "Начальное состояние собрано"));
                _initializing = false;
            }
            break;
        }
    }
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        ReviewUpdate();
        if (_archive == null || _round <= 0) return;
        if (_archive.Paused)
        {
            if (_clock.RealTime < _nextRetry) return;
            _nextRetry = _clock.RealTime + TimeSpan.FromSeconds(3);
            if (_archive.Resume(_round, Now, _clock.CurTick.Value)) { StartScan(); Log.Warning("Запись реконструкции восстановлена, собирается новое состояние."); }
            else Log.Warning($"Запись реконструкции приостановлена: {_archive.Fault} очередь={_archive.Backlog}");
            return;
        }
        var ticks = Math.Max(1, (int)_clock.TickRate);
        _sampleWork += _paths.Count;
        var quota = _sampleWork / ticks;
        _sampleWork %= ticks;
        for (var i = 0; i < quota && _paths.TryDequeue(out var id); i++)
        {
            if (!_sampling.Contains(id)) continue;
            Moved(id, true);
            _paths.Enqueue(id);
        }
        if (_initializing || _scanning.Valid || _pendingGrids.Count > 0) Baseline();
        if (_clock.RealTime >= _nextFlush)
        {
            _archive.Flush();
            _nextFlush = _clock.RealTime + TimeSpan.FromSeconds(5);
        }
    }
}
