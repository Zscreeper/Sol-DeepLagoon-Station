using System.Linq;
using Content.Server._DeepLagoon.Medical;
using Content.Server._Shitmed.Medical.Surgery;
using Content.Server.Body.Systems;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Body.Part;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class TraumaTreatmentTests
{
    [Test]
    public async Task NerveTraumaCannotBeInflicted()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var patient = entities.SpawnEntity("MobHuman", map.GridCoords);
            var part = entities.System<BodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Torso).Single().Id;
            var woundable = entities.GetComponent<WoundableComponent>(part);
            var trauma = entities.System<TraumaSystem>();
            Assert.That(trauma.TryInflictTrauma((part, woundable), "NerveDamage", 80), Is.False);
            Assert.That(trauma.HasWoundableTrauma(part, "NerveDamage"), Is.False);
            entities.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("BoneDamage", "MendBones", "MendBones")]
    [TestCase("OrganDamage", "HealOrgans", "HealOrgans")]
    [TestCase("VeinsDamage", "StopInternalBleeding", "RepairVessels")]
    [TestCase("Shrapnel", "ExtractForeignBody", "ExtractForeignBody")]
    public async Task RepairClearsInjuryAndOperation(string injury, string operation, string step)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var patient = entities.SpawnEntity("MobHuman", map.GridCoords);
            var body = entities.System<BodySystem>();
            var part = body.GetBodyChildrenOfType(patient, BodyPartType.Torso).Single().Id;
            var woundable = entities.GetComponent<WoundableComponent>(part);
            var trauma = entities.System<TraumaSystem>();
            var surgery = entities.System<SurgerySystem>();
            var procedure = surgery.GetSingleton("DLSurgery" + operation).Value;
            var treatment = surgery.GetSingleton("DLSurgeryStep" + step).Value;
            bool Offered()
            {
                var valid = new SurgeryValidEvent(patient, part);
                entities.EventBus.RaiseLocalEvent(procedure, ref valid);
                return !valid.Cancelled;
            }

            Assert.That(Offered(), Is.False);
            if (injury == "BoneDamage")
            {
                var boneId = woundable.Bone.ContainedEntities.Single();
                var bone = entities.GetComponent<BoneComponent>(boneId);
                trauma.SetBoneIntegrity(boneId, 25);
                Assert.That(bone.BoneSeverity, Is.EqualTo(BoneSeverity.Damaged));
                trauma.SetBoneIntegrity(boneId, 10);
                Assert.That(bone.BoneSeverity, Is.EqualTo(BoneSeverity.Cracked));
                trauma.SetBoneIntegrity(boneId, bone.IntegrityCap);
            }
            Assert.That(trauma.TryInflictTrauma((part, woundable), injury, 80), Is.True);
            Assert.That(Offered(), Is.True);
            Assert.That(trauma.HasWoundableTrauma(part, injury), Is.True);
            if (injury == "BoneDamage")
                Assert.That(entities.GetComponent<BoneComponent>(woundable.Bone.ContainedEntities.Single()).BoneSeverity,
                    Is.EqualTo(BoneSeverity.Broken));
            if (injury == "VeinsDamage")
                Assert.That(entities.System<DeepLagoonInternalBleedingSystem>().GetRate(patient), Is.Positive);

            var completed = new SurgeryStepEvent(patient, patient, part, [], procedure);
            entities.EventBus.RaiseLocalEvent(treatment, ref completed);
            Assert.That(Offered(), Is.False);
            Assert.That(trauma.HasWoundableTrauma(part, injury), Is.False);
            if (injury == "BoneDamage")
                Assert.That(entities.GetComponent<BoneComponent>(woundable.Bone.ContainedEntities.Single()).BoneSeverity,
                    Is.EqualTo(BoneSeverity.Normal));
            Assert.That(entities.System<DeepLagoonNerveEffectsSystem>().GetInjury(part), Is.Zero);
            Assert.That(entities.System<DeepLagoonInternalBleedingSystem>().GetRate(patient), Is.Zero);
            entities.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }
}
