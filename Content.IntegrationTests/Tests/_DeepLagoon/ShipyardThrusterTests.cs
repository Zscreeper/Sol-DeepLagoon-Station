using System.Collections.Generic;
using System.Linq;
using Content.Server.Access.Systems;
using Content.Server.Cargo.Systems;
using Content.Server.Doors.Systems;
using Content.Server.Power.Components;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server._NF.Shipyard.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared._Mono.Ships;
using Content.Shared._NF.Shipyard.Prototypes;
using Content.Shared._NF.Shipyard;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class ShipyardThrusterTests
{
    [Test]
    public async Task CargoAndFactionShuttlesHaveThrustInAllFourDirections()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var loader = entities.System<MapLoaderSystem>();
            var maps = entities.System<SharedMapSystem>();
            var pion = prototypes.Index<VesselPrototype>("Pion");
            Assert.That(pion.Group, Is.EqualTo(ShipyardConsoleUiKey.Shipyard));
            Assert.That(pion.Purchasable && string.IsNullOrEmpty(pion.Access), Is.True);
            Assert.That(pion.Price, Is.EqualTo(150000));
            Assert.That(pion.Classes, Does.Contain(VesselClass.Cargo));

            foreach (var id in new[] { "Pion", "Seax", "Europa" })
            {
                maps.CreateMap(out var mapId);
                var vessel = prototypes.Index<VesselPrototype>(id);
                Assert.That(loader.TryLoadGrid(mapId, vessel.ShuttlePath, out var grid), Is.True, id);
                var directions = entities.EntityQuery<ThrusterComponent, TransformComponent>(true)
                    .Where(pair => pair.Item2.GridUid == grid.Value.Owner)
                    .Select(pair => pair.Item2.LocalRotation.GetCardinalDir())
                    .Distinct().ToArray();
                Assert.That(directions, Has.Length.EqualTo(4), id);
                maps.DeleteMap(mapId);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BlackMarketMedicalShuttlesHavePirateAccessAndPoweredThrusters()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var world = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        var ships = new Dictionary<string, EntityUid>();
        await pair.Server.WaitAssertion(() =>
        {
            var yard = entities.System<ShipyardSystem>();
            var console = entities.SpawnAtPosition("ComputerShipyardBlackMarket", world.GridCoords);
            var user = entities.SpawnAtPosition("MobHuman", world.GridCoords);
            var card = entities.SpawnAtPosition("ContractorIDCard", world.GridCoords);
            Assert.That(entities.System<SharedHandsSystem>().TryPickup(user, card), Is.True);
            var access = entities.System<AccessSystem>();
            var doors = entities.System<DoorSystem>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            foreach (var (id, price, size) in new[] { ("Pastel", 70000, VesselSize.Small), ("Pascal", 160000, VesselSize.Medium) })
            {
                var vessel = prototypes.Index<VesselPrototype>(id);
                Assert.That(vessel.Price, Is.EqualTo(price), id);
                Assert.That(vessel.Category, Is.EqualTo(size), id);
                Assert.That(vessel.Classes, Does.Contain(VesselClass.Medical), id);
                Assert.That(access.TrySetTags(card, []), Is.True);
                Assert.That(yard.GetAvailableShuttles(console, ShipyardConsoleUiKey.BlackMarket, targetId: card).available,
                    Does.Not.Contain(id));
                Assert.That(access.TrySetTags(card, ["Pirate"]), Is.True);
                Assert.That(yard.GetAvailableShuttles(console, ShipyardConsoleUiKey.BlackMarket, targetId: card).available,
                    Does.Contain(id));
                Assert.That(yard.GetAvailableShuttles(console, ShipyardConsoleUiKey.Shipyard, targetId: card).available,
                    Does.Not.Contain(id));

                entities.System<SharedMapSystem>().CreateMap(out var mapId);
                Assert.That(entities.System<MapLoaderSystem>().TryLoadGrid(mapId, vessel.ShuttlePath, out var grid), Is.True, id);
                var ship = grid.Value.Owner;
                ships.Add(id, ship);
                var appraisal = entities.System<PricingSystem>().AppraiseGrid(ship);
                TestContext.Progress.WriteLine($"{id} appraisal: {appraisal:F0}");
                Assert.That(appraisal, Is.LessThanOrEqualTo(price), id);
                var children = entities.GetComponent<TransformComponent>(ship).ChildEnumerator;
                var drives = 0;
                while (children.MoveNext(out var uid))
                {
                    if (entities.HasComponent<FTLDriveComponent>(uid))
                        drives++;
                    if (entities.HasComponent<DoorComponent>(uid) && entities.HasComponent<AccessReaderComponent>(uid) &&
                        !entities.HasComponent<FirelockComponent>(uid))
                        Assert.That(doors.HasAccess(uid, user), Is.True, $"{id} {entities.ToPrettyString(uid)}");
                }
                Assert.That(drives, Is.EqualTo(id == "Pascal" ? 1 : 0), id);
            }
        });
        // Let the substations and APCs ramp up under the combined shield and engine load.
        await pair.RunTicksSync(600);
        await pair.Server.WaitAssertion(() =>
        {
            var thrusters = entities.System<ThrusterSystem>();
            foreach (var (id, ship) in ships)
            {
                var directions = new HashSet<Direction>();
                var offline = new List<string>();
                var children = entities.GetComponent<TransformComponent>(ship).ChildEnumerator;
                while (children.MoveNext(out var uid))
                {
                    if (!entities.TryGetComponent<ThrusterComponent>(uid, out var thruster))
                        continue;
                    var transform = entities.GetComponent<TransformComponent>(uid);
                    var receiver = entities.GetComponent<ApcPowerReceiverComponent>(uid);
                    Assert.That(receiver.NeedsPower && receiver.Load > 0, Is.True, id);
                    if (!thrusters.CanEnable(uid, thruster))
                        offline.Add($"{id} at {transform.LocalPosition}, powered={receiver.Powered}, connected={receiver.Provider != null}");
                    directions.Add(transform.LocalRotation.GetCardinalDir());
                }
                Assert.That(offline, Is.Empty, string.Join("\n", offline));
                Assert.That(directions, Has.Count.EqualTo(4), id);
            }
        });
        await pair.CleanReturnAsync();
    }
}
