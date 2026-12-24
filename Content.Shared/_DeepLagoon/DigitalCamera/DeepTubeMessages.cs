using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

// No video or JPEG bytes in BUI/EUI events. The offer is bound to the player's secure transfer channel.
[Serializable, NetSerializable]
public sealed class DeepTubeOffer(int request, int transfer, int size, bool video, int sequence, string status)
    : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly int Transfer = transfer;
    public readonly int Size = size;
    public readonly bool Video = video;
    public readonly int Sequence = sequence;
    public readonly string Status = status;
}

[Serializable, NetSerializable]
public sealed class DeepTubeAdminOffer(DeepTubeOffer offer) : EuiMessageBase
{
    public readonly DeepTubeOffer Offer = offer;
}

[Serializable, NetSerializable]
public sealed class DeepTubeUnread(int count) : BoundUserInterfaceMessage
{
    public readonly int Count = count;
}

[Serializable, NetSerializable]
public sealed class DeepTubeFrameGrant(int request, int grant) : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly int Grant = grant;
}
