// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Numerics;
using Content.Shared._Shitmed.Targeting;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Localization;

namespace Content.Client._Shitmed.Medical.Surgery;

public sealed class SurgeryDollControl : Control
{
    public readonly record struct Part(
        Texture? Texture,
        Color Fallback,
        bool Bleeding,
        bool Selected,
        string Name,
        Action Select,
        bool IncisionOpen = false,
        bool Fractured = false,
        bool InternalBleeding = false,
        bool Shrapnel = false);

    private const float Scale = 7f;
    private static readonly (TargetBodyPart Slot, int X, int Y, int W, int H)[] Regions =
    {
        (TargetBodyPart.Torso, 11, 10, 9, 7),
        (TargetBodyPart.Groin, 11, 17, 9, 5),
        (TargetBodyPart.Head, 12, 3, 7, 7),
        (TargetBodyPart.RightLeg, 11, 20, 4, 6),
        (TargetBodyPart.LeftLeg, 16, 20, 4, 6),
        (TargetBodyPart.RightFoot, 9, 26, 6, 3),
        (TargetBodyPart.LeftFoot, 16, 26, 6, 3),
        (TargetBodyPart.RightArm, 7, 10, 5, 6),
        (TargetBodyPart.LeftArm, 19, 10, 5, 6),
        (TargetBodyPart.RightHand, 7, 16, 4, 4),
        (TargetBodyPart.LeftHand, 20, 16, 4, 4),
    };

    private readonly Dictionary<TargetBodyPart, Control> _hitAreas = new();
    private IReadOnlyDictionary<TargetBodyPart, Part> _parts = new Dictionary<TargetBodyPart, Part>();
    private TargetBodyPart? _hovered;

    public SurgeryDollControl()
    {
        SetSize = new Vector2(32 * Scale);
        foreach (var (slot, x, y, w, h) in Regions)
        {
            var hit = new Control
            {
                MouseFilter = MouseFilterMode.Stop,
                DefaultCursorShape = CursorShape.Hand,
                HorizontalAlignment = HAlignment.Left,
                VerticalAlignment = VAlignment.Top,
                Margin = new Thickness(x * Scale, y * Scale, 0, 0),
                SetSize = new Vector2(w * Scale, h * Scale),
                Visible = false,
            };
            hit.OnMouseEntered += _ => _hovered = slot;
            hit.OnMouseExited += _ => { if (_hovered == slot) _hovered = null; };
            hit.OnKeyBindDown += args =>
            {
                if (args.Function != EngineKeyFunctions.UIClick || !_parts.TryGetValue(slot, out var part))
                    return;
                part.Select();
                args.Handle();
            };
            _hitAreas.Add(slot, hit);
            AddChild(hit);
        }
    }

    public void SetParts(IReadOnlyDictionary<TargetBodyPart, Part> parts)
    {
        _parts = parts;
        foreach (var (slot, hit) in _hitAreas)
        {
            hit.Visible = parts.TryGetValue(slot, out var data);
            if (!hit.Visible)
            {
                hit.ToolTip = null;
                continue;
            }
            var tooltip = data.Name;
            if (data.IncisionOpen) tooltip += "\n" + Loc.GetString("dl-surgery-marker-incision");
            if (data.Fractured) tooltip += "\n" + Loc.GetString("dl-surgery-marker-fracture");
            if (data.InternalBleeding) tooltip += "\n" + Loc.GetString("dl-surgery-marker-internal-bleeding");
            if (data.Shrapnel) tooltip += "\n" + Loc.GetString("dl-surgery-marker-shrapnel");
            if (data.Bleeding) tooltip += "\n" + Loc.GetString("dl-surgery-marker-external-bleeding");
            hit.ToolTip = tooltip;
        }
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var scale = Scale * UIScale;
        var canvas = UIBox2.FromDimensions(Vector2.Zero, new Vector2(32 * scale));
        foreach (var (slot, x, y, w, h) in Regions)
        {
            if (!_parts.TryGetValue(slot, out var part))
                continue;
            var region = UIBox2.FromDimensions(new Vector2(x, y) * scale, new Vector2(w, h) * scale);
            if (part.Texture is { } texture)
                handle.DrawTextureRect(texture, canvas, Color.White);
            else
                handle.DrawRect(region, part.Fallback);
        }
        foreach (var (slot, x, y, w, h) in Regions)
        {
            if (!_parts.TryGetValue(slot, out var part))
                continue;
            var origin = new Vector2(x, y) * scale;
            var size = new Vector2(w, h) * scale;
            if (part.Selected || _hovered == slot)
            {
                var line = MathF.Max(1f, UIScale);
                var color = part.Selected ? Color.FromHex("#8ecfff") : Color.White;
                handle.DrawRect(UIBox2.FromDimensions(origin, new Vector2(size.X, line)), color);
                handle.DrawRect(UIBox2.FromDimensions(origin + new Vector2(0, size.Y - line), new Vector2(size.X, line)), color);
                handle.DrawRect(UIBox2.FromDimensions(origin, new Vector2(line, size.Y)), color);
                handle.DrawRect(UIBox2.FromDimensions(origin + new Vector2(size.X - line, 0), new Vector2(line, size.Y)), color);
            }
            if (slot == TargetBodyPart.Groin)
                continue; // Torso and groin are the same entity.

            if (part.Bleeding)
                handle.DrawRect(UIBox2.FromDimensions(origin + new Vector2(size.X - 0.4f * scale, 0),
                    new Vector2(0.4f * scale, 1.3f * scale)), Color.FromHex("#f05050"));

            var marker = origin + new Vector2(0.12f * scale, size.Y - 2.85f * scale);
            var pixel = 0.42f * scale;
            var stride = 1.42f * scale;
            // Fixed slots: incision, fracture, vascular trauma, foreign body. Icons never overlap.
            if (part.IncisionOpen)
                DrawMarker(handle, marker, pixel, "001010100", Color.FromHex("#ffb45a"));
            if (part.Fractured)
                DrawMarker(handle, marker + new Vector2(stride, 0), pixel, "110010011", Color.FromHex("#f4e7bd"));
            if (part.InternalBleeding)
                DrawMarker(handle, marker + new Vector2(0, stride), pixel, "010111111", Color.FromHex("#ff4960"));
            if (part.Shrapnel)
                DrawMarker(handle, marker + new Vector2(stride, stride), pixel, "010111010", Color.FromHex("#a0dfff"));
        }
    }

    private static void DrawMarker(DrawingHandleScreen handle, Vector2 origin, float pixel, string mask, Color color)
    {
        handle.DrawRect(UIBox2.FromDimensions(origin, new Vector2(pixel * 3.3f)), Color.FromHex("#20242b"));
        for (var i = 0; i < mask.Length; i++)
        {
            if (mask[i] != '1')
                continue;
            var point = origin + new Vector2(i % 3 + 0.15f, i / 3 + 0.15f) * pixel;
            handle.DrawRect(UIBox2.FromDimensions(point, new Vector2(pixel)), color);
        }
    }
}
