using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._DeepLagoon.BodyCustomization;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;

namespace Content.Tests._DeepLagoon;

[TestFixture]
public sealed class BodyCustomizationTests
{
    [Test]
    public void VisibilityPreferencesStayIndependentWhenSavingTheLobbyProfile()
    {
        var butt = BodyCustomizationCatalog.Default("butt");
        var anus = BodyCustomizationCatalog.Default("anus");
        butt.Enabled = anus.Enabled = true;
        butt.Visibility = 1;
        anus.Visibility = 2;
        var saved = BodyCustomizationCatalog.SanitizeForEditor([butt, anus]);
        Assert.That(saved.Single(f => f.Part == "anus").Visibility, Is.EqualTo(2));
        Assert.That(saved.Single(f => f.Part == "butt").Visibility, Is.EqualTo(1));
    }

    [TestCase("butt")]
    [TestCase("belly")]
    [TestCase("breasts")]
    [TestCase("anus")]
    [TestCase("penis")]
    public void PlayerBoundsConstrainBothDirectionsAndClampImmediately(string part)
    {
        foreach (var shape in BodyCustomizationCatalog.Parts[part].Keys)
        {
            var feature = BodyCustomizationCatalog.Default(part);
            feature.Shape = shape;
            feature.Enabled = true;
            var sizes = BodyCustomizationCatalog.Sizes(part, shape);
            feature.MinimumSize = 2;
            feature.MaximumSize = Math.Min(4, sizes.Length);
            feature.Size = sizes.Last();
            BodyCustomizationCatalog.ClampSize(feature);
            Assert.That(feature.Size, Is.EqualTo(sizes[feature.MaximumSize - 1]));
            Assert.That(BodyCustomizationCatalog.Resize([feature], part, 1), Is.False);
            for (var i = 0; i < sizes.Length + 2; i++) BodyCustomizationCatalog.Resize([feature], part, -1);
            Assert.That(feature.Size, Is.EqualTo(sizes[1]));
            Assert.That(BodyCustomizationCatalog.Resize([feature], part, -1), Is.False);
            feature.MinimumSize = int.MaxValue;
            feature.MaximumSize = -1;
            Assert.That(BodyCustomizationCatalog.SizeBounds(feature), Is.EqualTo((sizes.Length, sizes.Length)));
        }
    }

    [TestCase("butt", "0", null)]
    [TestCase("butt", "1", null)]
    [TestCase("butt", "2", "1")]
    [TestCase("butt", "4", "3")]
    [TestCase("butt", "8", "3")]
    [TestCase("belly", "1", null)]
    [TestCase("belly", "2", "1")]
    [TestCase("belly", "10", "2")]
    [TestCase("breasts", "a", null)]
    [TestCase("breasts", "b", "a")]
    [TestCase("breasts", "j", "i")]
    [TestCase("breasts", "impossible", "i")]
    [TestCase("penis", "1", null)]
    [TestCase("penis", "2", "1")]
    [TestCase("penis", "5", "2")]
    public void ClothingCapsThenCompressesWithoutChangingBareSize(string part, string size, string expected)
    {
        var feature = BodyCustomizationCatalog.Default(part);
        feature.Enabled = true;
        feature.Size = size;
        Assert.That(BodyCustomizationCatalog.ForClothing(feature)?.Size, Is.EqualTo(expected));
        Assert.That(feature.Size, Is.EqualTo(size));
        feature.ShowThroughClothing = false;
        Assert.That(BodyCustomizationCatalog.ForClothing(feature), Is.Null);
        feature.ShowThroughClothing = true;
        feature.Visibility = 2;
        Assert.That(BodyCustomizationCatalog.ForClothing(feature), Is.Null);
    }

    [Test]
    public void ClothingPreferenceIsIndependentAndOldProfilesKeepTheirDefault()
    {
        var original = BodyCustomizationCatalog.Default("breasts");
        var changed = original.Clone();
        changed.ShowThroughClothing = false;
        Assert.That(changed.ContentEquals(original), Is.False);
        Assert.That(BodyCustomizationCatalog.SanitizeForEditor([changed]).Single().ShowThroughClothing, Is.False);
        var legacy = System.Text.Json.JsonSerializer.Deserialize<BodyFeature>("{\"Part\":\"breasts\",\"Shape\":\"pair\",\"Size\":\"b\"}")!;
        Assert.That(legacy.ShowThroughClothing, Is.True);
        Assert.That(BodyCustomizationCatalog.SpriteState(legacy, "FRONT", true), Is.EqualTo("breasts_pair_b_0_FRONT"));
        legacy.Part = "penis"; legacy.Shape = "human"; legacy.Size = "2";
        Assert.That(BodyCustomizationCatalog.SpriteState(legacy, "FRONT", true), Is.EqualTo("penis_human_2_1_FRONT"));
    }

