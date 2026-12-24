using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server.Materials;
using Content.Server.Worldgen.Components;
using Content.Server.Worldgen.Components.Debris;
using Content.Shared.GameTicking;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.Worldgen.Systems.Debris;

[CVarDefs]
public sealed class AsteroidRegenerationCVars
{
    public static readonly CVarDef<int> MinedDelaySeconds =
        CVarDef.Create("cleanup.mined_asteroid_regeneration_seconds", 1800, CVar.SERVERONLY);
}

public readonly record struct AsteroidRegenerationMetrics(int PendingSlots, long UntouchedRemoved,
    long MinedRemoved, long Regenerated, long CoolingVisits, long BlockedVisits, long CapacityDeferrals,
    long SnapshotDeferrals, long SleepingOriginalsSkipped);

public sealed partial class DebrisFeaturePlacerSystem
{
    [Dependency] private EntityLookupSystem _regenerationLookup = default!;
    [Dependency] private IComponentFactory _regenerationComponents = default!;
    private sealed record AsteroidVacancy(string Prototype, TimeSpan Due);
    private sealed class VacantMap
    {
        public readonly Dictionary<Vector2i, Dictionary<Vector2, AsteroidVacancy>> Cells = new();
        public int Count;
    }

    // Empty controller entities can be evicted after two minutes. Keep only
    // the original map/cell, slot and prototype, never an entity or its cargo.
    private readonly Dictionary<EntityUid, VacantMap> _vacancies = new();
    private int _pendingVacancies;
    private long _untouchedRemoved, _minedRemoved, _regenerated, _coolingVisits, _blockedVisits;
    private long _capacityDeferrals, _snapshotDeferrals, _sleepingOriginals;

    /// <summary>Read-only O(1) snapshot for diagnostics, including scsi.</summary>
    public AsteroidRegenerationMetrics Regeneration => new(_pendingVacancies, _untouchedRemoved, _minedRemoved,
        _regenerated, _coolingVisits, _blockedVisits, _capacityDeferrals, _snapshotDeferrals, _sleepingOriginals);

