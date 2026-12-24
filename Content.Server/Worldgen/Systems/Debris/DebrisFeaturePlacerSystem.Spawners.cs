using Content.Server._Mono.Spawning;
using Content.Server.Spawners.Components;

namespace Content.Server.Worldgen.Systems.Debris;

public sealed partial class DebrisFeaturePlacerSystem
{
    /// <summary>
    /// MapInit has already resolved these markers synchronously. Follow their
    /// actual results, retaining the original random rolls and table semantics.
    /// Otherwise worldgen owns a deleted marker while its drone is untracked.
    /// </summary>
    private IEnumerable<EntityUid> ResolveSpawnedDebris(EntityUid spawned)
    {
        var pending = new Stack<EntityUid>();
        var seen = new HashSet<EntityUid>();
        pending.Push(spawned);
        while (pending.TryPop(out var uid))
        {
            if (!seen.Add(uid) || TerminatingOrDeleted(uid)) continue;
            if (TryComp<GridSpawnerComponent>(uid, out var grid))
            {
                if (grid.SpawnedGrid is { } result) pending.Push(result);
                // GridSpawner markers normally remain after loading. A worldgen
                // placement owns the grid itself and no longer needs its marker.
                QueueDel(uid);
                continue;
            }
            if (TryComp<RandomSpawnerComponent>(uid, out var random) && random.DeleteSpawnerAfterSpawn)
            {
                if (random.SpawnedEntity is { } result) pending.Push(result);
                continue;
            }
            if (TryComp<EntityTableSpawnerComponent>(uid, out var table) && table.DeleteSpawnerAfterSpawn)
            {
                foreach (var result in table.SpawnedEntities) pending.Push(result);
                continue;
            }
            if (!EntityManager.IsQueuedForDeletion(uid)) yield return uid;
        }
    }
}
