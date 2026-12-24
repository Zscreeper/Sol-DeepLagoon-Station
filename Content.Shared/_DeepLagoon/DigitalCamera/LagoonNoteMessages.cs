using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

public static class LagoonNoteLimits
{
    public const int MaxNotesPerDevice = 16;
    public const int MaxTotalNotes = 2048;
    public const int MaxTitleChars = 64;
    public const int MaxBodyChars = 4096;
    public const int MaxTitleBase64 = (MaxTitleChars * 4 + 2) / 3 * 4;
    public const int MaxBodyBase64 = MaxBodyChars * 4; // At most three UTF-8 bytes per UTF-16 code unit.

    public static bool IsValidTitle(string? title)
        => !string.IsNullOrWhiteSpace(title) && DigitalCameraLimits.IsValidTitle(title);

    public static bool IsValidBody(string? body)
    {
        if (body == null || body.Length > MaxBodyChars)
            return false;

        for (var index = 0; index < body.Length; index++)
        {
            var c = body[index];
            if (c < ' ' && c is not ('\t' or '\n' or '\r') || c is >= '\u007f' and <= '\u009f')
                return false;
            if (c is >= '\ud800' and <= '\udbff')
            {
                if (++index == body.Length || body[index] is < '\udc00' or > '\udfff')
                    return false;
            }
            else if (c is >= '\udc00' and <= '\udfff')
                return false;
        }

        return true;
    }
}

[Serializable, NetSerializable]
public enum LagoonNoteAction : byte
{
    List,
    Read,
    Create,
    Save,
    Delete,
}

[Serializable, NetSerializable]
public enum LagoonNoteResult : byte
{
    Success,
    Invalid,
    NotFound,
    Full,
}

[Serializable, NetSerializable]
public sealed class LagoonNoteInfo(int id, string title)
{
    public readonly int Id = id;
    public readonly string Title = title;
}

[Serializable, NetSerializable]
public sealed class LagoonNoteCommandMessage(
    LagoonNoteAction action, int requestId, int id = 0, string title = "", string body = "")
    : BoundUserInterfaceMessage
{
    public readonly LagoonNoteAction Action = action;
    public readonly int RequestId = requestId;
    public readonly int Id = id;
    public readonly string Title = title;
    public readonly string Body = body;
}

// Only List carries a catalog and only Read carries a note body.
[Serializable, NetSerializable]
public sealed class LagoonNoteReplyMessage(
    int requestId, LagoonNoteResult result, int id = 0, string title = "", string body = "", LagoonNoteInfo[]? catalog = null)
    : BoundUserInterfaceMessage
{
    public readonly int RequestId = requestId;
    public readonly LagoonNoteResult Result = result;
    public readonly int Id = id;
    public readonly string Title = title;
    public readonly string Body = body;
    public readonly LagoonNoteInfo[]? Catalog = catalog;
}
