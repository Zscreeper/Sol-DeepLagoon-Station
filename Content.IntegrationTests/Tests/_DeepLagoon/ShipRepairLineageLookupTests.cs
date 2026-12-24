using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server._Mono.ShipRepair;
using Content.Shared._Mono.ShipRepair.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

public sealed partial class ShipRepairLineageTests
{
    [Test]
    public async Task RepairListForManyDestroyedPartsScansLegacyOriginalsOnce()
    {
        await Server.WaitAssertion(() =>
        {
            var grid = NewGrid(20);
            var maps = SEntMan.System<SharedMapSystem>();
            var gridComponent = SEntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(grid);
            var originals = new List<EntityUid>();
            for (var i = 0; i < 64; i++)
            {
                maps.SetTile(grid, gridComponent, new Vector2i(i, 0), new Tile(TileMan[Plating].TileId));
                originals.Add(SEntMan.SpawnEntity("WallShuttle", new EntityCoordinates(grid, new Vector2(i + .5f, .5f))));
            }
            var repairs = SEntMan.System<ShipRepairSystem>();
            repairs.GenerateRepairData(grid);
            foreach (var original in originals) SEntMan.DeleteEntity(original);
            var lineages = SEntMan.System<ShipRepairLineageSystem>();
            var scans = lineages.LegacyLookupScans;
            Assert.That(repairs.GetShipyardRepairs(grid).Count, Is.EqualTo(64));
            Assert.That(lineages.LegacyLookupScans - scans, Is.EqualTo(1),
                "A missing original must not cause another full-world scan for every destroyed part.");
        });
    }

    [Test]
    public async Task LegacyLookupFindsMovedOriginalAndDoesNotCacheAbsenceAcrossQueries()
    {
        await Server.WaitAssertion(() =>
        {
            var lineages = SEntMan.System<ShipRepairLineageSystem>();
            var identity = Guid.NewGuid();
            var spec = new ShipRepairEntitySpecifier { ParkingOriginalIdentity = identity };
            using (lineages.BeginOriginalLookup())
            {
                Assert.That(lineages.TryFindCurrent(spec, out _), Is.False);
                Assert.That(lineages.TryFindCurrent(spec, out _), Is.False);
            }
            var other = NewGrid(20);
            var original = SEntMan.SpawnEntity("WallShuttle", new EntityCoordinates(other, new Vector2(.5f)));
            var legacy = SEntMan.AddComponent<ParkingOriginalComponent>(original);
            legacy.Identity = identity;
            using (lineages.BeginOriginalLookup())
            {
                Assert.That(lineages.TryFindCurrent(spec, out var current), Is.True);
                Assert.That(current, Is.EqualTo(original));
                Assert.That(SEntMan.GetComponent<ShipRepairOriginComponent>(current).Identity, Is.EqualTo(identity));
            }
            SEntMan.DeleteEntity(original);
            using (lineages.BeginOriginalLookup()) Assert.That(lineages.TryFindCurrent(spec, out _), Is.False);
        });
    }
}
