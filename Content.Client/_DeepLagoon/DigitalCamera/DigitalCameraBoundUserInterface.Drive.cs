using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraBoundUserInterface
{
    private int _driveGrant;
    private TimeSpan _nextDesktopTone;
    private int _desktopShutdown;
    private int _desktopNotice = 3;

    private void PlayDesktopTone(int choice, bool shutdown = false)
    {
        var path = choice switch
        {
            1 => "/Audio/Machines/chime.ogg",
            2 => "/Audio/Machines/twobeep.ogg",
            3 => "/Audio/Machines/quickbeep.ogg",
            4 => "/Audio/Machines/sonar-ping.ogg",
            5 => "/Audio/Machines/high_tech_confirm.ogg",
            6 => "/Audio/Machines/ding.ogg",
            _ => null,
        };
        var now = IoCManager.Resolve<IGameTiming>().RealTime;
        if (path == null || !shutdown && now < _nextDesktopTone)
            return;
        _nextDesktopTone = now + TimeSpan.FromMilliseconds(250);
        EntMan.System<SharedAudioSystem>().PlayGlobal(new SoundPathSpecifier(path),
            Filter.Local(), false, AudioParams.Default.WithVolume(-10f));
    }

    private bool ReceiveDrive(BoundUserInterfaceMessage message)
    {
        if (message is not (LagoonDriveGrant or LagoonDriveOffer or LagoonDriveUploadResult))
            return false;
        if (!_ready || !_networkConnected || _state is not { Computer: true } || _window == null)
            return true;
        switch (message)
        {
            case LagoonDriveGrant grant:
                if (_captureId != 0 || _tubeGrant != 0 || _driveGrant != 0 || grant.Transfer <= 0)
                {
                    Execute(SiteScript(grant.Request, "{\"ok\":false,\"error\":\"busy\"}"));
                    break;
                }
                _driveGrant = grant.Transfer;
                _window.Bridge.Expect(grant.Transfer, true);
                Execute(SiteScript(grant.Request, $"{{\"ok\":true,\"grant\":{grant.Transfer}}}"));
                break;
            case LagoonDriveOffer offer:
                _window.ReceiveTubeMedia(new DeepTubeOffer(offer.Request, offer.Transfer, offer.Size, true, 0, "ok"),
                    (transfer, status) => Execute($"window.lagoonDrive?.receive({offer.Request},{transfer}," +
                        $"{GameWebView.Quote(status)},JSON.parse({GameWebView.Quote(offer.Json)}))"), raw: true);
                break;
            case LagoonDriveUploadResult result:
                var ok = result.Ok ? "true" : "false";
                Execute($"window.lagoonDrive?.uploaded({result.Transfer},{ok},{GameWebView.Quote(result.Error)},{result.Id})");
                break;
        }
        return true;
    }

    private void UploadDrive(int grant)
    {
        var bytes = _window?.Bridge.Take(grant);
        if (bytes == null || !Media.Upload(grant, true, bytes, _ => { }, ok => FinishDrive(grant, ok)))
            FinishDrive(grant, false);
    }

    private void FinishDrive(int grant, bool ok)
    {
        if (grant <= 0 || _driveGrant != grant)
            return;
        _driveGrant = 0;
        if (_captureId == 0 && _tubeGrant == 0)
            _window?.Bridge.Expect(0, false);
        if (!ok)
            Execute($"window.lagoonDrive?.uploaded({grant},false,\"media_unavailable\",0)");
    }

    private void ClearDriveAccess()
    {
        if (_driveGrant <= 0)
            return;
        var id = _driveGrant;
        FinishDrive(id, false);
        Media.Cancel(id);
    }
}
