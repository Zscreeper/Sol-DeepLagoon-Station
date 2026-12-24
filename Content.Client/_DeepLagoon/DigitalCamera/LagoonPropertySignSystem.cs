using System.Numerics;
using System.Text;
using Content.Client.Resources;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed class LagoonPropertySignSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new SignOverlay(this, _resources.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11)));
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<SignOverlay>();
        base.Shutdown();
    }

    private sealed class SignOverlay(LagoonPropertySignSystem signs, Font font) : Overlay
    {
        private static readonly Color Background = Color.FromHex("#151421");

        public override OverlaySpace Space => OverlaySpace.ScreenSpace;

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (args.ViewportControl is not { } viewport || signs._player.LocalEntity is not { } viewer)
                return;

            var query = signs.EntityQueryEnumerator<LagoonPropertySignComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var sign, out var transform))
            {
                if (sign.Text.Length == 0 || !transform.Anchored || transform.MapID != args.MapId)
                    continue;

                var world = signs._transform.GetWorldPosition(transform);
                if (!args.WorldAABB.Contains(world) || !signs._interaction.InRangeUnobstructed(viewer, uid, range: 7f, collisionMask: CollisionGroup.Opaque))
                    continue;

                var text = sign.Crest ? $"♦ {sign.Text}" : sign.Text;
                var width = 0;
                foreach (var rune in text.EnumerateRunes())
                    if (font.TryGetCharMetrics(rune, 1f, out var metrics))
                        width += metrics.Advance;

                var center = viewport.WorldToScreen(world);
                var origin = center - new Vector2(width * .5f, 9f);
                var frame = new UIBox2(origin - new Vector2(6f, 2f), origin + new Vector2(width + 6f, 17f));
                var handle = args.ScreenHandle;
                handle.DrawRect(frame, Background);
                handle.DrawRect(frame, sign.Color, filled: false);
                if (!sign.Crest)
                    handle.DrawString(font, origin + Vector2.One, text, sign.Color.WithAlpha(.55f));
                handle.DrawString(font, origin, text, sign.Color);
            }
        }
    }
}
