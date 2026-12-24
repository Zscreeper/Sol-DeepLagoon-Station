using System.Threading;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Asynchronous;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class CameraMediaSystem : EntitySystem
{
    [Dependency] private readonly IClientNetManager _net = default!;
    [Dependency] private readonly ITransferManager _transfer = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ITaskManager _tasks = default!;

    private UploadState? _upload;
    private DownloadState? _download;
    private INetChannel? _sending;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<CameraMediaUploadCredit>(OnUploadCredit);
        SubscribeNetworkEvent<CameraMediaEnd>(OnEnd);
        _net.Disconnect += OnDisconnected;
    }

    public override void Shutdown()
    {
        _net.Disconnect -= OnDisconnected;
        if (_upload is {} upload)
            EndUpload(upload, false);
        if (_download is {} download)
            EndDownload(download, null);
        base.Shutdown();
    }

    public bool Upload(int id, bool video, byte[] data, Action<int> progress, Action<bool> complete)
    {
        if (id <= 0 || !CameraMediaLimits.IsValidLength(video, data.Length) || _upload != null ||
            _net.ServerChannel is not { IsConnected: true } channel || _sending == channel)
            return false;

        _upload = new UploadState(channel, id, data, progress, complete, _timing.RealTime);
        RaiseNetworkEvent(new CameraMediaUploadBegin(id, video, data.Length));
        return true;
    }

    public bool Receive(int id, bool video, int size, Action<int> progress, Action<byte[]?> complete)
    {
        if (id <= 0 || !CameraMediaLimits.IsValidLength(video, size) || _download != null ||
            _net.ServerChannel is not { IsConnected: true } channel)
            return false;

        _download = new DownloadState(channel, id, new byte[size], progress, complete, _timing.RealTime);
        RaiseNetworkEvent(new CameraMediaDownloadPull(id, 0));
        return true;
    }

    public void Cancel(int id)
    {
        if (_upload is {} upload && upload.Id == id)
            CancelUpload(upload);
        if (_download is {} download && download.Id == id)
            CancelDownload(download);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_upload is {} upload && Expired(upload))
            CancelUpload(upload, _timing.RealTime - upload.LastActivity >= CameraMediaProtocol.IdleTimeout
                ? CameraClientFailure.IdleTimeout : CameraClientFailure.TotalTimeout);
        if (_download is {} download && Expired(download))
            CancelDownload(download);
    }

    private bool Expired(TransferState state)
    {
        var now = _timing.RealTime;
        return !state.Channel.IsConnected || now - state.LastActivity >= CameraMediaProtocol.IdleTimeout ||
            now - state.Created >= CameraMediaProtocol.TotalTimeout;
    }

    private void OnUploadCredit(CameraMediaUploadCredit ev)
    {
        if (_upload is not {} upload || upload.Id != ev.Id)
            return;

        var length = CameraMediaProtocol.BlockLength(upload.Data.Length, ev.Offset);
        if (length == 0 || ev.Offset != upload.Offset)
        {
            CancelUpload(upload, CameraClientFailure.InvalidCredit);
            return;
        }

        upload.LastActivity = _timing.RealTime;
        if (upload.Sending)
            upload.HasCredit = true;
        else
            SendBlock(upload, length);
    }

    private async void SendBlock(UploadState upload, int length)
    {
        upload.Sending = true;
        _sending = upload.Channel;
        upload.HasCredit = false;
        var offset = upload.Offset;
        upload.Offset += length;
        var failure = CameraClientFailure.Unspecified;
        try
        {
            await using (var stream = _transfer.StartTransfer(upload.Channel, CameraMediaProtocol.UploadKey))
            {
                using var timeout = new CancellationTokenSource(CameraMediaProtocol.IdleTimeout);
                await CameraMediaProtocol.WriteBlock(stream, upload.Id, offset, upload.Data.AsMemory(offset, length), timeout.Token);
            }
        }
        catch (Exception ex)
        {
            failure = ex is OperationCanceledException ? CameraClientFailure.WriteTimeout : CameraClientFailure.WriteFailed;
        }
        finally
        {
            _tasks.RunOnMainThread(() =>
            {
                if (_sending == upload.Channel)
                    _sending = null;
                if (_upload != upload)
                    return;

                upload.Sending = false;
                if (failure != CameraClientFailure.Unspecified)
                {
                    CancelUpload(upload, failure);
                    return;
                }

                upload.LastActivity = _timing.RealTime;
                // Reserve 100% for the server's final validation result.
                upload.Progress(Math.Min(99, upload.Offset * 100 / upload.Data.Length));
                if (_upload == upload && upload.HasCredit)
                    SendBlock(upload, CameraMediaProtocol.BlockLength(upload.Data.Length, upload.Offset));
            });
        }
    }

    internal async void OnDownloadStream(TransferReceivedEvent ev)
    {
        using var stream = ev.DataStream;
        var download = _download;
        CameraMediaBlock? result = null;
        try
        {
            result = await CameraMediaProtocol.ReadBlock(stream);
        }
        catch (Exception)
        {
            // A truncated or invalid block fails only the corresponding download.
        }
        finally
        {
            _tasks.RunOnMainThread(() =>
            {
                if (download != null && _download == download && download.Channel == ev.Channel)
                    OnDownloadBlock(download, result);
            });
        }
    }

    private void OnDownloadBlock(DownloadState download, CameraMediaBlock? result)
    {
        if (result is {} stale && stale.Id != download.Id)
            return;

        if (result is not {} block || block.Offset != download.Offset ||
            block.Data.Length != CameraMediaProtocol.BlockLength(download.Data.Length, download.Offset))
        {
            CancelDownload(download);
            return;
        }

        block.Data.CopyTo(download.Data.AsMemory(download.Offset));
        download.Offset += block.Data.Length;
        download.LastActivity = _timing.RealTime;
        download.Progress(download.Offset * 100 / download.Data.Length);

        if (_download != download)
            return;
        if (download.Offset == download.Data.Length)
            EndDownload(download, download.Data);
        else
            RaiseNetworkEvent(new CameraMediaDownloadPull(download.Id, download.Offset));
    }

    private void OnEnd(CameraMediaEnd ev)
    {
        if (ev.Upload && _upload is {} upload && upload.Id == ev.Id)
            EndUpload(upload, ev.Success && upload.Offset == upload.Data.Length);
        else if (!ev.Upload && !ev.Success && _download is {} download && download.Id == ev.Id)
            EndDownload(download, null);
    }

    private void OnDisconnected(object? sender, NetDisconnectedArgs ev)
    {
        if (_upload is {} upload && upload.Channel == ev.Channel)
            EndUpload(upload, false);
        if (_download is {} download && download.Channel == ev.Channel)
            EndDownload(download, null);
    }

    private void CancelUpload(UploadState upload, CameraClientFailure failure = CameraClientFailure.Unspecified)
    {
        if (upload.Channel.IsConnected)
            RaiseNetworkEvent(new CameraMediaEnd(upload.Id, upload: true, success: false, failure));
        EndUpload(upload, false);
    }

    private void CancelDownload(DownloadState download)
    {
        if (download.Channel.IsConnected)
            RaiseNetworkEvent(new CameraMediaEnd(download.Id, upload: false, success: false));
        EndDownload(download, null);
    }

    private void EndUpload(UploadState upload, bool success)
    {
        _upload = null;
        if (success)
            upload.Progress(100);
        upload.Complete(success);
    }

    private void EndDownload(DownloadState download, byte[]? data)
    {
        _download = null;
        download.Complete(data);
    }

    private abstract class TransferState(INetChannel channel, int id, byte[] data, Action<int> progress, TimeSpan now)
    {
        public readonly INetChannel Channel = channel;
        public readonly int Id = id;
        public readonly byte[] Data = data;
        public readonly Action<int> Progress = progress;
        public readonly TimeSpan Created = now;
        public TimeSpan LastActivity = now;
        public int Offset;
    }

    private sealed class UploadState(INetChannel channel, int id, byte[] data, Action<int> progress,
        Action<bool> complete, TimeSpan now) : TransferState(channel, id, data, progress, now)
    {
        public readonly Action<bool> Complete = complete;
        public bool Sending;
        public bool HasCredit;
    }

    private sealed class DownloadState(INetChannel channel, int id, byte[] data, Action<int> progress,
        Action<byte[]?> complete, TimeSpan now) : TransferState(channel, id, data, progress, now)
    {
        public readonly Action<byte[]?> Complete = complete;
    }
}
