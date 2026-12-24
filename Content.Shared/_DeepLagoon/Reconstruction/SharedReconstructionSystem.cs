using Robust.Shared.Map;

namespace Content.Shared._DeepLagoon.Reconstruction;

// Append only. Values are persisted in the archive and on the wire.
public enum TraceKind : byte
{
    Spawn, End, Grid, Floor, Door, Move, Attach, Detach, Gap, Resume, Log,
    Insert, Remove, Pickup, Drop, Stack, Split, Merge, Craft, Consume, Store, Restore, Origin, Ammo, Transfer, Alias,
    ShotAttempt, ShotDenied, Shot, Projectile, Ray, Turn, Impact, Reflect, Pierce, Damage, ShotEnd, Explosion, BlastHit,
    Open, Close, Action, Refusal, Order, Payment, Dispense, Refund, Chat, Document, Announcement, Market,
    Relocate, Checkpoint, GridCell, Flag, FlightSegment
}

public enum TraceShape : byte { Unknown, Person, Ghost, Body, Npc, Item, Grid, Wall, Window, Door, Equipment, Floor, Obstacle }

/// <summary>Local sink. Client predictions never emit authoritative observations.</summary>
public abstract class SharedReconstructionSystem : EntitySystem
{
    public virtual bool Enabled => false;
    public virtual long NewLink() => 0;
    public virtual void Observe(EntityUid uid) { }
    public virtual void Record(TraceKind kind, EntityUid? actor = null, EntityUid? subject = null, EntityUid? target = null,
        EntityUid? source = null, string? detail = null, int count = 0, float value = 0, long link = 0,
        MapCoordinates? from = null, MapCoordinates? to = null, long related = 0, Guid? user = null)
    { }
}
