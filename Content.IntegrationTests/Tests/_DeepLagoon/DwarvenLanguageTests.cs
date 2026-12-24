using System.Linq;
using Content.Server._EinsteinEngines.Language;
using Content.Shared._EinsteinEngines.Language;
using Content.Shared._EinsteinEngines.Language.Components.Translators;
using Content.Shared._EinsteinEngines.Language.Systems;
using Content.Shared.Traits;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class DwarvenLanguageTests
{
    [Test]
    public async Task NativeSpeakerCannotBuyLanguageAndTranslatorSupportsBothDirections()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var entities = pair.Server.EntMan;
            var trait = prototypes.Index<TraitPrototype>("Dwarven");
            Assert.That(trait.SpeciesBlacklist.Contains("Dwarf"));
            Assert.That(trait.LanguagesSpoken, Does.Contain("Dwarven"));
            Assert.That(trait.LanguagesUnderstood, Does.Contain("Dwarven"));
            Assert.That(prototypes.Index<EntityPrototype>("MobDwarf").TryGetComponent<LanguageKnowledgeComponent>(
                out var native, entities.ComponentFactory));
            Assert.That(prototypes.Index<EntityPrototype>("DwarvenTranslator").TryGetComponent<HandheldTranslatorComponent>(
                out var translator, entities.ComponentFactory));
            foreach (var id in new[] { "TauCetiBasic", "Dwarven" })
            {
                Assert.That(native!.SpokenLanguages.Contains(id) && native.UnderstoodLanguages.Contains(id));
                Assert.That(translator!.SpokenLanguages.Contains(id) && translator.UnderstoodLanguages.Contains(id));
            }

            var language = prototypes.Index<LanguagePrototype>("Dwarven");
            var runes = entities.System<SharedLanguageSystem>().ObfuscateSpeech("Кирка", language);
            Assert.That(runes, Is.Not.Empty);
            Assert.That(runes.All(c => c is >= 'ᚠ' and <= 'ᛪ'));
        });
        await pair.CleanReturnAsync();
    }
}
