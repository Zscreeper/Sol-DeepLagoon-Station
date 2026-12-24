using System.Linq;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Mind.Components;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.LostFound;

public sealed partial class LostFoundBotSystem : EntitySystem
{
    [Dependency] private IGameTiming _clock = default!;
    [Dependency] private LostFoundStorageSystem _storage = default!;
    [Dependency] private LostFoundTerminalSystem _terminals = default!;
    [Dependency] private NPCSteeringSystem _steering = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private MobStateSystem _mobs = default!;

    private static readonly TimeSpan Recovery = TimeSpan.FromMinutes(2);
    private TimeSpan _nextStep;
    public string Status { get; private set; } = "Нет зоны уборки";
    public int Waiting { get; private set; }

    public bool IsServiceTerminal(EntityUid terminal) =>
        TryComp(terminal, out TransformComponent? x) &&
        TryComp<LostFoundZoneComponent>(x.ParentUid, out var zone) && zone.TerminalUid == terminal &&
        Tile(x) == zone.Terminal;

    public override void Update(float frameTime)
    {
        var now = _clock.RealTime;
        if (_nextStep > now) return;
        _nextStep = now + TimeSpan.FromMilliseconds(200);
        PromoteDue(now);
        Status = "Нет зоны уборки";
        var query = EntityQueryEnumerator<LostFoundZoneComponent, MapGridComponent>();
        while (query.MoveNext(out var grid, out var zone, out var map))
            if (zone.Tiles.Count != 0 && MetaData(grid).EntityLifeStage == EntityLifeStage.MapInitialized)
                Step(grid, zone, map, now);
    }

    private static EntityCoordinates Center(EntityUid grid, Vector2i tile) =>
        new(grid, (Vector2) tile + new Vector2(.5f));

    internal void Step(EntityUid grid, LostFoundZoneComponent zone, MapGridComponent map, TimeSpan now)
    {
        if (!zone.TerminalUid.IsValid() || TerminatingOrDeleted(zone.TerminalUid))
        {
            if (!zone.TerminalUid.IsValid()) zone.MissingTerminal = now - Recovery;
            zone.MissingTerminal ??= now;
            if (now - zone.MissingTerminal >= Recovery && !_map.GetTileRef(grid, map, zone.Terminal).Tile.IsEmpty)
            {
                zone.TerminalUid = SpawnAttachedTo("DLLostFoundTerminal", Center(grid, zone.Terminal));
                zone.MissingTerminal = null;
            }
        }

        if (!Healthy(grid, zone.Bot) || !zone.Tiles.ContainsKey(Tile(Transform(zone.Bot))) ||
            zone.Stalled is { } stalled && now - stalled >= Recovery)
        {
            if (!zone.Bot.IsValid()) zone.MissingBot = now - Recovery;
            zone.MissingBot ??= zone.Stalled ?? now;
            Stop(zone);
            if (now - zone.MissingBot < Recovery || _map.GetTileRef(grid, map, zone.Home).Tile.IsEmpty)
            {
                Status = "Ожидает восстановления";
                return;
            }

            // Only the currently assigned UID can collect. Never delete a possessed bot or its cargo.
            if (!TryReturn(zone.Bot, Center(grid, zone.Home)))
                zone.Bot = SpawnAttachedTo("DLLostFoundBot", Center(grid, zone.Home));
            zone.Stalled = null;
            zone.Retry.Clear();
        }
        zone.MissingBot = null;

        if (!_terminals.IsOperational(zone.TerminalUid))
        {
            Stop(zone);
            Status = "Пауза · терминал недоступен";
            return;
        }

        var at = Tile(Transform(zone.Bot));
        if (at != zone.LastTile)
        {
            zone.LastTile = at;
            zone.LastProgress = now;
            zone.Stalled = null;
        }

        if (zone.Ready.TryGetValue(at, out var here) && !_map.GetTileRef(grid, map, at).Tile.IsEmpty)
        {
            Stop(zone);
            Collect(zone, at, here);
            Status = "Собирает находки";
            return;
        }
        if (here != null) zone.Retry[at] = now + TimeSpan.FromMinutes(1);

        if (zone.Target is { } target)
        {
            if (!zone.Ready.ContainsKey(target))
                Stop(zone);
            else if (now - zone.LastProgress >= TimeSpan.FromSeconds(8) || now - zone.Dispatched >= Recovery ||
                     !TryComp<NPCSteeringComponent>(zone.Bot, out var steering) || steering.Status == SteeringStatus.NoPath)
            {
                zone.Retry[target] = now + TimeSpan.FromMinutes(1);
                zone.Stalled ??= now;
                Stop(zone);
            }
            else
            {
                if (zone.Route.TryPeek(out var waypoint) && waypoint == at && zone.Route.Count > 1)
                {
                    zone.Route.Pop();
                    Walk(grid, zone);
                }
                Status = "В пути · " + Area(zone, target);
                return;
            }
        }

        Status = zone.Ready.Count == 0 ? "Ожидает находок" : "Выбирает доступную цель";
        if (zone.Ready.Count == 0)
        {
            zone.Stalled = null;
            return;
        }
        if (now < zone.NextDispatch) return;
        zone.NextDispatch = now + TimeSpan.FromSeconds(2);
        if (Destination(zone, at, now) is not { } next) return;
        if (!PlanRoute(zone, at, next))
        {
            zone.Retry[next] = now + TimeSpan.FromMinutes(1);
            return;
        }
        zone.Target = next;
        zone.Dispatched = now;
        zone.LastProgress = now;
        _mover.SetSprinting((zone.Bot, Comp<InputMoverComponent>(zone.Bot)), ushort.MaxValue, walking: true);
        Walk(grid, zone);
        Status = "В пути · " + Area(zone, next);
    }

