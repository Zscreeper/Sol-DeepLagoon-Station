// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.FixedPoint;
using Content.Shared._Shitmed.CCVar;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.Medical.Surgery.Wounds;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Pain;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared.Armor;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Inventory;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Goobstation.Common.SecondSkin;

namespace Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;

public partial class TraumaSystem
{
    private const string TraumaContainerId = "Traumas";
    [Dependency] private DeepLagoonNerveEffectsSystem _dlNerveEffects = default!;

    private readonly Dictionary<ProtoId<DamageTypePrototype>, List<WoundSeverityCauseEntry>> _woundSeverityCauses = new();
    private readonly List<WoundSeverityCauseEntry> _anyDamageWoundCauses = new();

    private readonly record struct WoundSeverityCauseEntry(ProtoId<TraumaTypePrototype> Id, TraumaTypePrototype Proto, WoundSeverityCause Cause);

    private void InitProcess()
    {
        SubscribeLocalEvent<TraumaInflicterComponent, ComponentInit>(OnTraumaInflicterInit);
        SubscribeLocalEvent<TraumaComponent, ComponentGetState>(OnComponentGet);
        SubscribeLocalEvent<TraumaComponent, ComponentHandleState>(OnComponentHandleState);
        SubscribeLocalEvent<TraumaInflicterComponent, WoundSeverityPointChangedEvent>(OnWoundSeverityPointChanged);
        SubscribeLocalEvent<WoundableComponent, ApplyTraumaEvent>(OnApplyTrauma);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);

