using System.Numerics;
using Content.Client._CE.ZLevels.Core;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;
using Depth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._DeepLagoon.LustWish;

public sealed class LustWishDancePoleVisualSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SpriteSystem _sprites = default!;
    private readonly HashSet<Entity<MobStateComponent>> _nearby = new();

    public override void Initialize()
    {
        // The Z-level pre-pass resets mob offsets every frame. Add to the final animated pose.
        UpdatesAfter.Add(typeof(CEClientZLevelsPostAnimSystem));
    }

    public override void FrameUpdate(float frameTime)
    {
        var poles = EntityQueryEnumerator<LustWishDancePoleComponent, TransformComponent, SpriteComponent>();
        while (poles.MoveNext(out var uid, out _, out var pole, out var sprite))
        {
            var depth = Depth.BelowMobs;
            _nearby.Clear();
            _lookup.GetEntitiesInRange(pole.Coordinates, .71f, _nearby, LookupFlags.Dynamic | LookupFlags.Approximate);
            foreach (var (body, _) in _nearby)
            {
                var xform = Transform(body);
                if (!pole.Anchored || xform.ParentUid != pole.ParentUid ||
                    !HasComp<CEZPhysicsComponent>(body) || !TryComp<SpriteComponent>(body, out var mob))
                    continue;

                var delta = xform.LocalPosition - pole.LocalPosition;
                if (delta.X is < -.5f or >= .5f || delta.Y is < -.5f or >= .5f)
                    continue;

                // MOLOT raises everyone walking over the base by nine pixels.
                var pixels = new Vector2(0, 9);
                if (TryComp<LustWishPoleDancerComponent>(body, out var dance) && dance.Pole == uid)
                {
                    var t = (float) (_timing.CurTime - dance.Started).TotalSeconds;
                    pixels += DanceOffset(t);
                    if (t is >= 3.2f and < 3.8f)
                        depth = Depth.OverMobs;
                }

                _sprites.SetOffset((body, mob), mob.Offset + pixels / 32f);
            }

            if (sprite.DrawDepth != (int) depth)
                _sprites.SetDrawDepth((uid, sprite), (int) depth);
        }
    }

    // Keyframes in pixels, including the holds between turns in MOLOT's animatepole().
    private static Vector2 DanceOffset(float t)
    {
        const float swayStart = 5f;
        if (t is >= swayStart and < LustWishPoleDancerComponent.Duration)
        {
            // Ease into and out of one full sway, returning to rest at the centre.
            var phase = (t - swayStart) / (LustWishPoleDancerComponent.Duration - swayStart);
            var eased = phase * phase * (3f - 2f * phase);
            return new Vector2(2f * MathF.Sin(MathF.Tau * eased), 0);
        }

        var left = new Vector2(-6, 0);
        var top = new Vector2(-6, 24);
        var behind = new Vector2(6, 12);
        var front = new Vector2(-6, 4);
        return t switch
        {
            < 0f => Vector2.Zero,
            < 1f => left * t,
            < 2f => left,
            < 3f => Vector2.Lerp(left, top, t - 2f),
            < 3.2f => top,
            < 3.7f => Vector2.Lerp(top, behind, (t - 3.2f) / .5f),
            < 3.8f => behind,
            < 4.3f => Vector2.Lerp(behind, front, (t - 3.8f) / .5f),
            < 4.4f => front,
            < 4.7f => Vector2.Lerp(front, Vector2.Zero, (t - 4.4f) / .3f),
            _ => Vector2.Zero,
        };
    }
}
