using System.Numerics;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Buckle.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Utility;
using Depth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._DeepLagoon.LustWish;

/// <summary>Furniture backs stay below mobs. A separate, non-clickable child draws just the occupied front.</summary>
public sealed class LustWishFurnitureVisualSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    private readonly Dictionary<EntityUid, EntityUid> _fronts = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<LustWishXStandComponent, ComponentShutdown>((uid, _, _) => Clear(uid));
        SubscribeLocalEvent<LustWishPillowPileComponent, ComponentShutdown>((uid, _, _) => Clear(uid));
    }

    private void Clear(EntityUid uid)
    {
        if (_fronts.Remove(uid, out var child) && !TerminatingOrDeleted(child)) QueueDel(child);
    }

    public override void FrameUpdate(float frameTime)
    {
        var stands = EntityQueryEnumerator<LustWishXStandComponent, StrapComponent, SpriteComponent>();
        while (stands.MoveNext(out var uid, out _, out var strap, out var sprite))
            UpdateFront(uid, strap.BuckledEntities.Count > 0 ? "straps" : null, sprite.Color);

        var piles = EntityQueryEnumerator<LustWishPillowPileComponent, StrapComponent, SpriteComponent>();
        while (piles.MoveNext(out var uid, out var pile, out var strap, out var sprite))
        {
            if (sprite[0].RsiState.Name != pile.State) sprite.LayerSetState(0, pile.State);
            var front = strap.BuckledEntities.Count == 0 ? null : pile.State switch
            {
                "small-pink" => "front-pink",
                "small-teal" => "front-teal",
                _ => null,
            };
            UpdateFront(uid, front, Color.White);
        }
    }

    private void UpdateFront(EntityUid uid, string? state, Color tint)
    {
        if (state == null)
        {
            Clear(uid);
            return;
        }

        if (_fronts.TryGetValue(uid, out var child) && TryComp<SpriteComponent>(child, out var old))
        {
            old.Color = tint;
            if (old[0].RsiState.Name != state) old.LayerSetState(0, state);
            return;
        }

        child = Spawn(null, new EntityCoordinates(uid, Vector2.Zero));
        _fronts[uid] = child;
        var front = EnsureComp<SpriteComponent>(child);
        front.NoRotation = true;
        front.Color = tint;
        _sprites.SetDrawDepth((child, front), (int) Depth.OverMobs);
        var rsi = state == "straps" ? "XStandFront" : "PillowPile";
        _sprites.AddLayer((child, front), new SpriteSpecifier.Rsi(new ResPath($"_DeepLagoon/LustWish/{rsi}.rsi"), state));
        if (state != "straps") return;

        // The closed straps join eight metal fasteners painted into the open stand.
        // Reuse those precise regions of the original atlas above the occupant too.
        var icon = new SpriteSpecifier.Rsi(new ResPath("/Textures/_DeepLagoon/LustWish/XStand.rsi"), "icon");
        if (_sprites.GetFrame(icon, TimeSpan.Zero) is not AtlasTexture atlas) return;
        AddPair(11, 9, 3);
        AddPair(5, 17, 2);
        AddPair(10, 17, 2);
        AddPair(7, 21, 4);

        void AddPair(int x, int y, int width)
        {
            AddFastener(x, y, width);
            AddFastener(31 - x - width, y, width);
        }

        void AddFastener(int x, int y, int width)
        {
            var region = UIBox2.FromDimensions(atlas.SubRegion.TopLeft + new Vector2(x, y), new Vector2(width, 2));
            var part = _sprites.AddTextureLayer((child, front), new AtlasTexture(atlas.SourceTexture, region));
            front.LayerSetOffset(part, new Vector2(x + width / 2f - 16, 15 - y) / 32f);
        }
    }
}
