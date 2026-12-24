using System.Runtime.CompilerServices;
using Content.Shared.Lathe;

namespace Content.Server._DeepLagoon.Reconstruction;

internal readonly record struct ItemCraftOrder(EntityUid? Actor, Guid? User, long Link);

/// <summary>
/// A lathe combines consecutive requests for the same recipe even across users. Track
/// ranges of units separately from its gameplay/UI batch. Skipping and reordering a
/// batch preserves its ownership. Cancellation drops the weakly keyed attribution.
/// </summary>
internal sealed class ItemCraftOrders
{
    private readonly ConditionalWeakTable<LatheRecipeBatch, Ranges> _orders = new();
    private readonly ConditionalWeakTable<LatheComponent, Running> _started = new();

    private sealed class Running
    {
        public ItemCraftOrder Order;
    }

    private sealed class Ranges
    {
        private readonly Queue<(int End, ItemCraftOrder Order)> _segments = new();

        public void Add(int requested, int quantity, ItemCraftOrder order)
        {
            // An uninstrumented prefix can be present after loading a legacy queue.
            if (_segments.Count == 0 && requested > quantity)
                _segments.Enqueue((requested - quantity, default));
            _segments.Enqueue((requested, order));
        }

        public ItemCraftOrder At(int printed)
        {
            while (_segments.TryPeek(out var next))
            {
                if (printed < next.End)
                    return next.Order;
                _segments.Dequeue();
            }
            return default;
        }
    }

    public void Add(LatheRecipeBatch batch, int quantity, ItemCraftOrder order)
        => _orders.GetValue(batch, static _ => new()).Add(batch.ItemsRequested, quantity, order);

    public ItemCraftOrder Start(LatheComponent machine, LatheRecipeBatch batch)
    {
        var order = _orders.TryGetValue(batch, out var segments) ? segments.At(batch.ItemsPrinted) : default;
        _started.GetValue(machine, static _ => new()).Order = order;
        return order;
    }

    public ItemCraftOrder Finish(LatheComponent machine)
    {
        if (!_started.TryGetValue(machine, out var job))
            return default;
        var order = job.Order;
        job.Order = default;
        return order;
    }
}
