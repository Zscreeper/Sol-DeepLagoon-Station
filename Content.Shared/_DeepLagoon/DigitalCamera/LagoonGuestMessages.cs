using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

// Metadata only. The document itself is pulled over the separate media channel.
[Serializable, NetSerializable]
public sealed class LagoonGuestOffer(int request, int transfer, int size, string json) : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly int Transfer = transfer;
    public readonly int Size = size;
    public readonly string Json = json;
}

[Serializable, NetSerializable]
public sealed class LagoonGuestAdminOffer(int request, int transfer, int size, string json) : EuiMessageBase
{
    public readonly int Request = request;
    public readonly int Transfer = transfer;
    public readonly int Size = size;
    public readonly string Json = json;
}
