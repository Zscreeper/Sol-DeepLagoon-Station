#nullable enable
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
using Content.Client.Lobby.UI.Loadouts;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.Graphics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.DiscordLink;
using Content.Shared._DeepLagoon.DiscordLink;
using Content.Shared._DeepLagoon.Loadouts;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Localization;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class DiscordBoostLoadoutTests
{
    [TestPrototypes]
    private const string Prototypes = """
        - type: loadout
          id: TestDiscordBoosterLoadout
          personalRequirements:
          - kind: DiscordBoostRequirement

        - type: loadout
          id: TestBoostyTier1
          personalDonor: Boosty
          personalDonorTier: 1
          personalItems: [ClothingUniformJumpsuitColorGrey]
        - type: loadout
          id: TestBoostyTier2
          personalDonor: Boosty
          personalDonorTier: 2
          personalItems: [ClothingUniformJumpsuitColorGrey]
        - type: loadout
          id: TestBoostyTier3
          personalDonor: Boosty
          personalDonorTier: 3
          personalItems: [ClothingUniformJumpsuitColorGrey]
        """;

    [Test]
    public async Task PaidImpulseRemainsAvailableBetweenStatusUpdates()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var now = DateTimeOffset.UtcNow;
        var unixTime = now.ToUnixTimeSeconds();
        var (tier, expiresAt) = DiscordLinkSystem.ResolveBoostyStatus(default, (2, now.UtcDateTime.AddMonths(1)), unixTime);
        var remaining = DiscordLinkSystem.BoostyStatusSeconds(expiresAt, unixTime);
        Assert.That(tier, Is.EqualTo(1));
        Assert.That(remaining, Is.GreaterThan(DiscordLinkSystem.BoostStatusRefreshSeconds));

        var network = server.ResolveDependency<IEntityManager>().EntityNetManager!;
        await server.WaitPost(() =>
        {
            var session = server.ResolveDependency<Robust.Server.Player.IPlayerManager>().Sessions.Single();
            network.SendSystemNetworkMessage(new DiscordBoostStatusEvent(0, tier, remaining, spark: true), session.Channel);
        });
        await pair.RunTicksSync(5);

        await pair.Client.WaitAssertion(() =>
        {
            var local = pair.Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalSession;
            var supporters = pair.Client.ResolveDependency<IEntitySystemManager>().GetEntitySystem<SharedDiscordBoostSystem>();
            Assert.That(supporters.GetProductTier(local), Is.EqualTo(2));

            // Advance the received deadline without sleeping or delivering another server event.
            var expiry = supporters.GetType().GetField("_boostyExpiresAt", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var receivedDeadline = (DateTime) expiry.GetValue(supporters)!;
            expiry.SetValue(supporters, receivedDeadline.AddSeconds(-DiscordLinkSystem.BoostStatusRefreshSeconds));
            Assert.That(supporters.GetProductTier(local), Is.EqualTo(2));
            Assert.That(supporters.GetLoadoutPointBonus(local), Is.GreaterThanOrEqualTo(6));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public void BoostyStatusUsesTheExpiryOfTheEffectiveTier()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var unixTime = now.ToUnixTimeSeconds();
        var paidUntil = now.UtcDateTime.AddSeconds(20);
        var status = DiscordLinkSystem.ResolveBoostyStatus((1, 600), (3, paidUntil), unixTime);
        Assert.That(status.Tier, Is.EqualTo(2));
        Assert.That(DiscordLinkSystem.BoostyStatusSeconds(status.ExpiresAt, unixTime), Is.EqualTo(20));
        Assert.That(DiscordLinkSystem.ResolveBoostyStatus((1, 600), (3, paidUntil), unixTime + 20),
            Is.EqualTo((1, unixTime + 620)));
        Assert.That(DiscordLinkSystem.ResolveBoostyStatus((1, 600), (2, paidUntil), unixTime),
            Is.EqualTo((1, unixTime + 600)));
        Assert.That(DiscordLinkSystem.ResolveBoostyStatus((2, 20), (2, now.UtcDateTime.AddMinutes(10)), unixTime),
            Is.EqualTo((2, unixTime + 20)));
    }

    [Test]
    public async Task ServerRejectsSavedBoosterEquipmentAfterRevocation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var systems = server.ResolveDependency<IEntitySystemManager>();
        var linking = systems.GetEntitySystem<DiscordLinkSystem>();
        var loadouts = systems.GetEntitySystem<PersonalLoadoutSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var directory = Path.Combine(Path.GetTempPath(), "ss14-boost-test-" + Guid.NewGuid());
        using var store = new DiscordLinkStore(Path.Combine(directory, "links.db"));
        var storeField = typeof(DiscordLinkSystem).GetField("_store", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var enabledField = typeof(DiscordLinkSystem).GetField("_enabled", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await server.WaitPost(() =>
        {
            var admins = server.ResolveDependency<IAdminManager>();
            foreach (var player in server.ResolveDependency<Robust.Server.Player.IPlayerManager>().Sessions)
            {
                if (admins.GetAdminData(player, true) is {} admin) admin.Flags &= ~AdminFlags.Host;
                admins.GetType().GetMethod("UpdateAdminStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(admins, [player]);
            }
            config.SetCVar(CCVars.AutoVoteEnabled, false);
            config.SetCVar(CCVars.MapAutoVoteEnabled, false);
            config.SetCVar(CCVars.PresetAutoVoteEnabled, false);
            config.SetCVar(CCVars.VoteEnabled, false);
            var votes = server.ResolveDependency<Content.Server.Voting.Managers.IVoteManager>();
            foreach (var vote in votes.ActiveVotes.ToArray())
                vote.Cancel();
            votes.Update();
            config.SetCVar(CCVars.PersonalLoadoutsEnabled, true);
            storeField.SetValue(linking, store);
            enabledField.SetValue(linking, true);
        });
        var session = await server.AddDummySession();
        await PoolManager.WaitUntil(server, () => session.Status == SessionStatus.InGame, 600);
        try
        {
            await server.WaitAssertion(() =>
            {
                // Ordinary supporter tests must not inherit the local integration HOST override.
                if (server.ResolveDependency<IAdminManager>().GetAdminData(session, true) is {} admin)
                    admin.Flags &= ~AdminFlags.Host;
                // Exercise the authenticated production path with the test transport.
                var auth = session.GetType().GetProperty("AuthType")!;
                auth.SetValue(session, LoginType.LoggedIn);
                const string discord = "1554565156657299597";
                store.Consume(discord, store.Issue(session.UserId.UserId, session.Name));
                var prototype = server.ResolveDependency<IPrototypeManager>().Index<LoadoutPrototype>("TestDiscordBoosterLoadout");
                var profile = HumanoidCharacterProfile.DefaultWithSpecies();
                Assert.That(systems.GetEntitySystem<SharedDiscordBoostSystem>(), Is.SameAs(linking));
                Assert.That(loadouts.CanUse(prototype, profile, "Passenger", session, out _), Is.False);
                store.SetBoost(discord, true);
                Assert.That(loadouts.GetPoints(session), Is.EqualTo(loadouts.Points + 6));
                Assert.That(loadouts.CanUse(prototype, profile, "Passenger", session, out _), Is.True);
                Assert.That(loadouts.CanUse(prototype, profile, "Passenger", null, out _), Is.False);
                auth.SetValue(session, LoginType.GuestAssigned);
                Assert.That(loadouts.CanUse(prototype, profile, "Passenger", session, out _), Is.False);
                auth.SetValue(session, LoginType.LoggedIn);
                store.SetBoost(discord, false);
                Assert.That(loadouts.CanUse(prototype, profile, "Passenger", session, out var reason), Is.False);
                Assert.That(reason, Does.Contain("Discord"));
                var supporters = systems.GetEntitySystem<SharedDiscordBoostSystem>();
                var prototypes = server.ResolveDependency<IPrototypeManager>();
                var colors = new[] { 0x112233, 0x223344, 0x334455, 0x445566 };
                void CheckMarkingGlow(bool allowed)
                {
                    Assert.That(supporters.CanUseMarkingGlow(session), Is.EqualTo(allowed));
                    foreach (var mixed in new[] { false, true })
                    {
                        var entities = server.EntMan;
                        var marking = prototypes.Index<Content.Shared.Humanoid.Markings.MarkingPrototype>(mixed
                            ? "BlueMoonEarsHumanBigwolfHeadSide" : "SynthAccessoryHornsLights").AsMarking();
                        if (mixed) marking.SetUnshaded(1, true);
                        else marking.Unshaded = true;
                        marking.DrawOrder = 4;
                        var source = HumanoidCharacterProfile.DefaultWithSpecies(mixed ? "Human" : "Synth");
                        if (mixed) source = source.WithTraitPreference("GeneticModification", prototypes);
                        source = source.WithCharacterAppearance(source.Appearance.WithMarkings(new() { marking }));
                        var validated = (HumanoidCharacterProfile)source.Validated(session, Robust.Shared.IoC.IoCManager.Instance!);
                        var saved = validated.Appearance.Markings.Single(m => m.MarkingId == marking.MarkingId);
                        Assert.That(saved.HasGlow, Is.EqualTo(allowed), "Saving/importing a profile checks the current subscription");
                        Assert.That(marking.HasGlow, Is.True, "Validation does not mutate another profile's marking");
                        if (mixed)
                            Assert.That(Enumerable.Range(0, 3).Select(saved.IsUnshaded), Is.EqualTo(new[] { false, allowed, false }));
                        Assert.That(saved.DrawOrder, Is.EqualTo(marking.DrawOrder));
                        var dummy = entities.SpawnEntity("MobHumanDummy", Robust.Shared.Map.MapCoordinates.Nullspace);
                        entities.System<Content.Shared.Humanoid.SharedHumanoidAppearanceSystem>().LoadProfile(dummy, source);
                        entities.EventBus.RaiseEvent(EventSource.Local, new Content.Shared.GameTicking.PlayerSpawnCompleteEvent(
                            dummy, session, null, false, true, 1, EntityUid.Invalid, source));
                        Assert.That(entities.GetComponent<Content.Shared.Humanoid.HumanoidAppearanceComponent>(dummy).MarkingSet.Markings.Values
                            .SelectMany(list => list).Single(m => m.MarkingId == marking.MarkingId).HasGlow, Is.EqualTo(allowed), "Previously saved glow is rechecked on spawn");
                        entities.DeleteEntity(dummy);
                    }
                }
                const string video = "DLLoadoutVideoCamera";
                const string broadcast = "DLLoadoutBroadcastCamera";
                const string tripod = "DLLoadoutCameraTripod";
                const string laptop = "DLLoadoutLagoonLaptop";
                var equipment = systems.GetEntitySystem<PersonalLoadoutEquipSystem>();
                // A forged profile may attempt both cameras or duplicate standalone items.
                var cameraRole = new RoleLoadout(PersonalLoadoutSystem.Role);
                cameraRole.SelectedLoadouts["DLLoadoutCamera"] =
                    [new Loadout { Prototype = video }, new Loadout { Prototype = broadcast }];
                cameraRole.SelectedLoadouts["DLLoadoutCameraTripod"] =
                    [new Loadout { Prototype = tripod }, new Loadout { Prototype = tripod }];
                cameraRole.SelectedLoadouts[laptop] =
                    [new Loadout { Prototype = laptop }, new Loadout { Prototype = laptop }];
                var cameraProfile = profile.WithLoadout(cameraRole);
                foreach (var tier in new[] { 3, 2, 1, 0 })
                {
                    store.SetSupporter(discord, false, tier, colors);
                    CheckMarkingGlow(tier > 0);
                    foreach (var (item, required) in new[] { (video, 1), (broadcast, 2), (tripod, 2), (laptop, 2) })
                    {
                        var configured = prototypes.Index<LoadoutPrototype>(item);
                        Assert.That(configured.PersonalCost, Is.Zero);
                        Assert.That(loadouts.CanUse(configured, profile, "Passenger", session, out _), Is.EqualTo(tier >= required));
                    }
                    var permitted = equipment.UsableSelections(cameraProfile, "Passenger", session)
                        .Select(choice => choice.Prototype.ID).Where(id => id == video || id == broadcast || id == tripod || id == laptop);
                    Assert.That(permitted, Is.EquivalentTo(tier >= 2 ? new[] { video, tripod, laptop } : tier == 1 ? new[] { video } : Array.Empty<string>()));
                    Assert.That(loadouts.GetPoints(session), Is.EqualTo(loadouts.Points + (tier > 0 ? 3 * (tier + 1) : 0)));
                    var headshots = systems.GetEntitySystem<Content.Server._DeepLagoon.CharacterInfo.HeadshotSystem>();
                    var extended = (bool)headshots.GetType().GetMethod("Extended", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(headshots, new object[] { session })!;
                    Assert.That(extended, Is.EqualTo(tier >= 2), "GIF and 5 MB are available only from Boosty level 2");
                    Assert.That(supporters.HasActiveBoost(session), Is.False, "Boosty must not fabricate a Discord boost");
                    Assert.That(loadouts.CanUse(prototype, profile, "Passenger", session, out _), Is.EqualTo(tier > 0));
                    for (var required = 1; required <= 3; required++)
                    {
                        var id = new Robust.Shared.Prototypes.ProtoId<LoadoutPrototype>("TestBoostyTier" + required);
                        var item = prototypes.Index(id);
                        Assert.That(loadouts.CanUse(item, profile, "Passenger", session, out _), Is.EqualTo(tier >= required));
                    }
                }
                store.SetSupporter(discord, false, 0, colors, spark: true);
                Assert.That(supporters.GetProductTier(session), Is.EqualTo(1));
                CheckMarkingGlow(false);
                store.SetSupporter(discord, true, 0, colors);
                CheckMarkingGlow(true);
                Assert.That(supporters.GetBoostyTier(session), Is.Zero);
                Assert.That(supporters.GetProductTier(session), Is.EqualTo(2));
                Assert.That(supporters.GetSupporterTier(session), Is.EqualTo(1));
                Assert.That(supporters.HasOocColorAccess(session), Is.True);
                Assert.That(loadouts.CanUse(prototypes.Index(new Robust.Shared.Prototypes.ProtoId<LoadoutPrototype>("TestBoostyTier1")), profile, "Passenger", session, out _), Is.True);
                Assert.That(loadouts.CanUse(prototypes.Index(new Robust.Shared.Prototypes.ProtoId<LoadoutPrototype>("TestBoostyTier2")), profile, "Passenger", session, out _), Is.False);
                store.SetSupporter(discord, false, 0, colors);
                Assert.That(supporters.GetProductTier(session), Is.Zero);
                Assert.That(supporters.GetDonorColor(DonorCategory.Boosty, 1).ToHex(), Does.StartWith("#223344"));
            });
        }
        finally
        {
            await server.WaitPost(() =>
            {
                enabledField.SetValue(linking, false);
                storeField.SetValue(linking, null);
            });
            await server.RemoveDummySession(session);
        }
        var boosterNetwork = server.ResolveDependency<IEntityManager>().EntityNetManager!;
        await server.WaitPost(() =>
        {
            var realSession = server.ResolveDependency<Robust.Server.Player.IPlayerManager>().Sessions.Single();
            boosterNetwork.SendSystemNetworkMessage(new DiscordBoostStatusEvent(900), realSession.Channel);
        });
        await pair.RunTicksSync(5);
        await pair.Client.WaitAssertion(() =>
        {
            var local = pair.Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalSession;
            var supporters = pair.Client.ResolveDependency<IEntitySystemManager>().GetEntitySystem<SharedDiscordBoostSystem>();
            Assert.That(supporters.GetProductTier(local), Is.EqualTo(2));
            Assert.That(supporters.GetSupporterTier(local), Is.EqualTo(1));
            Assert.That(supporters.GetLoadoutPointBonus(local), Is.EqualTo(6));
            Assert.That(supporters.HasOocColorAccess(local), Is.True);
            Assert.That(supporters.CanUseMarkingGlow(local), Is.True);
        });
        // Exercise delivery of tier and palette data over the real test connection.
        var network = server.ResolveDependency<IEntityManager>().EntityNetManager!;
        await server.WaitPost(() =>
        {
            var realSession = server.ResolveDependency<Robust.Server.Player.IPlayerManager>().Sessions.Single();
            network.SendSystemNetworkMessage(new DiscordBoostStatusEvent(0, 2, 900, new[] { 0x112233, 0x223344, 0x334455, 0x445566 }), realSession.Channel);
        });
        await pair.RunTicksSync(5);
        await pair.Client.WaitAssertion(() =>
        {
            var local = pair.Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalSession;
            var clientSystems = pair.Client.ResolveDependency<IEntitySystemManager>();
            var supporters = clientSystems.GetEntitySystem<SharedDiscordBoostSystem>();
            Assert.That(supporters.GetBoostyTier(local), Is.EqualTo(2));
            Assert.That(supporters.HasActiveBoost(local), Is.False);
            var editor = new PersonalLoadoutEditor();
            var editorType = typeof(PersonalLoadoutEditor);
            editorType.GetField("_profile", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(editor, HumanoidCharacterProfile.DefaultWithSpecies());
            editorType.GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(editor, local);
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            var items = Enumerable.Range(1, 3).Select(tier => prototypes.Index(new ProtoId<LoadoutPrototype>("TestBoostyTier" + tier))).ToList();
            var list = (Control) editorType.GetMethod("MakeList", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor,
                new object?[] { items, new RoleLoadout(PersonalLoadoutSystem.Role), new Dictionary<string, Loadout>(), 0, null })!;
            list.Measure(new Vector2(640, 480));
            list.Arrange(new Robust.Shared.Maths.UIBox2(0, 0, 640, 480));
            var buttons = Descendants(list).OfType<Button>().Where(b => b.ToolTip?.Contains("Boosty") == true).ToArray();
            Assert.That(buttons.Length, Is.EqualTo(3));
            for (var tier = 1; tier <= 3; tier++)
            {
                var donorLabel = Loc.GetString("dl-loadout-donor-boosty", ("tier", tier));
                var button = buttons.Single(b => b.ToolTip!.Split('\n').Contains(donorLabel));
                Assert.That(button.Disabled, Is.EqualTo(tier == 3));
                Assert.That(Descendants(button).OfType<TextureRect>().Count(), Is.EqualTo(tier == 3 ? 2 : 1), "Locked tiles keep the item image and add a lock");
                var style = (StyleBoxFlat) button.StyleBoxOverride!;
                Assert.That(style.BorderColor, Is.EqualTo(supporters.GetDonorColor(DonorCategory.Boosty, tier)));
                Assert.That(button.Size.X, Is.EqualTo(156).Within(2), "Tier labels must fit within the tile");
            }
            list.Dispose();
            editor.Dispose();
        });
        foreach (var productTier in new[] { 1, 0, 2, 3, 4 })
        {
            await server.WaitPost(() =>
            {
                var realSession = server.ResolveDependency<Robust.Server.Player.IPlayerManager>().Sessions.Single();
                network.SendSystemNetworkMessage(new DiscordBoostStatusEvent(0, spark: productTier == 1,
                    purchasedTier: productTier, purchasedSeconds: 900), realSession.Channel);
            });
            await pair.RunTicksSync(5);
            await pair.Client.WaitAssertion(() =>
            {
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                var lobby = ui.GetUIController<Content.Client.Lobby.LobbyUIController>();
                lobby.OpenCharacterEditor();
                var catalogue = pair.Client.EntMan.System<PersonalLoadoutSystem>();
                var local = pair.Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalSession;
                var profile = HumanoidCharacterProfile.DefaultWithSpecies();
                var laptop = catalogue.Catalogue(profile, "Passenger", local).Single(p => p.ID == "DLLoadoutLagoonLaptop");
                Assert.That(laptop.PersonalCategory, Is.EqualTo("Items"));
                Assert.That(laptop.DummyEntity?.Id, Is.EqualTo("DLLagoonLaptop"));
                Assert.That(laptop.PersonalItems.Single().Id, Is.EqualTo("DLLagoonLaptop"));
                Assert.That(catalogue.CanUse(laptop, profile, "Passenger", local, out _), Is.EqualTo(productTier >= 3));
                var editor = (Content.Client.Lobby.UI.HumanoidProfileEditor)typeof(Content.Client.Lobby.LobbyUIController)
                    .GetField("_profileEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(lobby)!;
                editor.SetProfile(HumanoidCharacterProfile.DefaultWithSpecies("Synth"), editor.CharacterSlot);
                Assert.That(editor.HandleTguiProfileAction("marking-add", "{\"value\":\"SynthAccessoryHornsLights\"}"), Is.True);
                var index = editor.Profile!.Appearance.Markings.FindIndex(m => m.MarkingId == "SynthAccessoryHornsLights");
                using var state = System.Text.Json.JsonDocument.Parse(editor.CreateTguiProfileState("markings").ToString());
                Assert.That(state.RootElement.GetProperty("markings").EnumerateArray().Single(m => m.GetProperty("id").GetString() == "SynthAccessoryHornsLights")
                    .GetProperty("glowLocked").GetBoolean(), Is.EqualTo(productTier < 2));
                Assert.That(editor.HandleTguiProfileAction("marking-glow", System.Text.Json.JsonSerializer.Serialize(new { index, layer = 0 })), Is.EqualTo(productTier >= 2));
                Assert.That(editor.Profile.Appearance.Markings[index].Unshaded, Is.EqualTo(productTier >= 2));
                ui.WindowRoot.Children.OfType<Content.Client.Lobby.UI.CharacterEditorWindow>().Single().Close();
            });
        }
        await pair.CleanReturnAsync();
    }
    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

}
