using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

public static class DigitalCameraLimits
{
    public const int MaxVideoBytes = 8 * 1024 * 1024;
    public const int MaxPhotoBytes = 512 * 1024;
    public const int MaxEditorBytes = 5 * 1024 * 1024;
    public const int MaxEditorDimension = 1024;
    public const int MaxDurationMs = 60_000;

    // The browser counts Unicode scalar values, not UTF-16 code units.
    public static bool IsValidTitle(string text)
    {
        if (text.Length > 128)
            return false;

        var length = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (++length > 64 || c < ' ' || c is >= '\u007f' and <= '\u009f' or '\u2028' or '\u2029')
                return false;
            if (c is >= '\ud800' and <= '\udbff')
            {
                if (++index == text.Length || text[index] is < '\udc00' or > '\udfff')
                    return false;
            }
            else if (c is >= '\udc00' and <= '\udfff')
                return false;
        }

        return true;
    }
}

[Serializable, NetSerializable]
public enum DigitalCameraUiKey : byte
{
    Key,
    Tripod,
}

[Serializable, NetSerializable]
public enum CameraAction : byte
{
    Photo, Record, Stop, Cancel, View, Delete, Copy, Refresh, Edit, Title, Unlink, OpenEditor, EditorLayer, CloseEditor, RenameFile,
}

/// <summary>Device-local catalog entry. No content bytes enter the replicated UI state.</summary>
[Serializable, NetSerializable]
public sealed class CameraFileInfo(int id, bool video, int size, int durationMs, bool artworkSize = false, string title = "")
{
    public readonly int Id = id;
    public readonly bool Video = video;
    public readonly int Size = size;
    public readonly int DurationMs = durationMs;
    public readonly bool ArtworkSize = artworkSize;
    public readonly string Title = title;
}

[Serializable, NetSerializable]
public enum LagoonRoomMediaKind : byte
{
    None,
    Frame,
    Television,
}

[Serializable, NetSerializable]
public sealed class DigitalCameraState(
    bool computer, bool online, int battery, int used, int capacity, bool paired, int pairedUsed,
    CameraFileInfo[] files, CameraFileInfo[] source, int captureId, bool recording, bool uploading,
    bool streamLinked = false, bool streamMounted = false, bool streamReady = false, string streamTitle = "",
    bool laptop = false, bool openImport = false, bool networkConnected = false, string streamIssue = "", int scannedArtwork = 0, bool canRecord = true, LagoonRoomMediaKind roomMedia = LagoonRoomMediaKind.None, bool networkEnabled = true,
    int captureDurationMs = 0)
    : BoundUserInterfaceState
{
    public readonly bool Computer = computer;
    public readonly LagoonRoomMediaKind RoomMedia = roomMedia;
    public readonly bool CanRecord = canRecord;
    public readonly bool Laptop = laptop;
    public readonly bool OpenImport = openImport;
    public readonly int ScannedArtwork = scannedArtwork;
    // The local media transport and the in-game internet are independent.
    public readonly bool Online = online;
    public readonly bool NetworkConnected = networkConnected;
    public readonly bool NetworkEnabled = networkEnabled;
    public readonly int Battery = battery;
    public readonly int Used = used;
    public readonly int Capacity = capacity;
    public readonly bool Paired = paired;
    public readonly int PairedUsed = pairedUsed;
    public readonly CameraFileInfo[] Files = files;
    public readonly CameraFileInfo[] Source = source;
    public readonly int CaptureId = captureId;
    public readonly int CaptureDurationMs = captureDurationMs;
    public readonly bool Recording = recording;
    public readonly bool Uploading = uploading;
    public readonly bool StreamLinked = streamLinked;
    public readonly bool StreamMounted = streamMounted;
    public readonly bool StreamReady = streamReady;
    public readonly string StreamIssue = streamIssue;
    public readonly string StreamTitle = streamTitle;
}

// Address this to the operator only. A replicated UI state would expose the
// catalogs to every client with this device in their potentially visible set.
[Serializable, NetSerializable]
public sealed class CameraStateMessage(DigitalCameraState state) : BoundUserInterfaceMessage
{
    public readonly DigitalCameraState State = state;
}

[Serializable, NetSerializable]
public sealed class CameraCommandMessage(CameraAction action, int id = 0, string? title = null,
    CameraClientFailure failure = CameraClientFailure.Unspecified) : BoundUserInterfaceMessage
{
    public readonly CameraClientFailure Failure = failure;
    public readonly CameraAction Action = action;
    public readonly int Id = id;
    public readonly string? Title = title;
}

[Serializable, NetSerializable]
public sealed class CameraBatteryMessage(int battery) : BoundUserInterfaceMessage
{
    public readonly int Battery = battery;
}

[Serializable, NetSerializable]
public sealed class CameraNoticeMessage(string text) : BoundUserInterfaceMessage
{
    public readonly string Text = text;
}

[Serializable, NetSerializable]
public sealed class CameraDownloadMessage(int id, int transferId, bool video, int size) : BoundUserInterfaceMessage
{
    public readonly int Id = id;
    public readonly int TransferId = transferId;
    public readonly bool Video = video;
    public readonly int Size = size;
}
