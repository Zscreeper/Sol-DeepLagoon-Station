using Content.Client.Eui;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Eui;
using JetBrains.Annotations;

namespace Content.Client._DeepLagoon.DigitalCamera;

[UsedImplicitly]
public sealed class LagoonAdminBrowserEui : BaseEui
{
    private readonly DigitalCameraWindow _window;
    private bool _ready;

    public LagoonAdminBrowserEui()
    {
        _window = new DigitalCameraWindow
        {
            Title = Loc.GetString("dl-admin-browser"),
            Command = HandleCommand,
        };
        _window.OnClose += OnWindowClose;
    }

    public override void Opened() => _window.OpenCentered();

    public override void Closed()
    {
        _ready = false;
        _window.OnClose -= OnWindowClose;
        _window.Dispose();
    }

    private void OnWindowClose()
    {
        _ready = false;
        SendMessage(new CloseEuiMessage());
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        if (_ready && msg is LagoonSiteAdminReply reply)
            _window.Execute(DigitalCameraBoundUserInterface.SiteScript(reply.Request, reply.Json));
        if (_ready && msg is LagoonGuestAdminOffer document)
            _window.ReceiveSitePhoto(document.Request, document.Transfer, document.Size, document.Json);
        if (_ready && msg is TwinkerAdminImageOffer image)
            _window.ReceiveSitePhoto(image.Request, image.Transfer, image.Size);
        if (_ready && msg is DeepTubeAdminOffer tube)
            _window.ReceiveTubeMedia(tube.Offer);
    }

    private void HandleCommand(string command)
    {
        const string ready = "ready.0.";
        if (!_ready && command.StartsWith(ready, StringComparison.Ordinal) &&
            int.TryParse(command[ready.Length..], out var nonce) && nonce > 0)
        {
            _ready = true;
            _window.ShowPage();
            var language = Loc.GetString("dl-camera-language") == "ru" ? "ru" : "en";
            _window.Execute($"window.lagoonBrowser?.admin('{language}')");
            return;
        }

        if (_ready && command.StartsWith(CameraBridge.SitePrefix, StringComparison.Ordinal))
        {
            SendMessage(new LagoonSiteAdminMessage(command[CameraBridge.SitePrefix.Length..]));
            return;
        }

        if (_ready && LagoonBrowserCommands.TryRead(command, out var request) &&
            request.Action is LagoonBrowserAction.Open or LagoonBrowserAction.Page)
            SendMessage(new LagoonAdminBrowserMessage(request));
    }
}
