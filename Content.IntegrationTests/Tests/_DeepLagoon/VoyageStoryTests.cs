using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client.Cargo.UI;
using Content.Server._DeepLagoon.Economy;
using Content.Server._DeepLagoon.Voyages;
using Content.Server.Cargo.Components;
using Content.Server.Preferences.Managers;
using Content.Shared._DeepLagoon.Voyages;
using Content.Shared._NF.Bank.BUI;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Access.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Mobs.Components;
using Moq;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class VoyageStoryTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, Private)!.GetValue(value)!;
    private static IEnumerable<Control> Children(Control root)
    {
        foreach (var child in root.Children) { yield return child; foreach (var next in Children(child)) yield return next; }
    }

    [Test]
    public async Task SharedStoryPricesAndPlanetReputationSurviveChangingCustomersAndReopeningNegotiations()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server; var e = server.EntMan; var map = await pair.CreateTestMap();
        var player = await server.AddDummySession("story_supplier");
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        await PoolManager.WaitUntil(server, () => prefs.TryGetCachedPreferences(player.UserId, out _));
        var system = e.System<VoyageSystem>();
        var data = new List<CargoBountyData>();
        EntityUid console = default;
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            var actor = e.SpawnEntity("MobHumanDummy", map.GridCoords); e.EnsureComponent<MobStateComponent>(actor);
            server.PlayerMan.SetAttachedEntity(player, actor);
            console = e.SpawnEntity("ComputerCargoBounty", map.GridCoords);
            e.RemoveComponent<Content.Server.Power.Components.ApcPowerReceiverComponent>(console);
            e.RemoveComponent<AccessReaderComponent>(console);
            e.System<SharedTransformSystem>().AnchorEntity(console);
            e.System<SharedUserInterfaceSystem>().OpenUi(console, CargoConsoleUiKey.Bounty, actor);
            var station = e.SpawnEntity(null, map.GridCoords);
            var database = e.EnsureComponent<StationCargoBountyDatabaseComponent>(station);
            database.MaxBounties = 0; database.Bounties.Clear();
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            foreach (var id in new[] { "DLEnergySwordBounty", "USSPBountyCivilianMech", "USSPBountyMilitaryMech", "USSPKevlarVest" })
            {
                var proto = prototypes.Index<CargoBountyPrototype>(id);
                var found = new HashSet<string>();
                for (var i = 1; i <= 128 && found.Count < proto.Stories.Length; i++)
                {
                    var bounty = new CargoBountyData(proto, data.Count + 1) with { Instance = Guid.Parse((data.Count * 1000 + i).ToString("x32")) };
                    var story = VoyageOrderStories.Select(proto, bounty.Instance)!.Id;
                    if (proto.Stories.Contains(story) && found.Add(story)) data.Add(bounty with { VoyageDestination = "trade-5" });
                }
                Assert.That(found.Count, Is.EqualTo(proto.Stories.Length));
            }
            database.Bounties.AddRange(data);
            var medical = prototypes.Index<CargoBountyPrototype>("DLMedicalSuppliesBounty");
            database.Bounties.Add(new CargoBountyData(medical, 100) with { FundedReward = 4500, FoodAccount = SectorBankAccount.Medical, VoyageDestination = "nereid" });
            var random = new Mock<IRobustRandom>(); random.Setup(r => r.NextDouble()).Returns(.75);
            typeof(VoyageSystem).GetField("_contactRandom", Private)!.SetValue(system, random.Object);
        });
        await PoolManager.WaitUntil(server, () => system.Ready, 3600);
        VoyageOrderView[] views = [];
        await server.WaitAssertion(() =>
        {
            views = system.SectorOrderViews().Where(o => data.Any(d => d.Id == o.Name)).ToArray();
            Assert.That(views, Has.Length.EqualTo(6));
            Assert.That(views.Select(v => v.Customer!.Id).Distinct().Count(), Is.EqualTo(6));
            Assert.That(views.Single(v => v.Title == "Гирлянда повышенной опасности").Reward, Is.GreaterThanOrEqualTo(100000));
            Assert.That(views.Single(v => v.Title == "Последний аргумент").Reward, Is.GreaterThanOrEqualTo(100000));
            Assert.That(views.Single(v => v.Title == "Дресс-код делегации").Reward, Is.GreaterThanOrEqualTo(22500));
            Assert.That(views.Single(v => v.Title == "Чтобы все вернулись").Reward, Is.GreaterThanOrEqualTo(27500));
            data = data.Select(b => b with { VoyageReward = views.Single(v => v.Name == b.Id).Reward }).ToList();
        });
        await pair.Client.WaitAssertion(() =>
        {
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            foreach (var bounty in data)
            {
                var proto = prototypes.Index(bounty.Bounty);
                var view = views.Single(v => v.Name == bounty.Id);
                using var card = new BountyEntry(bounty, TimeSpan.Zero);
                Assert.That(Children(card).OfType<RichTextLabel>().Single(l => l.Name == "DescriptionLabel").GetMessage(), Does.Contain(view.Description));
                var expected = Robust.Shared.Utility.FormattedMessage.FromMarkupOrThrow(Loc.GetString("dl-economy-bounty-reward",
                    ("amount", view.Reward), ("currency", prototypes.Index(proto.RewardProto).Name))).ToString();
                var displayed = Children(card).OfType<RichTextLabel>().Single(l => l.Name == "RewardLabel").GetMessage()!;
                Assert.That(Robust.Shared.Utility.FormattedMessage.FromMarkupOrThrow(displayed).ToString(), Is.EqualTo(expected));
                for (var variant = 1; variant <= 3; variant++)
                    foreach (var tone in new[] { "positive", "neutral", "negative" })
                        foreach (var outcome in new[] { "accept", "accept-after-no", "haggle-yes", "haggle-no", "discount", "discount-after-no" })
                            Assert.That(Loc.TryGetString($"dl-voyage-contact-{outcome}-{tone}-{variant}", out _), Is.True);
            }
        });
        async Task Reply(VoyageOrderView order, VoyageReply reply, bool open = false)
        {
            await server.WaitAssertion(() => typeof(VoyageSystem).GetMethod("OnRequest", Private)!.Invoke(system,
                [new VoyageRequest { Console = e.GetNetEntity(console), Order = order.Id, Operation = Guid.NewGuid(),
                    Action = open ? VoyageAction.OpenContact : VoyageAction.ReplyContact, Reply = reply }, new EntitySessionEventArgs(player)]));
            await PoolManager.WaitUntil(server, () => !Field<HashSet<Guid>>(system, "_busy").Contains(player.UserId.UserId), 3600);
        }
        await Reply(views[0], VoyageReply.Haggle);
        await Reply(views[1], VoyageReply.Haggle);
        await Reply(views[0], VoyageReply.Haggle); // cannot reroll or charge another reputation penalty
        await Reply(views[0], VoyageReply.Accept);
        await Reply(views[1], VoyageReply.Discount);
        await Reply(views[1], VoyageReply.Discount, open: true);
        await server.WaitAssertion(() =>
        {
            var reputation = Field<Dictionary<(Guid, int, string), int>>(system, "_planetReputation");
            Assert.That(reputation.Single().Key.Item3, Is.EqualTo("trade-5"));
            Assert.That(reputation.Single().Value, Is.EqualTo(-10), "Two different customers on the same planet share reputation; a promise of a discount earns nothing yet.");
            var deals = Field<Dictionary<(Guid, int, string), VoyageDeal>>(system, "_contactDeals");
            Assert.That(deals.Single(d => d.Key.Item3 == views[0].Id).Value.Outcome, Is.EqualTo("accept-after-no"));
            Assert.That(deals.Single(d => d.Key.Item3 == views[1].Id).Value.Outcome, Is.EqualTo("discount-after-no"));
            Assert.That(system.SectorOrderViews().Single(v => v.Id == views[0].Id).Customer, Is.EqualTo(views[0].Customer));
        });
        VoyageOrderView otherPlanet = null!;
        await server.WaitAssertion(() => otherPlanet = system.SectorOrderViews().Single(v => v.Name == "MED100"));
        await Reply(otherPlanet, VoyageReply.Haggle);
        await server.WaitAssertion(() =>
        {
            var reputation = Field<Dictionary<(Guid, int, string), int>>(system, "_planetReputation");
            var profile = reputation.Keys.First().Item2;
            Assert.That(reputation[(player.UserId.UserId, profile, "trade-5")], Is.EqualTo(-10));
            Assert.That(reputation[(player.UserId.UserId, profile, "nereid")], Is.EqualTo(-5));
            Assert.That(reputation.GetValueOrDefault((player.UserId.UserId, profile + 1, "trade-5")), Is.Zero);
            typeof(VoyageSystem).GetMethod("ResetContactReputation", Private)!.Invoke(system, null);
            Assert.That(reputation, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }
}
