using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Doors.Systems;
using Content.Server.Mind;
using Content.Shared.Roles;
using Content.Server.Spawners.Components;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.Mapping;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared.Inventory;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Wall;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ApartmentElevatorTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task OccupiedArrivalDoesNotDelayTransferForAStandingPlayer(bool leavesVoluntarily)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var blockerSession = await pair.Server.AddDummySession();
        var tickRate = pair.Server.ResolveDependency<IGameTiming>().TickRate;
        EntityUid passenger = default, blocker = default, sourceGrid = default, destinationGrid = default, door = default;
        EntityCoordinates blockedPosition = default, outsideDoor = default;
        EntityUid travelAudio = default;

        void AssertBlockerPosition(EntityCoordinates expected)
        {
            var actual = pair.Server.EntMan.GetComponent<TransformComponent>(blocker).Coordinates;
            Assert.That(actual.EntityId, Is.EqualTo(expected.EntityId));
            Assert.That(Vector2.Distance(actual.Position, expected.Position), Is.LessThan(.01f));
        }

        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var maps = entities.System<SharedMapSystem>();
            maps.CreateMap(out var mapId);
            Assert.That(entities.System<MapLoaderSystem>().TryLoadGridTracked(mapId,
                new ResPath("/Maps/_DeepLagoon/Apartments/apartment_hub.yml"), out var stop), Is.True);
            destinationGrid = stop!.Value.Owner;
            var destination = entities.EntityQuery<ApartmentElevatorComponent, TransformComponent>()
                .Single(panel => panel.Item2.GridUid == destinationGrid &&
                    entities.GetComponent<ApartmentHubElevatorComponent>(panel.Item2.Owner).Group == "central");
            var destinationPanel = destination.Item2;
            var cabinCenter = (destination.Item1.CabinMin + destination.Item1.CabinMax) / 2;
            var doorOffset = destination.Item1.DoorOffsets.Single();
            var outward = Vector2.Normalize(doorOffset - cabinCenter);
            var doorPosition = destinationPanel.LocalPosition + destinationPanel.LocalRotation.RotateVec(doorOffset);
            outsideDoor = new EntityCoordinates(destinationGrid, doorPosition + destinationPanel.LocalRotation.RotateVec(outward));
            door = entities.EntityQuery<DoorComponent, TransformComponent>()
                .Single(entry => entry.Item2.GridUid == destinationGrid && entry.Item2.LocalPosition == doorPosition).Item2.Owner;
            blockedPosition = new EntityCoordinates(destinationGrid,
                destinationPanel.LocalPosition + destinationPanel.LocalRotation.RotateVec(cabinCenter));
            blocker = entities.SpawnEntity("MobHuman", blockedPosition);
            pair.Server.PlayerMan.SetStatus(blockerSession, SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(blockerSession, blocker);

            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(ApartmentCVars.Enabled, true);
            config.SetCVar(ApartmentCVars.DefaultTemplate, "DLApartmentBasic");
            var driver = pair.Server.PlayerMan.Sessions.Single(session => session != blockerSession);
            passenger = entities.SpawnEntity("MobHuman", outsideDoor);
            var mind = entities.System<MindSystem>().GetOrCreateMind(driver.UserId);
            entities.System<MindSystem>().TransferTo(mind.Owner, passenger);
            entities.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Contractor");
            pair.Server.PlayerMan.SetStatus(driver, SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(driver, passenger);
            var apartments = entities.System<ApartmentSystem>();
            GrantBasicApartment(apartments, driver.UserId);
            Assert.That(apartments.Enter(driver, driver.UserId, out var error), Is.True, error);
            sourceGrid = apartments.Instances[driver.UserId].Grid;
            var source = entities.EntityQuery<ApartmentElevatorComponent, TransformComponent>()
                .Single(panel => panel.Item2.GridUid == sourceGrid);
            // The panel in the legacy template shares the wall tile.
            entities.EnsureComponent<WallMountComponent>(source.Item2.Owner);
            var nearPanel = new Vector2(0, source.Item1.CabinMax.Y);
            entities.System<SharedTransformSystem>().SetCoordinates(passenger, new EntityCoordinates(sourceGrid,
                source.Item2.LocalPosition + source.Item2.LocalRotation.RotateVec(nearPanel)));
            Assert.That(entities.System<ApartmentElevatorSystem>()
                .RequestRide(driver, source.Item2.Owner, 0, true), Does.Contain("Двери закрываются"));
        });

        await pair.RunTicksSync(tickRate * 3);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            Assert.That(entities.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(sourceGrid));
            Assert.That(entities.HasComponent<ApartmentTripPendingComponent>(passenger), Is.True);
            AssertBlockerPosition(blockedPosition);
            Assert.That(entities.GetComponent<DoorComponent>(door).State, Is.EqualTo(DoorState.Open));
            var audio = entities.EntityQuery<AudioComponent, TransformComponent>()
                .Single(entry => entry.Item2.ParentUid == passenger && entry.Item1.FileName == "/Audio/_DeepLagoon/Apartments/travel.ogg");
            Assert.That(audio.Item1.Params.Loop, Is.True);
            travelAudio = audio.Item2.Owner;
            if (leavesVoluntarily)
                entities.System<SharedTransformSystem>().SetCoordinates(blocker, outsideDoor);
        });

        await pair.RunTicksSync(tickRate * 10);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(pair.Server.EntMan.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(destinationGrid),
                "A standing player must not add the old ten-second clearance wait.");
        });
        await pair.RunTicksSync(tickRate * 5);

        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            Assert.That(entities.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(destinationGrid));
            Assert.That(entities.HasComponent<ApartmentTripPendingComponent>(passenger), Is.False);
            Assert.That(entities.HasComponent<ApartmentElevatorExitDoorComponent>(door), Is.False);
            Assert.That(entities.EntityExists(travelAudio), Is.False);
            AssertBlockerPosition(outsideDoor);
            var position = entities.GetComponent<TransformComponent>(blocker).Coordinates;
            var tile = entities.System<SharedMapSystem>().GetTileRef(destinationGrid,
                entities.GetComponent<MapGridComponent>(destinationGrid), position);
            Assert.That(entities.System<TurfSystem>().IsSpace(tile), Is.False);
            foreach (var session in pair.Server.PlayerMan.Sessions)
                pair.Server.PlayerMan.SetAttachedEntity(session, null);
        });
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }

    private static void GrantBasicApartment(ApartmentSystem apartments, NetUserId owner)
    {
        var store = (IApartmentLayoutStore) typeof(ApartmentSystem).GetProperty("Store", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(apartments)!;
        store.BeginPurchase(owner.UserId, "DLApartmentBasic", 0);
        store.Grant(owner.UserId, "DLApartmentBasic");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task KnownNumberNeedsNoInvitationAndRoundTripRestoresExactGear(bool rotated)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var testMap = await pair.CreateTestMap();
        var observers = await pair.Server.AddDummySessions(2);
        var ghosts = new List<EntityUid>();
        EntityUid body = default, uniform = default, source = default, destination = default;
        EntityUid observerMap = default;
        var doors = new List<EntityUid>();
        NetUserId owner = new(Guid.NewGuid());
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            pair.Server.ResolveDependency<IConfigurationManager>().SetCVar(ApartmentCVars.Enabled, true);
            pair.Server.ResolveDependency<IConfigurationManager>().SetCVar(ApartmentCVars.DefaultTemplate, "DLApartmentBasic");
            var session = pair.Server.PlayerMan.Sessions.Single(session => !observers.Contains(session));
            var apartments = entities.System<ApartmentSystem>();
            GrantBasicApartment(apartments, owner);
            var home = apartments.PrepareElevatorApartment(owner);
            // This fixture installs a one-tile cabin at a known location.
            var templatePanels = new List<EntityUid>();
            var panels = entities.EntityQueryEnumerator<ApartmentElevatorComponent, TransformComponent>();
            while (panels.MoveNext(out var templatePanel, out _, out var templateTransform))
                if (templateTransform.GridUid == home.Grid) templatePanels.Add(templatePanel);
            foreach (var oldPanel in templatePanels) entities.DeleteEntity(oldPanel);
            var grid = testMap.Grid.Owner;
            var map = entities.System<SharedMapSystem>();
            observerMap = map.CreateMap(runMapInit: true);
            var observerSpawn = entities.SpawnEntity(null, new EntityCoordinates(observerMap, Vector2.Zero));
            entities.AddComponent<SpawnPointComponent>(observerSpawn).SpawnType = SpawnPointType.Observer;
            for (var x = -2; x <= 3; x++)
            for (var y = -2; y <= 3; y++) map.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
            var sourceCoordinates = new EntityCoordinates(grid, new Vector2(.5f, .5f));
            entities.EnsureComponent<ApartmentProtectedGridComponent>(grid);
            entities.SpawnEntity("DLApartmentBusStop", sourceCoordinates);
            source = entities.SpawnEntity("DLApartmentElevatorPanel", sourceCoordinates);
            destination = entities.SpawnEntity("DLApartmentElevatorPanel", new EntityCoordinates(home.Grid, new Vector2(2.5f, 2.5f)));
            if (rotated) entities.System<SharedTransformSystem>().SetLocalRotation(destination, Angle.FromDegrees(180));
            foreach (var (observer, panel) in observers.Zip(new[] { source, destination }))
            {
                pair.Server.PlayerMan.SetStatus(observer, Robust.Shared.Enums.SessionStatus.InGame);
                var ghost = entities.SpawnEntity("MobObserver", entities.GetComponent<TransformComponent>(panel).Coordinates);
                ghosts.Add(ghost);
                pair.Server.PlayerMan.SetAttachedEntity(observer, ghost);
            }
            foreach (var panel in new[] { source, destination })
            {
                var cabin = entities.GetComponent<ApartmentElevatorComponent>(panel);
                cabin.CabinMin = cabin.CabinMax = Vector2.Zero;
                cabin.DoorOffsets = new() { Vector2.UnitX };
                cabin.TravelTime = 4;
                var audio = entities.System<SharedAudioSystem>();
                Assert.That(audio.GetAudioLength(audio.ResolveSound(cabin.TravelSound!)).TotalSeconds, Is.EqualTo(12).Within(.0001));
                Assert.That(audio.GetAudioLength(audio.ResolveSound(cabin.ArrivalSound!)).TotalSeconds, Is.EqualTo(3).Within(.0001));
                var transform = entities.GetComponent<TransformComponent>(panel);
                var door = entities.SpawnEntity("Airlock", new EntityCoordinates(transform.GridUid!.Value, transform.LocalPosition + transform.LocalRotation.RotateVec(Vector2.UnitX)));
                doors.Add(door);
                Assert.That(entities.GetComponent<TransformComponent>(door).Anchored, Is.True, "Door must stand on an existing floor tile.");
            }
            body = entities.SpawnEntity("MobHuman", sourceCoordinates);
            pair.Server.PlayerMan.SetAttachedEntity(session, body);
            uniform = entities.SpawnEntity("ClothingUniformJumpsuitColorBlue", sourceCoordinates);
            Assert.That(entities.System<InventorySystem>().TryEquip(body, uniform, "jumpsuit", force: true), Is.True);
            var elevator = entities.System<Content.Server._DeepLagoon.Apartments.ApartmentElevatorSystem>();
            Assert.That(elevator.RequestRide(session, source, int.MaxValue, false), Does.Contain("Неизвестный номер"));
            Assert.That(entities.HasComponent<ApartmentTripPendingComponent>(body), Is.False);
            Assert.That(elevator.RequestRide(session, source, apartments.Number(owner), false), Does.Contain("Двери закрываются"));
        });
        // Moving out before the midpoint must leave inventory untouched.
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var origin = entities.GetComponent<TransformComponent>(source);
            entities.System<SharedTransformSystem>().SetCoordinates(body, new EntityCoordinates(origin.GridUid!.Value, origin.LocalPosition + new Vector2(0, 2)));
        });
        await pair.RunTicksSync(2);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var session = pair.Server.PlayerMan.Sessions.Single(session => !observers.Contains(session));
            Assert.That(entities.HasComponent<ApartmentTripPendingComponent>(body), Is.False);
            Assert.That(entities.System<ApartmentSystem>().TryGetVisit(session.UserId, out _, out _), Is.False);
            Assert.That(entities.System<InventorySystem>().TryGetSlotEntity(body, "jumpsuit", out var equipped), Is.True);
            Assert.That(equipped, Is.EqualTo(uniform));
            var origin = entities.GetComponent<TransformComponent>(source);
            entities.System<SharedTransformSystem>().SetCoordinates(body, new EntityCoordinates(origin.GridUid!.Value, origin.LocalPosition));
            Assert.That(entities.System<Content.Server._DeepLagoon.Apartments.ApartmentElevatorSystem>()
                .RequestRide(session, source, entities.System<ApartmentSystem>().Number(owner), false), Does.Contain("Двери закрываются"));
        });
        await pair.RunTicksSync(60);
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var door in doors)
            {
                Assert.That(pair.Server.EntMan.HasComponent<ApartmentElevatorDoorComponent>(door), Is.True);
                Assert.That(pair.Server.EntMan.GetComponent<DoorComponent>(door).State, Is.EqualTo(DoorState.Closed));
                Assert.That(pair.Server.EntMan.System<DoorSystem>().TryOpen(door), Is.False);
            }
        });
        await pair.RunTicksSync(90);
        await pair.RunTicksSync(15);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var mist = entities.EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            var cabins = new HashSet<EntityUid> { source, destination };
            while (mist.MoveNext(out _, out var metadata, out var transform))
            {
                if (metadata.EntityPrototype?.ID != "DLApartmentElevatorMist") continue;
                var panel = cabins.Single(c => entities.GetComponent<TransformComponent>(c).GridUid == transform.GridUid);
                Assert.That(transform.LocalPosition, Is.EqualTo(entities.GetComponent<TransformComponent>(panel).LocalPosition));
                cabins.Remove(panel);
            }
            Assert.That(cabins, Is.Empty, "Both cabins must have local mist before the passengers move.");
            Assert.That(entities.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(entities.GetComponent<TransformComponent>(source).GridUid));
        });
        await pair.RunTicksSync(75);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            Assert.That(entities.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(entities.GetComponent<TransformComponent>(destination).GridUid));
            Assert.That(entities.HasComponent<ApartmentTripPendingComponent>(body), Is.True);
            foreach (var door in doors) Assert.That(entities.System<DoorSystem>().TryOpen(door), Is.False);
        });
        await pair.RunTicksSync(60);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(pair.Server.EntMan.HasComponent<ApartmentTripPendingComponent>(body), Is.True);
            foreach (var door in doors) Assert.That(pair.Server.EntMan.HasComponent<ApartmentElevatorDoorComponent>(door), Is.True);
        });
        await pair.RunTicksSync(120);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var apartments = entities.System<ApartmentSystem>();
            var session = pair.Server.PlayerMan.Sessions.Single(session => !observers.Contains(session));
            Assert.That(apartments.TryGetVisit(session.UserId, out var home, out var resident), Is.True);
            Assert.That(home.Owner, Is.EqualTo(owner));
            Assert.That(resident, Is.EqualTo(body));
            Assert.That(entities.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(home.Grid));
            Assert.That(entities.HasComponent<ApartmentTripPendingComponent>(body), Is.False);
            Assert.That(entities.GetComponent<TransformComponent>(uniform).MapID, Is.Not.EqualTo(entities.GetComponent<TransformComponent>(body).MapID));
            Assert.That(entities.System<Content.Server._DeepLagoon.Apartments.ApartmentElevatorSystem>()
                .RequestRide(session, destination, 0, true), Does.Contain("Двери закрываются"));
        });
        await pair.RunTicksSync(420);
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var session = pair.Server.PlayerMan.Sessions.Single(session => !observers.Contains(session));
            Assert.That(entities.System<ApartmentSystem>().TryGetVisit(session.UserId, out _, out _), Is.False);
            Assert.That(entities.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(entities.GetComponent<TransformComponent>(source).GridUid));
            Assert.That(entities.System<InventorySystem>().TryGetSlotEntity(body, "jumpsuit", out var restored), Is.True);
            Assert.That(restored, Is.EqualTo(uniform));
            pair.Server.PlayerMan.SetAttachedEntity(session, null);
            entities.DeleteEntity(body);
        });
        await pair.Server.WaitAssertion(() =>
        {
            for (var index = 0; index < ghosts.Count; index++)
            {
                Assert.That(pair.Server.EntMan.GetComponent<TransformComponent>(ghosts[index]).MapUid,
                    Is.EqualTo(observerMap), "Ordinary ghosts must be returned from both residential elevator cabins.");
                pair.Server.PlayerMan.SetAttachedEntity(observers[index], null);
                pair.Server.EntMan.DeleteEntity(ghosts[index]);
            }
        });
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }
}
