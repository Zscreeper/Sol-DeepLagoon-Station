using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Body.Part;
using Content.Shared.Movement.Systems;
using Robust.Shared.Network;

namespace Content.Shared._DeepLagoon.Medical;

/// <summary>Organic anatomy helpers and fracture movement effects.</summary>
public sealed class DeepLagoonNerveEffectsSystem : EntitySystem
{
    public const string InjuryModifier = "DeepLagoonNerveDamage";
    [Dependency] private INetManager _net = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        base.Initialize();
        // A new component/event pair avoids duplicate subscriptions on BodyComponent.
        SubscribeLocalEvent<DeepLagoonNerveEffectsComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<DeepLagoonTraumaPainComponent, RefreshMovementSpeedModifiersEvent>(OnPersistentPainSpeed);
        SubscribeLocalEvent<DeepLagoonAcutePainComponent, RefreshMovementSpeedModifiersEvent>(OnAcutePainSpeed);
    }

    public bool IsOrganicPart(EntityUid part, WoundableComponent? woundable = null)
    {
        return !TerminatingOrDeleted(part)
            && !EntityManager.IsQueuedForDeletion(part)
            && TryComp<BodyPartComponent>(part, out var partComp)
            && partComp.Body is { } body
            && !TerminatingOrDeleted(body)
            && !EntityManager.IsQueuedForDeletion(body)
            && HasComp<DeepLagoonOrganicPhysiologyComponent>(body)
            && !HasComp<global::Content.Shared._Shitmed.Cybernetics.CyberneticsComponent>(part)
            && TryComp<global::Content.Shared.Damage.DamageableComponent>(part, out var damageable)
            && damageable.DamageContainerID?.Id == "OrganicPart"
            && Resolve(part, ref woundable, false)
            && woundable.AllowWounds && woundable.CanBleed
            && woundable.DamageContainerID?.Id == "OrganicPart";
    }

    public bool IsOrganicOrgan(EntityUid organ)
    {
        return !TerminatingOrDeleted(organ)
            && !EntityManager.IsQueuedForDeletion(organ)
            && !HasComp<global::Content.Shared._Shitmed.Cybernetics.CyberneticsComponent>(organ)
            && !HasComp<DeepLagoonNonOrganicOrganComponent>(organ);
    }

    // Artificial organs can suffer structural trauma, but not biological exposure or decay.
    public bool CanTakeOrganTrauma(EntityUid organ)
    {
        return !TerminatingOrDeleted(organ) && !EntityManager.IsQueuedForDeletion(organ);
    }

    // Re-evaluate only the patient whose anatomy was changed, after the body system finishes attaching/detaching.
    public void RefreshAnatomy(EntityUid body)
    {
        if (!_net.IsServer || !body.IsValid() || TerminatingOrDeleted(body) || EntityManager.IsQueuedForDeletion(body)
            || !HasComp<DeepLagoonOrganicPhysiologyComponent>(body))
            return;

        var bodySystem = EntityManager.System<global::Content.Shared.Body.Systems.SharedBodySystem>();
        foreach (var (part, _) in bodySystem.GetBodyChildren(body))
        {
            if (IsOrganicPart(part) && GetFracturePenalty(part) > 0f)
                EnsureComp<DeepLagoonNerveEffectsComponent>(body).Parts.Add(part);
        }
        if (TryComp<DeepLagoonNerveEffectsComponent>(body, out var effects))
            Recalculate(body, effects);

        EntityManager.System<DeepLagoonOrganExposureSystem>().RefreshFunctions(body);
        RefreshHeadTrauma(body);
    }

    public void RefreshHeadTrauma(EntityUid body)
    {
        if (!_net.IsServer || TerminatingOrDeleted(body) || EntityManager.IsQueuedForDeletion(body)
            || !HasComp<DeepLagoonOrganicPhysiologyComponent>(body))
            return;

        var jaw = false;
        var hearing = false;
        foreach (var (id, part) in EntityManager.System<global::Content.Shared.Body.Systems.SharedBodySystem>().GetBodyChildren(body))
        {
            if (part.PartType != BodyPartType.Head || !IsOrganicPart(id))
                continue;
            jaw |= HasComp<DeepLagoonJawFractureComponent>(id);
            hearing |= HasComp<DeepLagoonHearingTraumaComponent>(id);
        }
        if (jaw)
            EnsureComp<DeepLagoonJawFractureComponent>(body);
        else
            RemComp<DeepLagoonJawFractureComponent>(body);
        if (hearing)
            EnsureComp<DeepLagoonHearingTraumaComponent>(body);
        else
            RemComp<DeepLagoonHearingTraumaComponent>(body);
    }

    // Compatibility for callers of the retired structural nerve injury mechanic.
    public float GetInjury(EntityUid part) => 0f;

    public void TrackPart(EntityUid part)
    {
        if (_net.IsClient || !TryComp<BodyPartComponent>(part, out var partComp)
            || partComp.Body is not { } body || TerminatingOrDeleted(body))
            return;

        if (IsOrganicPart(part) && GetFracturePenalty(part) > 0f)
            EnsureComp<DeepLagoonNerveEffectsComponent>(body).Parts.Add(part);
        if (TryComp<DeepLagoonNerveEffectsComponent>(body, out var effects))
            Recalculate(body, effects);
    }

    // Called after the existing bloodstream interval check, not from a new Update().
    public void ProcessSymptoms(EntityUid body)
    {
        if (_net.IsClient || !TryComp<DeepLagoonNerveEffectsComponent>(body, out var effects))
            return;
        Recalculate(body, effects);
    }

    private float GetFracturePenalty(EntityUid part)
    {
        if (!TryComp<WoundableComponent>(part, out var woundable) || woundable.Bone == null)
            return 0f;

        var brokenPenalty = CompOrNull<BodyPartComponent>(part)?.PartType switch
        {
            BodyPartType.Leg => 0.15f,
            BodyPartType.Foot => 0.06f,
            _ => 0.04f,
        };

        var penalty = 0f;
        foreach (var bone in woundable.Bone.ContainedEntities)
        {
            if (!TryComp<BoneComponent>(bone, out var comp) || TerminatingOrDeleted(bone))
                continue;
            penalty = MathF.Max(penalty, comp.BoneSeverity switch
            {
                BoneSeverity.Cracked => brokenPenalty * 0.5f,
                BoneSeverity.Broken => brokenPenalty,
                _ => 0f,
            });
        }
        return penalty;
    }

    private void Recalculate(EntityUid body, DeepLagoonNerveEffectsComponent effects)
    {
        effects.Parts.RemoveWhere(part => !IsOrganicPart(part)
            || !TryComp<BodyPartComponent>(part, out var pc) || pc.Body != body
            || GetFracturePenalty(part) <= 0f);
        var legPenalty = 0f;
        var otherPenalty = 0f;
        foreach (var part in effects.Parts)
        {
            var penaltyForPart = GetFracturePenalty(part);
            if (CompOrNull<BodyPartComponent>(part)?.PartType is BodyPartType.Leg or BodyPartType.Foot)
                legPenalty += penaltyForPart;
            else
                otherPenalty += penaltyForPart;
        }

        // Preserve the old cap for other bones, but make weight-bearing fractures matter.
        // Analgesia is applied after the cap so morphine can remove the entire penalty.
        var penalty = MathF.Min(0.40f, legPenalty + MathF.Min(0.16f, otherPenalty));
        if (TryComp<DeepLagoonAnalgesiaComponent>(body, out var analgesia))
            penalty *= 1f - analgesia.FractureRelief;
        var speed = 1f - penalty;
        if (effects.SpeedMultiplier != speed)
        {
            effects.SpeedMultiplier = speed;
            Dirty(body, effects);
            _movement.RefreshMovementSpeedModifiers(body);
        }
        if (effects.Parts.Count == 0)
            RemComp<DeepLagoonNerveEffectsComponent>(body);
    }

    private void OnAcutePainSpeed(EntityUid uid, DeepLagoonAcutePainComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(component.SpeedMultiplier, component.SpeedMultiplier);
    }

    private void OnPersistentPainSpeed(EntityUid uid, DeepLagoonTraumaPainComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(component.SpeedMultiplier, component.SpeedMultiplier);
    }

    private void OnRefreshSpeed(EntityUid uid, DeepLagoonNerveEffectsComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(component.SpeedMultiplier, component.SpeedMultiplier);
    }
}
