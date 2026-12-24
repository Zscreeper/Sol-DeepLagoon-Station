using System;
using System.Linq;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.Loadouts;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LagoonPropertyPhysicalTests
{
    [Test]
    public async Task StylingRecolorsExistingWallsAndLampsAndCanResetThem()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;

        await pair.Server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            for (var x = 1; x < 5; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            var wall = entities.SpawnAttachedTo("WallSolid", map.GridCoords);
            var light = entities.SpawnAttachedTo("Poweredlight", map.GridCoords.Offset(new System.Numerics.Vector2(2, 0)));
            var bulbs = entities.System<SharedPoweredLightSystem>();
            var bulb = bulbs.GetBulb(light);
            Assert.That(bulb, Is.Not.Null);
            var component = entities.GetComponent<LightBulbComponent>(bulb!.Value);
            var original = component.Color;
            var styles = entities.System<LagoonPropertySystem>();
            var appearance = entities.System<SharedAppearanceSystem>();
            var expectedWall = Color.FromHex("#3699b8");
            var expectedLamp = Color.FromHex("#d06dfa");

            styles.ApplyStyle(map.Grid.Owner, new LagoonPropertySystem.Style(0, 1, -1, "neon", "none"), false);
            Assert.That(appearance.TryGetData<Color>(wall, PersonalLoadoutVisuals.Color, out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(expectedWall));
            Assert.That(component.Color, Is.EqualTo(expectedLamp));
            Assert.That(entities.GetComponent<LagoonPropertyDesignComponent>(map.Grid.Owner).Decals.Count, Is.Positive);
            Assert.That(entities.AllEntities<PoweredLightComponent>().Count(x =>
                entities.GetComponent<TransformComponent>(x.Owner).GridUid == map.Grid.Owner), Is.EqualTo(1));

            styles.ApplyStyle(map.Grid.Owner, new LagoonPropertySystem.Style(-1, -1, -1, "holiday", "none", "holiday"), false);
            Assert.That(component.Color, Is.EqualTo(Color.FromHex("#ffd088")));
            Assert.That(appearance.TryGetData<Color>(wall, PersonalLoadoutVisuals.Color, out actual), Is.True);
            Assert.That(actual, Is.EqualTo(Color.FromHex("#e77b7a")));

            styles.ApplyStyle(map.Grid.Owner, new LagoonPropertySystem.Style(-1, -1, -1, "standard", "none"), false);
            Assert.That(component.Color, Is.EqualTo(original));
            Assert.That(entities.GetComponent<LagoonPropertyDesignComponent>(map.Grid.Owner).Decals, Is.Empty);
            Assert.That(entities.HasComponent<LagoonPropertyPaintComponent>(wall), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NeonAndOrganizationCrestAreSeparateAnchoredEntities()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;

        await pair.Server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            entities.SpawnAttachedTo("WallSolid", map.GridCoords);
            entities.SpawnAttachedTo("WallSolid", map.GridCoords.Offset(new System.Numerics.Vector2(1, 0)));
            var grid = map.Grid.Owner;
            var styles = entities.System<LagoonPropertySystem>();
            var vessel = entities.EnsureComponent<LagoonVesselProfileComponent>(grid);
            styles.SetNeonSign(grid, grid, "Лагуна 7", 1);
            styles.LinkCrewBrand(grid, grid, vessel, new LagoonSitesStore.PropertyClubBrand(3, "Europa Crew", "Brand 7", 7));

            var signs = entities.AllEntities<LagoonPropertySignComponent>()
                .Where(sign => entities.GetComponent<TransformComponent>(sign.Owner).GridUid == grid).ToArray();
            Assert.That(signs, Has.Length.EqualTo(2));
            var neon = signs.Single(sign => !sign.Comp.Crest);
            var brand = signs.Single(sign => sign.Comp.Crest);
            var neonTransform = entities.GetComponent<TransformComponent>(neon.Owner);
            var brandTransform = entities.GetComponent<TransformComponent>(brand.Owner);
            Assert.That(neonTransform.Anchored, Is.True);
            Assert.That(brandTransform.Anchored, Is.True);
            Assert.That(neonTransform.LocalPosition, Is.Not.EqualTo(brandTransform.LocalPosition));
            Assert.That(neon.Comp.Text, Is.EqualTo("Лагуна 7"));
            Assert.That(brand.Comp.Text, Is.EqualTo("Brand 7"));
            Assert.That(brand.Comp.Color, Is.EqualTo(Color.FromHex("#56e2aa")));
            Assert.That(entities.GetComponent<Robust.Server.GameObjects.PointLightComponent>(neon.Owner).Color, Is.EqualTo(neon.Comp.Color));

            styles.SetNeonSign(grid, grid, "Лагуна 8", 0);
            Assert.That(neon.Comp.Text, Is.EqualTo("Лагуна 8"));
            Assert.That(entities.GetComponent<Robust.Server.GameObjects.PointLightComponent>(neon.Owner).Color, Is.EqualTo(Color.FromHex("#3699b8")));
            styles.SetNeonSign(grid, grid, "", 0);
            Assert.That(entities.EntityExists(neon.Owner), Is.False);
            Assert.That(entities.EntityExists(brand.Owner), Is.True);
            styles.LinkCrewBrand(grid, grid, vessel, null);
            Assert.That(vessel.BrandClub, Is.Zero);
            Assert.That(entities.EntityExists(brand.Owner), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FurnitureGlowStaysAttachedAndPublicPagesTrackOwnership()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;

        await pair.Server.WaitAssertion(() =>
        {
            var styles = entities.System<LagoonPropertySystem>();
            var grid = map.Grid.Owner;
            var lamp = entities.SpawnAttachedTo("LampGold", map.GridCoords);
            entities.EnsureComponent<ApartmentFurnitureIdentityComponent>(lamp).Id = "desk-lamp";
            Assert.That(styles.FurnitureGlows(grid).Single().Color, Is.EqualTo(-1));

            styles.SetFurnitureGlow(lamp, 1);
            var glow = entities.AllEntities<LagoonPropertyFurnitureGlowComponent>().Single(light =>
                entities.GetComponent<TransformComponent>(light.Owner).ParentUid == lamp);
            Assert.That(entities.GetComponent<Robust.Server.GameObjects.PointLightComponent>(glow.Owner).Color, Is.EqualTo(Color.FromHex("#d06dfa")));
            styles.SetFurnitureGlow(lamp, 7);
            Assert.That(entities.GetComponent<Robust.Server.GameObjects.PointLightComponent>(glow.Owner).Color, Is.EqualTo(Color.FromHex("#56e2aa")));
            Assert.That(styles.FurnitureGlows(grid).Single().Color, Is.EqualTo(7));
            styles.SetFurnitureGlow(lamp, -1);
            Assert.That(entities.EntityExists(glow.Owner), Is.False);

            var ship = entities.EnsureComponent<ParkingShuttleComponent>(grid);
            ship.Identity = Guid.NewGuid();
            ship.OwnerAccount = Guid.NewGuid();
            ship.ParkingProfile = 4;
            var profile = styles.ConfigureShip(grid, ship);
            profile.Title = "Asteria";
            profile.Description = "Vessel page";
            Assert.That(styles.Vessels("asteria"), Is.Empty);
            profile.Published = true;
            Assert.That(styles.Vessels("ASTERIA"), Is.EqualTo(new[] { new LagoonPropertySystem.PublicVesselPage("Asteria", "Vessel page") }));
            ship.Parked = true;
            Assert.That(styles.Vessels("asteria"), Is.Empty);
            ship.Parked = false;
            ship.OwnerAccount = Guid.NewGuid();
            Assert.That(styles.Vessels("asteria"), Is.Empty);
            Assert.That(styles.ConfigureShip(grid, ship).Published, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
