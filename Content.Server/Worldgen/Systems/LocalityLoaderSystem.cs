using Content.Shared._DeepLagoon.Performance;
using Content.Server.Worldgen.Components;
using Robust.Server.GameObjects;
using Content.Server._NF.Worldgen.Components.Debris; // Frontier
using Content.Shared.Humanoid; // Frontier
using Content.Shared.Mobs.Components; // Frontier
using System.Numerics;
using Content.Server._Mono.Worldgen.Components; // Frontier
using Robust.Shared.Map; // Frontier
using Content.Server._NF.Salvage; // Frontier
using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.Cleanup;
using EntityPosition = (Robust.Shared.GameObjects.EntityUid Entity, Robust.Shared.Map.EntityCoordinates Coordinates);
using Content.Server.StationEvents.Events; // Frontier

namespace Content.Server.Worldgen.Systems;

/// <summary>
///     This handles loading in objects based on distance from player, using some metadata on chunks.
/// </summary>
public sealed partial class LocalityLoaderSystem : BaseWorldSystem
{
    [Dependency] private TransformSystem _xformSys = default!;
    [Dependency] private LinkedLifecycleGridSystem _linkedLifecycleGrid = default!;
    private EntityQuery<LoadedChunkComponent> _loadedQuery;
    private EntityQuery<WorldControllerComponent> _controllerQuery;
    private EntityQuery<ChunkLoaderComponent> _chunkLoaderQuery;
    private readonly TickEntityBuckets _localityBuckets = new();
    private readonly List<EntityUid> _localityBatch = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<SpaceDebrisComponent, EntityTerminatingEvent>(OnDebrisDespawn);

        _loadedQuery = GetEntityQuery<LoadedChunkComponent>(); // Mono: Cached Queries
        _controllerQuery = GetEntityQuery<WorldControllerComponent>(); // Mono
        _chunkLoaderQuery = GetEntityQuery<ChunkLoaderComponent>(); // Mono
        TransformQuery = GetEntityQuery<TransformComponent>(); // Mono
        SubscribeLocalEvent<LocalityLoaderComponent, ComponentStartup>(OnLocalityStartup);
        SubscribeLocalEvent<LocalityLoaderComponent, ComponentShutdown>(OnLocalityShutdown);
    }
    // Frontier

    /// <inheritdoc />
    public override void Update(float frameTime)
    {
        var period = TickSpread.Period(_timing, 0.5f);

        _localityBuckets.Collect(
            _timing.CurTick.Value,
            period,
            _localityBatch);

        foreach (var uid in _localityBatch)
        {
            if (TerminatingOrDeleted(uid) ||
                !TryComp<LocalityLoaderComponent>(uid, out var loadable) ||
                !TransformQuery.TryComp(uid, out var xform) ||
                MetaData(uid).EntityPaused)
            {
                continue;
            }

            if (!_controllerQuery.TryComp(
                    xform.MapUid, out var controller))
            {
                _localityBuckets.Remove(uid);

                PopulateLocalStructure(uid);
                RemCompDeferred<LocalityLoaderComponent>(uid);
                continue;
            }

            var worldPos = _xformSys.GetWorldPosition(xform);
            var coords = WorldGen.WorldToChunkCoords(worldPos).Floored();
            var done = false;

            for (var i = -1; i < 2 && !done; i++)
            {
                for (var j = -1; j < 2 && !done; j++)
                {
                    if (!TryGetExistingChunk(
                            coords + (i, j),
                            controller,
                            out var chunk))
                    {
                        continue;
                    }

                    if (!_loadedQuery.TryGetComponent(
                            chunk, out var loaded) ||
                        loaded.Loaders is null)
                    {
                        continue;
                    }

                    foreach (var loader in loaded.Loaders)
                    {
                        var distance = loadable.LoadingDistance;

                        if (_chunkLoaderQuery.TryComp(
                                loader, out var cLoad))
                        {
                            distance = cLoad.LoadingDistance;
                        }

                        if (!TransformQuery.TryComp(
                                loader, out var loaderXform))
                        {
                            continue;
                        }

                        var delta =
                            _xformSys.GetWorldPosition(loaderXform)
                            - worldPos;

                        if (delta.LengthSquared() >
                            distance * distance)
                        {
                            continue;
                        }

                        _localityBuckets.Remove(uid);

                        PopulateLocalStructure(uid);

                        RemCompDeferred<LocalityLoaderComponent>(uid);

                        done = true;
                        break;
                    }
                }
            }
        }
    }

    private void PopulateLocalStructure(EntityUid uid)
    {
        if (!TryComp<WorldDebrisCleanupComponent>(uid, out var state))
        {
            RaiseLocalEvent(uid, new LocalStructureLoadedEvent());
            return;
        }

        // A saved, previously populated encounter retains both its cargo and
        // its provenance. A cold *unvisited* hull still gets its first population.
        if (state.Populated || state.Fragment) return;
        var previous = new HashSet<EntityUid>();
        var children = Transform(uid).ChildEnumerator;
        while (children.MoveNext(out var child)) previous.Add(child);
        RaiseLocalEvent(uid, new LocalStructureLoadedEvent());
        if (!TerminatingOrDeleted(uid))
            EntityManager.System<WorldDebrisCleanupSystem>().RegisterGenerated(uid, previous);
    }

    private void OnLocalityStartup(
    EntityUid uid,
    LocalityLoaderComponent component,
    ComponentStartup args)
    {
        _localityBuckets.Add(uid);
    }

    private void OnLocalityShutdown(
        EntityUid uid,
        LocalityLoaderComponent component,
        ComponentShutdown args)
    {
        _localityBuckets.Remove(uid);
    }

    // Frontier
    private void OnDebrisDespawn(EntityUid entity, SpaceDebrisComponent component, EntityTerminatingEvent e)
    {
        if (entity.IsValid())
        {
            DespawnRestrictions(entity);

            // Do not delete the grid, it is being deleted.
            _linkedLifecycleGrid.UnparentPlayersFromGrid(grid: entity, deleteGrid: false, ignoreLifeStage: true);
        }
    }
    // Frontier
}

/// <summary>
///     A directed fired on a loadable entity when a local loader enters it's vicinity.
/// </summary>
public record struct LocalStructureLoadedEvent;
