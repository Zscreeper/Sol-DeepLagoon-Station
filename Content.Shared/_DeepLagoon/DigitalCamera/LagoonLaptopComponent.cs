using Content.Shared.Item;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[RegisterComponent]
public sealed partial class LagoonLaptopComponent : Component
{
    public bool Open;

    public ProtoId<ItemSizePrototype> ClosedSize = "Normal";
}

[Serializable, NetSerializable]
public enum LagoonLaptopVisuals : byte
{
    Open,
}
