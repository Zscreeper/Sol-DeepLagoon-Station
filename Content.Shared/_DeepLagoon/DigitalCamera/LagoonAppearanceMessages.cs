using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

public enum LagoonAppearanceAction : byte { Open, Save, Import, Image, Delete }

// No account, character, tier or storage key ever comes from the WebView.
[Serializable, NetSerializable]
public sealed class LagoonAppearanceCommand(
    int request, LagoonAppearanceAction action, int slot = 0, int background = 0, int accent = 0,
    int windows = 0, int icons = 0, bool motion = false, bool shuffle = false, int file = 0, int version = 0)
    : BoundUserInterfaceMessage
{
    public const int CustomBackground = 4;
    public const int LastBackground = 24;
    public static int AccentCount(int tier) => tier switch { <= 0 => 2, 1 => 10, 2 => 20, _ => 24 };

    public readonly int Request = request;
    public readonly LagoonAppearanceAction Action = action;
    public readonly int Slot = slot;
    public readonly int Background = background;
    public readonly int Accent = accent;
    public readonly int Windows = windows;
    public readonly int Icons = icons;
    public readonly bool Motion = motion;
    public readonly bool Shuffle = shuffle;
    public readonly int File = file;
    public readonly int Version = version;

    public bool Valid(int tier) =>
        Request > 0 && Slot >= 0 && Slot < (tier >= 4 ? 5 : 1) && Version >= 0 &&
        Background is >= 0 and <= LastBackground && (tier > 0 || Background <= 1) &&
        Accent >= 0 && Accent < AccentCount(tier) &&
        Windows is >= 0 and <= 2 && Icons is >= 0 and <= 2 && File >= -1 &&
        (tier >= 2 || Background != CustomBackground && File == 0) &&
        (tier >= 3 || Windows == 0 && Icons == 0) &&
        (tier >= 4 || !Motion && !Shuffle) &&
        Action switch
        {
            LagoonAppearanceAction.Open => true,
            LagoonAppearanceAction.Save => File == 0 || Background == CustomBackground,
            LagoonAppearanceAction.Import or LagoonAppearanceAction.Image => tier >= 2,
            LagoonAppearanceAction.Delete => File == 0,
            _ => false,
        };
}

[Serializable, NetSerializable]
public sealed class LagoonAppearanceReply(int request, string json, int transfer = 0, int size = 0)
    : BoundUserInterfaceMessage
{
    public readonly int Request = request;
    public readonly string Json = json;
    public readonly int Transfer = transfer;
    public readonly int Size = size;
}
