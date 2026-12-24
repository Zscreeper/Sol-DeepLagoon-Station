using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[Serializable, NetSerializable]
public enum LagoonBrowserAction : byte
{
    Open,
    Page,
    Add,
    Remove,
    Sync,
    Close,
    TradeActivity,
    NetworkEnable,
    NetworkDisable,
    NetworkCheck,
}

// ID order is shared with the bundled browser document.
[Serializable, NetSerializable]
public enum LagoonBrowserPage : byte
{
    Search = 0,
    Help = 1,
    Computer = 2,
    Laptop = 3,
    Camera = 4,
    Tripod = 5,
    Gallery = 6,
    Broadcast = 7,
    Notes = 8,
    Calculator = 9,
    System = 10,
    Browser = 11,
    Twinker = 12,
    DeepTube = 13,
    Breddit = 14,
    DLChat = 15,
    News = 16,
    DeepTrade = 17,
    Arcade = 18,
    GuestSites = 19,
    Network = 20,
    Equipment = 21,
    Workshop = 22,
}

[Serializable, NetSerializable]
public readonly struct LagoonBrowserCommand(LagoonBrowserAction action, LagoonBrowserPage page = LagoonBrowserPage.Search)
{
    public readonly LagoonBrowserAction Action = action;
    public readonly LagoonBrowserPage Page = page;

    public bool IsNetworkControl => Action is LagoonBrowserAction.NetworkEnable or LagoonBrowserAction.NetworkDisable or LagoonBrowserAction.NetworkCheck;

    public bool IsValid => Action switch
    {
        LagoonBrowserAction.Open or LagoonBrowserAction.Sync or LagoonBrowserAction.Close
            or LagoonBrowserAction.TradeActivity or LagoonBrowserAction.NetworkEnable
            or LagoonBrowserAction.NetworkDisable or LagoonBrowserAction.NetworkCheck => Page == LagoonBrowserPage.Search,
        LagoonBrowserAction.Page or LagoonBrowserAction.Add or LagoonBrowserAction.Remove =>
            Page is >= LagoonBrowserPage.Search and <= LagoonBrowserPage.Workshop,
        _ => false,
    };
}

[Serializable, NetSerializable]
public sealed class LagoonBrowserCommandMessage(LagoonBrowserCommand command) : BoundUserInterfaceMessage
{
    public readonly LagoonBrowserCommand Command = command;
}

[Serializable, NetSerializable]
public sealed class LagoonBrowserBookmarksMessage(LagoonBrowserPage[] pages, string[]? guestSlugs = null) : BoundUserInterfaceMessage
{
    public readonly LagoonBrowserPage[] Pages = pages;
    public readonly string[] GuestSlugs = guestSlugs ?? [];
}

// Only report the active operator's effective state and whether a control was acknowledged.
[Serializable, NetSerializable]
public sealed class LagoonNetworkStatusMessage(bool connected, bool enabled, bool confirmed = false) : BoundUserInterfaceMessage
{
    public readonly bool Connected = connected;
    public readonly bool Enabled = enabled;
    public readonly bool Confirmed = confirmed;
}

public static class LagoonAdminBrowser
{
    public const string Command = "lagoonbrowser";
}

[Serializable, NetSerializable]
public sealed class LagoonAdminBrowserMessage(LagoonBrowserCommand command) : EuiMessageBase
{
    public readonly LagoonBrowserCommand Command = command;
}
