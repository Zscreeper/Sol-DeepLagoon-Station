using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[Serializable, NetSerializable]
public sealed class LagoonArtworkHidden(string key) : BoundUserInterfaceMessage
{
    public readonly string Key = key;
}

public static class LagoonSiteProtocol
{
    // Only the native sign-in dialog writes to this transfer. Neither the BUI
    // nor the embedded document receives a password or a recovery code.
    public const string Credentials = "dl.lagoon_sites.credentials";
    public const string WallpaperUpload = "dl.lagoon_desktop.image";
    public const string DLChatUpload = "dl.lagoon_sites.dlchat_image";

    // A formatted news draft may occupy up to 18 KiB before base64 encoding.
    public const int MaxEncodedRequest = 24_576;
    public const int GuestDocumentBytes = 2 * 1024 * 1024;
}

[Serializable, NetSerializable]
public sealed class LagoonSiteMessage(string payload) : BoundUserInterfaceMessage
{
    public readonly string Payload = payload;
}

[Serializable, NetSerializable]
public sealed class LagoonSiteReply(int request, string json) : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly string Json = json;
}

[Serializable, NetSerializable]
public sealed class LagoonSitePrompt(int request, int site, string action, int grant, string wallet = "") : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly int Site = site;
    public readonly string Action = action;
    public readonly int Grant = grant;
    public readonly string Wallet = wallet;
}

[Serializable, NetSerializable]
public sealed class LagoonSiteAdminMessage(string payload) : EuiMessageBase
{
    public readonly string Payload = payload;
}

[Serializable, NetSerializable]
public sealed class LagoonSiteAdminReply(int request, string json) : EuiMessageBase
{
    public readonly int Request = request;
    public readonly string Json = json;
}

[Serializable, NetSerializable]
public sealed class TwinkerImageOffer(int request, int transfer, int size) : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly int Transfer = transfer;
    public readonly int Size = size;
}

[Serializable, NetSerializable]
public sealed class TwinkerAdminImageOffer(int request, int transfer, int size) : EuiMessageBase
{
    public readonly int Request = request;
    public readonly int Transfer = transfer;
    public readonly int Size = size;
}

[Serializable, NetSerializable]
public sealed class DLChatBadgeMessage(int unread, long chat, string preview) : BoundUserInterfaceMessage
{
    public readonly int Unread = unread;
    public readonly long Chat = chat;
    public readonly string Preview = preview;
}

[Serializable, NetSerializable]
public sealed class TwinkerBadgeMessage(int unread) : BoundUserInterfaceMessage
{
    public readonly int Unread = unread;
}
