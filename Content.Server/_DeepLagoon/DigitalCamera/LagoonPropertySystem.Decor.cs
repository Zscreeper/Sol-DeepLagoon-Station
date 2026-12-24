using System.Numerics;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.ShuttleParking;
using Robust.Shared.Map;

namespace Content.Server._DeepLagoon.DigitalCamera;

[RegisterComponent]
public sealed partial class LagoonPropertyFurnitureGlowComponent : Component
{
    [DataField] public int Color;
}

public sealed partial class LagoonPropertySystem
{
    internal sealed record LightingScene(string Mode, int Color);
    internal sealed record PublicVesselPage(string Title, string Text);

    internal PublicVesselPage[] Vessels(string query)
    {
        var matches = new List<PublicVesselPage>(20);
        var vessels = EntityQueryEnumerator<LagoonVesselProfileComponent, ParkingShuttleComponent>();
        while (vessels.MoveNext(out var profile, out var ship))
        {
            if (!profile.Published || profile.Title.Length == 0 || !profile.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                ship.Parked || ship.Identity == Guid.Empty || profile.OwnerAccount == Guid.Empty ||
                profile.OwnerAccount != ship.OwnerAccount || profile.OwnerProfile != ship.ParkingProfile)
                continue;

            var result = new PublicVesselPage(profile.Title, profile.Description);
            var position = matches.FindIndex(page => string.CompareOrdinal(result.Title, page.Title) < 0);
            if (position >= 0)
                matches.Insert(position, result);
            else if (matches.Count < 20)
                matches.Add(result);
            if (matches.Count > 20)
                matches.RemoveAt(20);
        }
        return matches.ToArray();
    }

    internal static bool ValidScene(string scene) => scene is "standard" or "warm" or "cool" or "dark" or "neon" or "holiday";

    internal static Style InteriorKit(int index)
    {
        var (accent, scene, pattern) = index switch
        {
            0 => (8, "cool", "bands"),
            1 => (7, "neon", "borders"),
            2 => (10, "cool", "panels"),
            3 => (9, "warm", "borders"),
            4 => (8, "neon", "panels"),
            5 => (3, "warm", "bands"),
            6 => (1, "warm", "panels"),
            7 => (10, "cool", "borders"),
            8 => (0, "neon", "bands"),
            9 => (3, "warm", "panels"),
            10 => (2, "cool", "bands"),
            11 => (3, "holiday", "holiday"),
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };
        return new Style(index, accent, -1, scene, "none", pattern, LightColor: index);
    }

    internal IEnumerable<(EntityUid Entity, string Key, int Color)> FurnitureGlows(EntityUid grid)
    {
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (!TryComp<ApartmentFurnitureIdentityComponent>(child, out var furniture) || furniture.Stored || furniture.Id.Length == 0)
                continue;

            yield return (child, furniture.Id, FindFurnitureGlow(child)?.Comp.Color ?? -1);
        }
    }

    private Entity<LagoonPropertyFurnitureGlowComponent>? FindFurnitureGlow(EntityUid furniture)
    {
        var children = Transform(furniture).ChildEnumerator;
        while (children.MoveNext(out var child))
            if (TryComp<LagoonPropertyFurnitureGlowComponent>(child, out var glow))
                return (child, glow);
        return null;
    }

    internal void SetFurnitureGlow(EntityUid furniture, int index)
    {
        var glow = FindFurnitureGlow(furniture);
        if (Palette(index) is not { } color)
        {
            if (glow != null)
                Del(glow.Value.Owner);
            return;
        }

        var uid = glow?.Owner ?? EntityManager.SpawnAttachedTo("DLLagoonFurnitureGlow", new EntityCoordinates(furniture, Vector2.Zero));
        Comp<LagoonPropertyFurnitureGlowComponent>(uid).Color = index;
        _pointLights.SetColor(uid, color);
    }
}
