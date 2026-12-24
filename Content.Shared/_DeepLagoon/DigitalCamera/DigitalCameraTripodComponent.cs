using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[RegisterComponent]
public sealed partial class DigitalCameraTripodComponent : Component;

[Serializable, NetSerializable]
public enum DigitalCameraTripodVisuals : byte { State }

[Serializable, NetSerializable]
public enum TripodVisualState : byte { Folded, Empty, Mounted, Recording }

[Serializable, NetSerializable]
public enum TripodAction : byte { Photo, Record, Stop, Cancel, Eject, Refresh, SetTubeFrame }

[Serializable, NetSerializable]
public enum TripodPhase : byte { Ready, Countdown, Capturing, Uploading, Busy, Broadcasting }

[Serializable, NetSerializable]
public sealed class TripodCommandMessage(TripodAction action, int delay = 0, int id = 0,
    Vector2 offset = default, float rotation = 0, float zoom = 1,
    CameraClientFailure failure = CameraClientFailure.Unspecified) : BoundUserInterfaceMessage
{
    public readonly CameraClientFailure Failure = failure;
    public readonly TripodAction Action = action;
    public readonly int Delay = delay;
    public readonly Vector2 Offset = offset;
    public readonly float Rotation = rotation;
    public readonly float Zoom = zoom;
    public readonly int Id = id;
}

[Serializable, NetSerializable]
public sealed class TripodStateMessage(NetEntity camera, TripodPhase phase, bool video, int seconds, int battery,
    int captureId, bool showControls = false, bool canRecord = true, bool canBroadcast = true,
    int captureDurationMs = 0) : BoundUserInterfaceMessage
{
    public readonly NetEntity Camera = camera;
    public readonly TripodPhase Phase = phase;
    public readonly bool Video = video;
    public readonly int Seconds = seconds;
    public readonly int Battery = battery;
    public readonly int CaptureId = captureId;
    public readonly int CaptureDurationMs = captureDurationMs;
    public readonly bool ShowControls = showControls;
    public readonly bool CanRecord = canRecord;
    public readonly bool CanBroadcast = canBroadcast;
}