    // Same local coordinates on a translated or rotated outpost. A route can
    // only cross public tiles, even if a private room would be a shortcut.
    // Let normal movement and door access handle dynamic obstacles.
    internal static bool PlanRoute(LostFoundZoneComponent zone, Vector2i start, Vector2i goal)
    {
        zone.Route.Clear();
        if (!zone.Tiles.ContainsKey(start) || !zone.Tiles.ContainsKey(goal) || goal == zone.Terminal)
            return false;
        var previous = new Dictionary<Vector2i, Vector2i> { [start] = start };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(start);
        ReadOnlySpan<Vector2i> steps = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];
        while (queue.TryDequeue(out var point))
        {
            if (point == goal)
            {
                zone.Route.Push(goal);
                var direction = goal - previous[goal];
                for (var tile = previous[goal]; tile != start; tile = previous[tile])
                {
                    var step = tile - previous[tile];
                    if (direction != step) zone.Route.Push(tile);
                    direction = step;
                }
                return true;
            }
            foreach (var step in steps)
            {
                var adjacent = point + step;
                if (adjacent != zone.Terminal && zone.Tiles.ContainsKey(adjacent) && previous.TryAdd(adjacent, point))
                    queue.Enqueue(adjacent);
            }
        }
        return false;
    }

    private void Walk(EntityUid grid, LostFoundZoneComponent zone)
    {
        var move = _steering.Register(zone.Bot, Center(grid, zone.Route.Peek()));
        move.DirectMove = true;
        move.Walk = true;
        move.Range = .2f;
        move.Flags = PathFlags.Interact;
        move.Status = SteeringStatus.Moving;
    }

    private bool TryReturn(EntityUid bot, EntityCoordinates home)
    {
        if (TerminatingOrDeleted(bot) || EntityManager.IsQueuedForDeletion(bot) || HasComp<ActorComponent>(bot) ||
            CompOrNull<MindContainerComponent>(bot)?.HasMind == true || _mobs.IsIncapacitated(bot) ||
            !TryComp<InputMoverComponent>(bot, out var mover) || !mover.CanMove || MetaData(bot).EntityPaused ||
            (MetaData(bot).Flags & MetaDataFlags.InContainer) != 0 ||
            TryComp<PullableComponent>(bot, out var pull) && !_pulling.TryStopPull(bot, pull))
            return false;
        _transform.SetCoordinates(bot, home);
        return true;
    }

    private bool Healthy(EntityUid grid, EntityUid bot) =>
        bot.IsValid() && !TerminatingOrDeleted(bot) && !EntityManager.IsQueuedForDeletion(bot) &&
        !MetaData(bot).EntityPaused && !HasComp<ActorComponent>(bot) && CompOrNull<MindContainerComponent>(bot)?.HasMind != true &&
        !_mobs.IsIncapacitated(bot) &&
        TryComp<InputMoverComponent>(bot, out var mover) && mover.CanMove && Transform(bot).ParentUid == grid &&
        (!TryComp<PullableComponent>(bot, out var pull) || !pull.BeingPulled);

    private void Stop(LostFoundZoneComponent zone)
    {
        if (zone.Target != null && !TerminatingOrDeleted(zone.Bot))
            _steering.Unregister(zone.Bot);
        zone.Target = null;
        zone.Route.Clear();
    }

    internal static Vector2i? Destination(LostFoundZoneComponent zone, Vector2i at, TimeSpan now)
    {
        Vector2i? best = null;
        var score = double.NegativeInfinity;
        foreach (var (point, pile) in zone.Ready)
        {
            if (zone.Retry.GetValueOrDefault(point) > now) continue;
            var count = pile.Count;
            for (var y = -1; y <= 1; y++)
            for (var x = -1; x <= 1; x++)
                if ((x != 0 || y != 0) && zone.Ready.TryGetValue(point + new Vector2i(x, y), out var nearby))
                    count += nearby.Count;
            var value = (count + pile.Count) / (8d + Vector2.Distance(at, point));
            if (value <= score) continue;
            score = value;
            best = point;
        }
        return best;
    }

    private string Area(LostFoundZoneComponent zone, Vector2i tile) =>
        Loc.GetString("dl-finder-area-" + zone.Tiles[tile]);

    private void Collect(LostFoundZoneComponent zone, Vector2i at, HashSet<EntityUid> pile)
    {
        if (_storage.IsCollecting || pile.Count == 0) return;

        var uid = pile.First();
        var bot = zone.Bot;
        var grid = Transform(bot).ParentUid;
        var terminal = zone.TerminalUid;
        if (!_items.TryGetValue(uid, out var item)) return;
        EntityUid? mind = _holderMinds.TryGetValue(uid, out var owner) ? owner : null;

        // Leave the original both physically accessible and in Ready while the bot
        // is working. Re-entering this tile never queues a second copy.
        _storage.BeginCollection(terminal, uid, mind, Area(zone, at), CanContinue, Finished);

        bool CanContinue()
        {
            // A handled interaction may arrive after the previous bot update.
            FlushInteractions();
            return _items.GetValueOrDefault(uid) == item && item.Ready && item.Zone == zone && item.Tile == at &&
                   zone.Bot == bot && zone.TerminalUid == terminal && zone.Tiles.ContainsKey(at) &&
                   Healthy(grid, bot) && Tile(Transform(bot)) == at &&
                   TryComp(uid, out TransformComponent? x) && x.ParentUid == grid && Tile(x) == at;
        }

        void Finished(bool collected)
        {
            if (collected)
            {
                if (!TerminatingOrDeleted(bot))
                    _popup.PopupEntity(Loc.GetString("dl-finder-collected", ("count", 1)), bot);
            }
            else if (_items.GetValueOrDefault(uid) == item)
            {
                // A failed probe or a changed item must not monopolize this pile.
                // Never overwrite a new deadline set by an intervening interaction.
                Touch(uid);
            }
        }
    }
}