    private void InitializeRegeneration()
    {
        SubscribeLocalEvent<OwnedDebrisComponent, EntityTerminatingEvent>(OnOwnedTerminating);
        SubscribeLocalEvent<WorldControllerComponent, ComponentShutdown>(OnRegenerationMapShutdown);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _vacancies.Clear();
            _pendingVacancies = 0;
            _untouchedRemoved = _minedRemoved = _regenerated = _coolingVisits = _blockedVisits = 0;
            _capacityDeferrals = _snapshotDeferrals = _sleepingOriginals = 0;
        });
    }

    private void OnRegenerationMapShutdown(EntityUid uid, WorldControllerComponent component, ComponentShutdown args)
    {
        if (_vacancies.Remove(uid, out var map))
            _pendingVacancies -= map.Count;
    }

    private void OnOwnedTerminating(EntityUid uid, OwnedDebrisComponent owned, ref EntityTerminatingEvent args)
    {
        // This fires at real root teardown (including the last tile mined by
        // hand), never on queue admission, component removal or grid split.
        if (!HasComp<WorldgenAsteroidComponent>(uid) || HasComp<MiningFragmentComponent>(uid) ||
            TryComp<WorldDebrisCleanupComponent>(uid, out var state) && state.Fragment ||
            Prototype(uid) is not { } prototype || !HasComp<WorldgenAsteroidComponent>(prototype))
            return;

        var cleanup = EntityManager.System<WorldDebrisCleanupSystem>();
        if (!cleanup.Enabled) return;
        var chunks = EntityManager.System<SpaceChunkSystem>();
        if (chunks.IsRetiring(uid) || chunks.IsStagingMap(Transform(uid).MapUid))
        {
            _sleepingOriginals++;
            return;
        }

        var controller = owned.OwningController;
        if (!TryComp<WorldChunkComponent>(controller, out var world) || TerminatingOrDeleted(world.Map) ||
            !HasComp<WorldControllerComponent>(world.Map) ||
            !TryComp<DebrisFeaturePlacerControllerComponent>(controller, out var placer) ||
            !placer.OwnedDebris.TryGetValue(owned.LastKey, out var current) || current != uid)
            return;

        if (!_vacancies.TryGetValue(world.Map, out var map))
            _vacancies.Add(world.Map, map = new());
        if (!map.Cells.TryGetValue(world.Coordinates, out var slots))
            map.Cells.Add(world.Coordinates, slots = new());
        var mined = cleanup.WasMined(uid);
        var delay = mined ? Math.Max(0, _config.GetCVar(AsteroidRegenerationCVars.MinedDelaySeconds)) : 0;
        if (!slots.ContainsKey(owned.LastKey))
        {
            _pendingVacancies++;
            map.Count++;
        }
        slots[owned.LastKey] = new(prototype.ID, _clock.CurTime + TimeSpan.FromSeconds(delay));
        if (mined) _minedRemoved++;
        else _untouchedRemoved++;
    }

    private bool HasRegenerationSlots(EntityUid map, Vector2i cell) =>
        _vacancies.TryGetValue(map, out var state) && state.Cells.ContainsKey(cell);

    private void ForgetVacancy(EntityUid map, Vector2i cell, Vector2 point)
    {
        if (!_vacancies.TryGetValue(map, out var state) || !state.Cells.TryGetValue(cell, out var slots) ||
            !slots.Remove(point)) return;
        _pendingVacancies--;
        state.Count--;
        if (slots.Count == 0) state.Cells.Remove(cell);
        if (state.Count == 0) _vacancies.Remove(map);
    }

    private bool VisitRegenerationSlots(EntityUid controller, DebrisFeaturePlacerControllerComponent placer,
        EntityUid chunk)
    {
        if (controller != chunk || _pendingVacancies == 0 || !TryComp<WorldChunkComponent>(chunk, out var world) ||
            !_vacancies.TryGetValue(world.Map, out var state) || !state.Cells.TryGetValue(world.Coordinates, out var slots) ||
            !TryComp<MapComponent>(world.Map, out var map))
            return false;

        // Consume this approach even when all slots are cooling down. No timer
        // can materialize fresh ore around a ship which stayed in the cell.
        placer.DoSpawns = false;
        if (!EntityManager.System<WorldDebrisCleanupSystem>().Enabled)
            return true;
        var restoring = EntityManager.System<SpaceChunkSystem>().DeferWorldgen(chunk);
        foreach (var (point, vacancy) in slots.ToArray())
        {
            if (vacancy.Due > _clock.CurTime)
            {
                _coolingVisits++;
                continue;
            }
            var request = new DeferredAsteroid(chunk, world.Map, point, vacancy.Prototype, vacancy);
            if (restoring) _snapshotDeferrals++;
            else if (!CanGenerateAsteroid()) _capacityDeferrals++;
            else if (!map.MapPaused && TryRegenerate(controller, placer, world, map, request)) continue;
            // Unloading cancels this attempt. The vacancy itself survives
            // eviction, to be considered again on a subsequent approach.
            EnqueuePlacement(controller, request);
        }
        return true;
    }

    // Return false only for an in-progress restore. A blocked or stale slot
    // must not pin the head of the deferred generation queue.
    private bool TryRegenerate(EntityUid controller, DebrisFeaturePlacerControllerComponent placer,
        WorldChunkComponent world, MapComponent map, DeferredAsteroid request)
    {
        if (!EntityManager.System<WorldDebrisCleanupSystem>().Enabled ||
            !_vacancies.TryGetValue(request.Map, out var state) ||
            !state.Cells.TryGetValue(world.Coordinates, out var slots) ||
            !slots.TryGetValue(request.Point, out var vacancy) || !ReferenceEquals(vacancy, request.Vacancy) ||
            !_prototypes.TryIndex<EntityPrototype>(vacancy.Prototype, out var prototype) ||
            !HasComp<WorldgenAsteroidComponent>(prototype) || HasComp<MiningFragmentComponent>(prototype))
            return true;

        // Check the full possible regenerated footprint, including the outer
        // neighbour tiles of a blob. A mined hull's remaining AABB is too small.
        var radius = Math.Max(placer.SafetyZoneRadius, 1f);
        if (prototype.TryComp<BlobFloorPlanBuilderComponent>(out var blob, _regenerationComponents))
            radius = Math.Max(radius, blob.Radius + 2f);
        var coords = new EntityCoordinates(request.Map, request.Point);
        var bounds = Box2.UnitCentered.Enlarged(radius).Translated(request.Point);
        if (!EntityManager.System<SpaceChunkSystem>().PrepareArrival(coords, radius + 1))
            return false;
        if (placer.OwnedDebris.ContainsKey(request.Point) || HasCollisions(map.MapId, bounds) ||
            _regenerationLookup.AnyEntitiesIntersecting(map.MapId, bounds, LookupFlags.Dynamic | LookupFlags.Static))
        {
            _blockedVisits++;
            return true;
        }

        // Preserve the original accepted roll, without rerolling a wreck or
        // repeating unrelated carvers. Occupancy was rechecked immediately above.
        SpawnDebris(controller, placer, request.Point, coords, vacancy.Prototype);
        if (placer.OwnedDebris.TryGetValue(request.Point, out var replacement) &&
            replacement is { } live && HasComp<WorldgenAsteroidComponent>(live) && !TerminatingOrDeleted(live))
        {
            ForgetVacancy(request.Map, world.Coordinates, request.Point);
            _regenerated++;
        }
        return true;
    }
}
