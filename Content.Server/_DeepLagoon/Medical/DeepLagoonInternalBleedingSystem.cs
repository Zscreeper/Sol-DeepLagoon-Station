using Content.Server.Body.Components;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.CCVar;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared.Body.Part;
using Content.Shared.FixedPoint;
using Robust.Shared.Configuration;

namespace Content.Server._DeepLagoon.Medical;

public sealed class DeepLagoonInternalBleedingSystem : EntitySystem
{
    [Dependency] private DeepLagoonNerveEffectsSystem _dlNerveEffects = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TraumaBloodlossComponent, TraumaInducedEvent>(OnTraumaInduced);
        SubscribeLocalEvent<WoundableComponent, DeepLagoonWoundableAttachedEvent>(OnPartAdded);
    }

    private void OnTraumaInduced(Entity<TraumaBloodlossComponent> ent, ref TraumaInducedEvent args)
    {
        if (args.Trauma.Comp.HoldingWoundable is { } part)
            TrackPart(part);
    }

    private void OnPartAdded(Entity<WoundableComponent> ent, ref DeepLagoonWoundableAttachedEvent args)
    {
        if (GetPartRate(ent.Comp, out _) > 0f)
            TrackPart(ent.Owner);
        _dlNerveEffects.TrackPart(ent.Owner);
    }

    private void TrackPart(EntityUid part)
    {
        if (!_dlNerveEffects.IsOrganicPart(part)
            || !TryComp<BodyPartComponent>(part, out var partComp) || partComp.Body is not { } body
            || !HasComp<BloodstreamComponent>(body) || TerminatingOrDeleted(body))
            return;

        var bleeding = EnsureComp<DeepLagoonInternalBleedingComponent>(body);
        if (!bleeding.Parts.Contains(part))
            bleeding.Parts.Add(part);
    }

    // Called only by the existing BloodstreamSystem after its per-entity interval check.
    public float GetRate(EntityUid body)
    {
        _dlNerveEffects.ProcessSymptoms(body);
        if (!TryComp<DeepLagoonInternalBleedingComponent>(body, out var bleeding))
            return 0f;

        if (!_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled))
        {
            bleeding.ActiveChestBleed = false;
            bleeding.ChestBleedElapsed = TimeSpan.Zero;
            bleeding.PendingBloodLoss = 0f;
            return 0f;
        }

        var rate = 0f;
        bleeding.ActiveChestBleed = false;
        for (var i = bleeding.Parts.Count - 1; i >= 0; i--)
        {
            var part = bleeding.Parts[i];
            if (TerminatingOrDeleted(part) || !TryComp<BodyPartComponent>(part, out var partComp)
                || partComp.Body != body || !TryComp<WoundableComponent>(part, out var woundable)
                || !_dlNerveEffects.IsOrganicPart(part, woundable))
            {
                bleeding.Parts.RemoveAt(i);
                continue;
            }

            var partRate = GetPartRate(woundable, out var activeBleed);
            if (partComp.PartType == BodyPartType.Torso && activeBleed)
                bleeding.ActiveChestBleed = true;
            if (partRate <= 0f)
                bleeding.Parts.RemoveAt(i);
            else
                rate += partRate;
        }

        if (!bleeding.ActiveChestBleed)
            bleeding.ChestBleedElapsed = TimeSpan.Zero;

        if (bleeding.Parts.Count == 0)
            RemComp<DeepLagoonInternalBleedingComponent>(body);

        // Multiple injuries remain treatable, but never increase internal loss without limit.
        if (HasComp<DeepLagoonReinforcedVesselsComponent>(body))
            rate *= 0.8f;
        var cappedRate = MathF.Min(rate, 1.5f);
        if (TryComp<DeepLagoonAnalgesiaComponent>(body, out var analgesia))
            cappedRate *= 1f - analgesia.BleedingRelief;
        return cappedRate;
    }

    // This is independent of the normal internal bleeding rate and analgesia.
    public bool ShouldCoughBlood(EntityUid body, TimeSpan elapsed, bool alive)
    {
        if (!TryComp<DeepLagoonInternalBleedingComponent>(body, out var bleeding))
            return false;

        if (!alive || !_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled) || !bleeding.ActiveChestBleed)
        {
            bleeding.ChestBleedElapsed = TimeSpan.Zero;
            return false;
        }

        bleeding.ChestBleedElapsed += elapsed;
        var interval = TimeSpan.FromMinutes(1);
        if (bleeding.ChestBleedElapsed < interval)
            return false;

        bleeding.ChestBleedElapsed -= interval;
        return true;
    }

    public FixedPoint2 AccumulateBloodLoss(EntityUid body, float amount)
    {
        if (!TryComp<DeepLagoonInternalBleedingComponent>(body, out var bleeding))
            return FixedPoint2.Zero;

        bleeding.PendingBloodLoss += amount;
        var loss = FixedPoint2.New(bleeding.PendingBloodLoss);
        bleeding.PendingBloodLoss -= loss.Float();
        return loss;
    }

    private float GetPartRate(WoundableComponent woundable, out bool activeBleed)
    {
        activeBleed = false;
        var rate = 0f;
        if (woundable.Wounds == null)
            return rate;

        foreach (var wound in woundable.Wounds.ContainedEntities)
        {
            if (!TryComp<TraumaInflicterComponent>(wound, out var inflicter))
                continue;

            foreach (var trauma in inflicter.TraumaContainer.ContainedEntities)
            {
                if (!TerminatingOrDeleted(trauma) && !EntityManager.IsQueuedForDeletion(trauma)
                    && TryComp<TraumaBloodlossComponent>(trauma, out var bloodloss))
                {
                    // A sealed vessel still leaks a little around an embedded fragment.
                    var stabilized = HasComp<DeepLagoonStabilizedBleedingComponent>(trauma);
                    activeBleed |= !stabilized && bloodloss.Amount > 0f;
                    var multiplier = stabilized ? 0.1f : 1f;
                    rate += MathF.Max(0f, bloodloss.Amount) * multiplier;
                }
            }
        }

        return rate;
    }
}