    [Test]
    public void LobbyLimitsDoNotRestrictRuntimeSizesOrMutateSavedInput()
    {
        var features = BodyCustomizationCatalog.Order.Select(BodyCustomizationCatalog.Default).ToList();
        foreach (var part in features) part.Enabled = true;
        foreach (var part in features) part.Size = BodyCustomizationCatalog.Sizes(part.Part, part.Shape).Last();
        var editor = BodyCustomizationCatalog.SanitizeForEditor(features);
        foreach (var (part, maximum) in new[] { ("butt", "4"), ("belly", "3"), ("breasts", "j"), ("anus", "1"), ("penis", "3") })
        {
            Assert.That(editor.Single(f => f.Part == part).Size, Is.EqualTo(maximum));
            Assert.That(BodyCustomizationCatalog.Resize(editor, part, 1), Is.True);
            Assert.That(editor.Single(f => f.Part == part).Size, Is.Not.EqualTo(maximum));
        }
        Assert.That(features.Single(f => f.Part == "breasts").Size, Is.EqualTo("impossible"));
        Assert.That(BodyCustomizationCatalog.Sanitize(editor).Single(f => f.Part == "breasts").Size, Is.EqualTo("k"));
        foreach (var shape in BodyCustomizationCatalog.Parts["breasts"].Keys)
            Assert.That(BodyCustomizationCatalog.EditorSizes("breasts", shape).Last(), Is.EqualTo("j"));
        Assert.That(BodyCustomizationCatalog.Resize(editor, "womb", 1), Is.False);
        Assert.That(BodyCustomizationCatalog.Resize(editor, "penis", 10), Is.False);
        var penis = editor.Single(f => f.Part == "penis");
        penis.Enabled = false;
        Assert.That(BodyCustomizationCatalog.Resize(editor, "penis", 1), Is.False);
    }

    [Test]
    public void EditingOtherAppearanceFieldsPreservesAnatomyAndClonesTheDraft()
    {
        var breast = BodyCustomizationCatalog.Default("breasts");
        breast.Enabled = true; breast.Size = "g";
        breast.SecondaryEnabled = true; breast.SecondaryColor = "#FF3300";
        var appearance = new HumanoidCharacterAppearance { BodyFeatures = [breast], PlantigradeLegs = true };
        var changed = appearance.WithSkinColor(Robust.Shared.Maths.Color.Blue).WithWidth(1.1f);
        Assert.That(changed.BodyFeatures.Single().ContentEquals(breast), Is.True);
        changed.BodyFeatures[0].Size = "a";
        Assert.That(appearance.BodyFeatures.Single().Size, Is.EqualTo("g"));
        Assert.That(changed.PlantigradeLegs, Is.True);
        var alternate = appearance.Clone();
        alternate.PlantigradeLegs = false;
        Assert.That(alternate.Equals(appearance), Is.False);
        Assert.That(alternate.MemberwiseEquals(appearance), Is.False);
        Assert.That(appearance.MemberwiseEquals(changed), Is.False);
    }

