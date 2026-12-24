using System.IO;
using System.Threading;
using Content.Shared._DeepLagoon.PdaMessenger;
using Robust.Client.UserInterface;
using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Asynchronous;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraBoundUserInterface
{
    private LagoonLoginWindow? _sitePrompt;
    // A remembered login may deliver its first count before the WebView is ready.
    private int _twinkerUnread;
    private int _chatUnread;
    private int _picker;

    private void PublishDLChatBadge(long chat = 0, string preview = "")
    {
        if (!_ready || _state is not { Computer: true })
            return;
        var data = _networkConnected && preview.Length != 0 ? $"JSON.parse({GameWebView.Quote(preview)})" : "null";
        Execute($"window.lagoonSites?.dlChatBadge({(_networkConnected ? _chatUnread : 0)},{chat},{data})");
    }

    private void PublishTwinkerBadge()
    {
        if (_state is { Computer: true })
            Execute($"window.lagoonSites?.badge({(_networkConnected ? _twinkerUnread : 0)})");
    }

    internal static string SiteScript(int request, string json) =>
        $"window.lagoonSites?.reply({request},JSON.parse({GameWebView.Quote(json)}))";

    private bool OnSiteCommand(string command)
    {
        if (!command.StartsWith(CameraBridge.SitePrefix, StringComparison.Ordinal))
            return false;
        if (_ready && _networkConnected && _state is { Computer: true })
            SendMessage(new LagoonSiteMessage(command[CameraBridge.SitePrefix.Length..]));
        return true;
    }

    private bool ReceiveSite(BoundUserInterfaceMessage message)
    {
        if (message is LagoonArtworkHidden hidden)
        {
            if (_state is { Computer: true })
                Execute($"window.lagoonHideArt?.({GameWebView.Quote(hidden.Key)})");
            return true;
        }
        if (ReceiveDrive(message) || ReceiveTube(message))
            return true;
        if (message is LagoonGuestOffer document)
        {
            if (_networkConnected && _state is { Computer: true })
                _window?.ReceiveSitePhoto(document.Request, document.Transfer, document.Size, document.Json);
            return true;
        }
        if (message is TwinkerImageOffer photo)
        {
            if (_networkConnected && _state is { Computer: true })
                _window?.ReceiveSitePhoto(photo.Request, photo.Transfer, photo.Size);
            return true;
        }
        if (message is DLChatBadgeMessage notice)
        {
            _chatUnread = _networkConnected ? notice.Unread : 0;
            PublishDLChatBadge(notice.Chat, notice.Preview);
            if (_ready && _networkConnected && notice.Chat > 0 && notice.Preview.Length != 0 && _chatUnread > 0)
                PlayDesktopTone(_desktopNotice);
            return true;
        }
        if (message is TwinkerBadgeMessage badge)
        {
            _twinkerUnread = badge.Unread;
            PublishTwinkerBadge();
            return true;
        }
        if (message is LagoonSiteReply reply)
        {
            if (_networkConnected && _state is { Computer: true })
                Execute(SiteScript(reply.Request, reply.Json));
            return true;
        }

        if (message is not LagoonSitePrompt prompt)
            return false;
        if (!_ready || !_networkConnected || _state is not { Computer: true } ||
            prompt.Site is not (>= 12 and <= 15 or 17))
            return true;
        if (prompt is { Site: 15, Action: "external" })
        {
            ChooseExternalImage(prompt);
            return true;
        }
        if (prompt.Site == 17
                ? prompt.Action is not ("login" or "first" or "create" or "change")
                : prompt.Action is not ("login" or "register" or "reset"))
            return true;

        CloseSitePrompt();
        var dialog = new LagoonLoginWindow(prompt.Site, prompt.Action, prompt.Wallet,
            canRemember: _state.RoomMedia == LagoonRoomMediaKind.None);
        _sitePrompt = dialog;
        dialog.Submit = data =>
        {
            if (_sitePrompt != dialog || !_ready || !_networkConnected)
                return;
            _sitePrompt = null;
            SubmitCredentials(prompt, data);
        };
        dialog.OnClose += () =>
        {
            if (_sitePrompt == dialog)
            {
                _sitePrompt = null;
                Execute(PromptScript(prompt, "{\"ok\":false,\"error\":\"cancelled\"}"));
            }
        };
        dialog.OpenCentered();
        dialog.FocusLogin();
        return true;
    }

    private void CloseSitePrompt()
    {
        if (!_pickingWallpaper || !_ready)
            _picker = 0;
        _sitePrompt?.Close();
        _sitePrompt = null;
    }

    private async void ChooseExternalImage(LagoonSitePrompt prompt)
    {
        if (_picker != 0)
        {
            Execute(PromptScript(prompt, "{\"ok\":false,\"error\":\"busy\"}"));
            return;
        }
        _picker = prompt.Grant;
        _pickingWallpaper = prompt.Site == 0;
        try
        {
            var dialog = IoCManager.Resolve<IFileDialogManager>();
            await using var file = await dialog.OpenFile(new FileDialogFilters(
                new FileDialogFilters.Group("png", "jpg", "jpeg")), FileAccess.Read);
            if (_picker != prompt.Grant || !_ready || prompt.Site != 0 && !_networkConnected)
                return;
            if (file == null)
            {
                Execute(PromptScript(prompt, "{\"ok\":false,\"error\":\"cancelled\"}"));
                return;
            }
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int length;
            while ((length = await file.ReadAsync(chunk)) > 0)
            {
                if (buffer.Length + length > PdaMessengerLimits.ImageBytes)
                    throw new InvalidDataException();
                buffer.Write(chunk, 0, length);
            }
            if (buffer.Length == 0)
                throw new InvalidDataException();
            if (_picker == prompt.Grant && _ready && (prompt.Site == 0 || _networkConnected))
                SubmitCredentials(prompt, buffer.ToArray());
        }
        catch (Exception)
        {
            if (_picker == prompt.Grant && _ready && (prompt.Site == 0 || _networkConnected))
                Execute(PromptScript(prompt, "{\"ok\":false,\"error\":\"invalid_photo\"}"));
        }
        finally
        {
            if (_picker == prompt.Grant)
            {
                _picker = 0;
                _pickingWallpaper = false;
            }
        }
    }

    private async void SubmitCredentials(LagoonSitePrompt prompt, byte[] data)
    {
        var tasks = IoCManager.Resolve<ITaskManager>();
        try
        {
            var channel = IoCManager.Resolve<IClientNetManager>().ServerChannel;
            if (channel is not { IsConnected: true })
                throw new InvalidOperationException();
            var transfers = IoCManager.Resolve<ITransferManager>();
            await using var stream = transfers.StartTransfer(channel,
                prompt.Site == 0 ? LagoonSiteProtocol.WallpaperUpload :
                prompt.Action == "external" ? LagoonSiteProtocol.DLChatUpload : LagoonSiteProtocol.Credentials);
            using var timeout = new CancellationTokenSource(CameraMediaProtocol.IdleTimeout);
            await CameraMediaProtocol.WriteBlock(stream, prompt.Grant, prompt.Request, data, timeout.Token);
        }
        catch (Exception)
        {
            tasks.RunOnMainThread(() =>
                Execute(PromptScript(prompt, "{\"ok\":false,\"error\":\"offline\"}")));
        }
        finally
        {
            Array.Clear(data, 0, data.Length);
        }
    }
}
