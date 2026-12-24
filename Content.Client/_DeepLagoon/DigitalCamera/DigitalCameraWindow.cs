using System.IO;
using System.Net;
using System.Numerics;
using Content.Client._DeepLagoon.WebUI;
using Content.Client.UserInterface.Controls;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Client.UserInterface.Controls;
using Robust.Client.WebView;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraWindow : FancyWindow
{
    private readonly WebViewControl _view;
    private readonly Label _loading;
    private bool _initialized;
    private bool _viewFocused;
    private bool _closed;
    private float _wait;
    private float _clockDelay;
    private bool _checkUnsaved;
    private CameraMediaSystem? _siteMedia;
    private int _siteTransfer;
    private bool _siteTransferIsWallpaper;
    private int _closeRequest;
    private float _closeWait;
    public Func<int>? StationSeconds;
    public readonly CameraBridge Bridge = new();
    public Action<string>? Command;
    public Action? BrowserUnavailable;
    public CameraCaptureSystem? Capture;

    public DigitalCameraWindow()
    {
        Title = Loc.GetString("dl-camera-window");
        SetSize = new Vector2(882, 548);
        MinSize = new Vector2(652, 435);
        _loading = new Label { Text = Loc.GetString("dl-camera-connecting") };
        _view = new WebViewControl
        {
            HorizontalExpand = true,
            VerticalExpand = true,
            Url = CameraBridge.Document,
            KeyboardFocusOnClick = true,
        };
        _view.AddBeforeBrowseHandler(BeforeBrowse);
        _view.AddResourceRequestHandler(Request);
        WebViewLifetime.Register(_view, Shutdown);
        ContentsContainer.AddChild(_view);
        ContentsContainer.AddChild(_loading);
    }

    private void BeforeBrowse(IBeforeBrowseContext context)
    {
        if (!context.IsRedirect && context.Method == "GET" && context.Url == CameraBridge.Document)
            return;
        context.DoCancel();
        if (!context.IsRedirect && context.Method == "GET")
            Bridge.InterceptUpload(context.Url);
    }

    // Only the bridge and immutable buffers cross the CEF IO thread boundary.
    private void Request(IRequestHandlerContext context)
    {
        var url = context.Url;
        if (!CameraBridge.IsLocalRequest(context.Method, context.IsNavigation, context.IsDownload,
                context.RequestInitiator, url))
        {
            context.DoCancel();
            return;
        }
        if (context.IsNavigation || CameraBridge.IsStatic(url))
            return;

        var route = url[CameraBridge.Root.Length..];
        byte[]? data = null;
        var mime = "application/octet-stream";
        if (route.StartsWith("frame.bmp?t=", StringComparison.Ordinal))
        {
            var ids = route["frame.bmp?t=".Length..].Split('.');
            if (ids.Length == 2 && int.TryParse(ids[0], out var frame) && int.TryParse(ids[1], out var completed))
                data = Capture?.TakeFrame(frame, completed);
            mime = "image/bmp";
        }
        else if (route.StartsWith("sound.ogg?id=", StringComparison.Ordinal) &&
                 int.TryParse(route["sound.ogg?id=".Length..], out var sound))
        {
            data = Capture?.GetSound(sound);
            mime = "audio/ogg";
        }
        else if (route.StartsWith("media?id=", StringComparison.Ordinal) &&
                 int.TryParse(route["media?id=".Length..], out var playback))
            data = Bridge.TakePlayback(playback);
        else if (route.StartsWith("tube-media?id=", StringComparison.Ordinal) &&
                 int.TryParse(route["tube-media?id=".Length..], out var tube))
            data = TakeTubeMedia(tube, out mime);
        else if (route.StartsWith("guest-data?id=", StringComparison.Ordinal) &&
                 int.TryParse(route["guest-data?id=".Length..], out var document))
            data = Bridge.TakeSitePhoto(document, true);
        else if (route.StartsWith("site-image?id=", StringComparison.Ordinal) &&
                 int.TryParse(route["site-image?id=".Length..], out var image))
        {
            data = Bridge.TakeSitePhoto(image);
            mime = "image/jpeg";
        }
        else if (route.StartsWith("cmd?", StringComparison.Ordinal) && Bridge.Enqueue(route[4..]))
            data = new byte[] { 1 };

        if (data == null)
            context.DoCancel();
        else
            context.DoRespondStream(new MemoryStream(data, false), mime, HttpStatusCode.OK);
    }

    public void ReceiveSitePhoto(int request, int transfer, int size, string? document = null, bool wallpaper = false)
    {
        void Ready(int id) => Execute(wallpaper
            ? $"window.lagoonStyle?.image({request},{id})"
            : document == null
            ? $"window.lagoonSites?.image({request},{id})"
            : DigitalCameraBoundUserInterface.SiteScript(request, id > 0 ? document : "{\"ok\":false,\"error\":\"media_unavailable\"}"));
        if (_closed || transfer <= 0 || _siteTransfer != 0 ||
            document != null && size is <= 0 or > LagoonSiteProtocol.GuestDocumentBytes)
        {
            Ready(0);
            return;
        }
        _siteMedia = IoCManager.Resolve<IEntitySystemManager>().GetEntitySystem<CameraMediaSystem>();
        _siteTransfer = transfer;
        _siteTransferIsWallpaper = wallpaper;
        if (_siteMedia.Receive(transfer, document != null, size, _ => { }, data =>
            {
                if (_closed || _siteTransfer != transfer)
                    return;
                _siteTransfer = 0;
                Bridge.SetSitePhoto(transfer, data, document != null);
                Ready(data == null ? 0 : transfer);
            }))
            return;
        _siteTransfer = 0;
        Ready(0);
    }

    public void ClearSitePhoto(bool keepWallpaper = false)
    {
        // Coverage only controls the browser. The desktop can still load local
        // settings when camera state updates arrive outside LagoonNet.
        if (keepWallpaper && _siteTransferIsWallpaper)
            return;
        _siteTransferIsWallpaper = false;
        var transfer = _siteTransfer;
        _siteTransfer = 0;
        if (transfer > 0)
            _siteMedia?.Cancel(transfer);
        Bridge.SetSitePhoto(0, null);
    }

    public void ShowPage()
    {
        _loading.Visible = false;
    }

    public override void Close()
    {
        // A user can close the outer game window before the editor's debounce expires.
        // Server-initiated disposal (loss of access or power) must remain immediate.
        if (!_checkUnsaved || _closed || !IsOpen || StationSeconds == null)
        {
            base.Close();
            return;
        }

        if (_closeWait > 0)
            return;
        _closeWait = 4;
        Execute($"window.lagoonDesktop.requestClose({++_closeRequest})");
    }

    public void Execute(string script)
    {
        if (!_closed && !_view.Disposed && _view.IsInsideTree)
            _view.ExecuteJavaScript(script);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_closed)
            return;
        if (!_initialized)
            _initialized = WebViewLifetime.InitializeViewport(_view);
        // Native chat and other Station controls can take focus without a DOM blur.
        var focused = _view.HasKeyboardFocus();
        if (_viewFocused && !focused)
            Execute("window.lagoonSites?.arcadeBlur();window.lagoonRoomMedia?.blur()");
        _viewFocused = focused;
        // Keep a failed WebView from trapping the user in its window.
        if (_closeWait > 0 && (_closeWait -= args.DeltaSeconds) <= 0)
            _checkUnsaved = false;
        // Use the PDA clock locally. No server update is required to tick the panel.
        if (StationSeconds != null && (_clockDelay -= args.DeltaSeconds) <= 0)
        {
            _clockDelay = 1;
            Execute($"window.lagoonDesktop.clock({StationSeconds()})");
        }
        if (_loading.Visible && _wait <= 15 && (_wait += args.DeltaSeconds) > 15)
        {
            _loading.Text = Loc.GetString("dl-camera-missing-browser");
            BrowserUnavailable?.Invoke();
        }

        for (var i = 0; i < 4 && Bridge.Next() is { } command; i++)
        {
            if (command.StartsWith("ack.", StringComparison.Ordinal))
            {
                Execute("window.camera.ack(" + GameWebView.Quote(command) + ")");
                continue;
            }
            // A command can add or remove a finder in the root currently being traversed.
            var pending = command;
            UserInterfaceManager.DeferAction(() =>
            {
                if (_closed)
                    return;
                if (_closeRequest > 0 && pending.StartsWith("desktop-", StringComparison.Ordinal))
                {
                    if (pending == $"desktop-close.{_closeRequest}.1")
                        base.Close();
                    else if (pending == $"desktop-prompt.{_closeRequest}.1")
                        _closeWait = float.PositiveInfinity;
                    else if (pending == $"desktop-stay.{_closeRequest}.1")
                        _closeWait = 0;
                    return;
                }
                if (pending == "web-page.16" || pending.StartsWith(CameraBridge.NoteCommandPrefix, StringComparison.Ordinal))
                    _checkUnsaved = true;
                else if (!pending.StartsWith(CameraBridge.BrowserCommandPrefix, StringComparison.Ordinal))
                    _view.ReleaseKeyboardFocus();
                Command?.Invoke(pending);
            });
        }
    }

    private void Shutdown()
    {
        _closed = true;
        ClearTubeMedia();
        ClearSitePhoto();
        Bridge.Close();
        Command = null;
        StationSeconds = null;
        BrowserUnavailable = null;
        Capture = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_closed)
        {
            Shutdown();
            WebViewLifetime.Close(_view);
            WebViewLifetime.DetachClosingChildren(this);
        }
        base.Dispose(disposing);
    }
}
