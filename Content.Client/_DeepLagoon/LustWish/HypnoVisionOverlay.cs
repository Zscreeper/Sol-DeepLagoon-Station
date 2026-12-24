using System.Numerics;
using Content.Client.Resources;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.LustWish;

public sealed class HypnoVisionOverlay : Overlay
{
    private readonly IEntityManager _entities = IoCManager.Resolve<IEntityManager>();
    private readonly IPlayerManager _players = IoCManager.Resolve<IPlayerManager>();
    private readonly IConfigurationManager _config = IoCManager.Resolve<IConfigurationManager>();
    private readonly ShaderInstance _shader = IoCManager.Resolve<IPrototypeManager>()
        .Index<ShaderPrototype>("DLHypnoVision").InstanceUnique();
    private readonly Font _font = IoCManager.Resolve<IResourceCache>().GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 16);
    private readonly List<(string Text, float Width)> _lines = new();
    private readonly HypnoVisionPlayback _playback = new();
    private string _text = string.Empty;
    private int _width;
    private float _scale;

    public override OverlaySpace Space => OverlaySpace.WorldSpace | OverlaySpace.ScreenSpace;

    protected override void FrameUpdate(FrameEventArgs args)
    {
        var wearer = _players.LocalEntity;
        if (wearer == null && _playback.Wearer == null)
            return;
        _entities.TryGetComponent(wearer, out HypnoVisionComponent? vision);
        _playback.Update(wearer, vision, args.DeltaSeconds);
        if (_playback.Text != _text)
        {
            _lines.Clear();
            _text = _playback.Text;
        }
    }

    public static float PhraseAlpha(double elapsed)
    {
        var t = (float) (elapsed % 60);
        var fade = Math.Clamp(Math.Min(t, 6f - t) / 1.25f, 0f, 1f);
        return fade * fade * (3f - 2f * fade);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_playback.Strength <= 0f || _playback.Wearer != _players.LocalEntity ||
            !_entities.TryGetComponent(_players.LocalEntity, out EyeComponent? eye) || args.Viewport.Eye != eye.Eye)
            return;

        var tint = _playback.Hue switch
        {
            HypnoHue.Pink => new Vector3(0.94f, 0.32f, 0.63f),
            HypnoHue.Navy => new Vector3(0.14f, 0.26f, 0.66f),
            HypnoHue.Turquoise => new Vector3(0.12f, 0.76f, 0.73f),
            _ => new Vector3(0.62f, 0.33f, 0.88f),
        };
        if (args.Space == OverlaySpace.WorldSpace)
        {
            var reduced = _config.GetCVar(CCVars.ReducedMotion);
            _shader.SetParameter("tint", tint);
            _shader.SetParameter("strength", _playback.Strength * (reduced ? 0.55f : 1f));
            _shader.SetParameter("pattern", (float) Math.Min(1, _playback.Elapsed / 2));
            _shader.SetParameter("phase", reduced ? 0f : (float) (_playback.Elapsed * 0.012 % Math.Tau));
            args.WorldHandle.UseShader(_shader);
            args.WorldHandle.DrawRect(args.WorldAABB, Color.White);
            args.WorldHandle.UseShader(null);
            return;
        }

        var alpha = _playback.TextAlpha;
        if (alpha <= 0f)
            return;

        var bounds = args.ViewportBounds;
        var handle = args.ScreenHandle;
        var scale = Math.Clamp(bounds.Height / 900f, 0.75f, 1.6f);
        if (_width != bounds.Width || _scale != scale || _lines.Count == 0)
            Wrap(handle, bounds.Width, scale);

        var height = _font.GetLineHeight(scale);
        var anchor = _playback.Anchor;
        var halfWidth = 0f;
        foreach (var line in _lines)
            halfWidth = Math.Max(halfWidth, line.Width * 0.5f);
        var margin = Math.Min(bounds.Width * 0.5f, halfWidth + bounds.Width * 0.09f);
        var x = bounds.Left + Math.Clamp(bounds.Width * anchor.X, margin, bounds.Width - margin);
        var y = bounds.Top + Math.Clamp(bounds.Height * anchor.Y - _lines.Count * height * 0.5f,
            0f, Math.Max(0f, bounds.Height - _lines.Count * height));
        var pale = Vector3.Lerp(tint, Vector3.One, 0.77f);
        var ink = new Color(pale.X, pale.Y, pale.Z, alpha * 0.94f);
        foreach (var (line, width) in _lines)
        {
            var pos = new Vector2(x - width / 2f, y);
            handle.DrawString(_font, pos + new Vector2(1, 2), line, scale, Color.Black.WithAlpha(alpha * 0.8f));
            handle.DrawString(_font, pos, line, scale, ink);
            y += height;
        }
    }

    private void Wrap(DrawingHandleScreen handle, int width, float scale)
    {
        _scale = scale;
        _width = width;
        _lines.Clear();
        var remaining = _text;
        while (remaining.Length > 0)
        {
            var count = remaining.Length;
            while (count > 1 && handle.GetDimensions(_font, remaining.AsSpan(0, count), scale).X > width * 0.68f)
            {
                count--;
                if (char.IsHighSurrogate(remaining[count - 1]))
                {
                    if (count == 1) { count++; break; }
                    count--;
                }
            }
            if (count < remaining.Length && remaining.LastIndexOf(' ', count) is var split && split > 0)
                count = split;
            var line = remaining[..count];
            _lines.Add((line, handle.GetDimensions(_font, line, scale).X));
            remaining = remaining[count..].TrimStart();
        }
    }

    protected override void DisposeBehavior()
    {
        _shader.Dispose();
        base.DisposeBehavior();
    }
}
