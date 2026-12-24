using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server.Destructible;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Damage;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Cleanup;

public sealed partial class AgeCleanupSystem
{
    public long DroneCombatHits { get; private set; }
    public long DroneCombatExtensions { get; private set; }

    private void InitializeDroneCombat()
    {
        // A projectile impact counts even when armour absorbs all damage.
        // ProjectileHitEvent fires after reflection, never for a shot into empty space.
        SubscribeLocalEvent<PhysicsComponent, ProjectileHitEvent>(OnDroneProjectileHit);
        SubscribeLocalEvent<DamageableComponent, DamageChangedEvent>(OnDroneDamage,
            before: [typeof(DestructibleSystem)]);
    }

    private void OnDroneProjectileHit(Entity<PhysicsComponent> ent, ref ProjectileHitEvent args)
    {
        if (!TryComp<ProjectileComponent>(ent.Owner, out var projectile)) return;
        RecordDroneHit(args.Shooter ?? projectile.Shooter, projectile.Weapon, args.Target);
    }

    private void OnDroneDamage(EntityUid uid, DamageableComponent damageable, DamageChangedEvent args)
    {
        // Hitscan guns pass the gun as Origin, melee passes the user. A direct
        // projectile already reported its contact before damage was distributed.
        if (!args.DamageIncreased || args.Origin is not { } attacker ||
            HasComp<ProjectileComponent>(args.Tool) && args.OriginFlag != DamageableSystem.DamageOriginFlag.Explosion)
            return;
        RecordDroneHit(attacker, args.Tool, uid);
    }

    private readonly record struct CombatSide(EntityUid? Drone, bool Player);

    private CombatSide Combatant(EntityUid? entity)
    {
        if (entity is not { } uid || !TryComp(uid, out TransformComponent? x))
            return default;

        // Resolve held guns and body parts before looking at their floor.
        // A boarder firing from the wreck is still a player.
        var grid = x.GridUid;
        for (var depth = 0; depth < 16 && uid != grid && uid != x.MapUid; depth++)
        {
            if (HasComp<ActorComponent>(uid) || TryComp<MindContainerComponent>(uid, out var mind) && mind.HasMind)
                return new(null, true);
            if (HasComp<MobStateComponent>(uid)) return default;
            uid = x.ParentUid;
            if (!TryComp(uid, out x)) return default;
        }
        if (grid is not { } hull) return default;
        if (HasComp<NpcDroneCleanupComponent>(hull)) return new(hull, false);
        return new(null, HasComp<ShipOwnershipComponent>(hull) ||
            TryComp<ParkingShuttleComponent>(hull, out var ship) && !ship.Parked && ship.OwnerAccount != Guid.Empty ||
            TryComp<RecoveryShipOwnerComponent>(hull, out var owner) && owner.User != Guid.Empty);
    }

    private void RecordDroneHit(EntityUid? shooter, EntityUid? weapon, EntityUid target)
    {
        if (!SalvageEnabled || _tracked.Count == 0) return;
        var source = Combatant(shooter);
        if (source == default && weapon != shooter)
            source = Combatant(weapon);
        if (source == default) return;
        var victim = Combatant(target);
        var grid = source.Player ? victim.Drone : victim.Player ? source.Drone : null;
        if (grid is not { } drone || !TryComp<AgeCleanupComponent>(drone, out var age) ||
            !IsDroneTimer(age.Kind) || MetaData(drone).EntityPaused)
            return;
        DroneCombatHits++;
        if (ExtendDroneDeadline(age)) DroneCombatExtensions++;
    }
}
