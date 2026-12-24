using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[Serializable, NetSerializable]
public sealed class LagoonDriveOffer(int request, int transfer, int size, string json) : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly int Transfer = transfer;
    public readonly int Size = size;
    public readonly string Json = json;
}

[Serializable, NetSerializable]
public sealed class LagoonDriveGrant(int request, int transfer) : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly int Transfer = transfer;
}

[Serializable, NetSerializable]
public sealed class LagoonDriveUploadResult(int transfer, bool ok, string error, long id) : BoundUserInterfaceMessage
{
    public readonly int Transfer = transfer;
    public readonly bool Ok = ok;
    public readonly string Error = error;
    public readonly long Id = id;
}
