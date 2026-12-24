using Content.Server.Destructible;
using Content.Server.Popups;
using Content.Shared.Climbing.Systems;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.IdentityManagement;

namespace Content.Server._DeepLagoon.Climbing;

public sealed class TableOverloadSystem : EntitySystem
{
    [Dependency] private DestructibleSystem _destructible = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private PopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<DestructibleComponent, TableOverloadEvent>(OnOverload);
    }

    private void OnOverload(Entity<DestructibleComponent> ent, ref TableOverloadEvent args)
    {
        var threshold = _destructible.DestroyedAt(ent, ent.Comp);
        if (threshold == FixedPoint2.MaxValue || !TryComp<DamageableComponent>(ent, out var damageable))
            return;

        // Trigger the material's own break sound, debris and deconstruction rules.
        var damage = new DamageSpecifier();
        damage.DamageDict["Blunt"] = FixedPoint2.Max(FixedPoint2.New(1), threshold - damageable.TotalDamage);
        _damage.TryChangeDamage(ent, damage, ignoreResistances: true, ignoreGlobalModifiers: true, origin: args.Climber);
        args.Broken = EntityManager.IsQueuedForDeletion(ent) || damageable.TotalDamage >= threshold;
        if (args.Broken)
            _popup.PopupEntity(Loc.GetString("dl-table-overload",
                ("user", Identity.Entity(args.Climber, EntityManager))), args.Climber);
    }
}
