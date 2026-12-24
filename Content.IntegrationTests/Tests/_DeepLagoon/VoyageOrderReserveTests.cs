using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Client.Cargo.UI;
using Content.Server._DeepLagoon.Economy;
using Content.Server._DeepLagoon.Voyages;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Cargo;
using Content.Shared._DeepLagoon.Voyages;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class VoyageOrderReserveTests
{
    [Test]
    public async Task OfflineSectorReplenishesSixtyOrdersWithSpecializedDestinationsAndEnforcesTheNewContracts()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        StationCargoBountyDatabaseComponent database = null!;
        VoyageSystem voyages = null!;
        await pair.Server.WaitAssertion(() =>
        {
            var server = pair.Server;
            var e = server.EntMan;
            server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var station = e.SpawnEntity(null, map.GridCoords);
            database = e.EnsureComponent<StationCargoBountyDatabaseComponent>(station);
            database.Bounties.Clear();
            database.MaxBounties = 0;
            string[] ids = ["DLEconomyFoodBurger", "DLMedicalSuppliesBounty", "DLEngineeringBoardsBounty",
                "DLEnergySwordBounty", "USSPBountyCivilianMech", "USSPBountyMilitaryMech", "USSPBountyLaserGun", "USSPVT7"];
            database.AvailableBounties.AddRange(ids.Select(id => new ProtoId<CargoBountyPrototype>(id)));
            voyages = e.System<VoyageSystem>();
            var orders = voyages.SectorOrderViews();
            Assert.That(orders, Has.Length.EqualTo(60));
            var initial = voyages.RouteGraph.Systems.Where(VoyageOrderPolicy.InitiallyAvailable).ToArray();
            Assert.That(initial, Has.Length.EqualTo(17));
            Assert.That(orders.Select(o => o.Destination).Distinct(), Is.EquivalentTo(initial.Select(n => n.Id)));
            Assert.That(orders.All(o => VoyageOrderPolicy.Accepts(initial.Single(n => n.Id == o.Destination),
                prototypes.Index<CargoBountyPrototype>(database.Bounties.Single(b => o.Id.EndsWith(b.Instance.ToString("N"))).Bounty))), Is.True);
            var assignments = orders.ToDictionary(o => o.Id, o => o.Destination);
            var unknown = voyages.RouteGraph.Systems.FindIndex(n => !n.Known);
            voyages.RouteGraph.Systems[unknown] = voyages.RouteGraph.Systems[unknown] with { Known = true };
            var refreshed = voyages.SectorOrderViews();
            Assert.That(refreshed.All(o => assignments[o.Id] == o.Destination), Is.True, "Survey and polling cannot reassign existing demand.");
            Assert.That(refreshed.Any(o => o.Destination == voyages.RouteGraph.Systems[unknown].Id), Is.False);
            Assert.That(database.Bounties.All(b => b.FundedReward < 0), Is.True, "Offline publication does not reserve money or accrue meal allowance.");
            var other = e.EnsureComponent<StationCargoBountyDatabaseComponent>(e.SpawnEntity(null, map.GridCoords));
            other.Bounties.Clear(); other.MaxBounties = 0;
            other.AvailableBounties.Add("DLEconomyFoodBurger");
            Assert.That(voyages.SectorOrderViews(), Has.Length.EqualTo(60), "The reserve belongs to the sector, not each station.");
            var cargo = e.System<CargoSystem>();
            foreach (var bounty in database.Bounties.Take(10).ToArray())
                Assert.That(cargo.TakeVoyageBounty(station, bounty), Is.True);
            Assert.That(voyages.SectorOrderViews(), Has.Length.EqualTo(60));

            foreach (var id in ids)
            {
                var proto = prototypes.Index<CargoBountyPrototype>(id);
                Assert.That(VoyageOrderPolicy.Entries(proto).Select(entry => entry.Amount), Is.EqualTo(proto.Entries.Select(entry => entry.Amount * 2)));
                // Validate every real story, including the cheap weapon story and the military multiplier.
                for (var i = 0; i < 32; i++)
                {
                    var instance = Guid.NewGuid();
                    var reward = VoyageOrderStories.Reward(proto, -1, instance);
                    if (id == "USSPBountyCivilianMech") Assert.That(reward, Is.EqualTo(150000));
                    else if (id == "USSPBountyMilitaryMech") Assert.That(reward, Is.EqualTo(200000));
                    else if (id is "DLEnergySwordBounty" or "USSPBountyLaserGun" or "USSPVT7") Assert.That(reward, Is.GreaterThanOrEqualTo(100000));
                    else Assert.That(reward, Is.EqualTo(VoyageOrderStories.ScaleBaseReward(proto, instance, proto.Reward) + 20000));
                    Assert.That(VoyageOrderStories.Reward(proto, reward, instance), Is.EqualTo(reward));
                }
            }
            var sword = prototypes.Index<CargoBountyPrototype>("DLEnergySwordBounty");
            var crate = e.SpawnEntity("CrateGenericSteel", map.GridCoords);
            var container = e.System<SharedContainerSystem>().EnsureContainer<Robust.Shared.Containers.Container>(crate, "reserve-test");
            e.System<SharedContainerSystem>().Insert(e.SpawnEntity("EnergySword", map.GridCoords), container);
            Assert.That(cargo.IsBountyComplete(crate, sword), Is.False, "One sword no longer satisfies an order for two.");
            e.System<SharedContainerSystem>().Insert(e.SpawnEntity("EnergySword", map.GridCoords), container);
            Assert.That(cargo.IsBountyComplete(crate, sword), Is.True);
        });
        await pair.Client.WaitAssertion(() =>
        {
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            foreach (var id in new[] { "DLEnergySwordBounty", "USSPBountyCivilianMech", "USSPBountyMilitaryMech", "DLMedicalSuppliesBounty" })
            {
                var proto = prototypes.Index<CargoBountyPrototype>(id);
                using var card = new BountyEntry(new CargoBountyData(proto, 1), TimeSpan.Zero);
                var expected = string.Join(", ", proto.Entries.Select(entry => Loc.GetString("bounty-console-manifest-entry",
                    ("amount", entry.Amount * 2), ("item", Loc.GetString(entry.Name)))));
                var text = card.FindControl<RichTextLabel>("ManifestLabel").GetMessage()!;
                Assert.That(FormattedMessage.FromMarkupOrThrow(text).ToString(), Does.Contain(FormattedMessage.FromMarkupOrThrow(expected).ToString()));
            }
        });
        await PoolManager.WaitUntil(pair.Server, () => voyages.Ready, 3600);
        await pair.Server.WaitAssertion(() => database.Bounties.RemoveAt(0));
        // No board query or connected supplier is needed for the periodic server refill.
        // The refill uses wall time, not the accelerated simulation ticks in this harness.
        await Task.Delay(TimeSpan.FromSeconds(6));
        await PoolManager.WaitUntil(pair.Server, () => database.Bounties.Count == 60, 3600);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LegacyFoodBoardGrowsBeyondSixtyToCoverMissingPortsAndScienceRequiresRealData()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            pair.Server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var station = e.SpawnEntity(null, map.GridCoords);
            var db = e.EnsureComponent<StationCargoBountyDatabaseComponent>(station);
            db.Bounties.Clear(); db.MaxBounties = 60;
            db.AvailableBounties.Add("DLEconomyFoodBurger");
            var food = prototypes.Index<CargoBountyPrototype>("DLEconomyFoodBurger");
            for (var i = 0; i < 60; i++) db.Bounties.Add(new CargoBountyData(food, i));
            var voyages = e.System<VoyageSystem>();
            var orders = voyages.SectorOrderViews();
            Assert.That(orders.Length, Is.GreaterThan(60));
            Assert.That(orders.Select(o => o.Destination).Distinct().Count(), Is.EqualTo(17));
            Assert.That(db.Bounties.Count(b => b.Bounty.Id == food.ID), Is.EqualTo(60), "Keep existing contracts.");
            var cargo = e.System<CargoSystem>();
            var research = prototypes.Index<CargoBountyPrototype>("DLSciencePoints35000");
            var disk = e.SpawnEntity("ResearchDisk35000", map.GridCoords);
            e.SpawnEntity("ComputerPalletConsoleNFVeryHighMarket", map.GridCoords);
            var terminal = e.SpawnEntity("ComputerCargoBounty", map.GridCoords);
            Assert.That(cargo.AppraiseVoyageCargo(terminal, new System.Collections.Generic.Dictionary<Robust.Shared.GameObjects.EntityUid, int> { [disk] = 1 }),
                Is.GreaterThanOrEqualTo(e.System<PricingSystem>().GetPrice(disk) * 1.5), "Use the actual sale terminal's better market rate.");
            Assert.That(cargo.IsValidBountyEntry(disk, research.Entries[0]), Is.True);
            e.GetComponent<Content.Server.Research.Disk.ResearchDiskComponent>(disk).Points = 0;
            Assert.That(cargo.IsValidBountyEntry(disk, research.Entries[0]), Is.False);
            Assert.That(cargo.IsValidBountyEntry(e.SpawnEntity("ResearchDisk", map.GridCoords), research.Entries[0]), Is.False);
            var rare = prototypes.Index<CargoBountyPrototype>("DLScienceAncientStorage");
            Assert.That(cargo.IsValidBountyEntry(e.SpawnEntity("TechDiskBluespaceBags", map.GridCoords), rare.Entries[0]), Is.True);
            Assert.That(cargo.IsValidBountyEntry(e.SpawnEntity("TechDiskCivBluespaceBags", map.GridCoords), rare.Entries[0]), Is.False);
            foreach (var proto in prototypes.EnumeratePrototypes<CargoBountyPrototype>().Where(p => p.VoyageRareTechnology))
            {
                Assert.That(VoyageOrderStories.Reward(proto, -1, Guid.NewGuid()), Is.InRange(50000, 100000));
                Assert.That(VoyageOrderPolicy.Entries(proto).Single().Amount, Is.EqualTo(2));
            }
        });
        await pair.CleanReturnAsync();
    }
}
