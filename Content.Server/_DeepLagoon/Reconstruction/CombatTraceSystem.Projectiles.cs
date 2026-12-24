using System.Numerics;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared._Mono.Weapons.Hitscan.Components;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.Weapons.Hitscan.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Spawners;

namespace Content.Server._DeepLagoon.Reconstruction;

public sealed partial class CombatTraceSystem
{
    [Dependency] private SharedPhysicsSystem _physics = default!;

    private readonly record struct Flight(Shot Shot, Vector2 Velocity, MapCoordinates Point, bool Ended = false);
    private readonly Dictionary<EntityUid, Flight> _flights = new();

    // Hitscan reflection, diffraction and damage callbacks are synchronous and can
    // recursively trace additional beams, even with a different beam entity.
    internal readonly record struct Beam(Shot Shot, int Segments, int Contacts);
    private Beam _beam;

    private void InitializeProjectiles()
    {
        SubscribeLocalEvent<ProjectileComponent, TimedDespawnEvent>(OnTimeout);
        SubscribeLocalEvent<ProjectileComponent, EntityTerminatingEvent>(OnTerminating);
        SubscribeLocalEvent<ProjectileComponent, ComponentShutdown>(OnProjectileShutdown);
        SubscribeLocalEvent<ThrownItemComponent, ThrowDoHitEvent>(OnThrownHit);
        SubscribeLocalEvent<ThrownItemComponent, ComponentShutdown>(OnThrownShutdown);
        SubscribeLocalEvent<HitscanAmmoComponent, HitscanRaycastFiredEvent>(OnRay, before: [typeof(HitscanReflectSystem)]);
        SubscribeLocalEvent<HitscanAmmoComponent, HitscanDamageDealtEvent>(OnRayDamage);
        SubscribeLocalEvent<HitscanAmmoComponent, HitscanReflectedEvent>(OnRayReflection);
        SubscribeLocalEvent<HitscanMultiRaycastComponent, HitscanContactEvent>(OnRayContact);
    }

    internal Beam BeginRay(Shot shot)
    {
        var previous = _beam;
        _beam = new Beam(shot, 0, 0);
        return previous;
    }

    internal void EndRay(EntityUid uid, Beam previous)
    {
        var (shot, segments, contacts) = _beam;
        _beam = previous;
        if (shot.Id == 0)
            return;

        _trace.Record(TraceKind.ShotEnd, shot.Actor, uid, source: shot.Gun, count: contacts,
            detail: segments == 0 ? "нет результата трассировки" : contacts == 0 ? "луч без контакта" : "луч завершён",
            link: shot.Id, related: shot.Salvo);
    }

    private void OnRay(Entity<HitscanAmmoComponent> ent, ref HitscanRaycastFiredEvent args)
    {
        var shot = _beam.Shot;
        if (shot.Id == 0 || !args.FromCoordinates.IsValid(EntityManager))
            return;

        var from = _transform.ToMapCoordinates(args.FromCoordinates);
        var to = from.Offset(args.ShotDirection * args.DistanceTried);
        _beam = _beam with
        {
            Segments = _beam.Segments + 1,
            Contacts = _beam.Contacts + args.HitEntities.Count
        };
        _trace.Record(TraceKind.Ray, shot.Actor, ent.Owner, args.Shooter, shot.Gun,
            detail: MetaData(ent.Owner).EntityPrototype?.ID, count: args.HitEntities.Count,
            value: args.DistanceTried, link: shot.Id, from: from, to: to, related: shot.Salvo);
        if (HasComp<HitscanMultiRaycastComponent>(ent))
            return;

        foreach (var target in args.HitEntities)
            _trace.Record(TraceKind.Impact, shot.Actor, ent.Owner, target, shot.Gun, "луч",
                link: shot.Id, from: to, related: shot.Salvo);
    }

