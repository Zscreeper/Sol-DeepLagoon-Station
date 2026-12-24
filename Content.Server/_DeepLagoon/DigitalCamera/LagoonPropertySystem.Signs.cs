using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class LagoonPropertySystem
{
    internal const int MaximumSignLength = 24;
    private float _brandRefresh;
    private bool _updatingBrands;

    internal static string? ReadNeonText(string raw)
    {
        var text = raw.Trim(' ');
        return text.Length <= MaximumSignLength && text.All(SignCharacter) ? text : null;
    }

    private static bool SignCharacter(char value) => char.IsLetterOrDigit(value) || value is ' ' or '-' or '.' or '!' or '?' or '&';

    internal (string Text, int Color) ReadNeonSign(EntityUid grid) => FindPropertySign(grid, false) is { } sign
        ? (sign.Comp.Text, Array.IndexOf(Colors, sign.Comp.Color))
        : ("", 1);

    internal void SetNeonSign(EntityUid grid, EntityUid actor, string text, int color) =>
        SetPropertySign(grid, actor, text, Palette(color) ?? Colors[1], false);

    internal void LinkCrewBrand(EntityUid grid, EntityUid actor, LagoonVesselProfileComponent profile, LagoonSitesStore.PropertyClubBrand? brand)
    {
        profile.BrandClub = brand?.Id ?? 0;
        ShowCrewBrand(grid, actor, brand);
    }

    private void ShowCrewBrand(EntityUid grid, EntityUid source, LagoonSitesStore.PropertyClubBrand? brand)
    {
        if (brand is null)
        {
            SetPropertySign(grid, source, "", null, true);
            return;
        }

        static string Fit(string value) => new string(value.Where(SignCharacter).Take(MaximumSignLength).ToArray()).Trim();
        var text = Fit(brand.Brand);
        if (text.Length == 0)
            text = Fit(brand.Name);
        if (text.Length == 0)
            text = $"#{brand.Id}";
        SetPropertySign(grid, source, text, Palette(brand.Color) ?? Colors[0], true);
    }

    private Entity<LagoonPropertySignComponent>? FindPropertySign(EntityUid grid, bool crest)
    {
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (TryComp<LagoonPropertySignComponent>(child, out var sign) && sign.Crest == crest)
                return (child, sign);
        }
        return null;
    }

    private void SetPropertySign(EntityUid grid, EntityUid source, string text, Color? color, bool crest)
    {
        var sign = FindPropertySign(grid, crest);
        if (text.Length == 0 || color is not { } tint)
        {
            if (sign != null)
                Del(sign.Value.Owner);
            return;
        }

        if (sign == null)
        {
            var coordinates = PropertySignCoordinates(grid, source);
            var entity = EntityManager.SpawnAttachedTo(crest ? "DLLagoonOrganizationCrest" : "DLLagoonNeonSign", coordinates);
            sign = (entity, Comp<LagoonPropertySignComponent>(entity));
        }

        var (uid, component) = sign.Value;
        if (component.Text == text && component.Color == tint)
            return;

        component.Text = text;
        component.Color = tint;
        Dirty(uid, component);
        _meta.SetEntityName(uid, text);
        if (!crest)
            _pointLights.SetColor(uid, tint);
    }

    private EntityCoordinates PropertySignCoordinates(EntityUid grid, EntityUid source)
    {
        var location = source == grid ? Vector2.Zero : _transform.WithEntityId(Transform(source).Coordinates, grid).Position;
        var occupied = new HashSet<Vector2>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<LagoonPropertySignComponent>(child) || HasComp<LagoonVesselPlaqueComponent>(child))
                occupied.Add(Transform(child).LocalPosition);
        }

        var position = location;
        var best = float.MaxValue;
        children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (!_tags.HasTag(child, "Wall") || !Transform(child).Anchored)
                continue;

            var cell = Transform(child).LocalPosition;
            var distance = Vector2.DistanceSquared(location, cell);
            if (distance >= best || occupied.Contains(cell))
                continue;
            best = distance;
            position = cell;
        }
        if (best == float.MaxValue && TryComp<MapGridComponent>(grid, out var mapGrid))
        {
            foreach (var tile in _map.GetAllTiles(grid, mapGrid))
            {
                if (tile.Tile.IsEmpty)
                    continue;
                var cell = _map.TileCenterToVector((grid, mapGrid), tile.GridIndices);
                var distance = Vector2.DistanceSquared(location, cell);
                if (distance >= best || occupied.Contains(cell))
                    continue;
                best = distance;
                position = cell;
            }
        }
        return new EntityCoordinates(grid, position);
    }

    public override void Update(float frameTime)
    {
        _brandRefresh -= frameTime;
        if (_brandRefresh > 0 || _updatingBrands)
            return;
        _brandRefresh = 20f;

        var links = new List<(EntityUid Grid, long Club, Guid Owner, int Profile)>();
        var query = EntityQueryEnumerator<LagoonVesselProfileComponent, ParkingShuttleComponent>();
        while (query.MoveNext(out var grid, out var profile, out var ship))
        {
            if (profile.BrandClub <= 0 || ship.Parked)
                continue;

            if (profile.OwnerAccount != ship.OwnerAccount || profile.OwnerProfile != ship.ParkingProfile)
            {
                SetPropertySign(grid, grid, "", null, true);
                continue;
            }
            links.Add((grid, profile.BrandClub, profile.OwnerAccount, profile.OwnerProfile));
        }
        if (links.Count > 0)
            RefreshCrewBrands(links);
    }

    private async void RefreshCrewBrands(List<(EntityUid Grid, long Club, Guid Owner, int Profile)> links)
    {
        _updatingBrands = true;
        try
        {
            var brands = await EntityManager.System<DigitalCameraSystem>().LoadPropertyBrands(
                links.Select(link => (link.Club, link.Owner)).ToArray());
            foreach (var link in links)
            {
                if (!TryComp<LagoonVesselProfileComponent>(link.Grid, out var profile) || profile.BrandClub != link.Club ||
                    !TryComp<ParkingShuttleComponent>(link.Grid, out var ship) || ship.Parked ||
                    profile.OwnerAccount != link.Owner || profile.OwnerProfile != link.Profile ||
                    ship.OwnerAccount != link.Owner || ship.ParkingProfile != link.Profile)
                    continue;

                ShowCrewBrand(link.Grid, link.Grid, brands.GetValueOrDefault((link.Club, link.Owner)));
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"Could not update LagoonNet organization crests ({ex.GetType().Name}).");
        }
        finally
        {
            _updatingBrands = false;
        }
    }
}
