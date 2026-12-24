using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Server.Containers;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.Spawners.EntitySystems;

public sealed partial class ContainerSpawnPointSystem : EntitySystem
{
    [Dependency] private ContainerSystem _container = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private StationSpawningSystem _stationSpawning = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerSpawningEvent>(HandlePlayerSpawning, before: new []{ typeof(SpawnPointSystem) });
    }

    public void HandlePlayerSpawning(PlayerSpawningEvent args)
    {
        if (args.SpawnResult != null)
            return;

        // DeltaV - Ignore these two desired spawn types
        if (args.DesiredSpawnPointType is SpawnPointType.Observer or SpawnPointType.LateJoin)
            return;

        if (!args.RequireJobCryosleep &&
            args.HumanoidCharacterProfile?.SpawnPriority != SpawnPriorityPreference.Cryosleep &&
            (!_proto.TryIndex(args.Job, out var jobProto) || jobProto.JobEntity == null))
        {
            return;
        }

        var query = EntityQueryEnumerator<ContainerSpawnPointComponent, ContainerManagerComponent, TransformComponent>();
        var possibleContainers = new List<Entity<ContainerSpawnPointComponent, ContainerManagerComponent, TransformComponent>>();

        while (query.MoveNext(out var uid, out var spawnPoint, out var container, out var xform))
        {
            if (args.Station != null && _station.GetOwningStation(uid, xform) != args.Station)
                continue;
            if (spawnPoint.Job != null && spawnPoint.Job != args.Job)
                continue;
            if (args.RequireJobCryosleep && (spawnPoint.Job == null || !HasComp<CryostorageComponent>(uid)))
                continue;
            if (args.DesiredSpawnPointType == SpawnPointType.Job)
            {
                if (spawnPoint.SpawnType is SpawnPointType.Job or SpawnPointType.Unset)
                    possibleContainers.Add((uid, spawnPoint, container, xform));
                continue;
            }

            // If it's unset, then we allow it to be used for both roundstart and midround joins
            if (spawnPoint.SpawnType == SpawnPointType.Unset)
            {
                // make sure we also check the job here for various reasons.
                if (spawnPoint.Job == null || spawnPoint.Job == args.Job)
                    possibleContainers.Add((uid, spawnPoint, container, xform));
                continue;
            }

            if (_gameTicker.RunLevel == GameRunLevel.InRound && spawnPoint.SpawnType == SpawnPointType.LateJoin)
            {
                possibleContainers.Add((uid, spawnPoint, container, xform));
            }

            if (_gameTicker.RunLevel != GameRunLevel.InRound &&
                spawnPoint.SpawnType == SpawnPointType.Job &&
                (args.Job == null || spawnPoint.Job == args.Job))
            {
                possibleContainers.Add((uid, spawnPoint, container, xform));
            }
        }

        if (possibleContainers.Count == 0)
            return;
        _random.Shuffle(possibleContainers);
        // Place the mob before applying role gear so a rejected spawn cannot charge for a purchase.
        args.SpawnResult = _stationSpawning.TrySpawnPlayerMob(
            possibleContainers[0].Comp3.Coordinates,
            args.Job,
            args.HumanoidCharacterProfile,
            args.Station,
            entity: null,
            session: args.Session,
            deferStartingGear: args.DeferStartingGear,
            place: mob =>
            {
                foreach (var (uid, spawnPoint, manager, xform) in possibleContainers)
                {
                    if (_container.TryGetContainer(uid, spawnPoint.ContainerId, out var container, manager) &&
                        _container.Insert(mob, container, containerXform: xform))
                    {
                        return true;
                    }
                }

                return false;
            });
    }
}
