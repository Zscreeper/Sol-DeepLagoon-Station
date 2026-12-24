using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._NF.GameRule;

public sealed partial class PointOfInterestSystem
{
    private static readonly ProtoId<PointOfInterestPrototype> CoinRelay = "LagoonNetworkRelayCoin";
    private static readonly ProtoId<PointOfInterestPrototype> TriadRelay = "LagoonNetworkRelayTriad";

    internal const int CoinRelayCount = 8;
    internal const int RelayCount = 10;
    internal const float RelayPoiClearance = 1000f;

    [Dependency] private SharedTransformSystem _transform = default!;

    internal void GenerateLagoonNetworkRelays(MapId map, IEnumerable<EntityUid> placedPois)
    {
        // The hub loads with a randomized transform. Measure the ring from the actual grid center.
        var hubs = AllEntityQuery<LagoonNetworkRelayOriginComponent, MapGridComponent, TransformComponent>();
        while (hubs.MoveNext(out var hub, out _, out var grid, out var transform))
        {
            if (transform.MapID != map)
                continue;

            var center = Vector2.Transform(grid.LocalAABB.Center, _transform.GetWorldMatrix(hub));
            var exclusions = new List<(Vector2 Center, float Radius)>();
            foreach (var poi in placedPois)
            {
                // A concealed POI must not influence the public relay layout.
                const IFFFlags concealed = IFFFlags.Hide | IFFFlags.HideLabel | IFFFlags.HideLabelAlways | IFFFlags.LocalRadarOnly;
                if (TryComp<IFFComponent>(poi, out var iff) && (iff.Flags & concealed) != 0)
                    continue;

                var bounds = Comp<MapGridComponent>(poi).LocalAABB;
                var position = Vector2.Transform(bounds.Center, _transform.GetWorldMatrix(poi));
                exclusions.Add((position, RelayPoiClearance + bounds.Size.Length() / 2));
            }

            var positions = new Vector2[RelayCount];
            // Independent random stream for the public ring, including when concealed POI generation takes retries.
            var random = new RobustRandom();
            if (!TryPlaceLagoonNetworkRelays(center, exclusions, random, positions))
            {
                Log.Error("Could not place all LagoonNet relays with the required clearance from public POIs.");
                return;
            }

            var coin = _proto.Index(CoinRelay);
            var triad = _proto.Index(TriadRelay);
            for (var index = 0; index < positions.Length; index++)
            {
                var isCoin = index < CoinRelayCount;
                var proto = isCoin ? coin : triad;
                var name = Loc.GetString(isCoin ? "lagoon-network-relay-coin" : "lagoon-network-relay-triad",
                    ("number", isCoin ? index + 1 : index - CoinRelayCount + 1));

                if (!TrySpawnPoiGrid(map, proto, positions[index], out _, name))
                    Log.Error($"Could not load LagoonNet relay platform {proto.ID} at slot {index + 1}.");
            }

            return;
        }
    }

    internal static bool TryPlaceLagoonNetworkRelays(Vector2 center,
        IReadOnlyList<(Vector2 Center, float Radius)> exclusions, IRobustRandom random, Span<Vector2> positions)
    {
        const int orientationAttempts = 64;
        const int candidatesPerSector = 32;
        const float sector = MathF.Tau / RelayCount;
        const float angularJitter = 5 * MathF.PI / 180;
        // Reserve room for the machine's local offset from the grid origin while keeping it inside 7–8 km.
        const float minimumRadius = 7020f;
        const float maximumRadius = 7980f;

        for (var attempt = 0; attempt < orientationAttempts; attempt++)
        {
            var rotation = random.NextFloat(0, MathF.Tau);
            var placed = 0;
            while (placed < positions.Length)
            {
                var found = false;
                for (var candidate = 0; candidate < candidatesPerSector; candidate++)
                {
                    var angle = rotation + placed * sector + random.NextFloat(-angularJitter, angularJitter);
                    var radius = random.NextFloat(minimumRadius, maximumRadius);
                    var position = center + radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    if (exclusions.Any(exclusion => Vector2.DistanceSquared(position, exclusion.Center) < exclusion.Radius * exclusion.Radius))
                        continue;

                    positions[placed++] = position;
                    found = true;
                    break;
                }

                if (!found)
                    break;
            }

            if (placed == positions.Length)
                return true;
        }

        return false;
    }
}
