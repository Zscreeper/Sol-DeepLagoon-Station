using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.GameTicking;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class CameraMediaSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly ITransferManager _transfer = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ITaskManager _tasks = default!;

    private const int MaxUploads = 8;
    private const int MaxDownloads = 8;
    private const int MaxValidators = 2;
    private static readonly TimeSpan BlockInterval = TimeSpan.FromMilliseconds(125);
    private readonly Dictionary<INetChannel, UploadState> _uploads = new();
    private readonly Dictionary<INetChannel, DownloadState> _downloads = new();
    private readonly Dictionary<INetChannel, int> _reading = new();
    private readonly HashSet<INetChannel> _sending = new();
    private readonly DeepTubeBudget _tubeBudget = new();
    // Independent credit keeps pages from consuming the live video budget.
    internal const int GuestMbps = 16;
    private readonly DeepTubeBudget _guestBudget = new();
    private int _tubeDownloads;
    private bool _httpAtStartup;
    private int _validating;

    // The engine selects the transport for a session at login. Enabling the CVar
    // on a running server must not turn cameras on for existing UDP sessions.
    public bool Enabled => _httpAtStartup && _config.GetCVar(CVars.TransferHttp);

    public override void Initialize()
    {
        base.Initialize();
        _httpAtStartup = _config.GetCVar(CVars.TransferHttp);
        _config.OnValueChanged(CVars.TransferHttp, OnTransferHttpChanged);
        _transfer.RegisterTransferMessage(CameraMediaProtocol.UploadKey, OnUploadStream, NetMessageAccept.Server);
        _transfer.RegisterTransferMessage(CameraMediaProtocol.DownloadKey);
        SubscribeNetworkEvent<CameraMediaUploadBegin>(OnUploadBegin);
        SubscribeNetworkEvent<CameraMediaDownloadPull>(OnDownloadPull);
        SubscribeNetworkEvent<CameraMediaEnd>(OnEnd);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Clear());
    }

    public override void Shutdown()
    {
        _config.UnsubValueChanged(CVars.TransferHttp, OnTransferHttpChanged);
        Clear();
        base.Shutdown();
    }

    private void OnTransferHttpChanged(bool enabled)
    {
        // Re-enabling requires a restart because clients may have joined on UDP.
        _httpAtStartup &= enabled;
    }

    internal bool ExpectUpload(EntityUid actor, int id, bool video, int durationMs, Action<byte[]?> complete,
        bool artworkSize = false, bool reserveArtworkMetadata = false, bool editedSize = false, VideoSaveTrace? trace = null)
    {
        trace?.BeginUpload(durationMs);
        bool Reject(string reason)
        {
            trace?.Fail(reason);
            return false;
        }

        if (!Enabled)
            return Reject("transport_disabled");
        if (id <= 0 || video && (durationMs <= 0 || durationMs > DigitalCameraLimits.MaxDurationMs))
            return Reject("invalid_capture");
        if (_uploads.Count >= MaxUploads)
            return Reject("upload_limit");
        if (!_players.TryGetSessionByEntity(actor, out var session) || !session.Channel.IsConnected)
            return Reject("disconnected");

        return _uploads.TryAdd(session.Channel, new UploadState(actor, session, id, _timing.RealTime, video,
            durationMs, complete, artworkSize, reserveArtworkMetadata) { EditedSize = editedSize, Trace = trace })
            || Reject("upload_busy");
    }

    internal bool ExpectDriveUpload(EntityUid actor, int id, Action<byte[]?> complete, Func<bool> permitted)
    {
        if (!Enabled || id <= 0 || _uploads.Count >= MaxUploads ||
            !_players.TryGetSessionByEntity(actor, out var session) || !session.Channel.IsConnected)
            return false;
        return _uploads.TryAdd(session.Channel, new UploadState(actor, session, id, _timing.RealTime, true, 0,
            complete, false, false) { SiteAccess = permitted });
    }

    internal bool OfferDrive(ICommonSession session, int id, byte[] bytes, Func<bool> permitted)
    {
        if (!CanOfferSitePhoto(session) || id <= 0 || !CameraMediaLimits.IsValidLength(true, bytes.Length) ||
            !session.Channel.IsConnected || !permitted())
            return false;
        return _downloads.TryAdd(session.Channel, new DownloadState(EntityUid.Invalid, session, id, _timing.RealTime, bytes)
        {
            Guest = true,
            SiteAccess = permitted,
        });
    }

    public bool OfferDownload(EntityUid actor, int id, byte[] data)
    {
        if (!Enabled || id <= 0 || !CameraMediaLimits.IsValidLength(true, data.Length) ||
            _downloads.Count - _tubeDownloads >= MaxDownloads || !_players.TryGetSessionByEntity(actor, out var session) ||
            !session.Channel.IsConnected)
            return false;

        return _downloads.TryAdd(session.Channel, new DownloadState(actor, session, id, _timing.RealTime, data));
    }

    // The moderation EUI can have no attached body. Bind the read to the
    // original channel and to a live, server-owned permission check instead.
    internal bool OfferSitePhoto(ICommonSession session, int id, byte[] data, Func<bool> permitted)
    {
        if (!Enabled || id <= 0 || !CameraMediaLimits.IsValidLength(false, data.Length) ||
            _downloads.Count - _tubeDownloads >= MaxDownloads || !session.Channel.IsConnected || !permitted())
            return false;

        return _downloads.TryAdd(session.Channel, new DownloadState(EntityUid.Invalid, session, id,
            _timing.RealTime, data) { SiteAccess = permitted });
    }

    internal bool OfferGuestDocument(ICommonSession session, int id, byte[] data, Func<bool> permitted)
    {
        if (id <= 0 || data.Length is <= 0 or > LagoonSiteProtocol.GuestDocumentBytes ||
            !CanOfferSitePhoto(session) || !session.Channel.IsConnected || !permitted())
            return false;
        return _downloads.TryAdd(session.Channel, new DownloadState(EntityUid.Invalid, session, id,
            _timing.RealTime, data) { SiteAccess = permitted, Guest = true });
    }

    internal bool CanOfferSitePhoto(ICommonSession session) =>
        Enabled && _downloads.Count - _tubeDownloads < MaxDownloads && !_downloads.ContainsKey(session.Channel);

    internal bool CanOfferTube(ICommonSession session) =>
        Enabled && _tubeDownloads < DeepTubeBudget.Viewers && !_downloads.ContainsKey(session.Channel) &&
        _config.GetCVar(DeepTubeCVars.MediaMbps) > 0;

    internal bool OfferTube(ICommonSession session, int id, byte[] bytes, bool video, Func<bool> permitted,
        Action<bool>? complete)
    {
        if (id <= 0 || !CanOfferTube(session) || !CameraMediaLimits.IsValidLength(video, bytes.Length) ||
            !session.Channel.IsConnected || !permitted())
            return false;
        var state = new DownloadState(EntityUid.Invalid, session, id, _timing.RealTime, bytes)
        {
            Tube = true,
            SiteAccess = permitted,
            TubeComplete = complete,
        };
        if (!_downloads.TryAdd(session.Channel, state))
            return false;
        _tubeDownloads++;
        return true;
    }

    public void Cancel(EntityUid actor, int id)
    {
        foreach (var upload in _uploads.Values)
        {
            if (upload.Actor != actor || upload.Id != id)
                continue;
            EndUpload(upload, null, notify: false);
            break;
        }

        foreach (var download in _downloads.Values)
        {
            if (download.Actor != actor || download.Id != id)
                continue;
            EndDownload(download, false);
            break;
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.RealTime;
        foreach (var upload in _uploads.Values.ToArray())
        {
            if (TransferFailure(upload, now) is { } reason)
            {
                upload.Trace?.Fail(reason);
                EndUpload(upload, null);
            }
            else if (upload.CreditAt is {} creditAt && now >= creditAt)
            {
                upload.CreditAt = null;
                SendCredit(upload);
            }
            else if (upload.ReadyToValidate && _validating < MaxValidators)
                Validate(upload);
        }

        if (_downloads.Count == 0)
            return;
        var pending = _downloads.Values.ToArray();
        var catchingUp = _timing.TickRemainder >= _timing.TickPeriod;
        var guestStart = _guestBudget.Begin(now, GuestMbps, pending.Length, catchingUp);
        var start = _tubeDownloads > 0
            ? _tubeBudget.Begin(now, _config.GetCVar(DeepTubeCVars.MediaMbps), pending.Length, catchingUp)
            : guestStart;
        for (var i = 0; i < pending.Length; i++)
        {
            var index = (start + i) % pending.Length;
            var download = pending[index];
            if (!Valid(download, now))
                EndDownload(download, false);
            else if (!_sending.Contains(download.Session.Channel) && download.Requested && now >= download.SendAt &&
                     (!download.Guest || _guestBudget.TrySpend(
                         CameraMediaProtocol.BlockLength(download.Data.Length, download.Offset), index)) &&
                     (!download.Tube || _tubeBudget.TrySpend(
                         CameraMediaProtocol.BlockLength(download.Data.Length, download.Offset), index)))
                SendBlock(download);
        }
    }

    private void OnUploadBegin(CameraMediaUploadBegin ev, EntitySessionEventArgs args)
    {
        if (!_uploads.TryGetValue(args.SenderSession.Channel, out var upload) || upload.Id != ev.Id)
        {
            SendEnd(args.SenderSession.Channel, ev.Id, upload: true, success: false);
            return;
        }
        if (upload.Data != null)
            return;

        var largeTransfer = upload.Video || upload.EditedSize;
        var failure = TransferFailure(upload, _timing.RealTime);
        if (failure != null || largeTransfer != ev.Video ||
            !CameraMediaLimits.IsValidLength(largeTransfer, ev.Size) ||
            upload.EditedSize && ev.Size > DigitalCameraLimits.MaxEditorBytes)
        {
            upload.Trace?.Fail(failure ?? (largeTransfer != ev.Video ? "type_mismatch" : "invalid_size"),
                $"declared_bytes={ev.Size}");
            EndUpload(upload, null);
            return;
        }

        upload.Data = new byte[ev.Size];
        upload.Trace?.Received(0, ev.Size);
        SendCredit(upload);
    }

    private void SendCredit(UploadState upload)
    {
        upload.AwaitingBlock = true;
        upload.LastActivity = _timing.RealTime;
        RaiseNetworkEvent(new CameraMediaUploadCredit(upload.Id, upload.Offset), upload.Session.Channel);
    }

    private async void OnUploadStream(TransferReceivedEvent ev)
    {
        using var stream = ev.DataStream;
        var streams = _reading.GetValueOrDefault(ev.Channel);
        // One already-cancelled block may still be closing while a new upload begins.
        if (streams >= 2)
        {
            if (_uploads.TryGetValue(ev.Channel, out var active))
                active.Trace?.Fail("stream_limit");
            ev.Channel.Disconnect("Invalid camera transfer stream.");
            return;
        }
        _reading[ev.Channel] = streams + 1;

        // Capture the grant before waiting to prevent a stale stream claiming a later grant.
        _uploads.TryGetValue(ev.Channel, out var upload);
        var granted = Enabled && upload?.AwaitingBlock == true;

        CameraMediaBlock? result = null;
        var overflow = false;
        string? readError = null;
        try
        {
            result = await CameraMediaProtocol.ReadBlock(stream);
        }
        catch (InvalidDataException)
        {
            overflow = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            readError = ex.GetType().Name;
        }
        finally
        {
            _tasks.RunOnMainThread(() =>
            {
                var remaining = _reading[ev.Channel] - 1;
                if (remaining == 0)
                    _reading.Remove(ev.Channel);
                else
                    _reading[ev.Channel] = remaining;
                if (overflow)
                {
                    upload?.Trace?.Fail("oversized_block");
                    ev.Channel.Disconnect("Oversized camera transfer stream.");
                    return;
                }

                if (!granted || upload?.Data == null || !upload.AwaitingBlock || !_uploads.TryGetValue(ev.Channel, out var current) ||
                    current != upload)
                    return;
                OnUploadBlock(upload, result, readError);
            });
        }
    }

    private void OnUploadBlock(UploadState upload, CameraMediaBlock? result, string? readError)
    {
        // The previous capture can finish on the wire after the player has cancelled it.
        if (result is {} stale && stale.Id != upload.Id)
            return;

        upload.AwaitingBlock = false;
        var failure = TransferFailure(upload, _timing.RealTime);
        if (upload.Data == null || result is not {} block || failure != null ||
            block.Offset != upload.Offset ||
            block.Data.Length != CameraMediaProtocol.BlockLength(upload.Data.Length, upload.Offset))
        {
            upload.Trace?.Fail(failure ?? (readError != null ? "block_read_failed" :
                result == null ? "empty_block" : result.Value.Offset != upload.Offset ? "wrong_offset" : "wrong_length"),
                $"block_offset={result?.Offset} block_bytes={result?.Data.Length} exception={readError ?? "none"}");
            EndUpload(upload, null);
            return;
        }

        block.Data.CopyTo(upload.Data.AsMemory(upload.Offset));
        upload.Offset += block.Data.Length;
        upload.Trace?.Received(upload.Offset, upload.Data.Length);
        upload.LastActivity = _timing.RealTime;
        if (upload.Offset < upload.Data.Length)
            upload.CreditAt = upload.LastActivity + BlockInterval;
        else
            upload.ReadyToValidate = true;
    }

    private async void Validate(UploadState upload)
    {
        if (upload.Data is not {} data)
            return;

        upload.ReadyToValidate = false;
        if (upload.SiteAccess != null)
        {
            EndUpload(upload, data);
            return;
        }
        _validating++;
        byte[]? clean = null;
        string? validationError = null;
        try
        {
            clean = await Task.Run(() =>
                CameraMediaValidation.TryValidate(upload.Video, upload.DurationMs, data, out var result, upload.ArtworkSize, upload.ReserveArtworkMetadata, upload.EditedSize) ? result : null);
        }
        catch (Exception ex)
        {
            validationError = ex.GetType().Name;
            if (upload.Trace == null)
                Log.Error($"Camera media validation failed: {ex}");
        }
        finally
        {
            _tasks.RunOnMainThread(() =>
            {
                _validating--;
                if (_uploads.TryGetValue(upload.Session.Channel, out var current) && current == upload)
                {
                    var failure = TransferFailure(upload, _timing.RealTime);
                    if (failure != null || clean == null)
                        upload.Trace?.Fail(failure ?? (validationError == null ? "invalid_webm" : "validation_exception"),
                            validationError == null ? null : $"exception={validationError}");
                    EndUpload(upload, failure == null ? clean : null);
                }
            });
        }
    }

    private void OnDownloadPull(CameraMediaDownloadPull ev, EntitySessionEventArgs args)
    {
        if (!_downloads.TryGetValue(args.SenderSession.Channel, out var download) || download.Id != ev.Id)
        {
            SendEnd(args.SenderSession.Channel, ev.Id, upload: false, success: false);
            return;
        }

        if (!Valid(download, _timing.RealTime) || ev.Offset != download.Offset ||
            CameraMediaProtocol.BlockLength(download.Data.Length, ev.Offset) == 0)
        {
            EndDownload(download, false);
            return;
        }

        download.Requested = true;
        download.LastActivity = _timing.RealTime;
    }

    private async void SendBlock(DownloadState download)
    {
        var length = CameraMediaProtocol.BlockLength(download.Data.Length, download.Offset);
        if (length == 0)
        {
            EndDownload(download, false);
            return;
        }

        download.Requested = false;
        _sending.Add(download.Session.Channel);
        var offset = download.Offset;
        download.Offset += length;
        download.SendAt = _timing.RealTime + BlockInterval;
        var success = false;
        try
        {
            await using (var stream = _transfer.StartTransfer(download.Session.Channel, CameraMediaProtocol.DownloadKey))
            {
                using var timeout = new CancellationTokenSource(CameraMediaProtocol.IdleTimeout);
                await CameraMediaProtocol.WriteBlock(stream, download.Id, offset, download.Data.AsMemory(offset, length), timeout.Token);
            }
            success = true;
        }
        catch (Exception)
        {
            // A failed send must release the download offer.
        }
        finally
        {
            _tasks.RunOnMainThread(() =>
            {
                _sending.Remove(download.Session.Channel);
                if (!_downloads.TryGetValue(download.Session.Channel, out var current) || current != download)
                    return;
                if (!success || download.Offset == download.Data.Length)
                    EndDownload(download, success);
            });
        }
    }

    private void OnEnd(CameraMediaEnd ev, EntitySessionEventArgs args)
    {
        if (ev.Success)
            return;

        var channel = args.SenderSession.Channel;
        if (ev.Upload && _uploads.TryGetValue(channel, out var upload) && upload.Id == ev.Id)
        {
            upload.Trace?.ClientFailed(ev.Failure);
            EndUpload(upload, null);
        }
        else if (!ev.Upload && _downloads.TryGetValue(channel, out var download) && download.Id == ev.Id)
            EndDownload(download, false);
    }

    private bool Valid(TransferState state, TimeSpan now) => TransferFailure(state, now) == null;

    private string? TransferFailure(TransferState state, TimeSpan now)
    {
        if (!Enabled)
            return "transport_disabled";
        if (!state.Session.Channel.IsConnected)
            return "disconnected";
        if (now - state.LastActivity >= CameraMediaProtocol.IdleTimeout)
            return "idle_timeout";
        if (now - state.Created >= CameraMediaProtocol.TotalTimeout)
            return "total_timeout";
        if (state.SiteAccess is { } permitted)
            return permitted() ? null : "access_lost";
        return _players.TryGetSessionByEntity(state.Actor, out var session) && ReferenceEquals(session, state.Session)
            ? null : "session_changed";
    }

    private void EndUpload(UploadState state, byte[]? data, bool notify = true)
    {
        if (_uploads.GetValueOrDefault(state.Session.Channel) != state)
            return;
        _uploads.Remove(state.Session.Channel);
        if (data == null)
            state.Trace?.Fail(notify ? "upload_failed" : "upload_cancelled");
        else
            state.Trace?.Validated();
        if (notify)
            state.Complete(data);
        SendEnd(state.Session.Channel, state.Id, upload: true, success: data != null);
    }

    private void EndDownload(DownloadState state, bool success)
    {
        if (_downloads.GetValueOrDefault(state.Session.Channel) != state)
            return;
        _downloads.Remove(state.Session.Channel);
        if (state.Tube)
        {
            _tubeDownloads--;
            state.TubeComplete?.Invoke(success);
        }
        SendEnd(state.Session.Channel, state.Id, upload: false, success);
    }

    private void SendEnd(INetChannel channel, int id, bool upload, bool success)
    {
        if (channel.IsConnected)
            RaiseNetworkEvent(new CameraMediaEnd(id, upload, success), channel);
    }

    private void Clear()
    {
        foreach (var upload in _uploads.Values.ToArray())
            EndUpload(upload, null, notify: false);
        foreach (var download in _downloads.Values.ToArray())
            EndDownload(download, false);
    }

    private abstract class TransferState(EntityUid actor, ICommonSession session, int id, TimeSpan now)
    {
        public readonly EntityUid Actor = actor;
        public readonly ICommonSession Session = session;
        public readonly int Id = id;
        public readonly TimeSpan Created = now;
        public TimeSpan LastActivity = now;
        public int Offset;
        public Func<bool>? SiteAccess;
    }

    private sealed class UploadState(EntityUid actor, ICommonSession session, int id, TimeSpan now,
        bool video, int durationMs, Action<byte[]?> complete, bool artworkSize, bool reserveArtworkMetadata) : TransferState(actor, session, id, now)
    {
        public readonly bool Video = video;
        public readonly bool ArtworkSize = artworkSize;
        public readonly bool ReserveArtworkMetadata = reserveArtworkMetadata;
        public readonly int DurationMs = durationMs;
        public readonly Action<byte[]?> Complete = complete;
        public VideoSaveTrace? Trace;
        public byte[]? Data;
        public bool AwaitingBlock;
        public bool ReadyToValidate;
        public bool EditedSize;
        public TimeSpan? CreditAt;
    }

    private sealed class DownloadState(EntityUid actor, ICommonSession session, int id, TimeSpan now,
        byte[] data) : TransferState(actor, session, id, now)
    {
        public readonly byte[] Data = data;
        public bool Tube;
        public bool Guest;
        public Action<bool>? TubeComplete;
        public bool Requested;
        public TimeSpan SendAt = now;
    }
}
