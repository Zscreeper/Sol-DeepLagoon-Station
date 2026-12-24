using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[Serializable, NetSerializable]
public sealed class CameraMusicEvent(NetEntity camera, GameTick tick, string? asset, float gain, float positionSeconds) : EntityEventArgs
{
    public readonly NetEntity Camera = camera;
    public readonly GameTick Tick = tick;
    public readonly string? Asset = asset;
    public readonly float Gain = gain;
    public readonly float PositionSeconds = positionSeconds;
}
