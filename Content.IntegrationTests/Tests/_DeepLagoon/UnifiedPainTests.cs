using System.Linq;
using Content.Server._DeepLagoon.Medical;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.CCVar;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Components;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Pain;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Components;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Body.Part;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Events;
using Content.Shared.Traits.Assorted;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class UnifiedPainTests
{
    [Test]
    public async Task LegacyModeRestoresWoundPainAndClearsNewSymptomsInRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            Assert.That(pair.Server.CfgMan.GetCVar(SurgeryCVars.DeepLagoonPainEnabled), Is.True);
            var patient = e.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), patient);
            var leg = e.System<BodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Leg).First().Id;
            var bone = e.GetComponent<WoundableComponent>(leg).Bone!.ContainedEntities.Single();
            e.System<TraumaSystem>().SetBoneIntegrity(bone, 0);
            var fractureSpeed = e.GetComponent<DeepLagoonNerveEffectsComponent>(patient).SpeedMultiplier;
            var nerve = e.System<ConsciousnessSystem>().GetNerveSystem(patient)!.Value;
            var pain = e.System<PainSystem>();
            pain.TryAddPainModifier(nerve, leg, "ModeTest", 40);
            var baseline = nerve.Comp.Pain;
            var symptoms = e.System<DeepLagoonTraumaPainSystem>();
            symptoms.Process(patient);
            Assert.That(e.GetComponent<DeepLagoonTraumaPainComponent>(patient).Intensity, Is.Positive);
            e.EnsureComponent<DeepLagoonAnalgesiaComponent>(patient).PainRelief = 0.5f;
            e.AddComponent<DeepLagoonReducedPainSensitivityComponent>(patient);
            pain.RefreshPainRelief(patient);
            Assert.That(nerve.Comp.Pain.Float(), Is.EqualTo(baseline.Float() * 0.25f).Within(0.01));
            var acute = e.EnsureComponent<DeepLagoonAcutePainComponent>(patient);
            acute.ShockUntil = pair.Server.Timing.CurTime + TimeSpan.FromSeconds(60);
            acute.SpeedMultiplier = 0.85f;
            pain.RefreshPainRelief(patient);
            Assert.That(nerve.Comp.Pain.Float(), Is.Zero);

            pair.Server.CfgMan.SetCVar(SurgeryCVars.DeepLagoonPainEnabled, false);
            Assert.That(nerve.Comp.Pain, Is.EqualTo(baseline));
            Assert.That(e.HasComponent<DeepLagoonAcutePainComponent>(patient), Is.False);
            Assert.That(e.HasComponent<DeepLagoonTraumaPainComponent>(patient), Is.False);
            Assert.That(e.GetComponent<DeepLagoonNerveEffectsComponent>(patient).SpeedMultiplier, Is.EqualTo(fractureSpeed));
            symptoms.Process(patient);
            pain.RefreshPainRelief(patient);
            Assert.That(e.HasComponent<DeepLagoonTraumaPainComponent>(patient), Is.False);
            Assert.That(nerve.Comp.Pain, Is.EqualTo(baseline));
            // Legacy mode also ignores the new universal numbness multiplier.
            e.AddComponent<PainNumbnessComponent>(patient);
            pain.RefreshPainRelief(patient);
            Assert.That(pain.GetPainMultiplier(patient), Is.EqualTo(1f));
            e.RemoveComponent<PainNumbnessComponent>(patient);

            pair.Server.CfgMan.SetCVar(SurgeryCVars.DeepLagoonPainEnabled, true);
            Assert.That(nerve.Comp.Pain.Float(), Is.EqualTo(baseline.Float() * 0.25f).Within(0.01));
            symptoms.Process(patient);
            Assert.That(e.GetComponent<DeepLagoonTraumaPainComponent>(patient).Intensity, Is.Positive);
            e.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("DLIbuprofen", 0.625f, false)]
    [TestCase("DLTramadol", 0.3125f, false)]
    [TestCase("DLMorphine", 0f, false)]
    [TestCase("DLIbuprofen", 0.3125f, true)]
    [TestCase("DLTramadol", 0.15625f, true)]
    [TestCase("DLMorphine", 0f, true)]
    public async Task MedicineSuppressesWoundPainAndConsciousnessPenalty(string reagent, float remaining, bool surgery)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var patient = e.SpawnEntity("MobHuman", map.GridCoords);
            var torso = e.System<BodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Torso).Single().Id;
            var nerve = e.System<ConsciousnessSystem>().GetNerveSystem(patient)!.Value;
            var pain = e.System<PainSystem>();
            // Both the capped wound contribution and uncapped traumatic contribution must be mitigated.
            pain.TryAddPainModifier(nerve, torso, "TestWound", 100);
            pain.TryAddPainModifier(nerve, torso, "TestTrauma", 20, PainDamageTypes.TraumaticPain);
            Assert.That(nerve.Comp.Pain.Float(), Is.EqualTo(120));
            var consciousness = e.GetComponent<ConsciousnessComponent>(patient);
            var baseline = consciousness.Consciousness.Float() + nerve.Comp.Pain.Float();
            if (surgery)
                e.AddComponent<DeepLagoonReducedPainSensitivityComponent>(patient);

            var solutions = e.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(patient, "chemicals", out var chemicals, out var contents), Is.True);
            Assert.That(solutions.TryAddSolution(chemicals!.Value, new Solution(reagent, 5)), Is.True);
            var medicine = e.System<DeepLagoonTraumaMedicineSystem>();
            medicine.Process(patient, e.GetComponent<BloodstreamComponent>(patient), alive: true);
            Assert.That(nerve.Comp.Pain.Float(), Is.EqualTo(120 * remaining).Within(0.01));
            Assert.That(consciousness.Consciousness.Float(), Is.EqualTo(baseline - 120 * remaining).Within(0.01));

            // Combining weaker medication must not stack with the strongest one.
            solutions.TryAddSolution(chemicals.Value, new Solution("DLIbuprofen", 1));
            medicine.Process(patient, e.GetComponent<BloodstreamComponent>(patient), alive: true);
            Assert.That(nerve.Comp.Pain.Float(), Is.EqualTo(120 * remaining).Within(0.01));

            solutions.RemoveAllSolution(chemicals.Value);
            medicine.Process(patient, e.GetComponent<BloodstreamComponent>(patient), alive: true);
            Assert.That(nerve.Comp.Pain.Float(), Is.EqualTo(surgery ? 60 : 120).Within(0.01));
            Assert.That(nerve.Comp.LastPainThreshold, Is.EqualTo(nerve.Comp.Pain),
                "Withdrawal must not count as a fresh impact for pain reflexes");
            e.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PainNumbnessSuppressesBothSystemsButKeepsInjuryAndHiddenHealth()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var patient = e.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), patient);
            var leg = e.System<BodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Leg).First().Id;
            var bone = e.GetComponent<WoundableComponent>(leg).Bone!.ContainedEntities.Single();
            e.System<TraumaSystem>().SetBoneIntegrity(bone, 0);
            var fractureSpeed = e.GetComponent<DeepLagoonNerveEffectsComponent>(patient).SpeedMultiplier;
            Assert.That(fractureSpeed, Is.LessThan(1f));
            var nerve = e.System<ConsciousnessSystem>().GetNerveSystem(patient)!.Value;
            var pain = e.System<PainSystem>();
            pain.TryAddPainModifier(nerve, leg, "TestPain", 20);
            var symptoms = e.System<DeepLagoonTraumaPainSystem>();
            symptoms.Process(patient);
            Assert.That(e.GetComponent<DeepLagoonTraumaPainComponent>(patient).Intensity, Is.Positive);

            e.AddComponent<PainNumbnessComponent>(patient);
            pain.RefreshPainRelief(patient);
            symptoms.Process(patient);
            Assert.That(nerve.Comp.Pain.Float(), Is.Zero);
            var state = e.GetComponent<DeepLagoonTraumaPainComponent>(patient);
            Assert.That(state.Intensity, Is.Zero);
            Assert.That(state.SpeedMultiplier, Is.EqualTo(1f));
            Assert.That(e.GetComponent<DeepLagoonNerveEffectsComponent>(patient).SpeedMultiplier, Is.EqualTo(fractureSpeed));
            Assert.That(e.GetComponent<BoneComponent>(bone).BoneIntegrity.Float(), Is.Zero);
            var health = new BeforeAlertSeverityCheckEvent("HumanHealth", 3);
            e.EventBus.RaiseLocalEvent(patient, health);
            Assert.That(health.CancelUpdate, Is.True);

            e.RemoveComponent<PainNumbnessComponent>(patient);
            pain.RefreshPainRelief(patient);
            symptoms.Process(patient);
            Assert.That(nerve.Comp.Pain.Float(), Is.EqualTo(20));
            Assert.That(state.Intensity, Is.Positive);
            e.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TemporarySuppressionPreservesPainDecayAndShockRecovery()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        EntityUid patient = default;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            patient = e.SpawnEntity("MobHuman", map.GridCoords);
            var torso = e.System<BodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Torso).Single().Id;
            var nerve = e.System<ConsciousnessSystem>().GetNerveSystem(patient)!.Value;
            var pain = e.System<PainSystem>();
            pain.TryAddPainModifier(nerve, torso, "TestPain", 40);
            pain.StartPainDecay(nerve, nerve.Comp.UnmitigatedPain, TimeSpan.FromSeconds(20));
            e.EnsureComponent<DeepLagoonAcutePainComponent>(patient).ShockUntil = pair.Server.Timing.CurTime + TimeSpan.FromSeconds(2);
            pain.RefreshPainRelief(patient);
            Assert.That(nerve.Comp.Pain.Float(), Is.Zero);
        });
        await pair.RunTicksSync(pair.SecondsToTicks(3));
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var nerve = e.System<ConsciousnessSystem>().GetNerveSystem(patient)!.Value;
            Assert.That(nerve.Comp.Pain.Float(), Is.InRange(32f, 35f),
                "Pain must return after shock expires, with decay elapsed during suppression");
            Assert.That(nerve.Comp.PainReliefMultiplier, Is.EqualTo(1f));
            e.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OrganexCanBeMixedWithoutBecomingIbuprofen(bool incremental)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var beaker = e.SpawnEntity("Beaker", MapCoordinates.Nullspace);
            var solutions = e.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetRefillableSolution(beaker, out var holder, out var contents), Is.True);
            var input = new Solution();
            // Add one of the shared reactants last, as in ordinary dispenser use.
            foreach (var (reagent, amount) in new[]
            {
                ("Tricordrazine", 5), ("TranexamicAcid", 4), ("Omnizine", 10), ("Kelotane", 3), ("Inaprovaline", 3),
            })
            {
                if (incremental)
                    solutions.TryAddSolution(holder!.Value, new Solution(reagent, amount));
                else
                    input.AddReagent(reagent, amount);
            }
            if (!incremental)
                solutions.TryAddSolution(holder!.Value, input);
            e.System<ChemicalReactionSystem>().FullyReactSolution(holder!.Value);
            Assert.That(contents!.GetTotalPrototypeQuantity("DLOrganex"), Is.EqualTo(FixedPoint2.New(2)));
            Assert.That(contents.GetTotalPrototypeQuantity("DLIbuprofen"), Is.EqualTo(FixedPoint2.Zero));
            e.DeleteEntity(beaker);
        });
        await pair.CleanReturnAsync();
    }
}
