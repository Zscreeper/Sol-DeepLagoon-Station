using System.Numerics;
using System.Text;
using Content.Client._DeepLagoon.WebUI;
using Robust.Shared.Maths;

namespace Content.Client._DeepLagoon.DigitalCamera;

/// <summary>Local speech already filtered by the server, projected through the capture eye.</summary>
internal sealed class CameraCaptions
{
    private const int MaxActive = 12;
    private const int MaxLines = 6;
    private const int MaxTextWidth = 300;
    internal const int LineHeight = 20;
    private readonly List<Speech> _active = new(MaxActive);
    internal readonly List<Caption> Visible = new(MaxActive);

    private sealed record Speech(NetEntity Source, long Start, int Duration, string[] Lines, int Width, bool Emote);
    internal readonly record struct Caption(UIBox2 Box, string[] Lines, bool Emote, long Expires);
    internal bool Active => _active.Count != 0;

    internal void Clear()
    {
        _active.Clear();
        Visible.Clear();
    }

    internal void Add(NetEntity source, long ms, string text, bool emote, Func<Rune, float> advance)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        var width = 0f;
        var widest = 0f;
        // Wrap once per utterance. Do not re-measure text on every rendered frame.
        foreach (var rune in text.Trim().EnumerateRunes())
        {
            if (rune.Value == '\r') continue;
            var size = advance(rune);
            if (rune.Value == '\n' || width + size > MaxTextWidth)
            {
                if (lines.Count == MaxLines - 1)
                {
                    line.Append('…');
                    width += 16;
                    break;
                }
                lines.Add(line.ToString());
                widest = MathF.Max(widest, width);
                line.Clear();
                width = 0;
                if (Rune.IsWhiteSpace(rune)) continue;
            }
            line.Append(rune.ToString());
            width += size;
        }
        if (line.Length != 0) lines.Add(line.ToString());
        if (lines.Count == 0) return;
        if (_active.Count == MaxActive) _active.RemoveAt(0);
        _active.Add(new Speech(source, ms, 2500 + (lines.Count - 1) * 600, lines.ToArray(),
            (int) MathF.Ceiling(MathF.Max(widest, width)) + 14, emote));
    }

    internal void Project(long ms, float zoom, Func<NetEntity, Vector2?> locate)
    {
        Visible.Clear();
        const int width = CameraCaptureViewport.Width;
        const int height = CameraCaptureViewport.Height;
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var speech = _active[i];
            var expires = speech.Start + speech.Duration;
            if (ms >= expires)
            {
                _active.RemoveAt(i);
                continue;
            }
            if (ms < speech.Start || locate(speech.Source) is not { } point ||
                !(point.X >= 0 && point.X < width && point.Y >= 0 && point.Y < height))
                continue;

            var h = speech.Lines.Length * LineHeight + 4;
            var x = Math.Clamp(MathF.Round(point.X - speech.Width / 2f), 3, width - speech.Width - 3);
            var y = MathF.Max(3, MathF.Round(point.Y - 20 * zoom - h));
            // Reserve the newest speech first. Moving up may hit another speaker's box.
            for (var j = 0; j < Visible.Count && y >= 3; j++)
            {
                var other = Visible[j].Box;
                if (x + speech.Width <= other.Left || x >= other.Right || y + h <= other.Top || y >= other.Bottom)
                    continue;
                y = other.Top - h - 3;
                j = -1;
            }
            if (y >= 3)
                Visible.Add(new Caption(UIBox2.FromDimensions(x, y, speech.Width, h), speech.Lines, speech.Emote, expires));
        }
    }

    // The pixels arrive asynchronously. Snapshot the matching projection before readback.
    internal TguiData[] Snapshot()
    {
        var result = new TguiData[Visible.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var item = Visible[i];
            result[i] = new TguiData().Number("x", item.Box.Left).Number("y", item.Box.Top)
                .Number("w", item.Box.Width).Number("h", item.Box.Height).Number("until", item.Expires)
                .String("text", string.Join('\n', item.Lines)).Bool("emote", item.Emote);
        }
        return result;
    }
}
