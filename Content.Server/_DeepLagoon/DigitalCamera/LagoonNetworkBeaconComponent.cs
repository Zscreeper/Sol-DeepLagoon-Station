namespace Content.Server._DeepLagoon.DigitalCamera;

[RegisterComponent]
public sealed partial class LagoonNetworkBeaconComponent : Component
{
    public const float Radius = 1000f;
    public const float RelayRadius = 10000f;

    [DataField]
    public bool LongRange;

    [ViewVariables]
    public bool Online;
}
