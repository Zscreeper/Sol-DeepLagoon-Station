using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.Medical;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DeepLagoonAcutePainComponent : Component
{
    [AutoNetworkedField] public float SpeedMultiplier = 1f;

    // Server-only timers. Keep the shock cooldown even after acute pain expires.
    public TimeSpan PainUntil;
    public TimeSpan NextPain;
    public TimeSpan ShockUntil;
    public TimeSpan NextShock;
    public TimeSpan HeavyWindowUntil;
    public TimeSpan NextHeavy;
    public int HeavyHits;
    public float RawPenalty;
    public float RawIntensity;
}
