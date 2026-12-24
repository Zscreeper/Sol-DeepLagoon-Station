using System;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.Apartments;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonPropertyStoreTests
{
    [OneTimeSetUp]
    public void InitializeSqlite()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    [Test]
    public async Task PresetsStayScopedToAccountCharacterAndProperty()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var mine = new LagoonSitesStore.PropertyScope(Guid.NewGuid().ToString(), 10, "apartment", "reef");
            var moved = new ApartmentPlacement { Id = "chair-1", Furniture = "armchair", X = 5, Y = -3, Rotation = 2 };
            store.WritePropertyPreset(mine, 1, "Reading room", new[] { moved }, "property_layout_save", () => true);
            Assert.That(store.ReadPropertyPreset<ApartmentPlacement[]>(mine, 1)[0].SameAs(moved), Is.True);
            foreach (var other in new[] { mine with { Owner = Guid.NewGuid().ToString() }, mine with { Profile = 11 },
                         mine with { Property = "trench" }, mine with { Kind = "ship" } })
                Assert.That(() => store.ReadPropertyPreset<ApartmentPlacement[]>(other, 1), Throws.ArgumentException);

            var ship = mine with { Kind = "ship", Property = Guid.NewGuid().ToString("N") };
            var style = new LagoonPropertySystem.Style(3, 5, 6, "standard", "arrow", "panels", 8, 2);
            store.WritePropertyPreset(ship, 1, "Test vessel", style, "property_ship_save", () => true);
            Assert.That(store.ReadPropertyPreset<LagoonPropertySystem.Style>(ship, 1), Is.EqualTo(style));
            Assert.That(() => store.DeletePropertyPreset(mine, 1, "property_layout_delete", () => false), Throws.ArgumentException);
            Assert.That(store.ReadPropertyPreset<ApartmentPlacement[]>(mine, 1)[0].SameAs(moved), Is.True);
            var scene = new LagoonPropertySystem.LightingScene("neon", 4);
            var lighting = mine with { Kind = "lighting" };
            store.WritePropertyPreset(lighting, 1, "Reading light", scene, "property_light_save", () => true);
            Assert.That(store.ReadPropertyPreset<LagoonPropertySystem.LightingScene>(lighting, 1), Is.EqualTo(scene));
            Assert.That(store.ReadPropertyPreset<ApartmentPlacement[]>(mine, 1)[0].SameAs(moved), Is.True);
            return true;
        });
    }

    [Test]
    public async Task InteriorCollectionsCoverBaseAndExclusiveLicenses()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var owner = Guid.NewGuid().ToString();
            Assert.That(store.PropertyInteriorKits(owner, 0), Is.Empty);
            Assert.That(store.PropertyInteriorKits(owner, 2), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5 }));
            Assert.That(store.PropertyInteriorKits(owner, 4), Has.Length.EqualTo(12));
            Assert.That(store.CanUseInteriorKit(owner, 4, 12), Is.False);
            Assert.That(LagoonPropertySystem.InteriorKit(11).Scene, Is.EqualTo("holiday"));
            Assert.That(LagoonPropertySystem.InteriorKit(11).WallPattern, Is.EqualTo("holiday"));
            return true;
        });
    }

    [Test]
    public async Task GuestsCannotOpenOrModerateABookAndClosingPreservesItsEntries()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var owner = Guid.NewGuid().ToString();
            var visitor = Guid.NewGuid().ToString();
            const string apartment = "reef";
            var enable = new SiteRequest("property_guest_enable", Enabled: true);
            var entry = new SiteRequest("property_guest_write", Text: "First visit");
            Assert.That(() => store.ChangeGuestbook(owner, apartment, visitor, 22, "Visitor", enable, () => true), Throws.ArgumentException);
            Assert.That(() => store.ChangeGuestbook(owner, apartment, visitor, 22, "Visitor", entry, () => true), Throws.ArgumentException);
            store.ChangeGuestbook(owner, apartment, owner, 11, "Owner", enable, () => true);
            store.ChangeGuestbook(owner, apartment, visitor, 22, "Visitor", entry, () => true);
            store.ChangeGuestbook(owner, apartment, visitor, 22, "Visitor", entry with { Text = "Back again" }, () => true);
            var guest = JsonSerializer.SerializeToElement(store.Guestbook(owner, apartment, false));
            Assert.That(guest.GetProperty("entries").GetArrayLength(), Is.EqualTo(1));
            var saved = guest.GetProperty("entries")[0];
            Assert.That(saved.GetProperty("text").GetString(), Is.EqualTo("Back again"));
            var remove = new SiteRequest("property_guest_delete", Id: saved.GetProperty("id").GetInt64());
            Assert.That(() => store.ChangeGuestbook(owner, apartment, visitor, 22, "Visitor", remove, () => true), Throws.ArgumentException);
            store.ChangeGuestbook(owner, apartment, owner, 11, "Owner", enable with { Enabled = false }, () => true);
            Assert.That(JsonSerializer.SerializeToElement(store.Guestbook(owner, apartment, false)).GetProperty("entries").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(JsonSerializer.SerializeToElement(store.Guestbook(owner, apartment, true)).GetProperty("entries").GetArrayLength(), Is.EqualTo(1));
            return true;
        });
    }

    [TestCase("  Лагуна 7!  ", "Лагуна 7!")]
    [TestCase("123456789012345678901234", "123456789012345678901234")]
    [TestCase("1234567890123456789012345", null)]
    [TestCase("ОТКРЫТО\nЗАКРЫТО", null)]
    [TestCase("[color=red]", null)]
    [TestCase("Station\u202e7", null)]
    [TestCase(" ", "")]
    public void NeonInscriptionAcceptsOnlyShortPrintableText(string input, string? expected)
    {
        Assert.That(LagoonPropertySystem.ReadNeonText(input), Is.EqualTo(expected));
    }

    [Test]
    public async Task OrganizationCrestsUseCurrentActiveMemberBrand()
    {
        using var store = new LagoonSitesStore(":memory:");
        var passenger = new SiteActor(Guid.NewGuid().ToString(), "Passenger", "Navigator");
        const string login = "crew-member";
        await store.Authenticate(15, "register", login, Guid.NewGuid().ToString(), "", passenger);
        await store.Run(() =>
        {
            var owner = new SiteActor(Guid.NewGuid().ToString(), "Owner", "Captain");
            var stranger = Guid.NewGuid().ToString();
            var until = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 600;
            store.UpdateAccess(owner.Uid, 4, until, 0);
            store.Workshop(owner, 1, new SiteRequest("org_create", Title: "Europa Crew"));
            var club = store.MyOrganizations(owner.Uid)[0].Id;
            Assert.That(store.PropertyClubBrands(owner.Uid, club), Is.Empty);

            store.Workshop(owner, 1, new SiteRequest("org_boost", Id: club, Slot: 2));
            store.Workshop(owner, 1, new SiteRequest("org_design", Id: club, Title: "First brand", Slot: 7));
            Assert.That(store.PropertyClubBrands(owner.Uid, club),
                Is.EqualTo(new[] { new LagoonSitesStore.PropertyClubBrand(club, "Europa Crew", "First brand", 7) }));
            Assert.That(store.PropertyClubBrands(stranger, club), Is.Empty);
            store.Workshop(owner, 1, new SiteRequest("org_invite", Id: club, Target: login));
            Assert.That(store.PropertyClubBrands(passenger.Uid, club), Is.Empty);
            store.Workshop(passenger, 2, new SiteRequest("org_accept", Id: club));
            Assert.That(store.PropertyClubBrands(passenger.Uid, club)[0].Brand, Is.EqualTo("First brand"));

            store.Workshop(owner, 1, new SiteRequest("org_design", Id: club, Title: "New brand", Slot: 2));
            Assert.That(store.PropertyClubBrands(owner.Uid, club)[0].Brand, Is.EqualTo("New brand"));
            store.Workshop(passenger, 2, new SiteRequest("org_leave", Id: club));
            Assert.That(store.PropertyClubBrands(passenger.Uid, club), Is.Empty);
            store.UpdateAccess(owner.Uid, 3, until, 0);
            Assert.That(store.PropertyClubBrands(owner.Uid, club), Is.Empty);
            return true;
        });
    }
}
