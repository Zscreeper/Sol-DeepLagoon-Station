using System.Linq;
using Content.Shared._Shitmed.CCVar;
using Content.Shared._Shitmed.DoAfter;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Weapons.Melee.Events;
using Content.Shared._Shitmed.Weapons.Ranged.Events;
using Content.Shared.Body.Part;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Gibbing.Events;
using Robust.Shared.Audio;
using Robust.Shared.Containers;

namespace Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;

public sealed partial class WoundSystem
{
    private const string WoundContainerId = "Wounds";
    private const string BoneContainerId = "Bone";

    // Scoped to the synchronous wound application, never stored on the patient.
    // Existing wounds can still be healed and can suffer later physical trauma.
    private EntityUid? _nonImpactWoundTarget;
    private (EntityUid Part, DamageChangedEvent Event, bool OriginalPart)? _activeWoundHit;

    public FixedPoint2 ApplyEyeWoundArmor(EntityUid body, EntityUid part, string damageType, FixedPoint2 severity)
    {
        if (_activeWoundHit is not { } hit || hit.Part != part || hit.Event.IgnoreResistances)
            return severity;

        return EntityManager.System<Content.Shared.Armor.SharedArmorSystem>()
            .ApplyEyeOnlyArmor(body, damageType, severity, hit.Event.ArmorPenetration, hit.Event.Tool);
    }

    public bool IsApplyingNonImpactWoundDamage(EntityUid woundable)
        => _nonImpactWoundTarget == woundable;

    public bool IsExplosionWoundDamage(EntityUid woundable, out bool canSever)
    {
        canSever = false;
        if (_activeWoundHit is not { } hit || hit.Part != woundable
            || hit.Event.OriginFlag != DamageableSystem.DamageOriginFlag.Explosion)
            return false;

        canSever = hit.Event.CanSever && hit.OriginalPart;
        return true;
    }

    private void InitWounding()
    {
        SubscribeLocalEvent<WoundableComponent, ComponentInit>(OnWoundableInit);
        SubscribeLocalEvent<WoundableComponent, MapInitEvent>(OnWoundableMapInit);
        SubscribeLocalEvent<WoundableComponent, EntInsertedIntoContainerMessage>(OnWoundableInserted);
        SubscribeLocalEvent<WoundableComponent, EntRemovedFromContainerMessage>(OnWoundableRemoved);
        SubscribeLocalEvent<WoundComponent, EntGotInsertedIntoContainerMessage>(OnWoundInserted);
        SubscribeLocalEvent<WoundComponent, EntGotRemovedFromContainerMessage>(OnWoundRemoved);
        SubscribeLocalEvent<WoundableComponent, AttemptEntityContentsGibEvent>(OnWoundableContentsGibAttempt);
        SubscribeLocalEvent<WoundComponent, WoundSeverityChangedEvent>(OnWoundSeverityChanged);
        SubscribeLocalEvent<WoundComponent, WoundSeverityPointChangedEvent>(OnWoundSeverityPointChanged);
        SubscribeLocalEvent<WoundableComponent, WoundHealAttemptOnWoundableEvent>(HealWoundsOnWoundableAttempt);
        SubscribeLocalEvent<WoundableComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<WoundableComponent, GetDoAfterDelayMultiplierEvent>(OnGetDoAfterDelayMultiplier);
        SubscribeLocalEvent<WoundableComponent, AttemptHandsMeleeEvent>(OnAttemptHandsMelee);
        SubscribeLocalEvent<WoundableComponent, AttemptHandsShootEvent>(OnAttemptHandsShoot);
        SubscribeLocalEvent<TraumaInflicterComponent, TraumaBeingRemovedEvent>(OnTraumaBeingRemoved);
        SubscribeLocalEvent<WoundableComponent, BodyPartAddedEvent>(OnWoundableAttached); // Arcane
    }

    // Arcane-Start
    // A severed part keeps the Severed severity when reattached, which blocks its healing until it is recomputed.
    private void OnWoundableAttached(Entity<WoundableComponent> ent, ref BodyPartAddedEvent args)
    {
        if (ent.Comp.WoundableSeverity == WoundableSeverity.Severed)
            CheckWoundableSeverityThresholds(ent, ent.Comp);

        // Relay attachment to other systems without registering the same component/event pair twice.
        var attached = new DeepLagoonWoundableAttachedEvent();
        RaiseLocalEvent(ent.Owner, ref attached);
    }
    // Arcane-End

    #region Event Handling

    private void OnWoundableInit(EntityUid uid, WoundableComponent comp, ComponentInit args)
    {
        comp.RootWoundable = uid;
        comp.Wounds = _container.EnsureContainer<Container>(uid, WoundContainerId);
        comp.Bone = _container.EnsureContainer<Container>(uid, BoneContainerId);
        comp.SortedThresholds = comp.Thresholds.OrderByDescending(kv => kv.Value).ToArray();
        if (_net.IsServer && comp.AllowWounds && comp.Wounds.ContainedEntities.Count == 0)
            comp.WoundableIntegrity = comp.IntegrityCap;
    }

