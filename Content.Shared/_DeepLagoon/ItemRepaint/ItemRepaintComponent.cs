using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._DeepLagoon.ItemRepaint;

/// <summary>Cosmetic RSI variants share the item's existing layer names and equipment states.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class ItemRepaintComponent : Component
{
    [DataField(required: true)]
    public List<ItemRepaintVariant> Variants = new();

    [DataField, AutoNetworkedField]
    public int Selected;
}

[DataDefinition]
public sealed partial class ItemRepaintVariant
{
    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public ResPath Sprite;
}

[Serializable, NetSerializable]
public enum ItemRepaintUiKey : byte
{
    Key,
}