    [Test]
    public void ImportedProfilesCannotSelectResourcePathsOrInvalidScales()
    {
        var sanitized = BodyCustomizationCatalog.Sanitize([
            new() { Part = "penis", Shape = "../../other", Size = "bad", Scale = float.NaN, Color = "bad", Visibility = 900 },
            new() { Part = "penis", Enabled = true }, new() { Part = "unknown" },
            new() { Part = "womb", Shape = "external", Size = "missing", Scale = float.PositiveInfinity },
        ]);
        Assert.That(sanitized, Has.Count.EqualTo(2));
        var external = sanitized.Single(f => f.Part == "penis");
        Assert.That(BodyCustomizationCatalog.Parts["penis"][external.Shape].ContainsKey(external.Size), Is.True);
        Assert.That(external.Scale, Is.EqualTo(1));
        Assert.That(external.Visibility, Is.EqualTo(2));
        Assert.That(sanitized.Single(f => f.Part == "womb").Shape, Is.EqualTo("internal"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExistingSqliteDatabaseUpgradesAndSavesAllEightParts(bool plantigradeLegs)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteServerDbContext>().UseSqlite(connection).Options;
        var user = new NetUserId(Guid.NewGuid());
        await using (var context = new SqliteServerDbContext(options))
        {
            await context.GetService<IMigrator>().MigrateAsync("20261012090000_DeepLagoonTattoos");
            await context.Database.MigrateAsync();
            context.Preference.Add(new Preference { UserId = user.UserId, AdminOOCColor = "#FFFFFF" });
            await context.SaveChangesAsync();
            Assert.That(context.Database.HasPendingModelChanges(), Is.False);
        }
        var database = new ServerDbSqlite(() => options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        var features = BodyCustomizationCatalog.Order.Select(BodyCustomizationCatalog.Default).ToList();
        foreach (var feature in features)
        {
            feature.Enabled = true;
            feature.ShowThroughClothing = Array.IndexOf(BodyCustomizationCatalog.Order, feature.Part) % 2 == 0;
        }
        var breast = features.Single(f => f.Part == "breasts");
        breast.SecondaryEnabled = true; breast.SecondaryColor = "#4466FF";
        breast.MinimumSize = 2; breast.MaximumSize = 5;
        var profile = new HumanoidCharacterProfile().WithCharacterAppearance(new HumanoidCharacterAppearance { BodyFeatures = features, PlantigradeLegs = plantigradeLegs })
            .WithArousalPreferences(new Content.Shared._DeepLagoon.InteractionPanel.BlueMoonPreferences { ChemicalSizeChanges = false })
            .WithInteractionPanelConsent(Content.Shared._DeepLagoon.InteractionPanel.InteractionPanelCategory.Vore,
                Content.Shared._DeepLagoon.InteractionPanel.InteractionPanelConsent.No);
        await database.SaveCharacterSlotAsync(user, profile, 0);
        await database.SaveCharacterSlotAsync(user, new HumanoidCharacterProfile(), 1);
        var loaded = await database.GetPlayerPreferencesAsync(user);
        var saved = (HumanoidCharacterProfile) loaded!.Characters[0];
        Assert.That(BodyCustomizationCatalog.ContentEquals(saved.Appearance.BodyFeatures, features), Is.True);
        Assert.That(saved.Appearance.BodyFeatures, Has.Count.EqualTo(8));
        Assert.That(saved.ArousalPreferences.ChemicalSizeChanges, Is.False);
        Assert.That(saved.VoreConsent, Is.EqualTo(Content.Shared._DeepLagoon.InteractionPanel.InteractionPanelConsent.No));
        Assert.That(((HumanoidCharacterProfile) loaded.Characters[1]).ArousalPreferences.ChemicalSizeChanges, Is.True);
        Assert.That(saved.Appearance.PlantigradeLegs, Is.EqualTo(plantigradeLegs));
        saved.Appearance.PlantigradeLegs = !plantigradeLegs;
        await database.SaveCharacterSlotAsync(user, saved, 0);
        var reloaded = await database.GetPlayerPreferencesAsync(user);
        Assert.That(((HumanoidCharacterProfile) reloaded!.Characters[0]).Appearance.PlantigradeLegs, Is.EqualTo(!plantigradeLegs));
    }

    [Test]
    public void PostgresMigrationMatchesModelAndOnlyAddsCosmeticData()
    {
        var options = new DbContextOptionsBuilder<PostgresServerDbContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused").Options;
        using var context = new PostgresServerDbContext(options);
        Assert.That(context.Database.HasPendingModelChanges(), Is.False);
        var sql = context.GetService<IMigrator>().GenerateScript("20261012090000_DeepLagoonTattoos", "20261012120000_DeepLagoonBodyCustomization");
        Assert.That(sql, Does.Contain("ADD body_features_json text"));
        Assert.That(sql, Does.Not.Contain("DROP TABLE"));
        var legSql = context.GetService<IMigrator>().GenerateScript("20261017163633_ArtArchive", "20261021190000_PlantigradeLegPreference");
        Assert.That(legSql, Does.Contain("ADD plantigrade_legs boolean NOT NULL DEFAULT FALSE"));
    }
}
