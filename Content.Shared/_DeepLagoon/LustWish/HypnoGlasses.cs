using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.LustWish;

[Serializable, NetSerializable]
public enum HypnoHue : byte
{
    Violet,
    Pink,
    Navy,
    Turquoise,
}

public sealed partial class LustWishAccessoryComponent
{
    [DataField] public HypnoHue HypnoHue;
    [DataField] public string Suggestion = string.Empty;
    [DataField] public bool HypnoEquippedByOther;
}

// Keep the suggestion off the public equipment state, including when another player opens the panel.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class HypnoVisionComponent : Component
{
    public const string AlertId = "DLLustWishHypnosis";
    public const int MaxLength = 120;
    public override bool SendOnlyToOwner => true;

    [AutoNetworkedField] public HypnoHue Hue;
    [AutoNetworkedField] public bool Active;
    [AutoNetworkedField] public string Suggestion = string.Empty;
}

[Serializable, NetSerializable]
public sealed class OpenHypnoSettingsEvent(NetEntity item, HypnoHue hue, string suggestion) : EntityEventArgs
{
    public NetEntity Item = item;
    public HypnoHue Hue = hue;
    public string Suggestion = suggestion;
}

[Serializable, NetSerializable]
public sealed class SetHypnoSettingsEvent(NetEntity item, HypnoHue hue, string suggestion) : EntityEventArgs
{
    public NetEntity Item = item;
    public HypnoHue Hue = hue;
    public string Suggestion = suggestion;
}
