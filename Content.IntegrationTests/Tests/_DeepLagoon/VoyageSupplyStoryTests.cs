using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client.Cargo.UI;
using Content.Server._DeepLagoon.Economy;
using Content.Server._DeepLagoon.Voyages;
using Content.Server._NF.Bank;
using Content.Server._NF.SectorServices;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Shared._DeepLagoon.Voyages;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Prototypes;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class VoyageSupplyStoryTests
{
    private static IEnumerable<Control> Children(Control root)
    {
        foreach (var child in root.Children) { yield return child; foreach (var next in Children(child)) yield return next; }
    }

    [Test]
    public async Task SupplyStoriesMatchBothBoardsAndPublishWithoutOnlineMealFunding()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server; var e = server.EntMan; var map = await pair.CreateTestMap();
        var system = e.System<VoyageSystem>();
        var data = new List<CargoBountyData>();
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var station = e.SpawnEntity(null, map.GridCoords);
            var database = e.EnsureComponent<StationCargoBountyDatabaseComponent>(station);
            database.MaxBounties = 0; database.Bounties.Clear();
            foreach (var id in new[] { "DLMedicalSuppliesBounty", "DLEngineeringBoardsBounty", "DLOxygenBounty", "DLRobotSensorsBounty", "DLConstructionMaterialsBounty", "DLEconomyFoodBurger" })
            {
                var proto = prototypes.Index<CargoBountyPrototype>(id);
                var found = new HashSet<string>();
                for (var i = 1; i <= 256 && found.Count < 3; i++)
                {
                    var bounty = new CargoBountyData(proto, data.Count + 1) with { Instance = Guid.Parse((data.Count * 1000 + i).ToString("x32")) };
                    if (found.Add(VoyageOrderStories.Select(proto, bounty.Instance)!.Id)) data.Add(bounty);
                }
                Assert.That(found.Count, Is.EqualTo(3), id);
            }
            database.Bounties.AddRange(data);
            var cargo = e.System<CargoSystem>();
            var oxygen = prototypes.Index<CargoBountyPrototype>("DLOxygenBounty").Entries.Single();
            var tank = e.SpawnEntity("OxygenTankFilled", map.GridCoords);
            var air = e.GetComponent<GasTankComponent>(tank).Air;
            Assert.That(cargo.IsValidBountyEntry(tank, oxygen), Is.True);
            air.Clear();
            Assert.That(cargo.IsValidBountyEntry(tank, oxygen), Is.False, "An empty tank is not a gas shipment.");
            air.SetMoles(Gas.Nitrogen, 4.1f);
            Assert.That(cargo.IsValidBountyEntry(tank, oxygen), Is.False, "A different gas cannot satisfy an oxygen order.");
            air.Clear(); air.SetMoles(Gas.Oxygen, 3.4f);
            Assert.That(cargo.IsValidBountyEntry(tank, oxygen), Is.False, "An almost empty tank cannot satisfy the manifest.");
            air.SetMoles(Gas.Oxygen, 4.1f); air.SetMoles(Gas.Plasma, 1);
            Assert.That(cargo.IsValidBountyEntry(tank, oxygen), Is.False, "Contaminated oxygen is rejected.");
            air.Clear(); air.SetMoles(Gas.Oxygen, 4.1f);
            Assert.That(cargo.IsValidBountyEntry(tank, oxygen), Is.True);
            var materials = prototypes.Index<CargoBountyPrototype>("DLConstructionMaterialsBounty");
            var steel = e.SpawnEntity("SheetSteel", map.GridCoords); var glass = e.SpawnEntity("SheetGlass", map.GridCoords);
            Assert.That(cargo.IsValidBountyEntry(steel, materials.Entries[0]), Is.True);
            Assert.That(cargo.IsValidBountyEntry(glass, materials.Entries[0]), Is.False);
            Assert.That(cargo.IsValidBountyEntry(glass, materials.Entries[1]), Is.True);
            Assert.That(cargo.IsValidBountyEntry(steel, materials.Entries[1]), Is.False);
            Assert.That(cargo.IsValidBountyEntry(e.SpawnEntity("APCElectronics", map.GridCoords), prototypes.Index<CargoBountyPrototype>("DLEngineeringBoardsBounty").Entries[0]), Is.True);
            Assert.That(cargo.IsValidBountyEntry(e.SpawnEntity("ProximitySensor", map.GridCoords), prototypes.Index<CargoBountyPrototype>("DLRobotSensorsBounty").Entries[0]), Is.True);
            Assert.That(cargo.IsValidBountyEntry(e.SpawnEntity("Brutepack", map.GridCoords), prototypes.Index<CargoBountyPrototype>("DLMedicalSuppliesBounty").Entries[0]), Is.True);
        });
        await PoolManager.WaitUntil(server, () => system.Ready, 3600);
        VoyageOrderView[] views = [];
        await server.WaitAssertion(() =>
        {
            views = system.SectorOrderViews().Where(o => data.Any(d => d.Id == o.Name)).ToArray();
            Assert.That(views, Has.Length.EqualTo(18));
            foreach (var bounty in data)
            {
                var proto = server.ResolveDependency<IPrototypeManager>().Index(bounty.Bounty);
                var story = VoyageOrderStories.Select(proto, bounty.Instance)!;
                var view = views.Single(v => v.Name == bounty.Id);
                Assert.That(view.Reward, Is.GreaterThanOrEqualTo(proto.Reward * story.PricePercent / 100 + 20000));
                Assert.That(view.Category, Is.EqualTo(Loc.GetString("dl-voyage-order-" + story.Category + "-category")));
                foreach (var outcome in new[] { "accept", "haggle-yes", "haggle-no", "discount" })
                    Assert.That(Loc.TryGetString("dl-voyage-story-" + story.Id + "-reply-" + outcome, out _), Is.True);
            }
            data = data.Select(b => b with { VoyageReward = views.Single(v => v.Name == b.Id).Reward }).ToList();
        });
        await pair.Client.WaitAssertion(() =>
        {
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            foreach (var bounty in data)
            {
                var proto = prototypes.Index(bounty.Bounty); var view = views.Single(v => v.Name == bounty.Id);
                using var card = new BountyEntry(bounty, TimeSpan.Zero);
                Assert.That(Children(card).OfType<RichTextLabel>().Single(l => l.Name == "DescriptionLabel").GetMessage(), Does.Contain(view.Description));
                var displayed = Children(card).OfType<RichTextLabel>().Single(l => l.Name == "RewardLabel").GetMessage()!;
                var expected = FormattedMessage.FromMarkupOrThrow(Loc.GetString("dl-economy-bounty-reward", ("amount", view.Reward), ("currency", prototypes.Index(proto.RewardProto).Name))).ToString();
                Assert.That(FormattedMessage.FromMarkupOrThrow(displayed).ToString(), Is.EqualTo(expected));
            }
        });
        await server.WaitAssertion(() =>
        {
            var services = e.System<SectorServiceSystem>();
            if (!e.EntityExists(services.GetServiceEntity())) e.EnsureComponent<StationSectorServiceHostComponent>(e.SpawnEntity(null, map.GridCoords));
            var treasury = e.GetComponent<SectorBankComponent>(services.GetServiceEntity());
            var economy = e.System<SectorEconomySystem>();
            var station = e.SpawnEntity(null, map.GridCoords);
            var database = e.EnsureComponent<StationCargoBountyDatabaseComponent>(station);
            database.MaxBounties = 1; database.Bounties.Clear();
            // Component initialization may fill its default slots; establish the test budget afterwards.
            typeof(SectorEconomySystem).GetField("_foodAllowance", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(economy, 100000m);
            server.CfgMan.SetCVar(SectorEconomyCVars.MealReward, 2000);
            var balance = economy.PayrollReserve(SectorBankAccount.Frontier) + 100000;
#pragma warning disable RA0002
            foreach (var account in treasury.Accounts.Values) account.Balance = 0;
            treasury.Accounts[SectorBankAccount.Frontier].Balance = balance;
#pragma warning restore RA0002
            var proto = server.ResolveDependency<IPrototypeManager>().Index<CargoBountyPrototype>("DLEconomyFoodBurger");
            var cargo = e.System<CargoSystem>();
            var prices = new HashSet<int>();
            for (var i = 0; i < 128 && prices.Count < 3; i++)
            {
                Assert.That(cargo.TryAddBounty(station, proto, database, deferMealFunding: true), Is.True);
                var bounty = database.Bounties.Single();
                var story = VoyageOrderStories.Select(proto, bounty.Instance)!;
                var expected = proto.Reward * story.PricePercent / 100 + 20000;
                Assert.That(bounty.FundedReward, Is.EqualTo(-1), "Publishing does not reserve a payment or require meal allowance.");
                Assert.That(treasury.Accounts[SectorBankAccount.Frontier].Balance, Is.EqualTo(balance));
                Assert.That(VoyageOrderStories.Reward(bounty, proto), Is.EqualTo(expected), "Existing reservations cannot be multiplied again.");
                prices.Add(expected);
                Assert.That(cargo.TryRemoveBounty((station, database), bounty, true), Is.True);
                Assert.That(treasury.Accounts[SectorBankAccount.Frontier].Balance, Is.EqualTo(balance), "Skipping refunds the exact reservation.");
            }
            Assert.That(prices, Is.EquivalentTo(new[] { 22250, 24500, 26750 }));
#pragma warning disable RA0002
            treasury.Accounts[SectorBankAccount.Frontier].Balance = 0;
#pragma warning restore RA0002
            Assert.That(cargo.TryAddBounty(station, proto, database, deferMealFunding: true), Is.True);
            Assert.That(database.Bounties, Has.Count.EqualTo(1), "Demand remains visible even when the treasury is empty.");
        });
        await pair.CleanReturnAsync();
    }
}
