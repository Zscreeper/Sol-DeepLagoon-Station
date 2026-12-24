using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared.Body.Part;

namespace Content.Shared._Shitmed.Medical.Surgery;

public abstract partial class SharedSurgerySystem
{
    private bool CanReducePain(EntityUid body, EntityUid part) =>
        TryComp<BodyPartComponent>(part, out var bp) && bp.Body == body
        && bp.PartType == BodyPartType.Torso && _dlNerveEffects.IsOrganicPart(part)
        && !HasComp<DeepLagoonReducedPainSensitivityComponent>(body)
        && _dlSurgeryResearch.HasTechnology(body, "DeepLagoonExperimentalSurgery", requireOperatingTable: true);

    private void OnReducePainValid(Entity<DeepLagoonReducePainSurgeryComponent> ent, ref SurgeryValidEvent args)
    {
        if (!CanReducePain(args.Body, args.Part))
            args.Cancelled = true;
    }

    private void OnReducePainStep(Entity<DeepLagoonReducePainSurgeryComponent> ent, ref SurgeryStepEvent args)
    {
        if (!_net.IsServer || !CanReducePain(args.Body, args.Part))
            return;
        EnsureComp<DeepLagoonReducedPainSensitivityComponent>(args.Body);
        EntityManager.System<PainSystem>().RefreshReducedPainSensitivity(args.Body);
    }

    private void OnReducePainCheck(Entity<DeepLagoonReducePainSurgeryComponent> ent, ref SurgeryStepCompleteCheckEvent args)
    {
        args.Cancelled |= !HasComp<DeepLagoonReducedPainSensitivityComponent>(args.Body);
    }
}
