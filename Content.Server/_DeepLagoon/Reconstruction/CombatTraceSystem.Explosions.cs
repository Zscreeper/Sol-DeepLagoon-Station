using Content.Shared._DeepLagoon.Reconstruction;
using Robust.Shared.Map;

namespace Content.Server._DeepLagoon.Reconstruction;

public sealed partial class CombatTraceSystem
{
    // Copy attribution when queued. By the time the flood fill finishes, its
    // initiating projectile will usually have been removed from the world.
    internal readonly record struct Blast(long Id, long Parent, EntityUid? Actor, EntityUid? Weapon);
    private Blast _damageSource;

    internal readonly struct DamageScope : IDisposable
    {
        private readonly CombatTraceSystem? _owner;
        private readonly Blast _previous;

        internal DamageScope(CombatTraceSystem owner, Blast source)
        {
            _owner = owner;
            _previous = owner._damageSource;
            owner._damageSource = source;
        }

        public void Dispose()
        {
            if (_owner != null)
                _owner._damageSource = _previous;
        }
    }

    internal DamageScope DamageFrom(EntityUid projectile) =>
        _flights.TryGetValue(projectile, out var flight)
            ? new DamageScope(this, new Blast(flight.Shot.Id, 0, flight.Shot.Actor, flight.Shot.Gun))
            : default;

    internal DamageScope DamageFrom(in Blast blast) => blast.Id != 0 ? new DamageScope(this, blast) : default;

    internal Blast QueueBlast(EntityUid? cause, EntityUid? user = null)
    {
        if (!Enabled)
            return default;

        var shot = cause is { } uid && _flights.TryGetValue(uid, out var flight) ? flight.Shot : _beam.Shot;
        return shot.Id != 0
            ? new Blast(_trace.NewLink(), shot.Id, shot.Actor, shot.Gun)
            : new Blast(_trace.NewLink(), _damageSource.Id, user ?? _damageSource.Actor, _damageSource.Weapon);
    }

    internal void MergeBlast(in Blast combined, EntityUid? cause, EntityUid? user, EntityCoordinates position, float intensity)
    {
        if (combined.Id == 0 || !Enabled)
            return;

        var part = QueueBlast(cause, user);
        _trace.Record(TraceKind.Action, part.Actor, cause, source: part.Weapon, detail: "объединён со взрывом",
            value: intensity, link: combined.Id, from: MapPosition(position), related: part.Parent);
    }

    internal void Detonated(in Blast blast, EntityUid? cause, MapCoordinates epicenter, string type, float intensity)
    {
        if (blast.Id != 0)
            _trace.Record(TraceKind.Explosion, blast.Actor, cause, source: blast.Weapon, detail: type,
                value: intensity, link: blast.Id, from: epicenter, related: blast.Parent);
    }

    internal void BlastEffect(in Blast blast, EntityUid? cause, EntityUid target, MapCoordinates epicenter,
        float amount, string effect)
    {
        if (blast.Id == 0)
            return;

        _trace.Record(TraceKind.BlastHit, blast.Actor, cause, target, blast.Weapon, effect, value: amount,
            link: blast.Id, from: epicenter, related: blast.Parent,
            to: TryComp(target, out TransformComponent? xform) ? _transform.GetMapCoordinates(xform) : null);
    }
}
