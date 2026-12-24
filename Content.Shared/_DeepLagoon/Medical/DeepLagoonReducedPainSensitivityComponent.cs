using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.Medical;

/// <summary>Permanent, non-stacking surgical reduction of pain sensitivity on this body.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonReducedPainSensitivityComponent : Component
{
    public const float Multiplier = 0.5f;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonReducePainSurgeryComponent : Component;
