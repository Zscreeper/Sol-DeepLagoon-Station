using Robust.Shared.Serialization;

namespace Content.Shared.VendingMachines
{
    [Serializable, NetSerializable]
    public sealed class VendingMachineEjectMessage : BoundUserInterfaceMessage
    {
        public readonly InventoryType Type;
        public readonly string ID;
        public readonly int Variant;
        public readonly string Tint;
        public readonly string Inscription;
        public VendingMachineEjectMessage(InventoryType type, string id, int variant = -1, string tint = "", string inscription = "")
        {
            Type = type;
            ID = id;
            Variant = variant;
            Tint = tint;
            Inscription = inscription;
        }
    }

    [Serializable, NetSerializable]
    public enum VendingMachineUiKey
    {
        Key,
    }
}
