using Content.Server.Body.Components;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.CCVar;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Damage;
using Robust.Shared.Configuration;

namespace Content.Server._DeepLagoon.Medical;

public sealed class DeepLagoonTraumaMedicineSystem : EntitySystem
{
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private TraumaSystem _trauma = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private DeepLagoonNerveEffectsSystem _anatomy = default!;
    [Dependency] private SlowOnDamageSystem _slowOnDamage = default!;
    [Dependency] private PainSystem _pain = default!;

    // Reuse the blood update interval. No global query or per-frame server work.
    public void Process(EntityUid body, BloodstreamComponent bloodstream, bool alive)
    {
        if (!alive || !HasComp<DeepLagoonOrganicPhysiologyComponent>(body)
            || !_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled)
            || !_solutions.ResolveSolution(body, bloodstream.ChemicalSolutionName,
                ref bloodstream.ChemicalSolution, out var solution))
        {
            Clear(body);
            return;
        }

        float ibuprofen = 0f, tramadol = 0f, morphine = 0f, organex = 0f, desoxy = 0f, omnizine = 0f;
        foreach (var (reagent, quantity) in solution.Contents)
        {
            switch (reagent.Prototype)
            {
                case "DLIbuprofen": ibuprofen += quantity.Float(); break;
                case "DLTramadol": tramadol += quantity.Float(); break;
                case "DLMorphine": morphine += quantity.Float(); break;
                case "DLOrganex": organex += quantity.Float(); break;
                case "Desoxyephedrine": desoxy += quantity.Float(); break;
                case "Omnizine": omnizine += quantity.Float(); break;
            }
        }

        // Full effect above one unit; taper off as the last unit is metabolized.
        // Overdosing never provides a stronger effect. Different analgesics do not stack.
        var i = Math.Clamp(ibuprofen, 0f, 1f);
        var t = Math.Clamp(tramadol, 0f, 1f);
        var m = Math.Clamp(morphine, 0f, 1f);
        var pain = MathF.Max(i * 0.375f, MathF.Max(t * 0.6875f, m));
        // A 16% fracture penalty becomes 10%, 5%, or 0% respectively.
        var fracture = MathF.Max(i * 0.375f, MathF.Max(t * 0.6875f, m));
        var bleeding = MathF.Max(i * 0.25f, MathF.Max(t * 0.50f, m * 0.75f));
        var d = Math.Clamp(desoxy, 0f, 1f);
        var o = Math.Clamp(omnizine, 0f, 1f);
        pain = MathF.Max(pain, MathF.Max(d * 0.70f, o * 0.50f));
        fracture = MathF.Max(fracture, MathF.Max(d * 0.30f, o * 0.20f));
        if (pain > 0f)
        {
            var state = EnsureComp<DeepLagoonAnalgesiaComponent>(body);
            var painChanged = state.PainRelief != pain;
            var fractureChanged = state.FractureRelief != fracture;
            state.PainRelief = pain;
            state.FractureRelief = fracture;
            state.BleedingRelief = bleeding;
            _slowOnDamage.SetAnalgesicRelief(body,
                MathF.Max(i * 0.20f, MathF.Max(t * 0.35f, m * 0.60f)));

            // Recalculate only when the effective analgesic strength changes.
            if (fractureChanged)
                _anatomy.ProcessSymptoms(body);
            if (painChanged)
                _pain.RefreshPainRelief(body);
            if (painChanged && TryComp<DeepLagoonTraumaPainComponent>(body, out var traumaPain))
                traumaPain.NextUpdate = default;
        }
        else
            Clear(body);

        // Never repair eyes or brain, dead/destroyed organs or cybernetic organs.
        // Use the same organic repair API as the existing organ medicines.
        var organRate = organex < 12f ? Math.Clamp(organex, 0f, 1f) * 0.0225f : 0f;
        var morphineRate = morphine < 8f ? Math.Clamp(morphine, 0f, 1f) * 0.0015f : 0f;
        var rate = MathF.Max(organRate, morphineRate);
        if (rate <= 0f)
            return;
        var elapsed = (float) bloodstream.UpdateInterval.TotalSeconds;
        foreach (var (id, organ) in _body.GetBodyOrgans(body))
        {
            if (organ.Body != body || organ.SlotId is "brain" or "eye" or "eyes"
                || !_anatomy.IsOrganicOrgan(id))
                continue;
            _trauma.HealOrganicOrganDamage(id, organ,
                FixedPoint2.New(organ.IntegrityCap.Float() * rate * elapsed));
        }
    }

    private void Clear(EntityUid body)
    {
        _slowOnDamage.SetAnalgesicRelief(body, 0f);
        if (!HasComp<DeepLagoonAnalgesiaComponent>(body))
            return;
        RemComp<DeepLagoonAnalgesiaComponent>(body);
        _pain.RefreshPainRelief(body);
        _anatomy.ProcessSymptoms(body);
        if (TryComp<DeepLagoonTraumaPainComponent>(body, out var traumaPain))
            traumaPain.NextUpdate = default;
    }
}
