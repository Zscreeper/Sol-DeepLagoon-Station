namespace Content.Shared._DeepLagoon.DigitalCamera;

[RegisterComponent]
public sealed partial class DigitalCameraGalleryComponent : Component
{
    [DataField(required: true)]
    public int CapacityBytes;
}
