using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Server.Decals;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.Loadouts;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Shuttles.Components;
using Content.Shared.Tag;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._DeepLagoon.DigitalCamera;

[RegisterComponent]
public sealed partial class LagoonPropertyPaintComponent : Component
{
    [DataField] public Color Color;
    [DataField] public Color Previous = Robust.Shared.Maths.Color.White;
}

[RegisterComponent]
public sealed partial class LagoonPropertyLampComponent : Component
{
    [DataField] public Color Color;
    [DataField] public Color Previous;
    [DataField] public bool WasOn;
}

[RegisterComponent]
public sealed partial class LagoonPropertyDesignComponent : Component
{
    [DataField] public int Finish = -1;
    [DataField] public int Accent = -1;
    [DataField] public int Console = -1;
    [DataField] public string Scene = "standard";
    [DataField] public string Emblem = "none";
    [DataField] public string WallPattern = "solid";
    [DataField] public int DesktopTheme = -1;
    [DataField] public int DesktopSplash = -1;
    [DataField] public int LightColor = -1;
    [DataField] public string SplashText = "";
    [DataField] public List<uint> Decals = [];
}

[RegisterComponent]
public sealed partial class LagoonVesselProfileComponent : Component
{
    [DataField] public Guid OwnerAccount;
    [DataField] public int OwnerProfile;
    [DataField] public string Title = "";
    [DataField] public string Description = "";
    [DataField] public bool Published;
    [DataField] public Dictionary<string, string> Crew = [];
    [DataField] public int CrewRevision;
    [DataField] public List<string> Travels = [];
    [DataField] public List<LagoonCrewPhoto> Photos = [];
    [DataField] public long NextPhotoId;
    [DataField] public long BrandClub;
}

[DataDefinition]
public sealed partial class LagoonCrewPhoto
{
    [DataField] public long Id;
    [DataField] public Guid Author;
    [DataField] public int Profile;
    [DataField] public long File;
    [DataField] public string Title = "";
    [DataField] public string AuthorName = "";
}

[RegisterComponent]
public sealed partial class LagoonPropertyDesktopComponent : Component
{
    [DataField] public int Theme = -1;
    [DataField] public int Splash = -1;
    [DataField] public string SplashText = "";
}

[RegisterComponent]
public sealed partial class LagoonVesselPlaqueComponent : Component;

public sealed partial class LagoonPropertySystem : EntitySystem
{
    internal const int NeutralLightColor = -2;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPointLightSystem _pointLights = default!;
    [Dependency] private SharedPoweredLightSystem _poweredLights = default!;
    [Dependency] private SharedLightBulbSystem _bulbs = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private MetaDataSystem _meta = default!;

    private static readonly Color[] Colors =
    [
        Color.FromHex("#3699b8"), Color.FromHex("#d06dfa"), Color.FromHex("#6cdadb"), Color.FromHex("#fbd174"),
        Color.FromHex("#8572ea"), Color.FromHex("#f78e81"), Color.FromHex("#b38592"), Color.FromHex("#56e2aa"),
        Color.FromHex("#80aeff"), Color.FromHex("#fdac67"), Color.FromHex("#afd6e4"), Color.FromHex("#fb685b"),
    ];

    internal readonly record struct Style(int Finish, int Accent, int Console, string Scene, string Emblem,
        string WallPattern = "solid", int DesktopTheme = -1, int DesktopSplash = -1, int LightColor = -1, string SplashText = "");

    public override void Initialize()
    {
        SubscribeLocalEvent<LagoonPropertyPaintComponent, ComponentStartup>(OnPaintStartup);
        SubscribeLocalEvent<LagoonPropertyDesktopComponent, ComponentStartup>(OnDesktopStartup);
        SubscribeLocalEvent<FTLCompletedEvent>(OnArrival);
    }

    internal static bool ValidColor(int style) => style >= -1 && style < Colors.Length;
    private static Color? Palette(int id) => id >= 0 && id < Colors.Length ? Colors[id] : null;

