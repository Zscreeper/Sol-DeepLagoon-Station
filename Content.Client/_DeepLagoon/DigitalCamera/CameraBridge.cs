using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Client._DeepLagoon.DigitalCamera;

/// <summary>
/// Only one trusted camera document can use the bridge. The official WebView exposes
/// GET without a request body. Capture chunks and notes are cancelled before resource dispatch
/// because the WebView's debug logger prints the full URL of resource requests.
/// Nothing in a resource URL is a disk path, JS expression or remote destination.
/// </summary>
public sealed class CameraBridge
{
    internal static CameraClientFailure FailureCode(string command) => command switch
    {
        "cancel-no-frame" => CameraClientFailure.NoFrame,
        "cancel-unsupported" => CameraClientFailure.UnsupportedCodec,
        "cancel-too-large" => CameraClientFailure.VideoTooLarge,
        "cancel-overloaded" => CameraClientFailure.EncoderOverloaded,
        "cancel-view-lost" => CameraClientFailure.ViewLost,
        "cancel-bridge" => CameraClientFailure.BridgeTransfer,
        "cancel-encoder" or "cancel" => CameraClientFailure.Encoder,
        _ => CameraClientFailure.Unspecified,
    };

    public const string Origin = "res://dlcamera";
    public const string Root = Origin + "/Camera/";
    public const string Document = Root + "index.html";
    public const int ChunkBytes = 96 * 1024;
    public const string Upload = Root + "put?";
    internal const string SitePrefix = "web-site.";
    private const string SiteUpload = Root + SitePrefix;
    public const string NoteUpload = Root + "note?";
    internal const string NoteCommandPrefix = "note-";
    internal const string BrowserCommandPrefix = "web-";
    internal const int NotePayloadLimit = 64 + LagoonNoteLimits.MaxTitleBase64 + LagoonNoteLimits.MaxBodyBase64;
    private readonly Queue<string> _commands = new();
    private int _expected;
    private int _limit;
    private byte[]? _buffer;
    private int _offset;
    private byte[]? _playback;
    private int _playbackId;
    private byte[]? _sitePhoto;
    private int _sitePhotoId;
    private bool _siteDocument;
    private bool _closed;

    public static bool IsStatic(string url) =>
        url is Root + "camera.css" or Root + "camera.js" or Root + "camera-codec.js"
            or Root + "artwork-credits.js" or Root + "select-menu.js"
            or Root + "camera-editor.js" or Root + "camera-editor.css" or Root + "camera-music.js"
            or Root + "desktop.js" or Root + "desktop.css"
            or Root + "drive.js" or Root + "drive.css" or Root + "desktop-widgets.js"
            or Root + "workshop.js" or Root + "workshop.css"
            or Root + "room-media.js" or Root + "room-media.css"
            or Root + "property.js" or Root + "property.css" or Root + "studio.js"
            or Root + "appearance.js" or Root + "appearance.css"
            or Root + "calculator.js" or Root + "notes.js" or Root + "notes.css"
            or Root + "sites.js" or Root + "sites.css"
            or Root + "twinker.js" or Root + "twinker.css"
            or Root + "breddit.js" or Root + "breddit.css" or Root + "breddit-admin.js" or Root + "breddit-admin.css"
            or Root + "dlchat.js" or Root + "dlchat.css" or Root + "dlchat-admin.js" or Root + "dlchat-admin.css"
            or Root + "deeptube.js" or Root + "deeptube.css"
            or Root + "arcade.js" or Root + "arcade.css"
            or Root + "deeptrade.js" or Root + "deeptrade.css"
            or Root + "news.js" or Root + "news.css" or Root + "news-admin.js" or Root + "news-admin.css"
            or Root + "guest-runtime.js" or Root + "guest-worker.js"
            or Root + "guest-sites.js" or Root + "guest-sites.css"
            or Root + "browser.js" or Root + "browser.css" or Root + "help.js";

    public static bool IsLocalRequest(string method, bool navigation, bool download, string? initiator, string url)
    {
        if (download || method != "GET")
            return false;
        if (navigation)
            return url == Document;
        return initiator == Origin && url.StartsWith(Root, StringComparison.Ordinal) &&
               url.Length <= 34_000 && !url.Contains('#') && !url.StartsWith(NoteUpload, StringComparison.Ordinal) &&
               !url.StartsWith(SiteUpload, StringComparison.Ordinal);
    }

    public void Expect(int captureId, bool video, int? limit = null)
    {
        lock (_commands)
        {
            _expected = captureId;
            _limit = limit ?? (video ? DigitalCameraLimits.MaxVideoBytes : DigitalCameraLimits.MaxPhotoBytes);
            _offset = 0;
            _buffer = null;
        }
    }