    private void OnRayContact(Entity<HitscanMultiRaycastComponent> ent, ref HitscanContactEvent args)
    {
        var shot = _beam.Shot;
        if (shot.Id != 0)
            _trace.Record(args.Pierced ? TraceKind.Pierce : TraceKind.Impact, shot.Actor, ent.Owner, args.Target, shot.Gun,
                "луч", link: shot.Id, from: args.Position, related: shot.Salvo);
    }

    private void OnRayReflection(Entity<HitscanAmmoComponent> ent, ref HitscanReflectedEvent args)
    {
        var shot = _beam.Shot;
        if (shot.Id == 0 || MapPosition(args.Origin) is not { } from)
            return;

        _trace.Record(TraceKind.Reflect, shot.Actor, ent.Owner, args.Target, shot.Gun, "луч", link: shot.Id,
            from: from, to: from.Offset(args.Direction), related: shot.Salvo);
    }

    private void OnRayDamage(Entity<HitscanAmmoComponent> ent, ref HitscanDamageDealtEvent args)
    {
        var shot = _beam.Shot;
        if (shot.Id != 0)
            _trace.Record(TraceKind.Damage, shot.Actor, ent.Owner, args.Target, shot.Gun, "луч",
                value: (float)args.DamageDealt.GetTotal(), link: shot.Id, related: shot.Salvo,
                from: TryComp(args.Target, out TransformComponent? xform) ? _transform.GetMapCoordinates(xform) : null);
    }

    internal void Launched(EntityUid uid, EntityUid gun, EntityUid? user, Shot shot, bool thrown = false)
    {
        if (!Enabled || !TryComp(uid, out TransformComponent? xform))
            return;

        var from = _transform.GetMapCoordinates(xform);
        if (shot.Id == 0)
            shot = Fired(gun, user, uid, from, null, false);

        if (thrown && !HasComp<ThrownItemComponent>(uid))
        {
            _trace.Record(TraceKind.ShotEnd, shot.Actor, uid, source: gun, detail: "предмет не запущен",
                link: shot.Id, from: from, related: shot.Salvo);
            return;
        }

        var velocity = _physics.GetMapLinearVelocity(uid, xform: xform);
        _flights[uid] = new Flight(shot, velocity, from);
        _trace.Record(TraceKind.Projectile, shot.Actor, uid, source: gun,
            detail: MetaData(uid).EntityPrototype?.ID ?? (thrown ? "предмет" : "снаряд"),
            value: velocity.Length(), link: shot.Id, from: from, to: from.Offset(velocity), related: shot.Salvo);
    }

    // Velocity arrows describe a direction, never a travelled distance. Segments join two
    // observed points only. A map transition starts a new track without connecting the maps.
    private Flight ObservePoint(EntityUid uid, Flight flight, MapCoordinates? end)
    {
        if (!Enabled) return flight;
        if (end == null && TryComp(uid, out TransformComponent? xform))
            end = _transform.GetMapCoordinates(xform);
        if (end is not { } point || point.MapId == MapId.Nullspace) return flight;
        if (flight.Point.MapId == point.MapId && Vector2.DistanceSquared(flight.Point.Position, point.Position) > .000001f)
        {
            var shot = flight.Shot;
            _trace.Record(TraceKind.FlightSegment, shot.Actor, uid, source: shot.Gun,
                link: shot.Id, from: flight.Point, to: point, related: shot.Salvo);
        }
        return flight with { Point = point };
    }

    // Reuse the physics pass's map velocity. A rocket can accelerate without
    // turning. Compare directions without normalizing or allocating vectors.
    internal static bool ChangedCourse(Vector2 oldVelocity, Vector2 velocity)
    {
        if (velocity.LengthSquared() <= 1e-10f)
            return false;
        if (Vector2.Dot(oldVelocity, velocity) <= 0f)
            return true;
        var cross = oldVelocity.X * velocity.Y - oldVelocity.Y * velocity.X;
        return cross * cross > 1e-10f * oldVelocity.LengthSquared() * velocity.LengthSquared();
    }