        BuildWoundSeverityCauseIndex();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<TraumaTypePrototype>())
            BuildWoundSeverityCauseIndex();
    }

    private void BuildWoundSeverityCauseIndex()
    {
        _woundSeverityCauses.Clear();
        _anyDamageWoundCauses.Clear();

        foreach (var proto in _prototype.EnumeratePrototypes<TraumaTypePrototype>())
        {
            if (proto.ID == NerveDamage.Id || proto.Causes == null)
                continue;

            foreach (var cause in proto.Causes)
            {
                if (cause is not WoundSeverityCause wsc)
                    continue;

                var entry = new WoundSeverityCauseEntry(proto.ID, proto, wsc);
                if (wsc.DamageTypes == null || wsc.DamageTypes.Count == 0)
                {
                    _anyDamageWoundCauses.Add(entry);
                    continue;
                }

                foreach (var dt in wsc.DamageTypes)
                {
                    if (!_woundSeverityCauses.TryGetValue(dt, out var list))
                        _woundSeverityCauses[dt] = list = new List<WoundSeverityCauseEntry>();

                    list.Add(entry);
                }
            }
        }
    }

    public bool TraumaBlocksHealing(ProtoId<TraumaTypePrototype> traumaType)
    {
        return _prototype.TryIndex(traumaType, out var proto) && proto.BlocksHealing;
    }

    public bool IsTraumaSurgicallyTreatable(ProtoId<TraumaTypePrototype> traumaType)
    {
        return _prototype.TryIndex(traumaType, out var proto) && proto.Treatment is SurgicalTreatment;
    }

    /// <summary>
    /// Collects every surgically-treatable trauma currently on a woundable.
    /// </summary>
    public bool TryGetSurgicallyTreatableTraumas(EntityUid woundable, out List<Entity<TraumaComponent>> traumas, WoundableComponent? woundableComp = null)
    {
        traumas = new List<Entity<TraumaComponent>>();
        if (!Resolve(woundable, ref woundableComp, false))
            return false;

        foreach (var woundEnt in _wound.GetWoundableWounds(woundable, woundableComp))
        {
            if (!TryComp<TraumaInflicterComponent>(woundEnt, out var inflicter))
                continue;

            foreach (var trauma in GetAllWoundTraumas(woundEnt, inflicter))
            {
                if (IsTraumaSurgicallyTreatable(trauma.Comp.TraumaType))
                    traumas.Add(trauma);
            }
        }

        return traumas.Count > 0;
    }

    /// <summary>
    /// Whether a woundable currently carries any trauma that blocks healing.
    /// </summary>
    public bool HasHealingBlockingTrauma(EntityUid woundable, WoundableComponent? woundableComp = null)
    {
        if (!Resolve(woundable, ref woundableComp, false))
            return false;

        foreach (var woundEnt in _wound.GetWoundableWounds(woundable, woundableComp))
        {
            if (!TryComp<TraumaInflicterComponent>(woundEnt, out var inflicter))
                continue;

            foreach (var trauma in GetAllWoundTraumas(woundEnt, inflicter))
            {
                if (!TraumaBlocksHealing(trauma.Comp.TraumaType))
                    continue;

                if (trauma.Comp.TraumaType == BoneDamage
                    && (woundableComp.Bone.ContainedEntities.FirstOrNull() is not { } bone
                        || !TryComp(bone, out BoneComponent? boneComp)
                        || boneComp.BoneSeverity != BoneSeverity.Broken))
                    continue;

                return true;
            }
        }

        return false;
    }

    private void OnTraumaInflicterInit(
        Entity<TraumaInflicterComponent> woundEnt,
        ref ComponentInit args)
    {
        woundEnt.Comp.TraumaContainer = _container.EnsureContainer<Container>(woundEnt, TraumaContainerId);
    }

    private void OnComponentGet(EntityUid uid, TraumaComponent comp, ref ComponentGetState args)
    {
        var state = new TraumaComponentState
        {
            TraumaTarget = GetNetEntity(comp.TraumaTarget),
            HoldingWoundable = GetNetEntity(comp.HoldingWoundable),
            TargetType = comp.TargetType,
            TraumaType = comp.TraumaType,
            TraumaSeverity = comp.TraumaSeverity,
        };

        args.State = state;
    }

    private void OnComponentHandleState(EntityUid uid, TraumaComponent component, ref ComponentHandleState args)
    {
        if (args.Current is not TraumaComponentState state)
            return;

        component.TraumaTarget = GetEntity(state.TraumaTarget);
        component.HoldingWoundable = GetEntity(state.HoldingWoundable);
        component.TargetType = state.TargetType;
        component.TraumaType = state.TraumaType;
        component.TraumaSeverity = state.TraumaSeverity;
    }


    private void OnWoundSeverityPointChanged(
        Entity<TraumaInflicterComponent> woundEnt,
        ref WoundSeverityPointChangedEvent args)
    {
        if (_net.IsClient
            || !_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled)
            || _wound.IsApplyingNonImpactWoundDamage(args.Component.HoldingWoundable)
            || HasComp<GodmodeComponent>(args.Component.HoldingWoundable))
            return;

        // Overflow is only used when we are capping the wound, so we use it over the computed delta
        // which will be useless in this specific scenario.
        var delta = args.Overflow ?? args.NewSeverity - args.OldSeverity;
        // Minor impacts can injure organs. Other trauma types retain their own gates.
        if (delta <= 0 || (delta < 1 && delta < woundEnt.Comp.SeverityThreshold))
            return;

        if (TerminatingOrDeleted(woundEnt.Owner) || EntityManager.IsQueuedForDeletion(woundEnt.Owner)
            || !TryComp<WoundableComponent>(args.Component.HoldingWoundable, out var woundableComp)
            || TerminatingOrDeleted(args.Component.HoldingWoundable)
            || EntityManager.IsQueuedForDeletion(args.Component.HoldingWoundable))
            return;

        if (!_dlNerveEffects.IsOrganicPart(args.Component.HoldingWoundable, woundableComp))
            return;

        var traumasToInduce = RandomTraumaChance(args.Component.HoldingWoundable, woundEnt, delta);
        if (traumasToInduce.Count <= 0)
            return;

        var woundable = args.Component.HoldingWoundable;
        ApplyTraumas((woundable, woundableComp), woundEnt, traumasToInduce, delta);
    }

    private bool IsCurrentTrauma(TraumaComponent trauma)
    {
        if (trauma.TraumaTarget is not { } target || TerminatingOrDeleted(target))
            return false;

        if (trauma.TraumaType == OrganDamage && TryComp<OrganComponent>(target, out var organ))
            return organ.OrganIntegrity < organ.IntegrityCap && organ.Body != null
                && TryComp<BodyPartComponent>(trauma.HoldingWoundable, out var site) && site.Body == organ.Body;

        return trauma.TraumaType != BoneDamage || !TryComp<BoneComponent>(target, out var bone)
            || bone.BoneIntegrity < bone.IntegrityCap;
    }

    public void PruneObsoleteTraumas(EntityUid part)
    {
        foreach (var wound in _wound.GetWoundableWounds(part).ToArray())
            foreach (var trauma in GetAllWoundTraumas(wound).ToArray())
                if (!IsCurrentTrauma(trauma.Comp))
                    RemoveTrauma(trauma);
    }

    private FixedPoint2? GetTraumaHealFloor(Entity<TraumaComponent> trauma)
    {
        if (trauma.Comp.TraumaTarget is not { } target)
            return null;

        if (TryComp<BoneComponent>(target, out var bone))
            return bone.HealSeverityFloor.GetValueOrDefault(bone.BoneSeverity);

        if (TryComp<OrganComponent>(target, out var organ))
            return organ.HealSeverityFloor.GetValueOrDefault(organ.OrganSeverity);

        return null;
    }

    #region Public API

    public IEnumerable<Entity<TraumaComponent>> GetAllWoundTraumas(
        EntityUid woundInflicter,
        TraumaInflicterComponent? component = null)
    {
        if (!Resolve(woundInflicter, ref component, false))
            yield break;

        foreach (var trauma in component.TraumaContainer.ContainedEntities)
        {
            if (!TerminatingOrDeleted(trauma) && (!_net.IsServer || !EntityManager.IsQueuedForDeletion(trauma))
                && TryComp<TraumaComponent>(trauma, out var traumaComp))
                yield return (trauma, traumaComp);
        }
    }

    public bool HasAssociatedTrauma(
        EntityUid woundable,
        EntityUid woundInflicter,
        WoundableComponent? woundableComp = null,
        ProtoId<TraumaTypePrototype>? traumaType = null,
        TraumaInflicterComponent? component = null,
        bool showAll = true)
    {
        if (!Resolve(woundInflicter, ref component, false)
            || !Resolve(woundable, ref woundableComp, false))
            return false;

        foreach (var trauma in GetAllWoundTraumas(woundInflicter, component))
        {
            if (!IsCurrentTrauma(trauma.Comp))
                continue;

            if (trauma.Comp.TraumaType != traumaType && traumaType != null)
                continue;

            if (!showAll)
            {
                // TODO: Fill this with other blocking traumas.
                if (trauma.Comp.TraumaType == BoneDamage
                    && (woundableComp.Bone.ContainedEntities.FirstOrNull() is not { } bone
                    || !TryComp(bone, out BoneComponent? boneComp)
                    || boneComp.BoneSeverity != BoneSeverity.Broken))
                    continue;
            }

            return true;
        }

        return false;
    }

    public bool TryGetAssociatedTrauma(
        EntityUid woundInflicter,
        [NotNullWhen(true)] out List<Entity<TraumaComponent>>? traumas,
        ProtoId<TraumaTypePrototype>? traumaType = null,
        TraumaInflicterComponent? component = null)
    {
        traumas = null;
        if (!Resolve(woundInflicter, ref component, false))
            return false;

        traumas = new List<Entity<TraumaComponent>>();
        foreach (var trauma in GetAllWoundTraumas(woundInflicter, component))
        {
            if (!IsCurrentTrauma(trauma.Comp))
                continue;

            if (trauma.Comp.TraumaType != traumaType && traumaType != null)
                continue;

            traumas.Add(trauma);
        }

        return true;
    }

    public bool HasWoundableTrauma(
        EntityUid woundable,
        ProtoId<TraumaTypePrototype>? traumaType = null,
        WoundableComponent? woundableComp = null,
        bool showAll = true) // Used to skip certain non-lethal traumas like minor bone fractures.
    {
        if (!Resolve(woundable, ref woundableComp, false))
            return false;

        foreach (var woundEnt in _wound.GetWoundableWounds(woundable, woundableComp))
        {
            if (!TryComp<TraumaInflicterComponent>(woundEnt, out var inflicterComp))
                continue;

            if (HasAssociatedTrauma(woundable, woundEnt, woundableComp, traumaType, inflicterComp, showAll))
                return true;
        }

        return false;
    }

    public bool TryGetWoundableTrauma(
        EntityUid woundable,
        [NotNullWhen(true)] out List<Entity<TraumaComponent>>? traumas,
        ProtoId<TraumaTypePrototype>? traumaType = null,
        WoundableComponent? woundableComp = null)
    {
        traumas = null;
        if (!Resolve(woundable, ref woundableComp, false))
            return false;

        traumas = new List<Entity<TraumaComponent>>();
        foreach (var woundEnt in _wound.GetWoundableWounds(woundable, woundableComp))
        {
            if (!TryComp<TraumaInflicterComponent>(woundEnt, out var inflicterComp))
                continue;

            if (TryGetAssociatedTrauma(woundEnt, out var traumasFound, traumaType, inflicterComp))
                traumas.AddRange(traumasFound);
        }

        return traumas.Count > 0;
    }

    public bool HasBodyTrauma(
        EntityUid body,
        ProtoId<TraumaTypePrototype>? traumaType = null,
        BodyComponent? bodyComp = null)
    {
        return Resolve(body, ref bodyComp, false) && _body.GetBodyChildren(body, bodyComp).Any(bodyPart => HasWoundableTrauma(bodyPart.Id, traumaType));
    }

    public bool TryGetBodyTraumas(
        EntityUid body,
        [NotNullWhen(true)] out List<Entity<TraumaComponent>>? traumas,
        ProtoId<TraumaTypePrototype>? traumaType = null,
        BodyComponent? bodyComp = null)
    {
        traumas = null;
        if (!Resolve(body, ref bodyComp, false))
            return false;

        traumas = new List<Entity<TraumaComponent>>();
        foreach (var bodyPart in _body.GetBodyChildren(body, bodyComp))
        {
            if (TryGetWoundableTrauma(bodyPart.Id, out var traumasFound, traumaType))
                traumas.AddRange(traumasFound);
        }

        return traumas.Count > 0;
    }

    public List<ProtoId<TraumaTypePrototype>> RandomTraumaChance(
        EntityUid target,
        Entity<TraumaInflicterComponent> woundInflicter,
        FixedPoint2 severity,
        WoundableComponent? woundable = null)
    {
        var traumaList = new List<ProtoId<TraumaTypePrototype>>();
        if (!Resolve(target, ref woundable, false)
            || !TryComp<WoundComponent>(woundInflicter, out var wound))
            return traumaList;

        var partType = CompOrNull<BodyPartComponent>(target)?.PartType ?? BodyPartType.Other;

        foreach (var entry in _anyDamageWoundCauses)
            TryRollWoundTrauma(entry, target, woundable, woundInflicter, severity, partType, traumaList);

        if (_woundSeverityCauses.TryGetValue(wound.DamageType, out var eligible))
            foreach (var entry in eligible)
                TryRollWoundTrauma(entry, target, woundable, woundInflicter, severity, partType, traumaList);

        traumaList.RemoveAll(trauma => trauma == NerveDamage);
        return traumaList;
    }

    private void TryRollWoundTrauma(
        WoundSeverityCauseEntry entry,
        EntityUid target,
        WoundableComponent woundable,
        Entity<TraumaInflicterComponent> woundInflicter,
        FixedPoint2 severity,
        BodyPartType partType,
        List<ProtoId<TraumaTypePrototype>> traumaList)
    {
        if (!entry.Cause.PartAllowed(partType))
            return;

        var damageType = Comp<WoundComponent>(woundInflicter).DamageType;
        // Poison and radiation have dedicated, low-dose organ exposure effects.
        // Do not additionally roll a large random organ injury from the same wound.
        if (entry.Id == OrganDamage && (damageType == "Poison" || damageType == "Radiation"))
            return;

        var piercing = damageType == "Piercing";
        var blunt = damageType == "Blunt";
        var vessel = entry.Id.Id == "VeinsDamage";
        var slash = damageType == "Slash";
        var lowOrgan = entry.Id == OrganDamage && (piercing || blunt || slash);
        var lowVessel = vessel && (piercing || blunt);

        // DeepLagoon: small penetrating wounds and meaningful impacts can injure bone.
        // Retain the original high-energy chance, and roll only once per wound event.
        // Slash rarely causes a full fracture. Do not route cuts through the much
        // higher blunt/piercing bone-injury chance.
        if (entry.Id == BoneDamage && slash)
        {
            if (severity < 1 || woundable.Bone == null
                || woundable.Bone.ContainedEntities.FirstOrNull() is not { } cutBone
                || !TryComp<BoneComponent>(cutBone, out var cutBoneComp)
                || cutBoneComp.BoneSeverity == BoneSeverity.Broken
                || !TryComp<BodyPartComponent>(target, out var cutPart)
                || cutPart.Body is not { } cutBody)
                return;

            var deduction = GetTraumaChanceDeduction(woundInflicter, cutBody,
                (target, woundable), Comp<WoundComponent>(woundInflicter).WoundSeverityPoint,
                entry.Id, partType);
            var cutChance = Math.Clamp(0.0005f + (float) severity * 0.0001f, 0f, 0.005f)
                * (1f - Math.Clamp((float) deduction, 0f, 0.95f));
            if (HasComp<DeepLagoonReinforcedBonesComponent>(cutBody))
                cutChance *= 0.75f;
            if (_random.Prob(cutChance * 0.75f))
                traumaList.Add(entry.Id);
            return;
        }

        if (entry.Id == BoneDamage && (piercing || blunt))
        {
            if (severity < (piercing ? 5 : 8) || woundable.Bone == null
                || woundable.Bone.ContainedEntities.Count == 0
                || !TryComp<BodyPartComponent>(target, out var bonePart)
                || bonePart.Body is not { } boneBody)
                return;

            var amount = (float) severity;
            var baseBoneChance = piercing
                ? Math.Clamp(0.22f + amount * 0.025f, 0f, 0.85f)
                : Math.Clamp(0.15f + amount * 0.025f, 0f, 0.90f);
            var deduction = GetTraumaChanceDeduction(woundInflicter, boneBody,
                (target, woundable), Comp<WoundComponent>(woundInflicter).WoundSeverityPoint,
                entry.Id, partType);
            var protection = 1f - Math.Clamp((float) deduction, 0f, 0.95f);
            var boneChance = baseBoneChance * protection;
            if (severity >= entry.Proto.SeverityGate && severity >= woundInflicter.Comp.SeverityThreshold)
            {
                var original = (float) GetWoundTraumaChance(entry, (target, woundable), woundInflicter, severity);
                if (original > 0f)
                    boneChance = MathF.Max(boneChance, original + 0.10f * protection);
            }

            if (HasComp<DeepLagoonReinforcedBonesComponent>(boneBody))
                boneChance *= 0.75f;
            if (_random.Prob(Math.Clamp(boneChance, 0f, 0.98f) * 0.75f))
                traumaList.Add(entry.Id);
            return;
        }

        if (lowOrgan)
        {
            if (severity < 1 || !TryComp<BodyPartComponent>(target, out var part)
                || part.Body is not { } body || part.Organs.Count == 0)
                return;

            // Cuts can reach organs, but are much less likely to do so than penetrating hits or impacts.
            // Use the actual wound delta rather than accumulated wound severity.
            var amount = (float) severity;
            var baseChance = piercing
                ? Math.Clamp(0.72f + amount * 0.035f, 0.72f, 0.98f)
                : slash
                    ? Math.Clamp(0.08f + amount * 0.009f, 0.08f, 0.30f)
                    : Math.Clamp(0.27f + amount * 0.022f, 0.27f, 0.75f);
            var deduction = GetTraumaChanceDeduction(woundInflicter, body, (target, woundable),
                Comp<WoundComponent>(woundInflicter).WoundSeverityPoint, entry.Id, partType);
            // Armor lowers risk for actual penetrating damage but does not make organs
            // immune. The normal wound and Godmode checks still apply.
            var organChance = FixedPoint2.New(Math.Clamp(baseChance *
                (1f - Math.Clamp((float) deduction, 0f, 0.9f)), 0.02f, 0.98f));
            if (organChance > 0 && _random.Prob((float) organChance))
                traumaList.Add(entry.Id);
            return;
        }
        else if (lowVessel)
        {
            if (severity < (piercing ? 4 : 6))
                return;
        }
        else if (severity < entry.Proto.SeverityGate || severity < woundInflicter.Comp.SeverityThreshold)
            return;

        // No stacking of persistent vessel injuries on one body part.
        if (vessel && HasWoundableTrauma(target, entry.Id, woundable))
            return;

        var chance = GetWoundTraumaChance(entry, (target, woundable), woundInflicter, severity);
        var blastDismemberment = false;
        if (entry.Id == Dismemberment)
        {
            blastDismemberment = _wound.IsExplosionWoundDamage(target, out var canSever);
            if (blastDismemberment && (!canSever || !TryComp<BodyPartComponent>(target, out var blastPart)
                || blastPart.Body == null || !blastPart.CanSever
                || HasComp<Content.Shared._Shitmed.Medical.Surgery.Steps.Parts.BodyPartReattachedComponent>(target)))
                return;
            // Keep the existing mangled-part requirement and make the final traumatic
            // detachment progressively less likely for larger parts.
            var minimumImpact = partType switch
            {
                BodyPartType.Hand or BodyPartType.Foot => 25,
                BodyPartType.Arm or BodyPartType.Leg => 32,
                BodyPartType.Head => 60,
                _ => 25,
            };
            if (severity < minimumImpact)
                return;

            chance *= partType switch
            {
                BodyPartType.Hand or BodyPartType.Foot => 0.30f,
                BodyPartType.Arm or BodyPartType.Leg => 0.20f,
                BodyPartType.Head => 0.05f,
                _ => 0.30f,
            };
        }
        if (TryComp<BodyPartComponent>(target, out var reinforcedPart) && reinforcedPart.Body is { } reinforcedBody)
        {
            if (entry.Id == BoneDamage && HasComp<DeepLagoonReinforcedBonesComponent>(reinforcedBody))
                chance *= 0.75f;
            if (entry.Id == Dismemberment && HasComp<DeepLagoonReinforcedLigamentsComponent>(reinforcedBody))
                chance *= 0.70f;
        }
        // Preserve the existing vessel balance before scaling the final roll.
        if (vessel)
            chance = FixedPoint2.Clamp(chance, 0, 1) * 0.70f;

        var finalChance = (float) FixedPoint2.Clamp(chance, 0, 1);
        finalChance *= vessel ? 0.90f : entry.Id == BoneDamage ? 0.75f : 1f;
        if (blastDismemberment)
            finalChance = MathF.Min(1f, finalChance * 1.10f);
        if (finalChance > 0f && _random.Prob(finalChance))
            traumaList.Add(entry.Id);
    }

    /// <summary>
    /// Runs the cause's <see cref="TraumaChance"/> provider (or the prototype BaseChance fallback),
    /// then applies the generic armour/weapon deduction wrapper.
    /// </summary>
    private FixedPoint2 GetWoundTraumaChance(
        WoundSeverityCauseEntry entry,
        Entity<WoundableComponent> target,
        Entity<TraumaInflicterComponent> woundInflicter,
        FixedPoint2 severity)
    {
        if (entry.Cause.Chance is not { } provider)
            return entry.Proto.BaseChance;

        var bodyPart = Comp<BodyPartComponent>(target);
        if (bodyPart.Body is not { } body)
            return FixedPoint2.Zero;

        var args = new TraumaChanceArgs(EntityManager, target, woundInflicter, severity, bodyPart, body);

        if (provider.Calculate(in args) is not { } baseChance)
            return FixedPoint2.Zero;

        var deduction = GetTraumaChanceDeduction(
            woundInflicter,
            body,
            target,
            Comp<WoundComponent>(woundInflicter).WoundSeverityPoint,
            entry.Id,
            bodyPart.PartType);

        if (deduction == 1)
            return FixedPoint2.Zero;

        return FixedPoint2.Clamp(
            baseChance - deduction + woundInflicter.Comp.TraumasChances.GetValueOrDefault(entry.Id),
            0,
            1);
    }

    public FixedPoint2 GetArmourChanceDeduction(EntityUid body, Entity<TraumaInflicterComponent> inflicter, ProtoId<TraumaTypePrototype> traumaType, BodyPartType coverage)
    {
        var deduction = FixedPoint2.Zero;

        var ev = new GetSecondSkinDeductionEvent((int) coverage, traumaType);
        RaiseLocalEvent(body, ref ev);
        deduction += ev.Deduction;

        foreach (var ent in _inventory.GetHandOrInventoryEntities(body, SlotFlags.WITHOUT_POCKET))
        {
            if (!TryComp<ArmorComponent>(ent, out var armour)
                || !armour.TraumaDeductions.TryGetValue(traumaType, out var traumaDeduction))
                continue;

            if (!inflicter.Comp.AllowArmourDeduction.Contains(traumaType) && traumaDeduction >= 0)
                continue;

            if (armour.ArmorCoverage.Contains(coverage))
                deduction += traumaDeduction;
        }

        return deduction;
    }

    public FixedPoint2 GetTraumaChanceDeduction(
        Entity<TraumaInflicterComponent> inflicter,
        EntityUid body,
        Entity<WoundableComponent> traumaTarget,
        FixedPoint2 severity,
        ProtoId<TraumaTypePrototype> traumaType,
        BodyPartType coverage)
    {
        var deduction = traumaTarget.Comp.TraumaDeductions.GetValueOrDefault(traumaType, FixedPoint2.Zero);
        deduction += GetArmourChanceDeduction(body, inflicter, traumaType, coverage);

        var traumaDeductionEvent = new TraumaChanceDeductionEvent(severity, traumaType, 0);
        RaiseLocalEvent(traumaTarget, ref traumaDeductionEvent);

        deduction += traumaDeductionEvent.ChanceDeduction;

        return deduction;
    }

    public void ApplyMangledTraumas(EntityUid woundable,
        EntityUid wound,
        FixedPoint2 severity,
        WoundableComponent? woundableComp = null,
        TraumaInflicterComponent? inflicterComponent = null)
    {
        if (!_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled)
            || !Resolve(wound, ref inflicterComponent, false)
            || !Resolve(woundable, ref woundableComp, false)
            || inflicterComponent.MangledMultipliers == null)
            return;

        var traumasToInduce = new List<ProtoId<TraumaTypePrototype>>();
        foreach (var traumaType in inflicterComponent.MangledMultipliers.Keys)
        {
            if (!_prototype.TryIndex(traumaType, out var proto))
                continue;

            // Mangling alone must not guarantee limb detachment. The normal
            // trauma roll and direct severing checks handle dismemberment.
            if (traumaType == Dismemberment
                && TryComp<BodyPartComponent>(woundable, out var limb)
                && limb.PartType is (BodyPartType.Hand or BodyPartType.Foot or BodyPartType.Arm or BodyPartType.Leg))
                continue;

            // TODO: NUKE OLD CHANCE HANDLERS AND MAKE ALL DAMAGES INTO TRAUMAS
            if (proto.Target == TraumaTarget.Bone
                && (woundableComp.Bone.ContainedEntities.FirstOrNull() is not { } bone
                    || !HasComp<BoneComponent>(bone)))
                continue;

            traumasToInduce.Add(traumaType);
        }

        ApplyTraumas((woundable, woundableComp), (wound, inflicterComponent), traumasToInduce, severity);
    }

    #endregion

    #region Trauma Application

    public EntityUid AddTrauma(
        EntityUid target,
        Entity<WoundableComponent> holdingWoundable,
        Entity<TraumaInflicterComponent> inflicter,
        ProtoId<TraumaTypePrototype> traumaType,
        FixedPoint2 severity,
        (BodyPartType, BodyPartSymmetry)? targetType = null)
    {
        if (traumaType == NerveDamage || TerminatingOrDeleted(inflicter))
            return EntityUid.Invalid;

        foreach (var trauma in inflicter.Comp.TraumaContainer.ContainedEntities)
        {
            var containedTraumaComp = Comp<TraumaComponent>(trauma);
            if (containedTraumaComp.TraumaType != traumaType
                || containedTraumaComp.TraumaTarget != target)
                continue;
            // Check for TraumaTarget isn't really necessary..
            // Right now wounds on a specified woundable can't wound other woundables, but in case IF something happens or IF someone decides to do that

            //  Allows us to create multiple dismemberment traumas on the same body part.
            if (targetType.HasValue
                && targetType.Value != containedTraumaComp.TargetType)
                continue;

            containedTraumaComp.TraumaSeverity = severity;
            Dirty(trauma, containedTraumaComp);
            return trauma;
        }

        var entityProto = inflicter.Comp.TraumaPrototypes.TryGetValue(traumaType, out var overrideProto)
            ? overrideProto
            : _prototype.Index(traumaType).TraumaEntity;
        var traumaEnt = Spawn(entityProto);
        var traumaComp = EnsureComp<TraumaComponent>(traumaEnt);

        traumaComp.TraumaSeverity = severity;

        traumaComp.TraumaTarget = target;

        if (targetType.HasValue)
            traumaComp.TargetType = targetType.Value;

        traumaComp.HoldingWoundable = holdingWoundable;

        _container.Insert(traumaEnt, inflicter.Comp.TraumaContainer);

        var evTrauma = new TraumaInducedEvent((traumaEnt, traumaComp), target, severity, traumaType);
        RaiseLocalEvent(traumaEnt, ref evTrauma);

        // Raise the event on the woundable
        var ev = new TraumaInducedEvent((traumaEnt, traumaComp), target, severity, traumaType);
        RaiseLocalEvent(holdingWoundable, ref ev);

        // Raise the event on the inflicter (wound)
        var ev1 = new TraumaInducedEvent((traumaEnt, traumaComp), target, severity, traumaType);
        RaiseLocalEvent(inflicter, ref ev1);

        Dirty(traumaEnt, traumaComp);
        return traumaEnt;
    }

    public void RemoveTrauma(
        Entity<TraumaComponent> trauma)
    {
        if (!_container.TryGetContainingContainer((trauma.Owner, Transform(trauma.Owner), MetaData(trauma.Owner)), out var traumaContainer))
            return;

        if (!TryComp<TraumaInflicterComponent>(traumaContainer.Owner, out var traumaInflicter))
            return;

        RemoveTrauma(trauma, (traumaContainer.Owner, traumaInflicter));
    }

    public void RemoveTrauma(
        Entity<TraumaComponent> trauma,
        Entity<TraumaInflicterComponent> inflicterWound)
    {
        _container.Remove(trauma.Owner, inflicterWound.Comp.TraumaContainer, reparent: false, force: true);

        if (trauma.Comp.TraumaTarget != null)
        {
            var evTrauma = new TraumaBeingRemovedEvent(trauma, trauma.Comp.TraumaTarget.Value, trauma.Comp.TraumaSeverity, trauma.Comp.TraumaType);
            RaiseLocalEvent(trauma.Owner, ref evTrauma);

            var ev = new TraumaBeingRemovedEvent(trauma, trauma.Comp.TraumaTarget.Value, trauma.Comp.TraumaSeverity, trauma.Comp.TraumaType);
            RaiseLocalEvent(inflicterWound, ref ev);

            if (trauma.Comp.HoldingWoundable != null)
            {
                var ev1 = new TraumaBeingRemovedEvent(trauma, trauma.Comp.TraumaTarget.Value, trauma.Comp.TraumaSeverity, trauma.Comp.TraumaType);
                RaiseLocalEvent(trauma.Comp.HoldingWoundable.Value, ref ev1);
            }
        }

        if (_net.IsServer)
        {
            if (trauma.Comp.TraumaType == NerveDamage && trauma.Comp.HoldingWoundable is { } part
                && !TerminatingOrDeleted(part) && !HasWoundableTrauma(part, NerveDamage))
            {
                _pain.TryRemovePainFeelsModifier(part, DeepLagoonNerveEffectsSystem.InjuryModifier, part);
                _dlNerveEffects.TrackPart(part);
            }
            QueueDel(trauma);
        }
    }

    #endregion

    #region Private API

    /// <summary>
    /// Applies an external trauma to an existing, still attached wound without spawning a host wound.
    /// The normal before/apply trauma events are preserved.
    /// </summary>
    public void ApplyTraumaToExistingWound(Entity<WoundableComponent> woundable, EntityUid woundUid,
        ProtoId<TraumaTypePrototype> traumaType, FixedPoint2 severity)
    {
        if (_net.IsClient || severity <= 0
            || TerminatingOrDeleted(woundable.Owner) || EntityManager.IsQueuedForDeletion(woundable.Owner)
            || !TryComp<BodyPartComponent>(woundable.Owner, out var part) || part.Body is not { } body
            || TerminatingOrDeleted(body) || EntityManager.IsQueuedForDeletion(body)
            || TerminatingOrDeleted(woundUid) || EntityManager.IsQueuedForDeletion(woundUid)
            || !TryComp<WoundComponent>(woundUid, out var wound)
            || wound.HoldingWoundable != woundable.Owner || wound.IsScar || wound.WoundSeverityPoint <= 0
            || woundable.Comp.Wounds == null || !woundable.Comp.Wounds.ContainedEntities.Contains(woundUid)
            || !TryComp<TraumaInflicterComponent>(woundUid, out var inflicter))
            return;

        // A blast's additional bone trauma uses the existing wound as its host.
        if (traumaType == BoneDamage)
            severity = FixedPoint2.Max(severity, 24);

        ApplyTrauma(woundable, (woundUid, inflicter), traumaType, severity);
    }

    /// <summary>
    /// Inflicts a trauma from an external cause (explosion, etc.) that has no existing wound to host it.
    /// </summary>
    public bool TryInflictTrauma(Entity<WoundableComponent> woundable, ProtoId<TraumaTypePrototype> traumaType, FixedPoint2 severity)
    {
        if (traumaType == NerveDamage || _net.IsClient
            || !_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled)
            || Comp<BodyPartComponent>(woundable).Body == null
            || !_wound.TryInduceWound(woundable, "Blunt", 0f, out var hostWound))
            return false;

        var inflicter = EnsureComp<TraumaInflicterComponent>(hostWound.Value.Owner);
        ApplyTrauma(woundable, (hostWound.Value.Owner, inflicter), traumaType, severity);
        return true;
    }

    /// <summary>
    /// Inflicts a trauma that targets a specific organ.
    /// </summary>
    public bool TryInflictOrganTrauma(Entity<WoundableComponent> woundable, EntityUid organ, ProtoId<TraumaTypePrototype> traumaType, FixedPoint2 severity)
    {
        if (traumaType == NerveDamage || _net.IsClient
            || Comp<BodyPartComponent>(woundable).Body == null
            || !_wound.TryInduceWound(woundable, "Blunt", 0f, out var hostWound))
            return false;

        var inflicter = EnsureComp<TraumaInflicterComponent>(hostWound.Value.Owner);
        AddTrauma(organ, woundable, (hostWound.Value.Owner, inflicter), traumaType, severity);
        return true;
    }

    private void ApplyTraumas(Entity<WoundableComponent> target, Entity<TraumaInflicterComponent> inflicter, List<ProtoId<TraumaTypePrototype>> traumas, FixedPoint2 severity)
    {
        if (_net.IsClient
            || !Comp<BodyPartComponent>(target).Body.HasValue)
            return;

        foreach (var traumaType in traumas)
        {
            if (TerminatingOrDeleted(target.Owner) || EntityManager.IsQueuedForDeletion(target.Owner)
                || TerminatingOrDeleted(inflicter.Owner) || EntityManager.IsQueuedForDeletion(inflicter.Owner)
                || !TryComp<BodyPartComponent>(target.Owner, out var part) || part.Body == null)
                break;
            ApplyTrauma(target, inflicter, traumaType, severity);
        }
    }

    /// <summary>
    /// Selects the target sub-entity for a single trauma, runs the before/apply events.
    /// </summary>
    private void ApplyTrauma(Entity<WoundableComponent> target, Entity<TraumaInflicterComponent> inflicter, ProtoId<TraumaTypePrototype> traumaType, FixedPoint2 severity)
    {
        if (!_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled)
            || !_dlNerveEffects.IsOrganicPart(target.Owner, target.Comp)
            || !_prototype.TryIndex(traumaType, out var proto))
            return;

        var targetChosen = SelectTraumaTarget(target, proto.Target);
        if (targetChosen == null || !targetChosen.Value.IsValid()
            || TerminatingOrDeleted(targetChosen.Value) || EntityManager.IsQueuedForDeletion(targetChosen.Value))
            return;

        var beforeTraumaInduced = new BeforeTraumaInducedEvent(severity, targetChosen.Value, traumaType);
        RaiseLocalEvent(target, ref beforeTraumaInduced);
        if (beforeTraumaInduced.Cancelled)
            return;

        var apply = new ApplyTraumaEvent(traumaType, target, inflicter, targetChosen.Value, severity);
        RaiseLocalEvent(target, ref apply);

        if (!apply.Handled)
            AddTrauma(targetChosen.Value, target, inflicter, traumaType, severity);

        // TODO: veins, would have been very lovely to integrate this into vascular system
        // TODO: FUCK YOURSELF
        //if (RandomVeinsTraumaChance(woundable))
        //{
        //    traumaApplied = ApplyDamageToVeins(woundable.Veins!.ContainedEntities[0], severity * _veinsDamageMultipliers[woundable.WoundableSeverity]);
        //    _sawmill.Info(traumaApplied
        //        ? $"A new trauma (Raw Severity: {severity}) was created on target: {target} of type Vein damage"
        //        : $"Tried to create a trauma on target: {target}, but no trauma was applied. Type: Vein damage.");
        //}
    }

    private EntityUid? SelectTraumaTarget(Entity<WoundableComponent> woundable, TraumaTarget target)
    {
        return target switch
        {
            TraumaTarget.Bone => woundable.Comp.Bone.ContainedEntities.FirstOrNull(),
            TraumaTarget.Organ => SelectRandomOrgan(woundable),
            TraumaTarget.ParentWoundable => woundable.Comp.ParentWoundable,
            TraumaTarget.Woundable => woundable.Owner,
            _ => null,
        };
    }

    private EntityUid? SelectRandomOrgan(Entity<WoundableComponent> woundable)
    {
        var organs = _body.GetPartOrgans(woundable)
            .Where(organ => organ.Component.IntegrityCap > 0 && organ.Component.OrganIntegrity > 0
                && _dlNerveEffects.CanTakeOrganTrauma(organ.Id)
                && !TerminatingOrDeleted(organ.Id) && !EntityManager.IsQueuedForDeletion(organ.Id))
            .ToList();
        if (organs.Count == 0)
            return null;

        _random.Shuffle(organs);
        return organs[0].Id;
    }

    /// <summary>
    /// Applies the old trauma behaviours.
    /// TODO: NUKE TS AS WELL, FUCK YOU MOCHO
    /// </summary>
    private void OnApplyTrauma(Entity<WoundableComponent> ent, ref ApplyTraumaEvent args)
    {
        var target = args.Woundable;
        var inflicter = args.Inflicter;
        var severity = args.Severity;
        var targetChosen = args.Target;
        var bodyPart = Comp<BodyPartComponent>(target);

        if (args.TraumaType == BoneDamage)
        {
            var boneDamage = severity;
            if (TryComp<WoundComponent>(inflicter.Owner, out var boneWound))
            {
                var bluntImpact = boneWound.DamageType == "Blunt";
                var piercingImpact = boneWound.DamageType == "Piercing";
                var cutImpact = boneWound.DamageType == "Slash";
                if (bluntImpact || piercingImpact)
                    boneDamage += FixedPoint2.Min(severity * 0.35f, 8);

                // A successful rare fracture roll affects the bone, not the flesh.
                // Blunt/piercing rolls are conditional on the existing bone-trauma roll,
                // preserving its armor and reinforced-bone protection. Slash was rolled above.
                if (_net.IsServer && TryComp<BoneComponent>(targetChosen, out var impactedBone)
                    && impactedBone.BoneSeverity != BoneSeverity.Broken
                    && _dlNerveEffects.IsOrganicPart(target.Owner, target.Comp))
                {
                    var impact = (float) severity;
                    var fractureChance = bluntImpact
                        ? Math.Clamp(0.018f + impact * 0.0042f, 0f, 0.18f)
                        : piercingImpact
                            ? Math.Clamp(0.01f + impact * 0.0025f, 0f, 0.12f)
                            : 0f;
                    if (cutImpact || (fractureChance > 0f && _random.Prob(fractureChance)))
                        boneDamage = FixedPoint2.Max(boneDamage,
                            impactedBone.BoneIntegrity - FixedPoint2.New(9));
                }
            }

            if (ApplyBoneTrauma(targetChosen, target, inflicter, boneDamage)
                && bodyPart.Body is { } bodyBone
                && _consciousness.TryGetNerveSystem(bodyBone, out var nerveBone))
            {
                _pain.TryAddPainModifier(
                    nerveBone.Value.Owner,
                    target.Owner,
                    "BoneDamage",
                    severity / 1.4f,
                    PainDamageTypes.TraumaticPain,
                    nerveBone.Value.Comp);
            }

            if (_net.IsServer)
                _dlNerveEffects.TrackPart(target.Owner);

            args.Handled = true;
        }
        else if (args.TraumaType == OrganDamage)
        {
            args.Handled = true;
            if (!TryComp<OrganComponent>(targetChosen, out var organ) || organ.OrganIntegrity <= 0
                || organ.IntegrityCap <= 0 || organ.Body != bodyPart.Body
                || !_dlNerveEffects.CanTakeOrganTrauma(targetChosen)
                || TerminatingOrDeleted(targetChosen) || EntityManager.IsQueuedForDeletion(targetChosen))
                return;

            // Separate injury chance from injury magnitude. Repeated minor punches must not
            // destroy a healthy vital organ in a few hits, even with lucky trauma rolls.
            var damageType = Comp<WoundComponent>(inflicter).DamageType;
            if (organ.Body is { } eyeOwner && organ.SlotId is "eye" or "eyes")
                severity = _wound.ApplyEyeWoundArmor(eyeOwner, target.Owner, damageType, severity);
            var organDamage = damageType == "Blunt"
                ? FixedPoint2.Min(FixedPoint2.Min(severity * 0.5f, 4), organ.IntegrityCap * 0.03f)
                : damageType == "Piercing"
                    ? FixedPoint2.Min(severity * 1.15f, organ.IntegrityCap * 0.12f)
                    : damageType == "Slash"
                        ? FixedPoint2.Min(FixedPoint2.Min(severity * 0.18f, 2), organ.IntegrityCap * 0.02f)
                        : FixedPoint2.Min(severity * 1.2f, organ.IntegrityCap * 0.18f);
            // Eyes are small and should not lose functional integrity too quickly.
            if (organ.SlotId is ("eye" or "eyes"))
                organDamage *= 0.8f;
            if (!_dlNerveEffects.IsOrganicOrgan(targetChosen))
                organDamage *= EntityManager.System<DeepLagoonOrganExposureSystem>().GetStructuralDamageMultiplier(targetChosen);
            else if (bodyPart.Body is { } reinforcedBody && HasComp<DeepLagoonReinforcedOrgansComponent>(reinforcedBody))
                organDamage *= 0.85f;
            organDamage = FixedPoint2.Min(organDamage, organ.OrganIntegrity);
            if (organDamage <= 0)
                return;

            var traumaEnt = AddTrauma(targetChosen, target, inflicter, OrganDamage, organDamage);

            if (traumaEnt != EntityUid.Invalid
                && !TryChangeOrganDamageModifier(targetChosen, organDamage, traumaEnt, "WoundableDamage"))
                TryCreateOrganDamageModifier(targetChosen, organDamage, traumaEnt, "WoundableDamage");
        }
        else if (args.TraumaType == NerveDamage)
        {
            args.Handled = true;
            return;
        }
        else if (args.TraumaType == Dismemberment)
        {
            if (_wound.IsExplosionWoundDamage(target, out _) && bodyPart.Body == null)
            {
                args.Handled = true;
                return;
            }
            if (!_wound.IsWoundableRoot(target)
                && _wound.TryInduceWound(targetChosen, "Blunt", 0f, out var woundInduced)) // We need this to add the trauma into.
            {
                AddTrauma(
                    targetChosen,
                    (targetChosen, Comp<WoundableComponent>(targetChosen)),
                    (woundInduced.Value.Owner, EnsureComp<TraumaInflicterComponent>(woundInduced.Value.Owner)),
                    Dismemberment,
                    severity,
                    (bodyPart.PartType, bodyPart.Symmetry));

                _wound.AmputateWoundable(targetChosen, target, target);
            }

            args.Handled = true;
        }
    }

    #endregion
}
