using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;

namespace Content.Server._DeepLagoon.Medical;

public sealed class DeepLagoonComplexSurgeryTreatmentSystem : EntitySystem
{
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private TraumaSystem _trauma = default!;
    [Dependency] private BloodstreamSystem _blood = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private DeepLagoonNerveEffectsSystem _anatomy = default!;
    [Dependency] private DeepLagoonComplexSurgerySystem _procedures = default!;
    [Dependency] private DeepLagoonSurgeryResearchSystem _research = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DeepLagoonHalfBleedingStepComponent, SurgeryStepEvent>(OnHalfBleeding);
        SubscribeLocalEvent<DeepLagoonComplexSurgeryStepComponent, SurgeryStepEvent>(OnTreatment);
        SubscribeLocalEvent<DeepLagoonOrganicPhysiologyComponent, DeepLagoonExternalBleedingQueryEvent>(OnBleedingQuery);
    }

    private void OnBleedingQuery(Entity<DeepLagoonOrganicPhysiologyComponent> ent, ref DeepLagoonExternalBleedingQueryEvent args)
        => args.Bleeding = TryComp<BloodstreamComponent>(ent.Owner, out var blood) && blood.BleedAmount > 0f;

    private void OnHalfBleeding(Entity<DeepLagoonHalfBleedingStepComponent> ent, ref SurgeryStepEvent args)
    {
        if (HasComp<DeepLagoonOrganicPhysiologyComponent>(args.Body) && _anatomy.IsOrganicPart(args.Part)
            && TryComp<BloodstreamComponent>(args.Body, out var blood))
            _blood.TryModifyBleedAmount(args.Body, -blood.BleedAmount * 0.5f, blood);
    }

    private void OnTreatment(Entity<DeepLagoonComplexSurgeryStepComponent> ent, ref SurgeryStepEvent args)
    {
        var procedure = ent.Comp.Procedure;
        var technology = procedure switch
        {
            DeepLagoonComplexProcedure.Vessels => null,
            DeepLagoonComplexProcedure.ReinforceNerves or DeepLagoonComplexProcedure.ReinforceVessels
                or DeepLagoonComplexProcedure.GroundNerves or DeepLagoonComplexProcedure.ReinforceLigaments
                or DeepLagoonComplexProcedure.ReinforceOrgans => "DeepLagoonExpertSurgery",
            DeepLagoonComplexProcedure.RepairJaw or DeepLagoonComplexProcedure.RepairHearing => null,
            _ => "DeepLagoonExperimentalSurgery",
        };
        // Recheck research and medical conditions on the authoritative server at completion.
        if (procedure == DeepLagoonComplexProcedure.Vessels && !_research.HasComplexAccess(args.Body)
            || technology != null && !_research.HasTechnology(args.Body, technology)
            || !_procedures.NeedsProcedure(args.Body, args.Part, procedure))
            return;

        switch (procedure)
        {
            case DeepLagoonComplexProcedure.Vessels:
                RemoveTraumas(args.Body, "VeinsDamage");
                // Reduce blood loss from remaining fragments, without extracting the fragments.
                if (_trauma.TryGetBodyTraumas(args.Body, out var shards, "Shrapnel"))
                    foreach (var shard in shards)
                        if (!TerminatingOrDeleted(shard.Owner) && !EntityManager.IsQueuedForDeletion(shard.Owner))
                            EnsureComp<DeepLagoonStabilizedBleedingComponent>(shard.Owner);
                foreach (var (id, _) in _body.GetBodyChildren(args.Body))
                {
                    if (!_anatomy.IsOrganicPart(id) || !TryComp<WoundableComponent>(id, out var woundable) || woundable.Bleeds <= 0)
                        continue;
                    woundable.Bleeds = 0;
                    Dirty(id, woundable);
                }
                if (TryComp<BloodstreamComponent>(args.Body, out var blood))
                {
                    _blood.TryModifyBleedAmount(args.Body, -blood.BleedAmount, blood);
                    var missing = Math.Clamp(1f - _blood.GetBloodLevelPercentage(args.Body, blood), 0f, 1f);
                    if (missing > 0f)
                        _blood.TryModifyBloodLevel(args.Body, FixedPoint2.New((float)blood.BloodMaxVolume * MathF.Min(0.05f, missing)), blood);
                }
                break;
            case DeepLagoonComplexProcedure.Stomach:
                HealDamage(args.Body, "Poison", 10);
                break;
            case DeepLagoonComplexProcedure.Liver:
                HealDamage(args.Body, "Radiation", 15);
                break;
            case DeepLagoonComplexProcedure.ReinforceNerves:
                EnsureComp<DeepLagoonReinforcedNervesComponent>(args.Body);
                break;
            case DeepLagoonComplexProcedure.ReinforceVessels:
                EnsureComp<DeepLagoonReinforcedVesselsComponent>(args.Body);
                break;
            case DeepLagoonComplexProcedure.ReinforceBones:
                EnsureComp<DeepLagoonReinforcedBonesComponent>(args.Body);
                break;
            case DeepLagoonComplexProcedure.GroundNerves:
                EnsureComp<DeepLagoonGroundedNervesComponent>(args.Body);
                break;
            case DeepLagoonComplexProcedure.ReinforceLigaments:
                EnsureComp<DeepLagoonReinforcedLigamentsComponent>(args.Body);
                break;
            case DeepLagoonComplexProcedure.ReinforceOrgans:
                EnsureComp<DeepLagoonReinforcedOrgansComponent>(args.Body);
                break;
            case DeepLagoonComplexProcedure.RepairJaw:
                RemComp<DeepLagoonJawFractureComponent>(args.Part);
                _anatomy.RefreshHeadTrauma(args.Body);
                break;
            case DeepLagoonComplexProcedure.RepairHearing:
                RemComp<DeepLagoonHearingTraumaComponent>(args.Part);
                _anatomy.RefreshHeadTrauma(args.Body);
                break;
        }
    }

    private void RemoveTraumas(EntityUid body, string type)
    {
        // The existing query returns a snapshot; only remove the requested trauma category.
        if (!_trauma.TryGetBodyTraumas(body, out var traumas, type))
            return;
        foreach (var trauma in traumas)
            if (!TerminatingOrDeleted(trauma.Owner) && !EntityManager.IsQueuedForDeletion(trauma.Owner))
                _trauma.RemoveTrauma(trauma);
    }

    private void HealDamage(EntityUid body, string type, int amount)
    {
        var heal = new DamageSpecifier();
        heal.DamageDict[type] = -amount;
        _damage.TryChangeDamage(body, heal, ignoreResistances: true, interruptsDoAfters: false);
    }
}
