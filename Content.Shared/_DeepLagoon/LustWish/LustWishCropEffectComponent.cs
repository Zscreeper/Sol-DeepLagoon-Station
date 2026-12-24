using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.LustWish;

/// <summary>One decaying effect on the recipient, independent of which crop dealt the hit.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LustWishCropEffectComponent : Component
{
    // MOLOT carbon life ticks recover five times as fast when lying down.
    public const int RestRate = 5;
    [AutoNetworkedField] public TimeSpan LastHit;
    [AutoNetworkedField] public TimeSpan DizzyUntil;
    [AutoNetworkedField] public bool Resting;
    public TimeSpan JitterUntil;
}
