using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Economy;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.NameIdentifier;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Prototypes;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class CargoIdentifierTests
{
    [Test]
    public async Task ExhaustedPoolCreatesDistinctIdsAndSkipsActiveAndHistoricalNumbers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            var em = pair.Server.EntMan;
            var cargo = em.System<CargoSystem>();
            var names = em.System<NameIdentifierSystem>();
            var prototype = pair.Server.ProtoMan.Index<CargoBountyPrototype>("DLEconomyFoodBurger");
            var a = em.SpawnEntity(null, map.GridCoords);
            var b = em.SpawnEntity(null, map.GridCoords);
            var first = em.AddComponent<StationCargoBountyDatabaseComponent>(a);
            var second = em.AddComponent<StationCargoBountyDatabaseComponent>(b);
            first.Bounties.Add(new CargoBountyData(prototype, 1000));
            first.History.Add(new CargoBountyHistoryData(new CargoBountyData(prototype, 1001),
                CargoBountyHistoryData.BountyResult.Completed, TimeSpan.Zero, null));
            names.CurrentIds["Bounty"].Clear();
            Assert.That(cargo.TryAddBounty(a, prototype, first, deferMealFunding: true), Is.True);
            Assert.That(cargo.TryAddBounty(b, prototype, second, deferMealFunding: true), Is.True);
            var ids = first.Bounties.Concat(second.Bounties).Select(order => order.Id).ToArray();
            Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Length));
            Assert.That(ids, Does.Not.Contain(first.History.Single().Id));
            Assert.That(first.Bounties.Last().Id, Is.Not.EqualTo(prototype.IdPrefix + "000"));
            Assert.That(first.TotalBounties + second.TotalBounties, Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task UnfundedFoodPollsReturnTheirIdAndLaterSuccessConsumesOnlyOne()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.CfgMan.SetCVar(SectorEconomyCVars.Enabled, true);
            var em = pair.Server.EntMan;
            var economy = em.System<SectorEconomySystem>();
            typeof(SectorEconomySystem).GetField("_foodAllowance", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(economy, 0m);
            var station = em.SpawnEntity(null, map.GridCoords);
            var db = em.AddComponent<StationCargoBountyDatabaseComponent>(station);
            var names = em.System<NameIdentifierSystem>();
            var cargo = em.System<CargoSystem>();
            var prototype = pair.Server.ProtoMan.Index<CargoBountyPrototype>("DLEconomyFoodBurger");
            var before = names.CurrentIds["Bounty"].Count;
            for (var attempt = 0; attempt < before + 1; attempt++)
                Assert.That(cargo.TryAddBounty(station, prototype, db), Is.False);
            Assert.That(names.CurrentIds["Bounty"].Count, Is.EqualTo(before));
            Assert.That(db.Bounties, Is.Empty);
            Assert.That(db.TotalBounties, Is.Zero);
            Assert.That(cargo.TryAddBounty(station, prototype, db, deferMealFunding: true), Is.True);
            Assert.That(names.CurrentIds["Bounty"].Count, Is.EqualTo(before - 1));
            Assert.That(db.Bounties.Count, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
