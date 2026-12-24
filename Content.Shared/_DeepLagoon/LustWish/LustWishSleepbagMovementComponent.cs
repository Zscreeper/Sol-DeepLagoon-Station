using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._DeepLagoon.LustWish;

/// <summary>One committed, predicted step. The normal mover still resolves contacts and collisions.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class LustWishSleepbagMovementComponent : Component
{
    public const float AirTime = .3f;
    public const float Period = 1.2f;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan Started;

    [AutoNetworkedField] public Vector2 Direction;
}
