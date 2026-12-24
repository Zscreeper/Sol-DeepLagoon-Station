using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server._NF.Bank;
using Content.Shared._DeepLagoon.Apartments;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private readonly HashSet<Guid> _propertyRequests = [];

    internal Task<Dictionary<(long Club, Guid Owner), LagoonSitesStore.PropertyClubBrand>> LoadPropertyBrands((long Club, Guid Owner)[] links)
    {
        var store = Sites;
        return store.Run(() => links.Distinct()
            .Select(link => (Link: link, Brand: store.PropertyClubBrands(link.Owner.ToString(), link.Club).FirstOrDefault()))
            .Where(item => item.Brand != null)
            .ToDictionary(item => item.Link, item => item.Brand!));
    }

    private static object PropertyNeonPayload((string Text, int Color) neon) => new { text = neon.Text, color = neon.Color };

    private bool CanUseApartmentWorkshop(EntityUid terminal, EntityUid actor) =>
        TryComp<ActorComponent>(actor, out var identity) &&
        EntityManager.System<ApartmentSystem>().PropertyApartment(identity.PlayerSession) is { } apartment &&
        Transform(terminal).GridUid == apartment.Grid && CanControl(actor, terminal) &&
        _interaction.InRangeUnobstructed(actor, terminal);

    internal void OpenApartmentWorkshop(EntityUid terminal, EntityUid actor)
    {
        if (CanUseApartmentWorkshop(terminal, actor))
            _ui.TryOpenUi(terminal, UiKey, actor);
    }

    private async Task HandleProperty(EntityUid device, UiSession session, SiteRequest cmd)
    {
        var profile = GuestProfile(session);
        if (profile <= 0 || !HasSiteAccess(device, session))
            throw new ArgumentException("forbidden");

        var uid = session.Player.UserId.UserId;
        var user = uid.ToString();
        var tier = DesktopTier(session);
        var epoch = session.SiteEpoch;
        var store = Sites;
        var apartments = EntityManager.System<ApartmentSystem>();
        var properties = EntityManager.System<LagoonPropertySystem>();
        var apartment = apartments.PropertyApartment(session.Player);
        var homeOwner = apartment?.Owner.UserId.ToString();
        var ownsApartment = apartment != null && apartment.Owner == session.Player.UserId;
        var grid = Transform(session.Actor).GridUid;
        var ownsShip = TryComp<ParkingShuttleComponent>(grid, out var ship) && !ship.Parked && ship.Identity != Guid.Empty &&
                       ship.OwnerAccount == uid && ship.ParkingProfile == profile;
        var shipId = ownsShip ? ship!.Identity : Guid.Empty;
        var name = MetaData(session.Actor).EntityName;

        bool Alive() => !_siteShutdown && session.SiteEpoch == epoch;
        bool Current() => Alive() && HasSiteAccess(device, session) && GuestProfile(session) == profile &&
                          Transform(session.Actor).GridUid == grid;
        bool IsApartmentCurrent() => Current() && apartment != null && apartments.PropertyApartment(session.Player) == apartment;
        bool IsShipCurrent() => Current() && ownsShip && TryComp<ParkingShuttleComponent>(grid, out var current) &&
                                current == ship && !current.Parked && current.Identity == shipId &&
                                current.OwnerAccount == uid && current.ParkingProfile == profile;
        async Task ApplyApartmentStyle(LagoonPropertySystem.Style style)
        {
            var home = apartment!;
            var previous = properties.CurrentStyle(home.Grid);
            properties.ApplyStyle(home.Grid, style, false);
            if (await apartments.SavePropertyApartment(session.Player, home))
                return;
            if (Exists(home.Grid))
                properties.ApplyStyle(home.Grid, previous, false);
            throw new ArgumentException("property_save");
        }

        if (!_propertyRequests.Add(uid))
            throw new ArgumentException("busy");

        try
        {
            if (cmd.Action == "property_vessel_find")
            {
                var query = PropertyText(cmd.Query, 50, required: true);
                var rows = properties.Vessels(query).Select(page => new { title = page.Title, text = page.Text }).ToArray();
                ReplySite(device, session, cmd.Request, new { ok = true, rows });
                return;
            }

            if (cmd.Action.StartsWith("property_photo_", StringComparison.Ordinal))
            {
                await HandlePropertyGallery(device, session, cmd, store, profile, tier, ownsShip, Current);
                return;
            }

            if (cmd.Action == "property_home")
            {
                if (apartment != null)
                {
                    var scope = new LagoonSitesStore.PropertyScope(user, profile, "apartment", apartment.Template.ID);
                    var state = await store.Run(() => new
                    {
                        layouts = ownsApartment ? store.ListPropertyPresets(scope) : null,
                        lighting = ownsApartment ? store.ListPropertyPresets(scope with { Kind = "lighting" }) : null,
                        kits = ownsApartment ? store.PropertyInteriorKits(user, tier) : [],
                        selected_style = ownsApartment ? store.SelectedStyle(user, profile, "interior") : -1,
                        guestbook = store.Guestbook(homeOwner!, apartment.Template.ID, ownsApartment),
                    });
                    if (IsApartmentCurrent())
                        ReplySite(device, session, cmd.Request, new { ok = true, kind = "apartment", owner = ownsApartment, tier, state,
                            design = ownsApartment ? PropertyStylePayload(properties.CurrentStyle(apartment.Grid)) : null,
                            neon = ownsApartment ? PropertyNeonPayload(properties.ReadNeonSign(apartment.Grid)) : null,
                            furniture = ownsApartment ? properties.FurnitureGlows(apartment.Grid).OrderBy(row => row.Key, StringComparer.Ordinal)
                                .Select(row => new { key = row.Key, name = Name(row.Entity), color = row.Color }).ToArray() : null });
                    return;
                }

                if (ownsShip && grid is { } ownGrid)
                {
                    var scope = new LagoonSitesStore.PropertyScope(user, profile, "ship", shipId.ToString("N"));
                    var state = await store.Run(() => new { layouts = store.ListPropertyPresets(scope),
                        selected_style = store.SelectedStyle(user, profile, "shuttle"),
                        brands = store.PropertyClubBrands(user).Select(brand => new { id = brand.Id, name = brand.Name, brand = brand.Brand }).ToArray() });
                    if (IsShipCurrent())
                    {
                        var data = properties.ConfigureShip(ownGrid, ship!);
                        var crew = data.Crew.Values.Select((crewName, index) => new { id = index + 1, name = crewName }).ToArray();
                        var aboard = PropertyPassengers(ownGrid).Where(x => x.Entity != session.Actor)
                            .Select(x => new { id = GetNetEntity(x.Entity).Id, name = x.Name, member = data.Crew.ContainsKey(x.Key) }).ToArray();
                        ReplySite(device, session, cmd.Request, new { ok = true, kind = "ship", owner = true, tier, state,
                            design = PropertyStylePayload(properties.CurrentStyle(ownGrid)), title = data.Title, text = data.Description,
                            branding = data.BrandClub, neon = PropertyNeonPayload(properties.ReadNeonSign(ownGrid)), published = data.Published,
                            crew, aboard, crew_revision = data.CrewRevision,
                            travels = data.Travels.AsEnumerable().Reverse().ToArray(), gallery = PropertyGalleryRows(data, uid, profile, true),
                            fixed_desktop = Transform(device).Anchored && Transform(device).GridUid == ownGrid });
                    }
                    return;
                }

                if (TryComp<LagoonVesselProfileComponent>(grid, out var page) && ship != null && !ship.Parked &&
                    page.OwnerAccount == ship.OwnerAccount && page.OwnerProfile == ship.ParkingProfile)
                {
                    var member = page.Crew.ContainsKey(PropertyCrewKey(uid, profile));
                    if (member || page.Title.Length != 0)
                    {
                        ReplySite(device, session, cmd.Request, new { ok = true, kind = member ? "ship_crew" : "ship_page", tier,
                            title = page.Title, text = page.Description,
                            gallery = member ? PropertyGalleryRows(page, uid, profile, false) : null });
                        return;
                    }
                }

                ReplySite(device, session, cmd.Request, new { ok = true, kind = "none" });
                return;
            }

            if (cmd.Action.StartsWith("property_guest_", StringComparison.Ordinal))
            {
                if (apartment == null || !IsApartmentCurrent() || cmd.Action == "property_guest_enable" && (!ownsApartment || cmd.Enabled && tier < 2))
                    throw new ArgumentException("forbidden");

                var result = await store.Run(() => store.ChangeGuestbook(homeOwner!, apartment.Template.ID, user, profile, name, cmd, Alive));
                if (IsApartmentCurrent())
                    ReplySite(device, session, cmd.Request, new { ok = true, guestbook = result });
                return;
            }

            if (cmd.Action.StartsWith("property_layout_", StringComparison.Ordinal))
            {
                if (!ownsApartment || !IsApartmentCurrent() || tier < 3 || !ValidPropertySlot(cmd.Slot, tier))
                    throw new ArgumentException("forbidden");

                var scope = new LagoonSitesStore.PropertyScope(user, profile, "apartment", apartment!.Template.ID);
                switch (cmd.Action)
                {
                    case "property_layout_save":
                    {
                        var preset = apartments.CapturePropertyLayout(session.Player, apartment);
                        if (preset.Length == 0) throw new ArgumentException("not_found");
                        var title = PropertyText(cmd.Title, 40, required: true);
                        await store.Run(() => store.WritePropertyPreset(scope, cmd.Slot, title, preset, cmd.Action, Alive));
                        break;
                    }
                    case "property_layout_load":
                    {
                        var preset = await store.Run(() => store.ReadPropertyPreset<ApartmentPlacement[]>(scope, cmd.Slot));
                        if (!IsApartmentCurrent() || DesktopTier(session) < 3)
                            throw new ArgumentException("forbidden");
                        if (await apartments.ApplyPropertyLayout(session.Player, apartment, preset) is { } error)
                        {
                            if (Current()) ReplySite(device, session, cmd.Request, new { ok = false, error = "property_layout", detail = error });
                            return;
                        }
                        break;
                    }
                    case "property_layout_delete":
                        await store.Run(() => store.DeletePropertyPreset(scope, cmd.Slot, cmd.Action, Alive));
                        break;
                    default:
                        throw SiteRequest.Invalid();
                }
            }
            else if (cmd.Action == "property_apart_style")
            {
                if (!ownsApartment || !IsApartmentCurrent()) throw new ArgumentException("forbidden");

                var style = ReadPropertyStyle(cmd, false);
                var unlocked = await store.Run(() => store.SelectedStyle(user, profile, "interior"));
                if (!IsApartmentCurrent() || !MayUsePropertyStyle(style, DesktopTier(session), unlocked))
                    throw new ArgumentException("forbidden");

                await ApplyApartmentStyle(style);
            }
            else if (cmd.Action == "property_interior_kit")
            {
                if (!ownsApartment || !IsApartmentCurrent() || !await store.Run(() => store.CanUseInteriorKit(user, tier, cmd.Slot)) || !IsApartmentCurrent())
                    throw new ArgumentException("forbidden");
                await ApplyApartmentStyle(LagoonPropertySystem.InteriorKit(cmd.Slot));
            }
            else if (cmd.Action == "property_furniture_glow")
            {
                var index = cmd.Slot - 1;
                if (!ownsApartment || !IsApartmentCurrent() || !LagoonPropertySystem.ValidColor(index) || index >= 0 && tier < 2)
                    throw new ArgumentException("forbidden");
                var home = apartment!;
                var furniture = properties.FurnitureGlows(home.Grid).ToArray();
                var furnished = furniture.FirstOrDefault(row => row.Key == cmd.Target);
                if (!furnished.Entity.IsValid())
                    throw new ArgumentException("not_found");
                if (index >= 0 && furnished.Color < 0 && furniture.Count(row => row.Color >= 0) >= 16)
                    throw new ArgumentException("property_limit");
                properties.SetFurnitureGlow(furnished.Entity, index);
                if (!await apartments.SavePropertyApartment(session.Player, home))
                {
                    if (Exists(furnished.Entity))
                        properties.SetFurnitureGlow(furnished.Entity, furnished.Color);
                    throw new ArgumentException("property_save");
                }
            }
            else if (cmd.Action.StartsWith("property_light_", StringComparison.Ordinal))
            {
                if (!ownsApartment || !IsApartmentCurrent() || tier < 3 || !ValidPropertySlot(cmd.Slot, tier))
                    throw new ArgumentException("forbidden");

                var scope = new LagoonSitesStore.PropertyScope(user, profile, "lighting", apartment!.Template.ID);
                var style = properties.CurrentStyle(apartment.Grid);
                switch (cmd.Action)
                {
                    case "property_light_save":
                        var title = PropertyText(cmd.Title, 40, required: true);
                        var color = style.LightColor == -1 && style.Accent < 0 ? LagoonPropertySystem.NeutralLightColor :
                            style.LightColor == -1 ? style.Accent : style.LightColor;
                        var scene = new LagoonPropertySystem.LightingScene(style.Scene, color);
                        await store.Run(() => store.WritePropertyPreset(scope, cmd.Slot, title, scene, cmd.Action, Alive));
                        break;
                    case "property_light_load":
                        var preset = await store.Run(() => store.ReadPropertyPreset<LagoonPropertySystem.LightingScene>(scope, cmd.Slot));
                        if (!IsApartmentCurrent() || DesktopTier(session) < 3 || !LagoonPropertySystem.ValidScene(preset.Mode) ||
                            preset.Color != LagoonPropertySystem.NeutralLightColor && !LagoonPropertySystem.ValidColor(preset.Color))
                            throw new ArgumentException("forbidden");
                        await ApplyApartmentStyle(style with { Scene = preset.Mode, LightColor = preset.Color });
                        break;
                    case "property_light_del":
                        await store.Run(() => store.DeletePropertyPreset(scope, cmd.Slot, cmd.Action, Alive));
                        break;
                    default:
                        throw SiteRequest.Invalid();
                }
            }
            else if (cmd.Action == "property_neon")
            {
                var text = LagoonPropertySystem.ReadNeonText(cmd.Text) ?? throw SiteRequest.Invalid();
                if (cmd.Slot is < 0 or > 11)
                    throw SiteRequest.Invalid();
                if (text.Length != 0 && tier < 2)
                    throw new ArgumentException("forbidden");

                if (ownsApartment && IsApartmentCurrent())
                {
                    var target = apartment!.Grid;
                    var old = properties.ReadNeonSign(target);
                    properties.SetNeonSign(target, session.Actor, text, cmd.Slot);
                    if (!await apartments.SavePropertyApartment(session.Player, apartment))
                    {
                        if (Exists(target))
                            properties.SetNeonSign(target, target, old.Text, old.Color);
                        throw new ArgumentException("property_save");
                    }
                }
                else if (IsShipCurrent() && grid is { } signVessel)
                    properties.SetNeonSign(signVessel, session.Actor, text, cmd.Slot);
                else
                    throw new ArgumentException("forbidden");
            }
            else if (IsShipCurrent() && grid is { } vessel)
            {
                var scope = new LagoonSitesStore.PropertyScope(user, profile, "ship", shipId.ToString("N"));
                switch (cmd.Action)
                {
                    case "property_ship_brand" when cmd.Id >= 0:
                    {
                        LagoonSitesStore.PropertyClubBrand? brand = null;
                        if (cmd.Id > 0)
                        {
                            if (tier < 2)
                                throw new ArgumentException("forbidden");
                            brand = await store.Run(() => store.PropertyClubBrands(user, cmd.Id).FirstOrDefault());
                            if (brand == null || !IsShipCurrent() || DesktopTier(session) < 2)
                                throw new ArgumentException("forbidden");
                        }
                        properties.LinkCrewBrand(vessel, session.Actor, properties.ConfigureShip(vessel, ship!), brand);
                        break;
                    }
                    case "property_ship_style":
                    {
                        var style = ReadPropertyStyle(cmd, true);
                        var unlocked = await store.Run(() => store.SelectedStyle(user, profile, "shuttle"));
                        if (!IsShipCurrent() || !MayUsePropertyStyle(style, DesktopTier(session), unlocked))
                            throw new ArgumentException("forbidden");
                        properties.ApplyStyle(vessel, style, true);
                        break;
                    }
                    case "property_ship_save" when tier >= 3 && ValidPropertySlot(cmd.Slot, tier):
                    {
                        var style = properties.CurrentStyle(vessel);
                        var title = PropertyText(cmd.Title, 40, required: true);
                        await store.Run(() => store.WritePropertyPreset(scope, cmd.Slot, title, style, cmd.Action, Alive));
                        break;
                    }
                    case "property_ship_load" when tier >= 3 && ValidPropertySlot(cmd.Slot, tier):
                    {
                        var style = await store.Run(() => store.ReadPropertyPreset<LagoonPropertySystem.Style>(scope, cmd.Slot));
                        if (!IsShipCurrent() || DesktopTier(session) < 3) throw new ArgumentException("forbidden");
                        properties.ApplyStyle(vessel, style, true);
                        break;
                    }
                    case "property_ship_delete" when tier >= 3 && ValidPropertySlot(cmd.Slot, tier):
                        await store.Run(() => store.DeletePropertyPreset(scope, cmd.Slot, cmd.Action, Alive));
                        break;
                    case "property_ship_page" when tier >= 2:
                    {
                        var title = PropertyText(cmd.Title, 50);
                        var description = PropertyText(cmd.Text, 600);
                        var data = properties.ConfigureShip(vessel, ship!);
                        data.Title = title;
                        data.Description = description;
                        if (title.Length == 0)
                            data.Published = false;
                        properties.UpdatePlaque(vessel, data, session.Actor);
                        break;
                    }
                    case "property_ship_public":
                    {
                        var data = properties.ConfigureShip(vessel, ship!);
                        if (cmd.Enabled && (tier < 2 || data.Title.Length == 0))
                            throw new ArgumentException("forbidden");
                        data.Published = cmd.Enabled;
                        break;
                    }
                    case "property_crew" when tier >= 2 && cmd.Id is > 0 and <= int.MaxValue:
                    {
                        var profileData = properties.ConfigureShip(vessel, ship!);
                        var passenger = PropertyPassengers(vessel).FirstOrDefault(x => GetNetEntity(x.Entity).Id == cmd.Id);
                        if (passenger.Key == null || passenger.Entity == session.Actor) throw new ArgumentException("not_found");
                        if (cmd.Enabled)
                        {
                            if (profileData.Crew.Count >= 30 && !profileData.Crew.ContainsKey(passenger.Key))
                                throw new ArgumentException("property_limit");
                            profileData.Crew[passenger.Key] = passenger.Name;
                        }
                        else
                            profileData.Crew.Remove(passenger.Key);
                        profileData.CrewRevision++;
                        break;
                    }
                    case "property_crew_remove" when tier >= 2 && cmd.Id is > 0 and <= 30:
                    {
                        var profileData = properties.ConfigureShip(vessel, ship!);
                        if (profileData.CrewRevision != cmd.Version) throw new ArgumentException("conflict");
                        var manifest = profileData.Crew;
                        var entry = manifest.ElementAtOrDefault((int) cmd.Id - 1);
                        if (entry.Key == null || entry.Value != cmd.Title) throw new ArgumentException("conflict");
                        manifest.Remove(entry.Key);
                        profileData.CrewRevision++;
                        break;
                    }
                    default:
                        throw new ArgumentException("forbidden");
                }
            }
            else
                throw new ArgumentException("forbidden");

            if (cmd.Action is not ("property_layout_save" or "property_layout_delete" or "property_ship_save" or "property_ship_delete" or "property_light_save" or "property_light_del"))
                await store.Run(() => { store.AuditProperty(user, cmd.Action); return true; });

            if (Current()) ReplySite(device, session, cmd.Request, new { ok = true });
        }
        finally
        {
            _propertyRequests.Remove(uid);
        }
    }

    private IEnumerable<(EntityUid Entity, string Key, string Name)> PropertyPassengers(EntityUid grid)
    {
        var passengers = EntityQueryEnumerator<BankCharacterComponent, ActorComponent, TransformComponent>();
        while (passengers.MoveNext(out var uid, out var character, out var actor, out var transform))
        {
            if (transform.GridUid == grid && character.Profile > 0 && actor.PlayerSession.UserId.UserId == character.User)
                yield return (uid, PropertyCrewKey(character.User, character.Profile), MetaData(uid).EntityName);
        }
    }

    private static bool ValidPropertySlot(int slot, int tier) => slot >= 1 && slot <= (tier >= 4 ? 8 : 3);

    private static object PropertyStylePayload(LagoonPropertySystem.Style style) => new
    {
        finish = style.Finish, accent = style.Accent, console = style.Console, scene = style.Scene, emblem = style.Emblem,
        wall_pattern = style.WallPattern, desktop_theme = style.DesktopTheme, desktop_splash = style.DesktopSplash,
        light_color = style.LightColor, splash_text = style.SplashText,
    };

    private static string PropertyText(string input, int limit, bool required = false)
    {
        var text = input.Trim();
        if (text.Length > limit || required && text.Length == 0 || text.Any(char.IsControl)) throw SiteRequest.Invalid();
        return text;
    }

    private static LagoonPropertySystem.Style ReadPropertyStyle(SiteRequest cmd, bool ship)
    {
        var colors = cmd.Target.Split(',');
        var pattern = string.IsNullOrEmpty(cmd.Material) ? "solid" : cmd.Material;
        var desktop = cmd.Offset - 1;
        var splash = ship ? cmd.File : -1;
        var splashText = ship && splash >= 0 ? LagoonPropertySystem.ReadNeonText(cmd.Text) ?? throw SiteRequest.Invalid() : "";
        var light = cmd.Category is >= 0 and <= 13 ? (cmd.Category == 13 ? LagoonPropertySystem.NeutralLightColor : (int) cmd.Category - 1) : int.MinValue;
        if (colors.Length != 3 || !int.TryParse(colors[0], out var finish) || !int.TryParse(colors[1], out var accent) ||
            !int.TryParse(colors[2], out var console) || !LagoonPropertySystem.ValidColor(finish) || !LagoonPropertySystem.ValidColor(accent) ||
            !LagoonPropertySystem.ValidColor(console) || !LagoonPropertySystem.ValidColor(desktop) || splash is < -1 or > 2 ||
            (!ship && (console != -1 || desktop != -1)) || pattern is not ("solid" or "panels" or "bands" or "borders" or "holiday") ||
            !LagoonPropertySystem.ValidScene(cmd.Kind) || light != LagoonPropertySystem.NeutralLightColor && !LagoonPropertySystem.ValidColor(light) ||
            (ship ? cmd.Asset is not ("none" or "arrow" or "orbit") : cmd.Asset != "none"))
            throw SiteRequest.Invalid();

        return new LagoonPropertySystem.Style(finish, accent, console, cmd.Kind, cmd.Asset, pattern, desktop, splash, light, splashText);
    }

    private static bool MayUsePropertyStyle(LagoonPropertySystem.Style style, int tier, int unlocked) =>
        tier >= 2 || (style.Finish < 0 || style.Finish == unlocked) && (style.Accent < 0 || style.Accent == unlocked) &&
        (style.Console < 0 || style.Console == unlocked) && (style.DesktopTheme < 0 || style.DesktopTheme == unlocked) &&
        (style.LightColor < 0 || style.LightColor == unlocked) &&
        (style.DesktopSplash < 0 || unlocked >= 0) && style.Emblem == "none" &&
        (style.WallPattern == "solid" || unlocked >= 0) && (style.Scene == "standard" || unlocked >= 0);
}
