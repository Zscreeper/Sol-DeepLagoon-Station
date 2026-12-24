using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

public static class TubeSourceProtocol
{
    public const string UploadKey = "dl.deep_tube.source";
    public const int SegmentMilliseconds = 2000;
    public const int MaxSegmentBytes = 512 * 1024;
    public const int RingSize = 4;
}

[Serializable, NetSerializable]
public sealed class TubeSourceState(int generation, NetEntity tripod, NetEntity camera,
    Vector2 offset, float rotation, float zoom, bool active) : EntityEventArgs
{
    public readonly int Generation = generation;
    public readonly NetEntity Tripod = tripod;
    public readonly NetEntity Camera = camera;
    public readonly Vector2 Offset = offset;
    public readonly float Rotation = rotation;
    public readonly float Zoom = zoom;
    public readonly bool Active = active;
}

[Serializable, NetSerializable]
public sealed class TubeSourceFailed(int generation) : EntityEventArgs
{
    public readonly int Generation = generation;
}
[Serializable, NetSerializable]
public sealed class TubeSourceReady(int generation) : EntityEventArgs
{
    public readonly int Generation = generation;
}
