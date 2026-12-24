using System.Linq;
using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraBoundUserInterface
{
    private bool _networkConnected;
    private bool _networkEnabled = true;
    private string NetworkScript => BuildNetworkScript(false);

    private string BuildNetworkScript(bool confirmed) =>
        $"window.lagoonNetwork({JsBool(_networkConnected)},{JsBool(_networkEnabled)},{JsBool(confirmed)})";

    private static string JsBool(bool value) => value ? "true" : "false";

    private bool ReceiveBrowser(BoundUserInterfaceMessage message)
    {
        if (message is LagoonArcadeFrame frame)
        {
            if (_networkConnected && _state is { Computer: true })
                Execute($"window.lagoonSites?.arcadeFrame(JSON.parse({GameWebView.Quote(frame.Json)}))");
            return true;
        }

        if (message is LagoonNetworkStatusMessage network)
        {
            _networkEnabled = network.Enabled;
            SetNetworkConnected(network.Connected);
            if (_state is { Computer: true })
                Execute(BuildNetworkScript(network.Confirmed));
            return true;
        }

        if (message is not LagoonBrowserBookmarksMessage bookmarks)
            return false;

        if (_networkConnected && _state is { Computer: true })
        {
            var ids = string.Join(",", bookmarks.Pages.Select(page => (byte) page));
            var slugs = string.Join(",", bookmarks.GuestSlugs.Select(slug => GameWebView.Quote(slug)));
            Execute("window.lagoonBrowser?.bookmarks([" + ids + "],[" + slugs + "])");
        }

        return true;
    }

    private void SetNetworkConnected(bool connected)
    {
        _networkConnected = connected;
        if (connected)
            return;
        CloseSitePrompt();
        ClearTubeAccess();
        ClearDriveAccess();
        _window?.ClearSitePhoto(keepWallpaper: true);
        _twinkerUnread = 0;
        _chatUnread = 0;
    }

    private bool OnBrowserCommand(string command)
    {
        if (!command.StartsWith(CameraBridge.BrowserCommandPrefix, StringComparison.Ordinal))
            return false;

        if (LagoonBrowserCommands.TryReadArcade(command, out var input) && input != null)
        {
            if (_ready && _state is { Computer: true } && (_networkConnected || input.Action is "close" or "pause"))
                SendMessage(input);
            return true;
        }

        if (_ready && _state is { Computer: true } && LagoonBrowserCommands.TryRead(command, out var request) &&
            (_networkConnected || request.Action == LagoonBrowserAction.Close || request.IsNetworkControl))
        {
            if (request.Action == LagoonBrowserAction.Close)
                CloseSitePrompt();
            SendMessage(new LagoonBrowserCommandMessage(request));
        }
        return true;
    }
}