    internal void Course(EntityUid uid, Vector2 velocity, TransformComponent xform)
    {
        if (!Enabled || !_flights.TryGetValue(uid, out var flight) || flight.Ended ||
            !ChangedCourse(flight.Velocity, velocity))
            return;

        var from = _transform.GetMapCoordinates(xform);
        var shot = flight.Shot;
        _flights[uid] = ObservePoint(uid, flight, from) with { Velocity = velocity };
        _trace.Record(TraceKind.Turn, shot.Actor, uid, source: shot.Gun, value: velocity.Length(),
            link: shot.Id, from: from, to: from.Offset(velocity), related: shot.Salvo);
    }

    internal void Contact(EntityUid uid, EntityUid target, MapCoordinates? at = null, string? detail = null)
    {
        if (_flights.TryGetValue(uid, out var flight) && !flight.Ended)
        {
            _flights[uid] = ObservePoint(uid, flight, at);
            var shot = flight.Shot;
            _trace.Record(TraceKind.Impact, shot.Actor, uid, target, shot.Gun, detail, link: shot.Id,
                from: at, related: shot.Salvo);
        }
    }

    internal void Result(EntityUid uid, EntityUid target, float damage, bool spent, MapCoordinates? at, string? detail = null)
    {
        if (!_flights.TryGetValue(uid, out var flight) || flight.Ended)
            return;

        var shot = flight.Shot;
        _trace.Record(TraceKind.Damage, shot.Actor, uid, target, shot.Gun, detail, value: damage,
            link: shot.Id, from: at, related: shot.Salvo);
        if (spent)
            End(uid, detail ?? "остановлен при попадании", at);
        else
            _trace.Record(TraceKind.Pierce, shot.Actor, uid, target, shot.Gun, link: shot.Id,
                from: at, related: shot.Salvo);
    }

    internal void Reflected(EntityUid uid, EntityUid target, MapCoordinates? at)
    {
        if (!_flights.TryGetValue(uid, out var flight) || flight.Ended || !TryComp(uid, out TransformComponent? xform))
            return;

        var from = at ?? _transform.GetMapCoordinates(xform);
        var velocity = _physics.GetMapLinearVelocity(uid, xform: xform);
        _flights[uid] = ObservePoint(uid, flight, from) with { Velocity = velocity };
        var shot = flight.Shot;
        _trace.Record(TraceKind.Reflect, shot.Actor, uid, target, shot.Gun, link: shot.Id,
            from: from, to: from.Offset(velocity), related: shot.Salvo);
    }

    internal void End(EntityUid uid, string reason, MapCoordinates? at = null)
    {
        if (!_flights.TryGetValue(uid, out var flight) || flight.Ended)
            return;

        // A detonation can be enqueued after impact and before entity shutdown.
        _flights[uid] = ObservePoint(uid, flight, at) with { Ended = true };
        var shot = flight.Shot;
        _trace.Record(TraceKind.ShotEnd, shot.Actor, uid, source: shot.Gun, detail: reason, link: shot.Id,
            from: at, related: shot.Salvo);
    }

    private void OnTimeout(Entity<ProjectileComponent> ent, ref TimedDespawnEvent args) =>
        End(ent.Owner, "истекло время полёта");

    private void OnTerminating(Entity<ProjectileComponent> ent, ref EntityTerminatingEvent args) =>
        End(ent.Owner, "удалён, причина неизвестна");

    private void OnProjectileShutdown(Entity<ProjectileComponent> ent, ref ComponentShutdown args)
    {
        End(ent.Owner, "прекратил полёт");
        _flights.Remove(ent.Owner);
    }

    private void OnThrownHit(EntityUid uid, ThrownItemComponent comp, ThrowDoHitEvent args) =>
        Contact(uid, args.Target, detail: "предмет");

    private void OnThrownShutdown(Entity<ThrownItemComponent> ent, ref ComponentShutdown args)
    {
        if (HasComp<ProjectileComponent>(ent))
            return;
        End(ent.Owner, "бросок завершён");
        _flights.Remove(ent.Owner);
    }
}
