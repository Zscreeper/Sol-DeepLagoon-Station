using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.Medical;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DeepLagoonTraumaPainComponent : Component
{
    [AutoNetworkedField]
    public float Intensity;

    [AutoNetworkedField]
    public float SpeedMultiplier = 1f;

    // Independent visual effect; does not grant actual drunkenness.
    [AutoNetworkedField]
    public float SkullDizziness;

    // Only the server uses these timers.
    public TimeSpan NextUpdate;
    public TimeSpan NextMessage;
}
