using Content.Server._Mono.FireControl;
using Content.Server.NPC.HTN;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared._Mono.FireControl;
using Content.Shared.GameTicking;
using Content.Shared.Mech.Components;
using Content.Shared.NPC;
using Content.Shared.Turrets;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.Reconstruction;

/// <summary>
/// Correlates the commands, server discharges and physical projectiles. All access is
/// on the simulation thread. A control command is never evidence of a discharge.
/// </summary>
public sealed partial class CombatTraceSystem : EntitySystem
{
    [Dependency] private SharedReconstructionSystem _trace = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;

    internal readonly record struct Shot(long Id, long Salvo, EntityUid Actor, EntityUid Gun);
    private readonly record struct Operator(EntityUid Actor, EntityUid? Source, long Salvo, string Type);
    private readonly record struct DenialKey(EntityUid Operator, EntityUid Weapon, EntityUid? Source, string Reason);
    private readonly record struct Denial(TimeSpan Start, int Repeats, MapCoordinates? From, MapCoordinates? To, long Salvo);

    private readonly Dictionary<DenialKey, Denial> _denials = new();
    private readonly List<DenialKey> _expired = new();
    private TimeSpan _nextFlush;
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(1);

    internal bool Enabled => _trace.Enabled;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnCleanup);
        InitializeProjectiles();
    }

    private void OnCleanup(RoundRestartCleanupEvent args)
    {
        _denials.Clear();
        _expired.Clear();
        _flights.Clear();
        _nextFlush = default;
    }

    private Operator ResolveOperator(EntityUid gun, EntityUid? user, bool deferred)
    {
        if (deferred && TryComp<FireControllableComponent>(gun, out var control) &&
            control.ActiveFireSource is { } source &&
            TryComp<AutoShootGunComponent>(gun, out var auto) && auto.RequestId == control.ConsoleRequestId &&
            TryComp<GunComponent>(gun, out var gunComp) && gunComp.ShootCoordinates == control.ConsoleFireCoordinates &&
            TryComp<FireControlConsoleComponent>(source.Console, out var console) &&
            console.ConnectedServer == control.ControllingServer &&
            TryComp<FireControlServerComponent>(console.ConnectedServer, out var server) &&
            server.Consoles.Contains(source.Console))
            return new(source.Operator, source.Console, control.TraceSalvo, "корабельная консоль");

        if (deferred && TryComp<FireControllableComponent>(gun, out var ship) && ship.TraceNpc is { } npc &&
            TryComp<AutoShootGunComponent>(gun, out var request) && request.RequestId == npc.Request &&
            TryComp<GunComponent>(gun, out var cannon) && cannon.ShootCoordinates == npc.Aim)
            return new(npc.Pilot, Transform(gun).GridUid, 0, "корабельный NPC");

        var actor = user ?? gun;
        if (TryComp<MechComponent>(actor, out var mech))
            return new(mech.PilotSlot?.ContainedEntity ?? actor, actor, 0, "мех");

        if (HasComp<ActorComponent>(actor))
            return new(actor, null, 0, "игрок");

        // The fixed SS14 and Frontier turret bases only identify their AI by its HTN root.
        if (HasComp<DeployableTurretComponent>(actor) || HasComp<TurretTargetSettingsComponent>(actor) ||
            TryComp<HTNComponent>(actor, out var ai) &&
            ai.RootTask?.Task.Id is "TurretCompound" or "StunTurretCompound" or "LaserTurretCompound")
            return new(actor, null, 0, "турель");

        if (HasComp<ActiveNPCComponent>(actor) || ai != null)
            return new(actor, null, 0, "NPC");

        if (HasComp<FireControllableComponent>(gun))
            return new(actor, Transform(gun).GridUid, 0, "корабельная автоматика");

        return new(actor, null, 0, actor == gun ? "автоматика" : "другой источник");
    }

    internal long Salvo(EntityUid actor, EntityUid console, EntityUid? grid, EntityCoordinates aim, int selected)
    {
        if (!Enabled)
            return 0;

        var link = _trace.NewLink();
        _trace.Record(TraceKind.ShotAttempt, actor, console, grid, detail: "команда на залп", count: selected,
            link: link, to: MapPosition(aim));
        return link;
    }

    internal Shot Fired(EntityUid gun, EntityUid? user, EntityUid? ammo, MapCoordinates from,
        MapCoordinates? aim, bool deferred)
    {
        if (!Enabled)
            return default;

        var op = ResolveOperator(gun, user, deferred);
        var shot = new Shot(_trace.NewLink(), op.Salvo, op.Actor, gun);
        _trace.Record(TraceKind.Shot, op.Actor, gun, ammo, op.Source, op.Type, link: shot.Id,
            from: from, to: aim, related: op.Salvo);
        return shot;
    }

    internal void Denied(EntityUid gun, EntityUid user, EntityCoordinates? aim, string reason, bool deferred)
    {
        if (!Enabled)
            return;

        var op = ResolveOperator(gun, user, deferred);
        Denied(gun, op.Actor, aim, reason, op.Source, op.Salvo);
    }

    // Write the first refusal immediately. Collapse only identical repeats within
    // the same short time window. A different operator/console/reason starts its own group.
    internal void Denied(EntityUid gun, EntityUid actor, EntityCoordinates? aim, string reason,
        EntityUid? source = null, long salvo = 0)
    {
        if (!Enabled)
            return;

        var key = new DenialKey(actor, gun, source, reason);
        var now = _timing.CurTime;
        if (_denials.TryGetValue(key, out var group))
        {
            if (now - group.Start < RepeatWindow)
            {
                _denials[key] = group with { Repeats = group.Repeats + 1, Salvo = group.Salvo == salvo ? salvo : 0 };
                return;
            }

            Flush(key, group);
        }

        var from = TryComp(gun, out TransformComponent? xform) ? _transform.GetMapCoordinates(xform) : (MapCoordinates?)null;
        var to = MapPosition(aim);
        _denials[key] = new Denial(now, 0, from, to, salvo);
        _trace.Record(TraceKind.ShotDenied, actor, gun, source: source, detail: reason, count: 1,
            related: salvo, from: from, to: to);
    }

    private MapCoordinates? MapPosition(EntityCoordinates? coords) =>
        coords is { } point && point.IsValid(EntityManager) ? _transform.ToMapCoordinates(point) : null;

    private void Flush(DenialKey key, Denial group)
    {
        if (group.Repeats != 0 && Enabled)
            _trace.Record(TraceKind.ShotDenied, key.Operator, key.Weapon, source: key.Source,
                detail: key.Reason, count: group.Repeats, from: group.From, to: group.To,
                value: (float)(_timing.CurTime - group.Start).TotalSeconds, related: group.Salvo);
    }

    public override void Update(float frameTime)
    {
        if (_denials.Count == 0 || _timing.CurTime < _nextFlush)
            return;

        var now = _timing.CurTime;
        _nextFlush = now + RepeatWindow;
        foreach (var (key, group) in _denials)
        {
            if (now - group.Start < RepeatWindow)
                continue;
            Flush(key, group);
            _expired.Add(key);
        }

        foreach (var key in _expired)
            _denials.Remove(key);
        _expired.Clear();
    }
}
