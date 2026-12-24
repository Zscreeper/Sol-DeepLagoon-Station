using System.Numerics;
using Content.Server.Worldgen.Components;
using Content.Server.Worldgen.Components.Debris;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server.Worldgen.Systems.Debris;

public sealed partial class DebrisFeaturePlacerSystem
{
    internal (Vector2i Chunk, Vector2 Point) ReadPersistenceOwner(EntityUid uid)
    {
        var owner = Comp<OwnedDebrisComponent>(uid);
        if (!TryComp<WorldChunkComponent>(owner.OwningController, out var chunk))
            throw new InvalidOperationException("Custom debris ownership must stay resident.");
        return (chunk.Coordinates, owner.LastKey);
    }
    internal IEnumerable<MappingDataNode?> PreparePersistenceOwner(EntityUid uid, EntitySerializer context)
    {
        var header = new OwnedDebrisComponent { LastKey = Comp<OwnedDebrisComponent>(uid).LastKey, OwningController = EntityUid.Invalid };
        yield return _dependencySerialization(context, header);
    }
    private MappingDataNode _dependencySerialization(EntitySerializer context, OwnedDebrisComponent header) =>
        IoCManager.Resolve<ISerializationManager>().WriteValueAs<MappingDataNode>(typeof(OwnedDebrisComponent), header, alwaysWrite: true, context: context);

    internal void RestorePersistenceOwner(EntityUid uid, EntityUid map, Vector2i cell, Vector2 point)
    {
        var controller = GetOrCreateChunk(cell, map) ?? throw new InvalidOperationException("Space chunk is unavailable.");
        var placer = Comp<DebrisFeaturePlacerControllerComponent>(controller);
        if (placer.OwnedDebris.TryGetValue(point, out var previous) && previous is { } live && live != uid && !TerminatingOrDeleted(live))
            throw new InvalidOperationException("Space chunk already has a live occupant at the saved point.");
        var owned = EnsureComp<OwnedDebrisComponent>(uid); owned.OwningController = controller; owned.LastKey = point;
        placer.OwnedDebris[point] = uid; placer.DoSpawns = false;
        ForgetVacancy(map, cell, point);
    }

    internal void ResumePersistenceWorldgen(EntityUid chunk)
    {
        if (!TryComp<DebrisFeaturePlacerControllerComponent>(chunk, out var placer) || !TryComp<WorldChunkComponent>(chunk, out var world)) return;
        // Finishing a snapshot is a continuation of an existing approach.
        var ev = new WorldChunkLoadedEvent(chunk, world.Coordinates); PopulateChunk(chunk, placer, ref ev);
    }
}
