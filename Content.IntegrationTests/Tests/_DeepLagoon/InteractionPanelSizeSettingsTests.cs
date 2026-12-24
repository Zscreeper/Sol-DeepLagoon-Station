using System.Linq;
using Content.Server._DeepLagoon.BodyCustomization;
using Content.Server._NF.CryoSleep;
using Content.Shared._DeepLagoon.BodyCustomization;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class InteractionPanelSizeSettingsTests
{
    [Test]
    public async Task ReagentsRespectLimitsAndDisableBlocksShrinkingAndCreation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var uid = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var system = entities.System<BodyCustomizationSystem>();
            var breast = BodyCustomizationCatalog.Default("breasts");
            breast.Enabled = true;
            breast.MinimumSize = 2;
            breast.MaximumSize = 4;
            var preferences = entities.GetComponent<InteractionPanelPreferencesComponent>(uid);
            preferences.Profile = new HumanoidCharacterProfile().WithCharacterAppearance(new HumanoidCharacterAppearance { BodyFeatures = [breast] });
            var body = entities.GetComponent<HumanoidAppearanceComponent>(uid);
            body.BodyFeatures = [breast.Clone()];
            system.ApplySizeSettings(uid);
            var sizes = BodyCustomizationCatalog.Sizes("breasts", breast.Shape);
            Assert.That(body.BodyFeatures.Single().Size, Is.EqualTo(sizes[1]));
            system.ApplyDose(uid, "breasts", 1, FixedPoint2.New(100000));
            Assert.That(body.BodyFeatures.Single().Size, Is.EqualTo(sizes[3]));
            system.ApplyDose(uid, "breasts", -1, FixedPoint2.New(100000));
            Assert.That(body.BodyFeatures.Single().Size, Is.EqualTo(sizes[1]));
            system.ApplySizeSettings(uid, "breasts", int.MaxValue);
            Assert.That(body.BodyFeatures.Single().Size, Is.EqualTo(sizes[3]));

            preferences.Profile = preferences.Profile.WithArousalPreferences(new BlueMoonPreferences { ChemicalSizeChanges = false });
            Assert.That(system.ApplyDose(uid, "breasts", -1, FixedPoint2.New(100)), Is.False);
            Assert.That(system.ApplyDose(uid, "breasts", 1, FixedPoint2.New(100)), Is.False);
            Assert.That(system.ApplyDose(uid, "penis", 1, FixedPoint2.New(100)), Is.False);
            Assert.That(body.BodyFeatures.Single().Size, Is.EqualTo(sizes[3]));
            Assert.That(body.BodyFeatures.Any(f => f.Part == "penis" && f.Enabled), Is.False);
            system.ApplySizeSettings(uid, "breasts", 2);
            Assert.That(body.BodyFeatures.Single().Size, Is.EqualTo(sizes[1]), "Manual changes still work with chemicals disabled");

            var absent = BodyCustomizationCatalog.Default("penis");
            absent.MinimumSize = 2; absent.MaximumSize = 2;
            var appearance = preferences.Profile.Appearance.Clone();
            appearance.BodyFeatures.Add(absent);
            preferences.Profile = preferences.Profile.WithCharacterAppearance(appearance)
                .WithArousalPreferences(new BlueMoonPreferences { ChemicalSizeChanges = true });
            system.ApplyDose(uid, "penis", 1, FixedPoint2.New(100));
            var created = body.BodyFeatures.Single(f => f.Part == "penis");
            Assert.That(created.Size, Is.EqualTo(BodyCustomizationCatalog.Sizes("penis", created.Shape)[1]));

            var lifecycle = entities.System<CryoSleepSystem>();
            var owner = new NetUserId(Guid.NewGuid());
            lifecycle.RegisterCharacterSlot(uid, owner, 3);
            Assert.That(lifecycle.TryGetBodyCharacterSlot(uid, owner, out var slot), Is.True);
            Assert.That(slot, Is.EqualTo(3));
            Assert.That(lifecycle.TryGetBodyCharacterSlot(uid, new NetUserId(Guid.NewGuid()), out _), Is.False);
            lifecycle.ForgetCharacterSlot(owner, 3);
            Assert.That(lifecycle.TryGetBodyCharacterSlot(uid, owner, out _), Is.False, "A deleted slot cannot receive an old body's settings");
            entities.DeleteEntity(uid);
        });
        await pair.CleanReturnAsync();
    }
}