    private void OnWoundableMapInit(EntityUid uid, WoundableComponent comp, MapInitEvent args)
    {
        if (HasComp<BonelessComponent>(uid))
            return;

        var bone = Spawn(comp.BoneEntity);
        if (!TryComp<BoneComponent>(bone, out var boneComp))
            return;

        _transform.SetParent(bone, uid);
        _container.Insert(bone, comp.Bone);
        boneComp.BoneWoundable = uid;
        Dirty(uid, comp);
    }

    private void OnWoundInserted(EntityUid uid, WoundComponent comp, EntGotInsertedIntoContainerMessage args)
    {
        if (comp.HoldingWoundable == EntityUid.Invalid)
            return;

        var parentWoundable = Comp<WoundableComponent>(comp.HoldingWoundable);

        if (!TryComp<WoundableComponent>(parentWoundable.RootWoundable, out var woundableRoot))
            return;

        var ev = new WoundAddedEvent(comp, parentWoundable, woundableRoot);
        RaiseLocalEvent(uid, ref ev);

        var ev1 = new WoundAddedEvent(comp, parentWoundable, woundableRoot);
        RaiseLocalEvent(comp.HoldingWoundable, ref ev1);
    }

    private void OnWoundRemoved(EntityUid woundEntity, WoundComponent wound, EntGotRemovedFromContainerMessage args)
    {
        // Do not delete a wound just because its container is being synchronized on the client.
        if (_timing.ApplyingState)
            return;

        if (wound.HoldingWoundable == EntityUid.Invalid)
            return;

        if (!TryComp(wound.HoldingWoundable, out WoundableComponent? oldParentWoundable) ||
            !TryComp(oldParentWoundable.RootWoundable, out WoundableComponent? oldWoundableRoot))
            return;

        var oldHoldingWoundable = wound.HoldingWoundable;

        var ev = new WoundRemovedEvent(wound, oldParentWoundable, oldWoundableRoot);
        RaiseLocalEvent(woundEntity, ref ev);

        var ev1 = new WoundRemovedEvent(wound, oldParentWoundable, oldWoundableRoot);
        RaiseLocalEvent(oldHoldingWoundable, ref ev1);

        wound.HoldingWoundable = EntityUid.Invalid;

        PredictedQueueDel(woundEntity);
        if (_net.IsServer && !TerminatingOrDeleted(oldHoldingWoundable))
        {
            UpdateWoundableIntegrity(oldHoldingWoundable, oldParentWoundable);
            CheckWoundableSeverityThresholds(oldHoldingWoundable, oldParentWoundable);
        }
    }

    private void OnWoundableInserted(EntityUid parentEntity, WoundableComponent parentWoundable, EntInsertedIntoContainerMessage args)
    {
        if (!TryComp<WoundableComponent>(args.Entity, out var childWoundable))
            return;

        InternalAddWoundableToParent(parentEntity, args.Entity, parentWoundable, childWoundable);

        if (TryComp<BodyPartComponent>(parentEntity, out var bodyPart)
            && bodyPart.Body is { } body)
            _trauma.UpdateBodyBoneAlert(body);
    }

    private void OnWoundableRemoved(EntityUid parentEntity, WoundableComponent parentWoundable, EntRemovedFromContainerMessage args)
    {
        if (!TryComp<WoundableComponent>(args.Entity, out var childWoundable))
            return;

        InternalRemoveWoundableFromParent(parentEntity, args.Entity, parentWoundable, childWoundable);

        if (TryComp<BodyPartComponent>(parentEntity, out var bodyPart)
            && bodyPart.Body is { } body)
            _trauma.UpdateBodyBoneAlert(body);
    }

    private void OnWoundableContentsGibAttempt(EntityUid uid, WoundableComponent comp, ref AttemptEntityContentsGibEvent args)
    {
        if (args.ExcludedContainers == null)
            args.ExcludedContainers = new List<string> { WoundContainerId, BoneContainerId };
        else
        {
            args.ExcludedContainers.Add(WoundContainerId);
            args.ExcludedContainers.Add(BoneContainerId);
        }
    }

    private void HealWoundsOnWoundableAttempt(Entity<WoundableComponent> woundable, ref WoundHealAttemptOnWoundableEvent args)
    {
        if (woundable.Comp.WoundableSeverity == WoundableSeverity.Severed)
            args.Cancelled = true;
    }

    private void OnWoundSeverityChanged(EntityUid wound, WoundComponent woundComponent, WoundSeverityChangedEvent args)
    {
        // A replicated healed state is not a request to delete the replicated entity.
        if (_timing.ApplyingState)
            return;

        if (args.NewSeverity != WoundSeverity.Healed)
            return;

        RemoveWound(wound, woundComponent);
    }

    private void OnWoundSeverityPointChanged(EntityUid uid, WoundComponent component, WoundSeverityPointChangedEvent args)
    {
        // Only gameplay, not state application, may destroy the woundable.
        if (_timing.ApplyingState)
            return;

        if (TerminatingOrDeleted(uid)
            || TerminatingOrDeleted(component.HoldingWoundable)
            || !TryComp<WoundableComponent>(component.HoldingWoundable, out var woundable)
            || woundable.WoundableSeverity != WoundableSeverity.Mangled
            || !TryComp<BodyPartComponent>(component.HoldingWoundable, out var bodyPart))
            return;

        if (bodyPart.Body is not null)
            return;

        DestroyWoundable(component.HoldingWoundable, component.HoldingWoundable, woundable);
    }

