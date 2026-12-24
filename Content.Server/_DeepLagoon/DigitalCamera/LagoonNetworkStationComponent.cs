using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.DigitalCamera;

/// <summary>Marks a station grid capable of providing LagoonNet coverage.</summary>
[RegisterComponent]
public sealed partial class LagoonNetworkStationComponent : Component
{
    /// <summary>Provides LagoonNet through a powered APC only to devices on this grid.</summary>
    [DataField]
    public bool GridOnly;

    internal EntityUid? WorkingApc;
    internal GameTick? LastOfflineCheck;
}
