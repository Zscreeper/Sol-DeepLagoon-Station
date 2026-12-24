using System.Linq;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;

namespace Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;

public sealed partial class WoundSystem
{
    /// <summary>Admin heal only: clear actual wounds and their child traumas.</summary>
    public void DeepLagoonRejuvenatePart(EntityUid part, WoundableComponent woundable)
    {
        if (!_net.IsServer || TerminatingOrDeleted(part) || woundable.Wounds == null)
            return;

        // Removal events can mutate the containers, so take snapshots.
        foreach (var wound in woundable.Wounds.ContainedEntities.ToArray())
        {
            if (TerminatingOrDeleted(wound))
                continue;
            foreach (var trauma in _trauma.GetAllWoundTraumas(wound).ToArray())
            {
                if (!TerminatingOrDeleted(trauma.Owner) && !EntityManager.IsQueuedForDeletion(trauma.Owner))
                    _trauma.RemoveTrauma(trauma);
            }
            // Administrative rejuvenation must not be blocked by healing floors or a
            // trauma that was queued for deletion during this same operation.
            // Normal surgery and medicine still use RemoveWound and its blockers.
            if (!TerminatingOrDeleted(wound) && woundable.Wounds.Contains(wound))
            {
                if (_container.Remove(wound, woundable.Wounds, reparent: false, force: true)
                    && !EntityManager.IsQueuedForDeletion(wound))
                    QueueDel(wound);
            }
        }

        woundable.Bleeds = 0;
        UpdateWoundableIntegrity(part, woundable);
        CheckWoundableSeverityThresholds(part, woundable);
        Dirty(part, woundable);
    }
}
