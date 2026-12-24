using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraWindow
{
    // One consumer in this local document. Never share buffers with camera playback or Twinker.
    private readonly object _tubeLock = new();
    private int _tubeTransfer;
    private int _tubeReady;
    private bool _tubeVideo;
    private bool _rawTubeMedia;
    private byte[]? _tubeData;

    public void ReceiveTubeMedia(DeepTubeOffer offer, Action<int, string>? complete = null, bool raw = false)
    {
        void Respond(int transfer, string status)
        {
            if (complete != null)
                complete(transfer, status);
            else
                Execute($"window.deepTube?.media({offer.Request},{transfer},{offer.Sequence},{GameWebView.Quote(status)})");
        }

        if (_closed)
            return;
        if (offer.Transfer <= 0 || _tubeTransfer != 0)
        {
            Respond(0, offer.Transfer <= 0 ? offer.Status : "busy");
            return;
        }

        _siteMedia = IoCManager.Resolve<IEntitySystemManager>().GetEntitySystem<CameraMediaSystem>();
        _tubeTransfer = offer.Transfer;
        var lastBucket = -1;
        void Progress(int percent)
        {
            if (raw || !offer.Video || offer.Sequence != 0 || _closed || _tubeTransfer != offer.Transfer ||
                percent / 5 == lastBucket)
                return;
            lastBucket = percent / 5;
            Execute($"window.deepTube?.progress({offer.Request},{percent})");
        }

        if (_siteMedia.Receive(offer.Transfer, offer.Video, offer.Size, Progress, data =>
            {
                if (_closed || _tubeTransfer != offer.Transfer)
                    return;
                _tubeTransfer = 0;
                lock (_tubeLock)
                {
                    _tubeReady = offer.Transfer;
                    _tubeData = data;
                    _tubeVideo = offer.Video;
                    _rawTubeMedia = raw;
                }
                Respond(data == null ? 0 : offer.Transfer, data == null ? "busy" : "ok");
            }))
        {
            Progress(0);
            return;
        }
        _tubeTransfer = 0;
        Respond(0, "busy");
    }

    private byte[]? TakeTubeMedia(int transfer, out string mime)
    {
        lock (_tubeLock)
        {
            mime = _rawTubeMedia ? "application/octet-stream" : _tubeVideo ? "video/webm" : "image/jpeg";
            if (_closed || transfer <= 0 || _tubeReady != transfer)
                return null;
            var bytes = _tubeData;
            _tubeData = null;
            return bytes;
        }
    }

    public void ClearTubeMedia()
    {
        var transfer = _tubeTransfer;
        _tubeTransfer = 0;
        if (transfer > 0)
            _siteMedia?.Cancel(transfer);
        lock (_tubeLock)
            _tubeData = null;
    }
}

public sealed partial class DigitalCameraBoundUserInterface
{
    private int _tubeGrant;
    private int _tubeUnread;

    private void PublishTubeBadge()
    {
        if (_state is { Computer: true })
            Execute($"window.deepTube?.badge({(_networkConnected ? _tubeUnread : 0)})");
    }

    private void ClearTubeAccess()
    {
        _tubeUnread = 0;
        PublishTubeBadge();
        _window?.ClearTubeMedia();
        if (_tubeGrant > 0)
        {
            var id = _tubeGrant;
            FinishTubeFrame(id, false);
            Media.Cancel(id);
        }
    }

    private bool ReceiveTube(BoundUserInterfaceMessage message)
    {
        switch (message)
        {
            case DeepTubeUnread badge:
                _tubeUnread = badge.Count;
                PublishTubeBadge();
                return true;
            case DeepTubeOffer media:
                if (_networkConnected && _state is { Computer: true })
                    _window?.ReceiveTubeMedia(media);
                return true;
            case DeepTubeFrameGrant grant:
                if (!_ready || !_networkConnected || _state is not { Computer: true } || _window == null)
                    return true;
                if (_captureId != 0 || _driveGrant != 0 || grant.Grant <= 0)
                {
                    Execute(SiteScript(grant.Request, "{\"ok\":false,\"error\":\"busy\"}"));
                    return true;
                }
                _tubeGrant = grant.Grant;
                _window.Bridge.Expect(_tubeGrant, false);
                Execute(SiteScript(grant.Request, $"{{\"ok\":true,\"grant\":{_tubeGrant}}}"));
                return true;
            default:
                return false;
        }
    }

    private void UploadTubeFrame(int grant)
    {
        var bytes = _window?.Bridge.Take(grant);
        if (bytes == null || !Media.Upload(grant, false, bytes, _ => { }, ok => FinishTubeFrame(grant, ok)))
            FinishTubeFrame(grant, false);
    }

    private void FinishTubeFrame(int grant, bool ok)
    {
        if (_tubeGrant != grant)
            return;
        _tubeGrant = 0;
        if (_captureId == 0)
            _window?.Bridge.Expect(0, false);
        Execute($"window.deepTube?.frame({grant},{(ok ? "true" : "false")})");
    }
}
