using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

public static class CameraMediaProtocol
{
    public const string UploadKey = "dl.digital_camera.upload";
    public const string DownloadKey = "dl.digital_camera.download";
    public const int BlockBytes = 64 * 1024;
    public const int HeaderBytes = 2 * sizeof(int);
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan TotalTimeout = TimeSpan.FromMinutes(3);

    public static int BlockLength(int total, int offset)
    {
        return offset < 0 || offset >= total || offset % BlockBytes != 0
            ? 0
            : Math.Min(BlockBytes, total - offset);
    }

    public static async Task WriteBlock(Stream stream, int id, int offset, ReadOnlyMemory<byte> data, CancellationToken cancel)
    {
        var header = new byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, id);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(sizeof(int)), offset);
        await stream.WriteAsync(header, cancel);
        await stream.WriteAsync(data, cancel);
    }

    public static async Task<CameraMediaBlock?> ReadBlock(Stream stream)
    {
        // The extra byte detects oversized messages without following sender-supplied lengths.
        var bytes = new byte[HeaderBytes + BlockBytes + 1];
        var length = 0;
        while (length < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(length));
            if (read == 0)
                break;
            length += read;
        }

        if (length == bytes.Length)
            throw new InvalidDataException("Camera transfer exceeded the block size.");
        if (length <= HeaderBytes)
            return null;

        var id = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        var offset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sizeof(int)));
        return new CameraMediaBlock(id, offset, bytes.AsMemory(HeaderBytes, length - HeaderBytes));
    }
}

public readonly record struct CameraMediaBlock(int Id, int Offset, ReadOnlyMemory<byte> Data);

[Serializable, NetSerializable]
public sealed class CameraMediaUploadBegin(int id, bool video, int size) : EntityEventArgs
{
    public readonly int Id = id;
    public readonly bool Video = video;
    public readonly int Size = size;
}

[Serializable, NetSerializable]
public sealed class CameraMediaUploadCredit(int id, int offset) : EntityEventArgs
{
    public readonly int Id = id;
    public readonly int Offset = offset;
}

[Serializable, NetSerializable]
public sealed class CameraMediaDownloadPull(int id, int offset) : EntityEventArgs
{
    public readonly int Id = id;
    public readonly int Offset = offset;
}

// Diagnostics only. A peer can report a reason for its own cancelled operation.
[Serializable, NetSerializable]
public enum CameraClientFailure : byte
{
    Unspecified,
    ViewLost,
    StateMismatch,
    Encoder,
    NoFrame,
    UnsupportedCodec,
    VideoTooLarge,
    EncoderOverloaded,
    BridgeTransfer,
    MissingPayload,
    UploadUnavailable,
    InvalidCredit,
    WriteFailed,
    WriteTimeout,
    IdleTimeout,
    TotalTimeout,
}

[Serializable, NetSerializable]
public sealed class CameraMediaEnd(int id, bool upload, bool success,
    CameraClientFailure failure = CameraClientFailure.Unspecified) : EntityEventArgs
{
    public readonly int Id = id;
    public readonly bool Upload = upload;
    public readonly bool Success = success;
    public readonly CameraClientFailure Failure = failure;
}