    private void OnDamageChanged(EntityUid uid, WoundableComponent component, DamageChangedEvent args)
    {
        if (!_net.IsServer
            || _timing.ApplyingState
            || args.OriginFlag == DamageableSystem.DamageOriginFlag.SurgicalTissueRepair
            || args.UncappedDamage == null
            || !component.AllowWounds
            || !_timing.IsFirstTimePredicted)
            return;

        TryComp<DamageableComponent>(uid, out var damageable);
        BodyPartComponent? bp = null;
        var needsRedirect = component.RedirectOverflowDamage
            && component.WoundableIntegrity <= 0
            && TryComp(uid, out bp)
            && bp.Body.HasValue;

        foreach (var (damageType, damageValue) in args.UncappedDamage.DamageDict)
        {
            if (damageValue == 0)
                continue;

            if (damageable != null
                    && !damageable.Damage.DamageDict.ContainsKey(damageType))
                continue;

            if (damageValue < 0)
            {
                HealWoundsCore(uid, -damageValue, damageType, out _, component, ignoreBlockers: args.IgnoreBlockers);
            }
            else
            {
                // Preserve treatment of existing wounds and non-organic damage.
                if (component.DamageContainerID?.Id == "OrganicPart"
                    && !_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled))
                    continue;

                if (!IsWoundPrototypeValid(damageType))
                    continue;

                var woundTarget = uid;
                var woundTargetComp = component;

                if (needsRedirect && bp!.Body.HasValue)
                {
                    var redirect = GetDamageRedirectTarget(bp.Body.Value, uid, damageType);
                    if (redirect != null
                        && redirect.Value != uid
                        && TryComp<WoundableComponent>(redirect.Value, out var redirectComp))
                    {
                        woundTarget = redirect.Value;
                        woundTargetComp = redirectComp;
                    }
                }

                var previousNonImpactTarget = _nonImpactWoundTarget;
                var previousHit = _activeWoundHit;
                _activeWoundHit = (woundTarget, args, woundTarget == uid);
                _nonImpactWoundTarget = args.OriginFlag is DamageableSystem.DamageOriginFlag.Chemical or DamageableSystem.DamageOriginFlag.Barotrauma
                    ? woundTarget : null;
                try
                {
                    TryInduceWound(woundTarget,
                        damageType,
                        damageValue *
                        args.UncappedDamage.WoundSeverityMultipliers.GetValueOrDefault(damageType, 1),
                        out _,
                        woundTargetComp);
                }
                finally
                {
                    _nonImpactWoundTarget = previousNonImpactTarget;
                    _activeWoundHit = previousHit;
                }
            }
        }

        UpdateWoundableIntegrity(uid, component);
        CheckWoundableSeverityThresholds(uid, component);
    }

    private void OnGetDoAfterDelayMultiplier(EntityUid uid, WoundableComponent component, ref GetDoAfterDelayMultiplierEvent args)
    {
        if (component.IntegrityCap <= 0)
            return;

        var integrityFraction = (float) (component.WoundableIntegrity / component.IntegrityCap);
        if (integrityFraction > 0.5f)
            return;

        args.Multiplier *= 1f + (0.5f - integrityFraction) * 2f;
    }

    private void OnAttemptHandsMelee(EntityUid uid, WoundableComponent component, ref AttemptHandsMeleeEvent args)
    {
        if (component.WoundableIntegrity > 25
            || args.Handled
            || !TryComp(uid, out BodyPartComponent? bodyPart)
            || bodyPart.Body is not { } body)
            return;

        if (TryFumble("arm-fumble", new SoundPathSpecifier("/Audio/Effects/slip.ogg"), body, 0.20f))
        {
            args.Handled = true;
            args.Cancel();
        }
    }

    private void OnAttemptHandsShoot(EntityUid uid, WoundableComponent component, ref AttemptHandsShootEvent args)
    {
        if (component.WoundableIntegrity > 25
            || args.Handled
            || !TryComp(uid, out BodyPartComponent? bodyPart)
            || bodyPart.Body is not { } body)
            return;

        if (TryFumble("arm-fumble", new SoundPathSpecifier("/Audio/Effects/slip.ogg"), body, 0.20f))
            args.Handled = true;
    }

    private void OnTraumaBeingRemoved(Entity<TraumaInflicterComponent> ent, ref TraumaBeingRemovedEvent args)
    {
        // Do not cascade predicted deletion from a replicated state.
        if (_timing.ApplyingState)
            return;

        if (TryComp<WoundComponent>(ent, out var woundComp))
        {
            if (woundComp.WoundSeverity != WoundSeverity.Healed)
                return;
            RemoveWound(ent);
        }
    }

    #endregion

    public DamageGroupPrototype? GetDamageGroupByType(string id)
    {
        return _damageTypeToGroup.GetValueOrDefault(id);
    }
}
