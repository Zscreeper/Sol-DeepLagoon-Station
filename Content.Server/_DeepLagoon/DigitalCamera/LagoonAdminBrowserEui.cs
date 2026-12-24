using Content.Server.EUI;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Eui;

namespace Content.Server._DeepLagoon.DigitalCamera;

internal sealed class LagoonAdminBrowserEui(DigitalCameraSystem devices) : BaseEui
{
    public readonly BrowserRateLimit Rate = new();
    public int PendingSites;
    public volatile bool Revoked;
    public TimeSpan GuestOpenAfter;

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);
        if (msg is LagoonAdminBrowserMessage browser)
            devices.OnAdminBrowserCommand(this, browser.Command);
        else if (msg is LagoonSiteAdminMessage site)
            devices.AdminSiteCommand(this, site.Payload);
    }

    public override void Closed()
    {
        Revoked = true;
        devices.AdminBrowserClosed(this);
    }
}

internal sealed class BrowserRateLimit
{
    private const int RequestsPerSecond = 32;
    private TimeSpan _nextWindow;
    private int _requests;

    public bool TryConsume(TimeSpan now)
    {
        if (now >= _nextWindow)
        {
            _nextWindow = now + TimeSpan.FromSeconds(1);
            _requests = 0;
        }

        if (_requests >= RequestsPerSecond)
            return false;

        _requests++;
        return true;
    }
}
