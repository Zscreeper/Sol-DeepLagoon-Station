using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.LustWish;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LustWishPillowPileComponent : Component
{
    [AutoNetworkedField] public string State = "pink-round";
}
