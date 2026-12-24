using System.Linq;
using System.Runtime.CompilerServices;
using Content.Shared.Pinpointer;
using Robust.Shared.Timing;

namespace Content.Server.Pinpointer;

public sealed partial class NavMapSystem
{
    private readonly ConditionalWeakTable<NavMapComponent, ChunkIndex> _chunkIndices = new();

    protected override NavMapDeltaState GetDeltaState(NavMapComponent component, GameTick fromTick)
    {
        if (!_chunkIndices.TryGetValue(component, out var index))
        {
            // Several sessions can request their first delta on the same grid in the same tick.
            lock (component)
                index = _chunkIndices.GetValue(component, static map => new ChunkIndex(map));
        }
        return new NavMapDeltaState(index.ModifiedSince(fromTick), component.Beacons, component.RegionProperties,
            index.GetOrigins());
    }

    private void MarkUpdated(NavMapComponent component, NavMapChunk chunk)
    {
        chunk.LastUpdate = _gameTiming.CurTick;
        if (_chunkIndices.TryGetValue(component, out var index))
            index.Updated(chunk);
    }

    // Built on the first delta. PVS readers run concurrently with each other during serialization.
    // Simulation updates the index between serialization passes. There is one node per live chunk.
    private sealed class ChunkIndex
    {
        private readonly LinkedList<NavMapChunk> _recent = new();
        private readonly Dictionary<Vector2i, LinkedListNode<NavMapChunk>> _nodes;
        private volatile HashSet<Vector2i>? _origins;

        public ChunkIndex(NavMapComponent map)
        {
            _nodes = new(map.Chunks.Count);
            foreach (var chunk in map.Chunks.Values.OrderByDescending(c => c.LastUpdate))
                Add(chunk);
        }

        public void Add(NavMapChunk chunk)
        {
            // Newly created chunks start at tick zero until their first tile is written.
            _nodes.Add(chunk.Origin, _recent.AddLast(chunk));
            _origins = null;
        }

        public void Updated(NavMapChunk chunk)
        {
            var node = _nodes[chunk.Origin];
            _recent.Remove(node);
            var next = _recent.First;
            while (next != null && next.Value.LastUpdate > chunk.LastUpdate)
                next = next.Next;

            if (next == null)
                _recent.AddLast(node);
            else
                _recent.AddBefore(next, node);
        }

        public void Remove(NavMapChunk chunk)
        {
            _recent.Remove(_nodes[chunk.Origin]);
            _nodes.Remove(chunk.Origin);
            _origins = null;
        }

        public Dictionary<Vector2i, int[]> ModifiedSince(GameTick fromTick)
        {
            var allModified = _recent.Last is {} oldest && oldest.Value.LastUpdate >= fromTick;
            var result = new Dictionary<Vector2i, int[]>(allModified ? _nodes.Count : 0);
            for (var node = _recent.First; node != null && node.Value.LastUpdate >= fromTick; node = node.Next)
            {
                var chunk = node.Value;
                result.Add(chunk.Origin, chunk.TileData);
            }

            return result;
        }

        public HashSet<Vector2i> GetOrigins()
        {
            if (_origins is {} origins)
                return origins;

            // Published sets are read-only for their lifetime, including already queued states.
            lock (_nodes)
                return _origins ??= new HashSet<Vector2i>(_nodes.Keys);
        }
    }
}
