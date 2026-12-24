using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[Serializable, NetSerializable]
public sealed class CameraCaptureEvent(
    NetEntity camera,
    GameTick tick,
    NetEntity source,
    string? text,
    bool emote,
    string? asset,
    float gain,
    ushort[]? offsets = null,
    float[]? pitches = null) : EntityEventArgs
{
    public readonly NetEntity Camera = camera;
    public readonly GameTick Tick = tick;
    public readonly NetEntity Source = source;
    public readonly string? Text = text;
    public readonly bool Emote = emote;
    public readonly string? Asset = asset;
    public readonly float Gain = gain;
    public readonly ushort[]? Offsets = offsets;
    public readonly float[]? Pitches = pitches;
}
