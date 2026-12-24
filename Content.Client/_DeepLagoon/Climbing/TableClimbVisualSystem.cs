using System.Numerics;
using Content.Client._CE.ZLevels.Core;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Climbing.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Map.Components;

namespace Content.Client._DeepLagoon.Climbing;

public sealed class TableClimbVisualSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SpriteSystem _sprites = default!;

    public override void Initialize()
    {
        UpdatesAfter.Add(typeof(CEClientZLevelsPostAnimSystem));
    }

    /// <summary>Find the actual supporting tile even when clicking high up on a tall sprite.</summary>
    public EntityUid? TableAt(TransformComponent xform, out bool hasPole)
    {
        hasPole = false;
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return null;

        EntityUid? table = null;
        foreach (var other in _maps.GetAnchoredEntities(grid, mapGrid, xform.Coordinates))
        {
            if (HasComp<LustWishDancePoleComponent>(other))
                hasPole = true;
            if (CompOrNull<ClimbableComponent>(other)?.IsTable == true)
                table = other;
        }

        return table;
    }

    public override void FrameUpdate(float frameTime)
    {
        // The CE pre-pass restores the base pose each frame. A pole supplies its own 9px lift.
        var query = EntityQueryEnumerator<ClimbingComponent, TransformComponent, SpriteComponent, CEZPhysicsComponent>();
        while (query.MoveNext(out var uid, out var climbing, out var xform, out var sprite, out _))
        {
            if (!climbing.IsClimbing || TableAt(xform, out var hasPole) == null || hasPole)
                continue;

            _sprites.SetOffset((uid, sprite), sprite.Offset + new Vector2(0, 8f / 32));
        }
    }
}
