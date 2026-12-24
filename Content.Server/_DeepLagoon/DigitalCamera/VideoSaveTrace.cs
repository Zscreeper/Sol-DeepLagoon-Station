using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.DigitalCamera;

/// <summary>One terminal diagnostic per video. Never retains the media or logs client text.</summary>
internal sealed class VideoSaveTrace(IGameTiming timing, Action<string> write, int operation,
    string player, EntityUid actor, EntityUid camera, EntityUid? tripod = null)
{
    private readonly TimeSpan _started = timing.RealTime;
    private TimeSpan? _uploadStarted;
    private TimeSpan? _lastBlock;
    private bool _finished;
    private int _durationMs;
    private int _received;
    private int _expected;
    private string _stage = "recording";

    public void BeginUpload(int durationMs)
    {
        _durationMs = durationMs;
        _uploadStarted = timing.RealTime;
        _stage = "awaiting_payload";
    }

    public void Received(int offset, int total)
    {
        _received = offset;
        _expected = total;
        _lastBlock = timing.RealTime;
        _stage = offset == total ? "validation" : "transfer";
    }

    public void Validated() => _stage = "gallery";

    public void ClientFailed(CameraClientFailure failure)
    {
        if (!Enum.IsDefined(failure))
            failure = CameraClientFailure.Unspecified;
        Fail(failure.ToString(), client: true);
    }

    public void Fail(string reason, string? detail = null, bool client = false)
    {
        if (_finished)
            return;

        _finished = true;
        var now = timing.RealTime;
        long Elapsed(TimeSpan? since) => since == null ? 0 : (long) (now - since.Value).TotalMilliseconds;
        write($"Camera video save failed: player={player} actor={actor} camera={camera} tripod={tripod?.ToString() ?? "none"} " +
              $"operation={operation} stage={_stage} source={(client ? "client" : "server")} reason={reason} " +
              $"duration_ms={_durationMs} elapsed_ms={Elapsed(_started)} upload_ms={Elapsed(_uploadStarted)} " +
              $"idle_ms={Elapsed(_lastBlock ?? _uploadStarted)} received_bytes={_received} expected_bytes={_expected}" +
              (detail == null ? "" : $" {detail}"));
    }
}
