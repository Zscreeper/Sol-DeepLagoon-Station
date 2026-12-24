using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Alert;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.Medical;

public enum DeepLagoonComplexProcedure : byte
{
    Vessels = 1,
    Stomach,
    Liver,
    ReinforceNerves,
    ReinforceVessels,
    ReinforceBones,
    GroundNerves,
    ReinforceLigaments,
    ReinforceOrgans,
    RepairJaw,
    RepairHearing,
}

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonComplexSurgeryConditionComponent : Component
{
    [DataField(required: true)] public DeepLagoonComplexProcedure Procedure;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonComplexSurgeryStepComponent : Component
{
    [DataField(required: true)] public DeepLagoonComplexProcedure Procedure;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonHalfBleedingStepComponent : Component;

// An embedded fragment can remain while its vessel has been surgically sealed.
[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonStabilizedBleedingComponent : Component;

// Body-local, non-stackable surgical enhancements. Networked for predicted stamina and surgery menu.
[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonReinforcedNervesComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonReinforcedVesselsComponent : Component;

[ByRefEvent]
public record struct DeepLagoonExternalBleedingQueryEvent(bool Bleeding);

public sealed class DeepLagoonComplexSurgerySystem : EntitySystem
{
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private TraumaSystem _trauma = default!;
    [Dependency] private DeepLagoonNerveEffectsSystem _anatomy = default!;
    [Dependency] private AlertsSystem _alerts = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DeepLagoonComplexSurgeryConditionComponent, SurgeryValidEvent>(OnValid);
        SubscribeLocalEvent<DeepLagoonComplexSurgeryStepComponent, SurgeryStepCompleteCheckEvent>(OnCheck);
    }

    private void OnValid(Entity<DeepLagoonComplexSurgeryConditionComponent> ent, ref SurgeryValidEvent args)
        => args.Cancelled |= !NeedsProcedure(args.Body, args.Part, ent.Comp.Procedure);

    private void OnCheck(Entity<DeepLagoonComplexSurgeryStepComponent> ent, ref SurgeryStepCompleteCheckEvent args)
        => args.Cancelled |= NeedsProcedure(args.Body, args.Part, ent.Comp.Procedure);

    public bool NeedsProcedure(EntityUid body, EntityUid part, DeepLagoonComplexProcedure procedure)
    {
        if (TerminatingOrDeleted(body) || !_anatomy.IsOrganicPart(part)
            || !TryComp<BodyPartComponent>(part, out var partComp) || partComp.Body != body)
            return false;

        if (procedure is DeepLagoonComplexProcedure.RepairJaw or DeepLagoonComplexProcedure.RepairHearing)
            return partComp.PartType == BodyPartType.Head && (procedure == DeepLagoonComplexProcedure.RepairJaw
                ? HasComp<DeepLagoonJawFractureComponent>(part) : HasComp<DeepLagoonHearingTraumaComponent>(part));

        if (procedure is DeepLagoonComplexProcedure.ReinforceBones or DeepLagoonComplexProcedure.GroundNerves
            or DeepLagoonComplexProcedure.ReinforceLigaments or DeepLagoonComplexProcedure.ReinforceOrgans)
        {
            if (partComp.PartType != BodyPartType.Torso)
                return false;
            switch (procedure)
            {
                case DeepLagoonComplexProcedure.GroundNerves:
                    return !HasComp<DeepLagoonGroundedNervesComponent>(body);
                case DeepLagoonComplexProcedure.ReinforceLigaments:
                    return !HasComp<DeepLagoonReinforcedLigamentsComponent>(body);
                case DeepLagoonComplexProcedure.ReinforceBones:
                    if (HasComp<DeepLagoonReinforcedBonesComponent>(body))
                        return false;
                    foreach (var (id, _) in _body.GetBodyChildren(body))
                        if (_anatomy.IsOrganicPart(id) && TryComp<WoundableComponent>(id, out var w)
                            && w.Bone != null && w.Bone.ContainedEntities.Count > 0)
                            return true;
                    return false;
                case DeepLagoonComplexProcedure.ReinforceOrgans:
                    if (HasComp<DeepLagoonReinforcedOrgansComponent>(body))
                        return false;
                    foreach (var (id, _) in _body.GetBodyChildren(body))
                        if (_anatomy.IsOrganicPart(id))
                            foreach (var (organ, comp) in _body.GetPartOrgans(id))
                                if (comp.Body == body && comp.IntegrityCap > 0 && _anatomy.IsOrganicOrgan(organ))
                                    return true;
                    return false;
            }
        }

        if (procedure is DeepLagoonComplexProcedure.ReinforceNerves or DeepLagoonComplexProcedure.ReinforceVessels)
        {
            if (partComp.PartType != BodyPartType.Torso || !HasComp<DeepLagoonOrganicPhysiologyComponent>(body))
                return false;
            return procedure == DeepLagoonComplexProcedure.ReinforceNerves
                ? HasComp<Content.Shared.Damage.Components.StaminaComponent>(body) && !HasComp<DeepLagoonReinforcedNervesComponent>(body)
                : TryComp<WoundableComponent>(part, out var tissue) && tissue.CanBleed && !HasComp<DeepLagoonReinforcedVesselsComponent>(body);
        }

        if (procedure == DeepLagoonComplexProcedure.Vessels)
        {
            if (partComp.PartType != BodyPartType.Torso)
                return false;
            if (_trauma.HasBodyTrauma(body, "VeinsDamage"))
                return true;
            if (_trauma.TryGetBodyTraumas(body, out var shards, "Shrapnel"))
                foreach (var shard in shards)
                    if (!TerminatingOrDeleted(shard.Owner) && !EntityManager.IsQueuedForDeletion(shard.Owner)
                        && !HasComp<DeepLagoonStabilizedBleedingComponent>(shard.Owner))
                        return true;
            foreach (var (id, _) in _body.GetBodyChildren(body))
                if (_anatomy.IsOrganicPart(id) && TryComp<WoundableComponent>(id, out var woundable) && woundable.Bleeds > 0)
                    return true;
            var ev = new DeepLagoonExternalBleedingQueryEvent(_alerts.IsShowingAlert(body, "Bleed"));
            RaiseLocalEvent(body, ref ev);
            return ev.Bleeding;
        }

        var slot = procedure == DeepLagoonComplexProcedure.Stomach ? "stomach" : "liver";
        var type = procedure == DeepLagoonComplexProcedure.Stomach ? "Poison" : "Radiation";
        if (!TryComp<DamageableComponent>(body, out var damage) ||
            !damage.Damage.DamageDict.TryGetValue(type, out var amount) || amount <= 0)
            return false;
        foreach (var (organ, comp) in _body.GetPartOrgans(part))
            if (comp.SlotId == slot && comp.Body == body && comp.OrganIntegrity > 0
                && !TerminatingOrDeleted(organ) && !EntityManager.IsQueuedForDeletion(organ))
                return true;
        return false;
    }
}
