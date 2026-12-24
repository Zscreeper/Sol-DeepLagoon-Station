using Content.Server.Gatherable.Components;

namespace Content.Server._Mono.Drill;

public sealed partial class ShipDrillSystem
{
    [Dependency] private EntityQuery<GatherableComponent> _gatherQuery = default!;

    public void DrillGatherable(EntityUid drilled, EntityUid drill)
    {
        // Overlapping drills can see the same donor until the deletion queue runs.
        if (_gatherQuery.TryComp(drilled, out var gather) &&
            !TerminatingOrDeleted(drilled) && !EntityManager.IsQueuedForDeletion(drilled))
        {
            _gather.Gather(drilled, drill, gather, true);
        }
    }
}
