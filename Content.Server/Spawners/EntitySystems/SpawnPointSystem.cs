using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server.Spawners.EntitySystems;

public sealed partial class SpawnPointSystem : EntitySystem
{
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private StationSystem _stationSystem = default!;
    [Dependency] private StationSpawningSystem _stationSpawning = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PlayerSpawningEvent>(OnPlayerSpawning);
    }

    private void OnPlayerSpawning(PlayerSpawningEvent args)
    {
        if (args.SpawnResult != null || args.RequireJobCryosleep)
            return;

        // TODO: Cache all this if it ends up important.
        var points = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        var rolePositions = new List<EntityCoordinates>();
        var arrivalPositions = new List<EntityCoordinates>();
        var observerPositions = new List<EntityCoordinates>();

        while ( points.MoveNext(out var uid, out var spawnPoint, out var xform))
        {
            if (args.Station != null && _stationSystem.GetOwningStation(uid, xform) != args.Station)
                continue;

            if (spawnPoint.Job != null && spawnPoint.Job != args.Job)
                continue;
            switch (spawnPoint.SpawnType)
            {
                case SpawnPointType.Job:
                    rolePositions.Add(xform.Coordinates);
                    break;
                case SpawnPointType.LateJoin:
                    arrivalPositions.Add(xform.Coordinates);
                    break;
                case SpawnPointType.Observer:
                    observerPositions.Add(xform.Coordinates);
                    break;
            }
        }

        var possiblePositions = args.DesiredSpawnPointType switch
        {
            SpawnPointType.Job => rolePositions,
            SpawnPointType.LateJoin => arrivalPositions,
            SpawnPointType.Observer => observerPositions,
            _ => _gameTicker.RunLevel == GameRunLevel.InRound ? arrivalPositions : rolePositions,
        };
        // A station without common arrivals may use this role's own points, never another role's room.
        if (possiblePositions.Count == 0 && args.DesiredSpawnPointType != SpawnPointType.Observer)
            possiblePositions = rolePositions.Count > 0 ? rolePositions : arrivalPositions;
        if (possiblePositions.Count == 0)
        {
            Log.Warning($"No suitable spawn point for job {args.Job} on station {args.Station}; leaving the spawn request unfulfilled.");
            return;
        }

        var spawnLoc = _random.Pick(possiblePositions);

        args.SpawnResult = _stationSpawning.SpawnPlayerMob(
            spawnLoc,
            args.Job,
            args.HumanoidCharacterProfile,
            args.Station,
            session: args.Session, deferStartingGear: args.DeferStartingGear);
    }
}
