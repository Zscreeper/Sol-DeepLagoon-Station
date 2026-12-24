using System.Numerics;
using Content.Shared._DeepLagoon.LustWish;

namespace Content.Client._DeepLagoon.LustWish;

public sealed class HypnoVisionPlayback
{
    // Keep each phrase still while visible. Leave the character, chat and status bar clear.
    private static readonly Vector2[] Positions =
    [
        new(0.32f, 0.29f), new(0.69f, 0.70f), new(0.52f, 0.24f),
        new(0.29f, 0.65f), new(0.61f, 0.34f), new(0.48f, 0.74f),
    ];

    private HypnoVisionComponent? _source;
    private float _wearTime;
    private float _removedTime;
    private float _fade;
    public EntityUid? Wearer { get; private set; }
    public HypnoHue Hue { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public double Elapsed { get; private set; }
    public float Strength => _wearTime * _fade;
    public float TextAlpha => Text.Length == 0 ? 0f : HypnoVisionOverlay.PhraseAlpha(Elapsed) * _fade;
    public Vector2 Anchor => Positions[(int) (Elapsed / 60) % Positions.Length];

    public void Update(EntityUid? wearer, HypnoVisionComponent? vision, float delta)
    {
        if (wearer != Wearer || vision != null && vision != _source)
        {
            Wearer = wearer;
            _wearTime = _fade = 0f;
            Elapsed = 0;
            Text = string.Empty;
        }
        _source = vision;
        if (vision != null && wearer != null)
        {
            _wearTime = Math.Min(1f, _wearTime + delta);
            _removedTime = 0f;
            _fade = 1f;
            Elapsed = vision.Active ? Elapsed + delta : 0;
            Hue = vision.Hue;
            Text = vision.Active ? vision.Suggestion : string.Empty;
            return;
        }

        // Freeze the last visible frame, so removal between reminders cannot start a new one.
        if (_fade <= 0f)
            return;
        _removedTime += delta;
        var remaining = Math.Max(0f, 1f - _removedTime / 5f);
        _fade = remaining * remaining * (3f - 2f * remaining);
        if (_fade <= 0f)
            Text = string.Empty;
    }
}
