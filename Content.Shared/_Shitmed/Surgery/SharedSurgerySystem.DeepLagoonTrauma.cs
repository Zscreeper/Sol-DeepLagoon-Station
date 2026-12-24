using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared.Body.Part;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared.Body.Organ;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Robust.Shared.Prototypes;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared.Stacks;

namespace Content.Shared._Shitmed.Medical.Surgery;

public abstract partial class SharedSurgerySystem
{
    [Dependency] private TraumaSystem _dlTrauma = default!;
    [Dependency] private DeepLagoonNerveEffectsSystem _dlNerveEffects = default!;
    [Dependency] private DeepLagoonSurgeryResearchSystem _dlSurgeryResearch = default!;
    [Dependency] private SharedStackSystem _repairStacks = default!;

    private void InitializeTraumaTreatment()
    {
        SubscribeLocalEvent<DeepLagoonTraumaRepairConditionComponent, SurgeryValidEvent>(OnDlTraumaValid);
        SubSurgery<DeepLagoonTraumaRepairStepComponent>(OnDlTraumaStep, OnDlTraumaCheck);
        SubscribeLocalEvent<DeepLagoonReducePainSurgeryComponent, SurgeryValidEvent>(OnReducePainValid);
        SubSurgery<DeepLagoonReducePainSurgeryComponent>(OnReducePainStep, OnReducePainCheck);
    }

    private void OnDlTraumaValid(Entity<DeepLagoonTraumaRepairConditionComponent> ent, ref SurgeryValidEvent args)
    {
        if (!TryComp<BodyPartComponent>(args.Part, out var part) || part.Body != args.Body
            || !_dlNerveEffects.IsOrganicPart(args.Part)
            || (ent.Comp.WholeBody ? part.PartType != BodyPartType.Torso
                || CountDlTraumaSites(args.Body, ent.Comp.TraumaType, ent.Comp.Mechanical) == 0
                : !HasDlRepairableTrauma(args.Part, ent.Comp.TraumaType, ent.Comp.Mechanical)))
            args.Cancelled = true;
    }

    private void OnDlTraumaStep(Entity<DeepLagoonTraumaRepairStepComponent> ent, ref SurgeryStepEvent args)
    {
        if (!_net.IsServer || !_dlNerveEffects.IsOrganicPart(args.Part)
            || !TryComp<BodyPartComponent>(args.Part, out var part) || part.Body != args.Body)
            return;

        if (ent.Comp.WholeBody)
        {
            if (part.PartType != BodyPartType.Torso || !_dlSurgeryResearch.HasComplexAccess(args.Body))
                return;

            foreach (var (id, _) in _body.GetBodyChildren(args.Body))
            {
                if (!IsDlTraumaSite(
                    id, ent.Comp.TraumaType, ent.Comp.Mechanical))
                    continue;

                if (ent.Comp.TraumaType.Id == "OrganDamage")
                {
                    // Complex treatment of organic organs.
                    if (ent.Comp.Mechanical)
                        continue;

                    foreach (var (organ, organComp) in _body.GetPartOrgans(id))
                    {
                        if (NeedsOrganRepair(organ, organComp, false))
                            _dlTrauma.RestoreOrganIntegrity(organ, organComp);
                    }

                    continue;
                }

                RepairDlTrauma(id, ent.Comp.TraumaType);
            }
            return;
        }

        if (ent.Comp.TraumaType.Id == "OrganDamage")
        {
            if (ent.Comp.Mechanical && !HasComp<DeepLagoonAutodocComponent>(args.User))
            {
                if (!HasDlRepairableTrauma(args.Part, ent.Comp.TraumaType, true))
                    return;

                var supplied = false;
                foreach (var tool in args.Tools)
                {
                    if (!HasComp<OrganRepairCableComponent>(tool) || !_repairStacks.Use(tool, 1))
                        continue;

                    supplied = true;
                    break;
                }
                if (!supplied)
                    return;
            }

            foreach (var (organ, organComp) in _body.GetPartOrgans(args.Part))
                if (NeedsOrganRepair(organ, organComp, ent.Comp.Mechanical))
                    _dlTrauma.RestoreOrganIntegrity(organ, organComp);
            return;
        }

        RepairDlTrauma(args.Part, ent.Comp.TraumaType);
    }

    private void RepairDlTrauma(EntityUid part, ProtoId<TraumaTypePrototype> traumaType)
    {
        if (traumaType.Id == "BoneDamage")
        {
            if (!TryComp<WoundableComponent>(part, out var woundable) || woundable.Bone == null)
                return;

            foreach (var bone in woundable.Bone.ContainedEntities)
                if (!TerminatingOrDeleted(bone) && TryComp<BoneComponent>(bone, out var boneComp)
                    && boneComp.BoneIntegrity < boneComp.IntegrityCap)
                    _dlTrauma.SetBoneIntegrity(bone, boneComp.IntegrityCap, boneComp);
            _dlNerveEffects.TrackPart(part);
            return;
        }

        if (!_dlTrauma.TryGetWoundableTrauma(part, out var traumas, traumaType))
            return;

        // TryGetWoundableTrauma returns a snapshot; removal may change the containers.
        foreach (var trauma in traumas)
        {
            if (TerminatingOrDeleted(trauma.Owner) || EntityManager.IsQueuedForDeletion(trauma.Owner))
                continue;

            _dlTrauma.RemoveTrauma(trauma);
        }
    }

    private void OnDlTraumaCheck(Entity<DeepLagoonTraumaRepairStepComponent> ent, ref SurgeryStepCompleteCheckEvent args)
    {
        args.Cancelled |= ent.Comp.WholeBody
            ? CountDlTraumaSites(args.Body, ent.Comp.TraumaType, ent.Comp.Mechanical) > 0
            : HasDlRepairableTrauma(args.Part, ent.Comp.TraumaType, ent.Comp.Mechanical);
    }

    public int CountDlTraumaSites(EntityUid body, ProtoId<TraumaTypePrototype> traumaType, bool mechanical = false)
    {
        var count = 0;
        foreach (var (part, _) in _body.GetBodyChildren(body))
            if (IsDlTraumaSite(part, traumaType, mechanical))
                count++;
        return count;
    }

    private bool IsDlTraumaSite(EntityUid part, ProtoId<TraumaTypePrototype> traumaType, bool mechanical) =>
        _dlNerveEffects.IsOrganicPart(part) && HasDlRepairableTrauma(part, traumaType, mechanical);

    private bool NeedsOrganRepair(EntityUid organ, OrganComponent component, bool mechanical) =>
        _dlNerveEffects.CanTakeOrganTrauma(organ)
        && _dlNerveEffects.IsOrganicOrgan(organ) != mechanical
        && component.OrganIntegrity < component.IntegrityCap;

    private bool HasDlRepairableTrauma(EntityUid part, ProtoId<TraumaTypePrototype> traumaType, bool mechanical)
    {
        if (traumaType.Id == "OrganDamage")
        {
            foreach (var (id, organ) in _body.GetPartOrgans(part))
                if (NeedsOrganRepair(id, organ, mechanical))
                    return true;
            return false;
        }

        if (traumaType.Id != "BoneDamage")
            return _dlTrauma.HasWoundableTrauma(part, traumaType);

        if (!TryComp<WoundableComponent>(part, out var woundable) || woundable.Bone == null)
            return false;

        foreach (var bone in woundable.Bone.ContainedEntities)
            if (TryComp<BoneComponent>(bone, out var boneComp) && boneComp.BoneIntegrity < boneComp.IntegrityCap)
                return true;

        return false;
    }
}