    public bool Append(string payload)
    {
        if (payload.Length is < 7 or > ChunkBytes * 4 / 3 + 48)
            return false;
        var parts = payload.Split('.', 4);
        if (parts.Length != 4 ||
            !int.TryParse(parts[0], out var id) || id <= 0 ||
            !int.TryParse(parts[1], out var offset) || offset < 0 ||
            !int.TryParse(parts[2], out var size) || size <= 0 ||
            parts[3].Length is 0 or > ChunkBytes * 4 / 3)
            return false;

        lock (_commands)
        {
            if (_closed || _expected != id || _offset != offset || size > _limit ||
                offset >= size || _buffer != null && _buffer.Length != size)
                return false;

            byte[] chunk;
            try
            {
                chunk = Convert.FromBase64String(parts[3].Replace('-', '+').Replace('_', '/'));
            }
            // The official content sandbox does not expose FormatException.
            catch (Exception)
            {
                return false;
            }
            if (chunk.Length != Math.Min(ChunkBytes, size - offset))
                return false;
            _buffer ??= new byte[size];
            Array.Copy(chunk, 0, _buffer, offset, chunk.Length);
            _offset += chunk.Length;
            return true;
        }
    }

    public void InterceptUpload(string url)
    {
        if (url.StartsWith(SiteUpload, StringComparison.Ordinal))
        {
            if (url.Length > SiteUpload.Length && url.Length <= SiteUpload.Length + LagoonSiteProtocol.MaxEncodedRequest)
                Enqueue(url[Root.Length..], SitePrefix.Length + LagoonSiteProtocol.MaxEncodedRequest);
            return;
        }

        if (url.StartsWith(NoteUpload, StringComparison.Ordinal))
        {
            if (url.Length > NoteUpload.Length && url.Length <= NoteUpload.Length + NotePayloadLimit)
                Enqueue(NoteCommandPrefix + url[NoteUpload.Length..], NoteCommandPrefix.Length + NotePayloadLimit);
            return;
        }

        if (!url.StartsWith(Upload, StringComparison.Ordinal) || url.Length > Upload.Length + ChunkBytes * 4 / 3 + 48)
            return;
        var payload = url[Upload.Length..];
        var parts = payload.Split('.', 3);
        if (parts.Length != 3 || !int.TryParse(parts[0], out var id) || !int.TryParse(parts[1], out var offset))
            return;
        // Never echo encoded media into a command or log. A stale ACK has a different id or offset.
        Enqueue($"ack.{id}.{offset}.{(Append(payload) ? 1 : 0)}");
    }

    public byte[]? Take(int captureId)
    {
        lock (_commands)
        {
            if (_closed || captureId <= 0 || captureId != _expected || _buffer == null || _offset != _buffer.Length)
                return null;
            var bytes = _buffer;
            _expected = 0;
            _buffer = null;
            return bytes;
        }
    }

    public void SetSitePhoto(int id, byte[]? bytes, bool document = false)
    {
        lock (_commands)
        {
            if (_closed)
                return;
            _siteDocument = document;
            _sitePhotoId = id;
            _sitePhoto = bytes;
        }
    }

    public byte[]? TakeSitePhoto(int id, bool document = false)
    {
        lock (_commands)
        {
            if (_closed || id <= 0 || id != _sitePhotoId || document != _siteDocument)
                return null;
            var bytes = _sitePhoto;
            _sitePhoto = null;
            return bytes;
        }
    }

    public void SetPlayback(int id, byte[]? bytes)
    {
        lock (_commands)
        {
            if (_closed)
                return;
            _playbackId = id;
            _playback = bytes;
        }
    }

    public byte[]? TakePlayback(int id)
    {
        lock (_commands)
        {
            if (_closed || id <= 0 || id != _playbackId)
                return null;
            var bytes = _playback;
            _playback = null;
            return bytes;
        }
    }

    public bool Enqueue(string command)
    {
        if (command.StartsWith(NoteCommandPrefix, StringComparison.Ordinal))
            return false;
        if (command.StartsWith(BrowserCommandPrefix, StringComparison.Ordinal) &&
            !LagoonBrowserCommands.TryRead(command, out _) && !LagoonBrowserCommands.TryReadArcade(command, out _))
            return false;
        // A title supports up to 64 Unicode characters, with up to 4 UTF-8 bytes each.
        var limit = command.StartsWith("title-", StringComparison.Ordinal) ||
            command.StartsWith("rename-", StringComparison.Ordinal) ? 384 : 80;
        return Enqueue(command, limit);
    }

    private bool Enqueue(string command, int limit)
    {
        lock (_commands)
        {
            if (_closed || _commands.Count >= 12 || command.Length == 0 || command.Length > limit)
                return false;
            _commands.Enqueue(command);
            return true;
        }
    }

    public string? Next()
    {
        lock (_commands)
            return _commands.Count == 0 ? null : _commands.Dequeue();
    }

    public void Close()
    {
        lock (_commands)
        {
            _closed = true;
            _commands.Clear();
            _sitePhoto = null;
            _playback = null;
            _buffer = null;
        }
    }
}
