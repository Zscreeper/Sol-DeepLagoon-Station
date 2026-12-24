using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[RegisterComponent]
public sealed partial class DigitalCameraComponent : Component
{
    [DataField]
    public bool CanRecord;

    [DataField]
    public bool CanBroadcast;

    [DataField]
    public float PhotoCharge = 1f;

    [DataField]
    public float RecordingChargePerSecond = 0.6f;

    [DataField]
    public float BrowsingChargePerSecond = 0.1f;
}

[Serializable, NetSerializable]
public enum DigitalCameraVisuals : byte
{
    Recording,
}
