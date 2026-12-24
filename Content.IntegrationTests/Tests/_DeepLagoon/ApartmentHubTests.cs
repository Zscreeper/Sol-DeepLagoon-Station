using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._NF.CryoSleep;
using Content.Server.Mind;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared.Access.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Light.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Inventory;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Preferences;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Station.Components;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.Shared.Prototypes;
using PointLightComponent = Robust.Server.GameObjects.PointLightComponent;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ApartmentHubTests
{
    private const string HubPath = "/Maps/_DeepLagoon/Apartments/apartment_hub.yml";

    [TestCase("MonoRogueTSFHyperwar", false)]
    [TestCase("MonoCrocus", false)]
    [TestCase("MonoStandard", true)]
    public async Task ResidentialHubIsUnavailableInCombatModes(string preset, bool enabled)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true, Connected = false });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var ticker = e.System<GameTicker>();
            var current = typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!;
            var runLevel = typeof(GameTicker).GetField("_runLevel", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var oldPreset = current.GetValue(ticker);
            var oldLevel = runLevel.GetValue(ticker);
            try
            {
                current.SetValue(ticker, pair.Server.ResolveDependency<IPrototypeManager>().Index<GamePresetPrototype>(preset));
                runLevel.SetValue(ticker, GameRunLevel.InRound);
                pair.Server.CfgMan.SetCVar(ApartmentCVars.Enabled, true);
                var hub = e.System<ApartmentHubSystem>();
                Assert.That(hub.EnabledForRound, Is.EqualTo(enabled));
                if (!enabled)
                {
                    e.System<ApartmentStopLoaderSystem>().Update(0);
                    Assert.That(e.EntityQuery<ApartmentHubComponent>(includePaused: true), Is.Empty);
                    Assert.That(hub.HasStationGate(default, default), Is.False);
                    Assert.That(hub.Travel(default, default), Is.EqualTo("Жилой хаб недоступен в этом режиме."));
                }
            }
            finally
            {
                current.SetValue(ticker, oldPreset);
                runLevel.SetValue(ticker, oldLevel);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HubLightsAreEnabledAndDoorsFollowTheCurrentCharactersFaction()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var outside = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var hubMap = e.System<SharedMapSystem>().CreateMap(out var mapId, runMapInit: false);
            Assert.That(e.System<MapLoaderSystem>().TryLoadGrid(mapId, new ResPath(HubPath), out var loaded), Is.True);
            e.System<SharedMapSystem>().InitializeMap(hubMap);
            var grid = loaded!.Value.Owner;
            var lamps = e.EntityQuery<PointLightComponent, TransformComponent>()
                .Where(x => x.Item2.GridUid == grid && e.GetComponent<MetaDataComponent>(x.Item2.Owner).EntityPrototype?.ID
                    is "AlwaysPoweredWallLight" or "AlwaysPoweredLightLED").ToArray();
            Assert.That(lamps.Length, Is.GreaterThanOrEqualTo(90));
            foreach (var lamp in lamps)
                Assert.That(lamp.Item1.Enabled, Is.True, $"Disabled hub light: {lamp.Item2.LocalPosition}");
            var doors = e.EntityQuery<DoorComponent, TransformComponent>().Where(x => x.Item2.GridUid == grid).ToArray();
            var access = e.System<AccessReaderSystem>();
            foreach (var (job, route, position) in new[]
                     {
                         ("Contractor", "central", new Vector2(-2.5f, -27.5f)),
                         ("MMCEmployee", "mmc", new Vector2(-36.5f, -30.5f)),
                         ("USSPRifleman", "camelot", new Vector2(-39.5f, -27.5f)),
                         ("Pirate", "pdv", new Vector2(34.5f, -27.5f)),
                         ("Fugitive", "underground", new Vector2(40.5f, -27.5f)),
                     })
            {
                var body = e.SpawnEntity("MobHuman", new EntityCoordinates(grid, Vector2.Zero));
                var mind = e.System<MindSystem>().CreateMind(null);
                e.System<MindSystem>().TransferTo(mind.Owner, body);
                e.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: job);
                var endpoint = e.SpawnEntity("DLApartmentHubGate", outside.GridCoords);
                var gate = e.GetComponent<ApartmentHubGateComponent>(endpoint);
                gate.Station = true; gate.Route = route; gate.Jobs.Add(job);
                var door = doors.Single(x => x.Item2.LocalPosition == position).Item2.Owner;
                Assert.That(access.IsAllowed(body, door), Is.True, job);
                var wrong = doors.Single(x => x.Item2.LocalPosition == new Vector2(3.5f, -27.5f)).Item2.Owner;
                Assert.That(access.IsAllowed(body, wrong), Is.False, job);
                var publicDoor = doors.Single(x => x.Item2.LocalPosition == new Vector2(3.5f, -7.5f)).Item2.Owner;
                Assert.That(access.IsAllowed(body, publicDoor), Is.True, job);
                foreach (var other in doors.Where(x => x.Item2.LocalPosition != position &&
                             e.TryGetComponent<AccessReaderComponent>(x.Item2.Owner, out var otherReader) &&
                             otherReader.AccessLists.Any(list => list.Any(tag => tag.Id.StartsWith("DLApartmentHub_")))))
                    Assert.That(access.IsAllowed(body, other.Item2.Owner), Is.False, $"{job} must not enter another route");
                var outsideBody = e.SpawnEntity("MobHuman", outside.GridCoords);
                e.System<MindSystem>().TransferTo(mind.Owner, outsideBody);
                e.TryGetComponent<AccessReaderComponent>(door, out var reader);
                Assert.That(access.IsAllowed(outsideBody, door), Is.False,
                    $"{job}: outsideGrid={e.GetComponent<TransformComponent>(outsideBody).GridUid}, hub={grid}, " +
                    $"outsideHub={e.HasComponent<ApartmentHubComponent>(e.GetComponent<TransformComponent>(outsideBody).GridUid!.Value)}, " +
                    $"tags={string.Join(',', access.FindAccessTags(outsideBody))}, reader={reader?.Enabled}, " +
                    $"lists={string.Join(';', reader?.AccessLists.Select(x => string.Join(',', x)) ?? Array.Empty<string>())}");
                e.DeleteEntity(endpoint);
                e.DeleteEntity(body);
                e.DeleteEntity(outsideBody);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("Contractor", "central")]
    [TestCase("MMCEmployee", "industrial")]
    [TestCase("Pirate", "frontier")]
    [TestCase("Fugitive", "frontier")]
    public async Task MappedHubElevatorRoundTripSelectsTheCharactersGroupAndKeepsGearInEscrow(string job, string group)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        EntityUid body = default, panel = default, homePanel = default, hubGrid = default, uniform = default;
        var ticks = pair.Server.ResolveDependency<IGameTiming>().TickRate;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            pair.Server.CfgMan.SetCVar(ApartmentCVars.Enabled, true);
            pair.Server.CfgMan.SetCVar(ApartmentCVars.DefaultTemplate, "DLApartmentBasic");
            e.System<SharedMapSystem>().CreateMap(out var mapId);
            Assert.That(e.System<MapLoaderSystem>().TryLoadGrid(mapId, new ResPath(HubPath), out var loaded), Is.True);
            hubGrid = loaded!.Value.Owner;
            Assert.That(e.HasComponent<ApartmentHubComponent>(hubGrid), Is.True);
            Assert.That(e.HasComponent<ApartmentProtectedGridComponent>(hubGrid), Is.True);
            var panels = e.EntityQuery<ApartmentHubElevatorComponent, TransformComponent>().Where(p => p.Item2.GridUid == hubGrid).ToArray();
            Assert.That(panels.Length, Is.EqualTo(3));
            Assert.That(panels.Select(p => p.Item1.Group), Is.EquivalentTo(new[] { "central", "industrial", "frontier" }));
            Assert.That(e.EntityQuery<ApartmentHubGateComponent, TransformComponent>().Count(p => p.Item2.GridUid == hubGrid), Is.EqualTo(7));
            foreach (var p in panels)
            {
                var cabin = e.GetComponent<ApartmentElevatorComponent>(p.Item2.Owner);
                foreach (var offset in cabin.DoorOffsets)
                    Assert.That(e.EntityQuery<DoorComponent, TransformComponent>().Any(d => d.Item2.GridUid == hubGrid &&
                        d.Item2.LocalPosition == p.Item2.LocalPosition + p.Item2.LocalRotation.RotateVec(offset)), Is.True);
            }
            panel = panels.Single(p => p.Item1.Group == group).Item2.Owner;
            var session = pair.Server.PlayerMan.Sessions.Single();
            pair.Server.PlayerMan.SetStatus(session, SessionStatus.InGame);
            body = e.SpawnEntity("MobHuman", e.GetComponent<TransformComponent>(panel).Coordinates);
            var mind = e.System<MindSystem>().GetOrCreateMind(session.UserId);
            e.System<MindSystem>().TransferTo(mind.Owner, body);
            pair.Server.PlayerMan.SetAttachedEntity(session, body);
            e.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: job);
            var t = e.GetComponent<TransformComponent>(panel);
            e.System<SharedTransformSystem>().SetCoordinates(body, new EntityCoordinates(hubGrid, t.LocalPosition + new Vector2(0, -1)));
            uniform = e.SpawnEntity("ClothingUniformJumpsuitColorBlue", e.GetComponent<TransformComponent>(body).Coordinates);
            Assert.That(e.System<InventorySystem>().TryEquip(body, uniform, "jumpsuit", force: true), Is.True);
            var apartments = e.System<ApartmentSystem>();
            var store = (IApartmentLayoutStore)typeof(ApartmentSystem).GetProperty("Store", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(apartments)!;
            store.BeginPurchase(session.UserId.UserId, "DLApartmentBasic", 0);
            store.Grant(session.UserId.UserId, "DLApartmentBasic");
            Assert.That(session.Status, Is.EqualTo(SessionStatus.InGame));
            Assert.That(session.AttachedEntity, Is.EqualTo(body));
            Assert.That(e.GetComponent<MobStateComponent>(body).CurrentState, Is.EqualTo(Content.Shared.Mobs.MobState.Alive));
            Assert.That(typeof(ApartmentElevatorSystem).GetMethod("Inside", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(e.System<ApartmentElevatorSystem>(), new object[] { body, panel }), Is.EqualTo(true),
                $"Body {e.GetComponent<TransformComponent>(body).Coordinates}, panel {t.Coordinates}, anchored {t.Anchored}");
            Assert.That(e.System<SharedInteractionSystem>().InRangeUnobstructed(body, panel), Is.True, "Wall-mounted panel must be reachable from its cabin.");
            Assert.That(e.System<ApartmentElevatorSystem>().RequestRide(session, panel, apartments.Number(session.UserId), false), Does.Contain("Двери закрываются"));
        });
        await pair.RunTicksSync(ticks * 17);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var session = pair.Server.PlayerMan.Sessions.Single();
            var apartments = e.System<ApartmentSystem>();
            Assert.That(apartments.TryGetVisit(session.UserId, out var home, out _), Is.True);
            homePanel = e.EntityQuery<ApartmentElevatorComponent, TransformComponent>().Single(p => p.Item2.GridUid == home.Grid).Item2.Owner;
            var t = e.GetComponent<TransformComponent>(homePanel);
            e.System<SharedTransformSystem>().SetCoordinates(body, new EntityCoordinates(home.Grid, t.LocalPosition + new Vector2(0, -1)));
            Assert.That(e.System<ApartmentElevatorSystem>().RequestRide(session, homePanel, 0, true), Does.Contain("Двери закрываются"));
        });
        await pair.RunTicksSync(ticks * 17);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var session = pair.Server.PlayerMan.Sessions.Single();
            Assert.That(e.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(hubGrid));
            Assert.That(Vector2.Distance(e.GetComponent<TransformComponent>(body).LocalPosition,
                e.GetComponent<TransformComponent>(panel).LocalPosition), Is.LessThan(4));
            Assert.That(e.System<ApartmentSystem>().TryGetVisit(session.UserId, out _, out _), Is.False);
            Assert.That(e.System<InventorySystem>().TryGetSlotEntity(body, "jumpsuit", out var item), Is.True);
            Assert.That(item, Is.Not.EqualTo(uniform), "The elevator must not return station gear inside the hub.");
            Assert.That(e.HasComponent<ApartmentChameleonGearComponent>(item.Value), Is.True);
            Assert.That(e.System<SharedContainerSystem>().TryGetContainingContainer(uniform, out var escrow), Is.True);
            Assert.That(escrow.ID, Is.EqualTo("apartment-gear"));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("MobHuman")]
    [TestCase("MobIPC")]
    [TestCase("MobSynth")]
    public async Task GateRoundTripUsesCurrentJobAndOriginalStationAndKeepsOrdinaryTeleportsBlocked(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var stationMap = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            pair.Server.CfgMan.SetCVar(ApartmentCVars.Enabled, true);
            var maps = e.System<SharedMapSystem>();
            maps.CreateMap(out var mapId);
            Assert.That(e.System<MapLoaderSystem>().TryLoadGrid(mapId, new ResPath(HubPath), out var loaded), Is.True);
            var hub = loaded!.Value.Owner;
            var grid = stationMap.Grid.Owner;
            for (var x = -2; x <= 2; x++) for (var y = -2; y <= 2; y++)
                maps.SetTile(stationMap.Grid, new Vector2i(x, y), stationMap.Tile.Tile);
            var station = e.SpawnEntity(null, MapCoordinates.Nullspace);
            e.EnsureComponent<StationMemberComponent>(grid).Station = station;
            var stationGate = e.SpawnEntity("DLApartmentHubGate", stationMap.GridCoords);
            var endpoint = e.GetComponent<ApartmentHubGateComponent>(stationGate);
            endpoint.Group = "industrial";
            endpoint.Route = "zvezda";
            endpoint.Station = true;
            endpoint.Companies.Add("Colonial"); // A civilian hired on Zvezda, not Central.
            endpoint.Jobs.Add("Contractor"); // Its prototype has no AssignedCompany.
            var hubGate = e.EntityQuery<ApartmentHubGateComponent, TransformComponent>()
                .Single(p => p.Item2.GridUid == hub && p.Item1.Route == "zvezda").Item2.Owner;
            var wrongGate = e.EntityQuery<ApartmentHubGateComponent, TransformComponent>()
                .Single(p => p.Item2.GridUid == hub && p.Item1.Route == "pdv").Item2.Owner;
            var otherIndustrialGate = e.EntityQuery<ApartmentHubGateComponent, TransformComponent>()
                .Single(p => p.Item2.GridUid == hub && p.Item1.Route == "camelot").Item2.Owner;
            var session = pair.Server.PlayerMan.Sessions.Single();
            pair.Server.PlayerMan.SetStatus(session, SessionStatus.InGame);
            var body = e.SpawnEntity(prototype, stationMap.GridCoords);
            var mind = e.System<MindSystem>().GetOrCreateMind(session.UserId);
            e.System<MindSystem>().TransferTo(mind.Owner, body);
            pair.Server.PlayerMan.SetAttachedEntity(session, body);
            var roles = e.System<SharedRoleSystem>();
            roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Contractor");
            e.EnsureComponent<PlayerJobComponent>(body).SpawnStation = station;
            var transport = e.System<ApartmentHubSystem>();
            Assert.That(transport.ValidGate(stationGate), Is.True, "Mapped gate must be anchored on a live grid.");
            Assert.That(transport.HasStationGate(body, station), Is.True);
            Assert.That(transport.Group(body), Is.EqualTo("industrial"));
            if (prototype != "MobHuman")
                Assert.That(e.EntityQuery<OrganComponent, MobStateComponent>().Any(x => x.Item1.Body == body), Is.True,
                    "The synthetic fixture must contain its real installed positronic brain.");

            void AssertCarriedCreaturesBlocked(EntityUid source)
            {
                var containers = e.System<SharedContainerSystem>();
                var carried = containers.EnsureContainer<ContainerSlot>(body, "hub-test-carried");
                var crate = e.SpawnEntity("CrateGeneric", e.GetComponent<TransformComponent>(body).Coordinates);
                var passenger = e.SpawnEntity("MobMouse", e.GetComponent<TransformComponent>(body).Coordinates);
                var hidden = containers.EnsureContainer<ContainerSlot>(crate, "hub-test-passenger");
                Assert.That(containers.Insert(passenger, hidden), Is.True);
                Assert.That(containers.Insert(crate, carried), Is.True);
                var before = e.GetComponent<TransformComponent>(body).Coordinates;
                Assert.That(transport.Travel(body, source), Does.Contain("освободите переносимых существ"),
                    "A creature inside carried cargo must still block travel.");
                Assert.That(e.GetComponent<TransformComponent>(body).Coordinates, Is.EqualTo(before));
                e.DeleteEntity(crate);

                var looseBrain = e.SpawnEntity("PositronicBrain", before);
                Assert.That(containers.Insert(looseBrain, carried), Is.True);
                Assert.That(transport.Travel(body, source), Does.Contain("освободите переносимых существ"),
                    "Only an installed organ belonging to this body is exempt; a loose brain is a passenger.");
                e.DeleteEntity(looseBrain);
            }

            AssertCarriedCreaturesBlocked(stationGate);
            Assert.That(transport.Travel(body, stationGate), Is.Null);
            Assert.That(e.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(hub));
            Assert.That(Vector2.Distance(e.GetComponent<TransformComponent>(body).LocalPosition,
                e.GetComponent<TransformComponent>(hubGate).LocalPosition), Is.LessThan(2),
                "Station return must select the exact named gate among the three industrial pads.");
            Assert.That(e.System<ApartmentTeleportSystem>().CanTeleport(body, stationMap.GridCoords), Is.False);
            e.System<SharedTransformSystem>().SetCoordinates(body, e.GetComponent<TransformComponent>(otherIndustrialGate).Coordinates);
            Assert.That(transport.Travel(body, otherIndustrialGate), Does.Contain("назначения недоступен"),
                "A different route in the same group must not use Zvezda's endpoint.");
            e.System<SharedTransformSystem>().SetCoordinates(body, e.GetComponent<TransformComponent>(wrongGate).Coordinates);
            Assert.That(transport.Travel(body, wrongGate), Does.Contain("фракции"));
            e.System<SharedTransformSystem>().SetCoordinates(body, e.GetComponent<TransformComponent>(hubGate).Coordinates);
            AssertCarriedCreaturesBlocked(hubGate);
            Assert.That(transport.Travel(body, hubGate), Is.Null);
            Assert.That(e.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(grid));
            // Changing a trusted server job must invalidate the old character's station access.
            roles.MindRemoveRole<JobRoleComponent>(mind.Owner);
            roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Pirate");
            Assert.That(transport.HasStationGate(body, station), Is.False);
            Assert.That(transport.Travel(body, stationGate), Does.Contain("фракции"));
            roles.MindRemoveRole<JobRoleComponent>(mind.Owner);
            roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Contractor");
            var apartments = e.System<ApartmentSystem>();
            var store = (IApartmentLayoutStore)typeof(ApartmentSystem).GetProperty("Store", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(apartments)!;
            store.BeginPurchase(session.UserId.UserId, "DLApartmentBasic", 0);
            store.Grant(session.UserId.UserId, "DLApartmentBasic");
            pair.Server.CfgMan.SetCVar(ApartmentCVars.DefaultTemplate, "DLApartmentBasic");
            Assert.That(e.HasComponent<ApartmentLatejoinSpawnComponent>(station), Is.False);
            var spawnHandler = typeof(ApartmentSystem).GetMethod("OnPlayerSpawnComplete", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var stationPosition = e.GetComponent<TransformComponent>(body).Coordinates;
            var profile = HumanoidCharacterProfile.DefaultWithSpecies();
            spawnHandler.Invoke(apartments, new object[] { new PlayerSpawnCompleteEvent(body, session, "Contractor", true, false, 1,
                station, profile) });
            Assert.That(apartments.TryGetVisit(session.UserId, out _, out _), Is.False, "An unset preference defaults to the station");
            Assert.That(e.GetComponent<TransformComponent>(body).Coordinates, Is.EqualTo(stationPosition));
            profile = profile.WithSpawnPriorityPreference(SpawnPriorityPreference.Apartment);
            spawnHandler.Invoke(apartments, new object[] { new PlayerSpawnCompleteEvent(body, session, "Contractor", false, false, 1,
                station, profile) });
            Assert.That(apartments.TryGetVisit(session.UserId, out _, out _), Is.False, "Round-start job spawns keep their normal location");
            spawnHandler.Invoke(apartments, new object[] { new PlayerSpawnCompleteEvent(body, session, "Contractor", true, false, 1,
                station, profile) });
            Assert.That(apartments.TryGetVisit(session.UserId, out var home, out var resident), Is.True,
                "A station with a character's gate must support apartment latejoin without the old Central-only marker.");
            Assert.That(resident, Is.EqualTo(body));
            Assert.That(e.GetComponent<TransformComponent>(body).GridUid, Is.EqualTo(home.Grid));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("/_Mono/Outpost/caelestinus_central", false)]
    [TestCase("/_Mono/POI/tsfmchalcyon", true)]
    [TestCase("/_Mono/POI/tsfmchalcyon_hw", true)]
    [TestCase("/_Mono/Supercapitals/chengdu", true)]
    [TestCase("/_Mono/POI/hokkaido", true)]
    [TestCase("/_Mono/POI/camelot", true)]
    [TestCase("/_Mono/POI/Dungeons/zvezda", true)]
    [TestCase("/_Mono/POI/pdvhelios", true)]
    [TestCase("/_Mono/POI/pdvhelios_hw", true)]
    [TestCase("/_Mono/Supercapitals/jupiter_hw", true)]
    [TestCase("/_Mono/Supercapitals/jupiter", true)]
    [TestCase("/_Mono/POI/underground", true)]
    public async Task StationMapHasAnAnchoredReachableGate(string path, bool gridFile)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var maps = e.System<SharedMapSystem>();
            var loader = e.System<MapLoaderSystem>();
            if (gridFile)
            {
                maps.CreateMap(out var mapId);
                Assert.That(loader.TryLoadGrid(mapId, new ResPath("/Maps" + path + ".yml"), out _), Is.True);
            }
            else
            {
                Assert.That(loader.TryLoadMap(new ResPath("/Maps" + path + ".yml"), out var map, out _), Is.True);
                maps.InitializeMap(map!.Value.Owner);
            }
            var gate = e.EntityQuery<ApartmentHubGateComponent, TransformComponent>().Single(g => g.Item1.Station).Item2.Owner;
            Assert.That(e.System<ApartmentHubSystem>().ValidGate(gate), Is.True);
            var t = e.GetComponent<TransformComponent>(gate);
            var tile = maps.GetTileRef(t.GridUid!.Value, e.GetComponent<MapGridComponent>(t.GridUid.Value), t.Coordinates);
            Assert.That(e.System<TurfSystem>().IsTileBlocked(tile, Content.Shared.Physics.CollisionGroup.MobMask), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
