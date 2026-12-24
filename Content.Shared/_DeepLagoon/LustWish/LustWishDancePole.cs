using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._DeepLagoon.LustWish;

[RegisterComponent, NetworkedComponent]
public sealed partial class LustWishDancePoleComponent : Component
{
    // Server reservation. Clients follow the dancer's replicated timeline.
    public EntityUid? Dancer;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class LustWishPoleDancerComponent : Component
{
    public const float Duration = 5.6f;

    [AutoNetworkedField] public EntityUid Pole;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan Started;
}