    internal Style CurrentStyle(EntityUid grid) => TryComp<LagoonPropertyDesignComponent>(grid, out var current)
        ? new(current.Finish, current.Accent, current.Console, current.Scene, current.Emblem,
            current.WallPattern, current.DesktopTheme, current.DesktopSplash, current.LightColor, current.SplashText)
        : new(-1, -1, -1, "standard", "none");

    internal void ApplyStyle(EntityUid grid, Style style, bool shuttle)
    {
        var current = EnsureComp<LagoonPropertyDesignComponent>(grid);
        current.Finish = style.Finish;
        current.Accent = style.Accent;
        current.Console = style.Console;
        current.Scene = style.Scene;
        current.Emblem = style.Emblem;
        current.WallPattern = style.WallPattern;
        current.DesktopTheme = style.DesktopTheme;
        current.DesktopSplash = style.DesktopSplash;
        current.LightColor = style.LightColor;
        current.SplashText = style.SplashText;

        EntityUid? navigation = null;
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var uid))
        {
            if (!Transform(uid).Anchored)
                continue;

            if (_tags.HasTag(uid, "Wall"))
                Paint(uid, WallColor(style, Transform(uid).LocalPosition));
            else if (shuttle && (HasComp<ShuttleConsoleComponent>(uid) || HasComp<RadarConsoleComponent>(uid)))
            {
                Paint(uid, Palette(style.Console));
                navigation ??= uid;
            }
            if (TryComp<PoweredLightComponent>(uid, out var light))
                SetLamp(uid, light, style.Scene, style.LightColor == NeutralLightColor ? null : Palette(style.LightColor) ?? Palette(style.Accent));
            if (shuttle && HasComp<DigitalCameraGalleryComponent>(uid) && !HasComp<DigitalCameraComponent>(uid))
                SetDesktop(uid, style.DesktopTheme, style.DesktopSplash, style.SplashText);
        }

        foreach (var id in current.Decals)
            _decals.RemoveDecal(grid, id);
        current.Decals.Clear();

        if (style.Accent >= 0 || style.Emblem != "none")
            PaintFloor(grid, current, style, navigation);
    }

    private static Color? WallColor(Style style, Vector2 position)
    {
        var cell = (int) MathF.Floor(position.X) + (int) MathF.Floor(position.Y);
        return style.WallPattern switch
        {
            "panels" when (cell & 1) != 0 => Palette(style.Accent) ?? Color.FromHex("#a6c0cd"),
            "bands" when Math.Abs((int) MathF.Floor(position.Y) % 4) <= 1 => Palette(style.Accent) ?? Color.FromHex("#a6c0cd"),
            "borders" when Math.Abs((int) MathF.Floor(position.X) % 4) == 0 => Palette(style.Accent) ?? Color.FromHex("#8b939e"),
            "holiday" => HolidayColor(cell),
            _ => Palette(style.Finish),
        };
    }

    private static Color HolidayColor(int cell) => Math.Abs(cell % 3) switch
    {
        0 => Color.FromHex("#e77b7a"),
        1 => Color.FromHex("#79cf9c"),
        _ => Color.FromHex("#ffd088"),
    };

    private void SetDesktop(EntityUid uid, int theme, int splash, string splashText)
    {
        if (theme < 0 && splash < 0 && !HasComp<LagoonPropertyDesktopComponent>(uid))
            return;

        var desktop = EnsureComp<LagoonPropertyDesktopComponent>(uid);
        desktop.Theme = theme;
        desktop.Splash = splash;
        desktop.SplashText = splashText;
        PublishDesktop(uid, desktop);
    }

    private void OnDesktopStartup(Entity<LagoonPropertyDesktopComponent> uid, ref ComponentStartup ev) => PublishDesktop(uid, uid.Comp);

    private void PublishDesktop(EntityUid uid, LagoonPropertyDesktopComponent desktop)
    {
        EnsureComp<AppearanceComponent>(uid);
        _appearance.SetData(uid, LagoonPropertyDesktopVisuals.Theme, desktop.Theme);
        _appearance.SetData(uid, LagoonPropertyDesktopVisuals.Splash, desktop.Splash);
        _appearance.SetData(uid, LagoonPropertyDesktopVisuals.SplashText, desktop.SplashText);
    }

    private void PaintFloor(EntityUid grid, LagoonPropertyDesignComponent current, Style style, EntityUid? navigation)
    {
        var gridComp = Comp<MapGridComponent>(grid);
        var tiles = _map.GetAllTiles(grid, gridComp).Where(tile => !tile.Tile.IsEmpty).Select(tile => tile.GridIndices).ToHashSet();
        var color = Palette(style.Accent) ?? Palette(style.Finish) ?? Color.White;
        // Put short accent strips immediately inside the two sides of the hull.
        if (style.Accent >= 0)
        {
            foreach (var row in tiles.GroupBy(tile => tile.Y).OrderBy(row => row.Key).Take(100))
            {
                var left = row.Min(tile => tile.X) + 1;
                var right = row.Max(tile => tile.X) - 1;
                if (right <= left)
                    continue;

                Add(new Vector2i(left, row.Key), "TrimlineWest");
                Add(new Vector2i(right, row.Key), "TrimlineEast");
            }
        }

        if (style.Emblem != "none" && navigation is { } console)
        {
            var origin = Transform(console).LocalPosition;
            var location = tiles.Where(tile => new Vector2(tile.X + .5f, tile.Y + .5f) != origin)
                .OrderBy(tile => Vector2.DistanceSquared(new Vector2(tile.X + .5f, tile.Y + .5f), origin)).ThenBy(tile => tile.X)
                .ThenBy(tile => tile.Y).FirstOrDefault();
            Add(location, style.Emblem == "arrow" ? "ArrowsGreyscale" : "TrimlineNorthEastCorner");
        }

        void Add(Vector2i tile, string decal)
        {
            if (tiles.Contains(tile) && _decals.TryAddDecal(decal, new EntityCoordinates(grid, new Vector2(tile.X, tile.Y)),
                    out var id, color, zIndex: 1))
                current.Decals.Add(id);
        }
    }

    private void SetLamp(EntityUid uid, PoweredLightComponent light, string scene, Color? accent)
    {
        if (_poweredLights.GetBulb(uid, light) is not { } bulb || !TryComp<LightBulbComponent>(bulb, out var bulbComp))
            return;

        if (scene == "standard")
        {
            if (TryComp<LagoonPropertyLampComponent>(bulb, out var original))
            {
                _bulbs.SetColor(bulb, original.Previous, bulbComp);
                _pointLights.SetColor(uid, original.Previous);
                _poweredLights.SetState(uid, original.WasOn, light);
                RemComp<LagoonPropertyLampComponent>(bulb);
            }
            return;
        }

        if (!TryComp<LagoonPropertyLampComponent>(bulb, out var state))
        {
            state = new LagoonPropertyLampComponent { Previous = bulbComp.Color, WasOn = light.On };
            AddComp(bulb, state);
        }

        state.Color = scene switch
        {
            "warm" => Color.FromHex("#ffc88f"),
            "cool" => Color.FromHex("#a6d9fc"),
            "neon" => accent ?? Color.FromHex("#e769ff"),
            "holiday" => HolidayColor((int) MathF.Floor(Transform(uid).LocalPosition.X) +
                                       (int) MathF.Floor(Transform(uid).LocalPosition.Y)),
            _ => state.Previous,
        };
        _bulbs.SetColor(bulb, state.Color, bulbComp);
        _pointLights.SetColor(uid, state.Color);
        _poweredLights.SetState(uid, scene != "dark", light);
    }

    private void Paint(EntityUid uid, Color? color)
    {
        if (color is not { } value)
        {
            if (!TryComp<LagoonPropertyPaintComponent>(uid, out var original))
                return;

            SetPaint(uid, original.Previous);
            RemComp<LagoonPropertyPaintComponent>(uid);
            return;
        }

        if (!TryComp<LagoonPropertyPaintComponent>(uid, out var paint))
        {
            var baseline = TryComp<AppearanceComponent>(uid, out var appearance) &&
                _appearance.TryGetData<Color>(uid, PersonalLoadoutVisuals.Color, out var prior, appearance) ? prior : Color.White;
            AddComp(uid, new LagoonPropertyPaintComponent { Previous = baseline, Color = value });
        }
        else
        {
            paint.Color = value;
            SetPaint(uid, value);
        }
    }

    private void OnPaintStartup(Entity<LagoonPropertyPaintComponent> uid, ref ComponentStartup ev) => SetPaint(uid, uid.Comp.Color);

    private void SetPaint(EntityUid uid, Color color)
    {
        EnsureComp<PersonalLoadoutVisualsComponent>(uid);
        EnsureComp<AppearanceComponent>(uid);
        _appearance.SetData(uid, PersonalLoadoutVisuals.Color, color);
    }

    internal LagoonVesselProfileComponent ConfigureShip(EntityUid grid, ParkingShuttleComponent ship)
    {
        var data = EnsureComp<LagoonVesselProfileComponent>(grid);
        if (data.OwnerAccount == ship.OwnerAccount && data.OwnerProfile == ship.ParkingProfile)
            return data;

        data.OwnerAccount = ship.OwnerAccount;
        data.OwnerProfile = ship.ParkingProfile;
        data.Title = data.Description = "";
        data.Published = false;
        data.Crew.Clear();
        data.CrewRevision = 0;
        data.Travels.Clear();
        data.Photos.Clear();
        data.NextPhotoId = 0;
        data.BrandClub = 0;
        SetPropertySign(grid, grid, "", null, true);
        UpdatePlaque(grid, data, grid);
        return data;
    }

    internal void UpdatePlaque(EntityUid grid, LagoonVesselProfileComponent profile, EntityUid host)
    {
        EntityUid? plaque = null;
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var uid))
        {
            if (HasComp<LagoonVesselPlaqueComponent>(uid))
            {
                plaque = uid;
                break;
            }
        }

        if (string.IsNullOrEmpty(profile.Title))
        {
            if (plaque != null)
                Del(plaque.Value);
            return;
        }

        if (plaque == null)
        {
            var origin = _transform.WithEntityId(Transform(host).Coordinates, grid).Position;
            var at = origin;
            var best = 9f;
            children = Transform(grid).ChildEnumerator;
            while (children.MoveNext(out var candidate))
            {
                if (!_tags.HasTag(candidate, "Wall") || !Transform(candidate).Anchored)
                    continue;

                var location = Transform(candidate).LocalPosition;
                var distance = Vector2.DistanceSquared(origin, location);
                if (distance >= best) continue;
                best = distance;
                at = location;
            }
            plaque = EntityManager.SpawnAttachedTo("DLLagoonVesselPlaque", new EntityCoordinates(grid, at));
        }

        _meta.SetEntityName(plaque.Value, profile.Title);
        _meta.SetEntityDescription(plaque.Value, profile.Description);
    }

    private void OnArrival(ref FTLCompletedEvent ev)
    {
        if (!TryComp<ParkingShuttleComponent>(ev.Entity, out var ship) || ship.Parked ||
            ship.Identity == Guid.Empty || ship.OwnerAccount == Guid.Empty || ship.ParkingProfile <= 0)
            return;

        var data = ConfigureShip(ev.Entity, ship);
        data.Travels.Add($"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC · {Name(ev.MapUid)}");
        if (data.Travels.Count > 40)
            data.Travels.RemoveAt(0);
    }
}
