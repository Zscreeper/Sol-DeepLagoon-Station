using Content.Server.NPC.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Timing;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Handles NPC which become aggressive after being attacked.
/// </summary>
public sealed partial class NPCRetaliationSystem : EntitySystem
{
    [Dependency] private NpcFactionSystem _npcFaction = default!;
    [Dependency] private IGameTiming _timing = default!;
    private TimeSpan _nextPausedCleanup;

    /// <inheritdoc />
    public override void Initialize()
    {
        SubscribeLocalEvent<NPCRetaliationComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<NPCRetaliationComponent, DisarmedEvent>(OnDisarmed);
    }

    private void OnDamageChanged(Entity<NPCRetaliationComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased)
            return;

        if (args.Origin is not {} origin)
            return;

        TryRetaliate(ent, origin);
    }

    private void OnDisarmed(Entity<NPCRetaliationComponent> ent, ref DisarmedEvent args)
    {
        TryRetaliate(ent, args.Source);
    }

    public bool TryRetaliate(Entity<NPCRetaliationComponent> ent, EntityUid target)
    {
        target = _npcFaction.GetFactionTarget(target);

        // don't retaliate against inanimate objects.
        if (!HasComp<MobStateComponent>(target))
            return false;

        // don't retaliate against the same faction
        if (!ent.Comp.RetaliateFriendlies && _npcFaction.IsEntityFriendly(ent.Owner, target))
            return false;

        _npcFaction.AggroEntity(ent.Owner, target);
        if (ent.Comp.AttackMemoryLength is {} memoryLength)
            ent.Comp.AttackMemories[target] = _timing.CurTime + memoryLength;

        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<NPCRetaliationComponent>();
        while (query.MoveNext(out var uid, out var retaliationComponent))
            CleanupExpiredMemories(uid, retaliationComponent);

        // Paused surfaces do not run the regular NPC update, but their old attacker
        // references must not prevent a closed planet snapshot. These deadlines already
        // use global CurTime, so the same entries would expire on the first resumed tick.
        if (_timing.RealTime < _nextPausedCleanup)
            return;
        _nextPausedCleanup = _timing.RealTime + TimeSpan.FromSeconds(1);
        var paused = AllEntityQuery<NPCRetaliationComponent, MetaDataComponent>();
        while (paused.MoveNext(out var uid, out var retaliationComponent, out var metadata))
        {
            if (metadata.EntityPaused && metadata.EntityLifeStage < EntityLifeStage.Terminating)
                CleanupExpiredMemories(uid, retaliationComponent);
        }
    }

    private void CleanupExpiredMemories(EntityUid uid, NPCRetaliationComponent component)
    {
        var changed = false;
        foreach (var entity in new ValueList<EntityUid>(component.AttackMemories.Keys))
        {
            if (!TerminatingOrDeleted(entity) && _timing.CurTime < component.AttackMemories[entity])
                continue;

            _npcFaction.DeAggroEntity(uid, entity);
            component.AttackMemories.Remove(entity);
            changed = true;
        }
        // Snapshot validation observes metadata ticks, including changes to server-only components.
        if (changed) EntityManager.DirtyEntity(uid);
    }
}
