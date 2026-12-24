using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.PdaMessenger;
using Robust.Shared;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private IConfigurationManager _siteConfig = default!;
    [Dependency] private ITransferManager _siteTransfers = default!;
    [Dependency] private ITaskManager _siteTasks = default!;

    private sealed record CredentialGrant(EntityUid Device, UiSession Session, SiteRequest Request,
        int Id, TimeSpan Until);

    private readonly Dictionary<INetChannel, CredentialGrant> _prompts = new();
    private readonly HashSet<INetChannel> _readingCredentials = new();
    private int _nextGrant;
    private bool _secureEndpoint;
    private bool SecureCredentials => _secureEndpoint && _media.Enabled;

    private void InitializeCredentials()
    {
        _secureEndpoint = IsSecureSiteEndpoint(_siteConfig.GetCVar(CVars.TransferHttpEndpoint));
        _siteConfig.OnValueChanged(CVars.TransferHttpEndpoint, SiteEndpointChanged);
        _siteTransfers.RegisterTransferMessage(LagoonSiteProtocol.Credentials, ev => ReadCredentials(ev, false), NetMessageAccept.Server);
        _siteTransfers.RegisterTransferMessage(LagoonSiteProtocol.WallpaperUpload, ev => ReadCredentials(ev, true, true), NetMessageAccept.Server);
        _siteTransfers.RegisterTransferMessage(LagoonSiteProtocol.DLChatUpload, ev => ReadCredentials(ev, true), NetMessageAccept.Server);
    }

    private void ShutdownCredentials()
    {
        _siteConfig.UnsubValueChanged(CVars.TransferHttpEndpoint, SiteEndpointChanged);
        _prompts.Clear();
        _wallpaperPrompts.Clear();
    }

    internal static bool IsSecureSiteEndpoint(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps &&
        url.Host.Length != 0 && url.UserInfo.Length == 0 && url.Query.Length == 0 && url.Fragment.Length == 0;

    // Transfer mode and its HTTPS -> WSS endpoint were fixed at connection
    // time. A runtime change cannot upgrade existing UDP/ws connections.
    private void SiteEndpointChanged(string endpoint) => _secureEndpoint = false;

    private void CancelCredentials(EntityUid device)
    {
        foreach (var (channel, prompt) in _prompts)
        {
            if (prompt.Device == device)
                _prompts.Remove(channel);
        }
    }

    private void PromptCredentials(EntityUid device, UiSession session, SiteRequest cmd)
    {
        if (!SecureCredentials)
            throw new ArgumentException("secure_required");
        if (session.Authenticating)
            throw new ArgumentException("busy");
        var grant = new CredentialGrant(device, session, cmd, ++_nextGrant, _timing.RealTime + TimeSpan.FromMinutes(3));
        _prompts[session.Player.Channel] = grant;
        _ui.ServerSendUiMessage(device, UiKey,
            new LagoonSitePrompt(cmd.Request, cmd.Site, cmd.Action, grant.Id,
                cmd.Site == 17 && cmd.Action == "change" ? session.Trade?.Address ?? "" : cmd.Address), session.Actor);
    }

    internal static async Task<CameraMediaBlock?> ReadCredentialBlock(Stream stream, int maximum = 2048)
    {
        const int header = CameraMediaProtocol.HeaderBytes;
        var buffer = new byte[header + maximum + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length)).ConfigureAwait(false);
            if (read == 0)
                break;
            length += read;
        }
        if (length == buffer.Length)
            throw new InvalidDataException();
        if (length <= header)
            return null;
        return new CameraMediaBlock(BinaryPrimitives.ReadInt32LittleEndian(buffer),
            BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(sizeof(int))), buffer.AsMemory(header, length - header));
    }

    private async void ReadCredentials(TransferReceivedEvent ev, bool image, bool wallpaper = false)
    {
        using var stream = ev.DataStream;
        if (!_readingCredentials.Add(ev.Channel))
        {
            ev.Channel.Disconnect("Invalid concurrent LagoonNet transfer.");
            return;
        }

        var prompts = wallpaper ? _wallpaperPrompts : _prompts;
        prompts.TryGetValue(ev.Channel, out var grant);
        var authorizedImage = image && grant?.Request is { Action: "external" } && grant.Request.Site == (wallpaper ? 0 : 15);
        CameraMediaBlock? result = null;
        var invalidStream = false;
        try
        {
            // Robust's ReceiveStream does not honor ReadAsync cancellation. Bound
            // the entire read and close a stalled channel to release its buffers.
            result = await ReadCredentialBlock(stream, authorizedImage ? PdaMessengerLimits.ImageBytes : 2048)
                .WaitAsync(CameraMediaProtocol.IdleTimeout);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidDataException)
        {
            invalidStream = true;
        }
        catch (Exception)
        {
            // Neither the payload nor transport exceptions belong in the logs.
        }
        finally
        {
            _siteTasks.RunOnMainThread(() =>
            {
                _readingCredentials.Remove(ev.Channel);
                if (invalidStream && ev.Channel.IsConnected)
                {
                    ev.Channel.Disconnect("Invalid LagoonNet transfer.");
                    return;
                }
                if (_siteShutdown || grant == null || prompts.GetValueOrDefault(ev.Channel) != grant ||
                    result is not { } block || block.Id != grant.Id || block.Offset != grant.Request.Request)
                    return;
                prompts.Remove(ev.Channel);
                if (authorizedImage && wallpaper)
                    CompleteWallpaperUpload(grant, block);
                else if (authorizedImage)
                    CompleteDLChatUpload(grant, block);
                else if (!image && grant.Request.Action != "external")
                    CompleteCredentials(grant, block);
            });
        }
    }

    private async void CompleteCredentials(CredentialGrant grant, CameraMediaBlock block)
    {
        var (device, session, cmd, _, expires) = grant;
        if (!HasSiteAccess(device, session) || session.Authenticating)
            return;

        session.Authenticating = true;
        var epoch = session.SiteEpoch;
        try
        {
            if (!SecureCredentials || _timing.RealTime > expires)
                throw new ArgumentException("secure_required");
            if (block.Data.Length > 2048)
                throw SiteRequest.Invalid();
            var fields = new UTF8Encoding(false, true).GetString(block.Data.Span).Split('\0');
            if (fields.Length != 4 || fields[0] is not ("0" or "1") || fields[3].Length > 128)
                throw SiteRequest.Invalid();

            if (cmd.Site == 17)
            {
                if (fields[0] != "0" || fields[1] != "" || fields[2].Length is < 6 or > 128 ||
                    (cmd.Action == "change" ? fields[3].Length < 6 : fields[3].Length != 0))
                {
                    ReplySite(device, session, cmd.Request, new { ok = false, error = "password_length" });
                    return;
                }
                // Only this native, single-use, channel-bound grant can carry credentials.
                await HandleDeepTrade(device, session, cmd, fields[2], fields[3]);
                return;
            }

            var actor = CurrentActor(session);
            var store = Sites;
            var account = await store.Authenticate(cmd.Site, cmd.Action, fields[1], fields[2], fields[3], actor,
                () => session.SiteEpoch == epoch);
            if (!HasSiteAccess(device, session) || session.SiteEpoch != epoch || !SecureCredentials)
                return;
            if (!await store.Run(() => store.IsCurrent(account)))
                throw new ArgumentException("invalid_credentials");
            if (!HasSiteAccess(device, session) || session.SiteEpoch != epoch || !SecureCredentials)
                return;
            var login = new SiteLogin(++_nextSiteLogin, account, fields[0] == "1" && RoomKind(device) == LagoonRoomMediaKind.None, Name(device));
            if (_siteSessions.TryGetValue((device, cmd.Site), out var old))
            {
                old.Revoked = true;
                if (cmd.Site == 13)
                    ClearTubeLogin(device, old.Id);
            }
            if (cmd.Site == 15)
            {
                ClearDLChatLogin(device);
                session.ChatBadgeDirty = true;
            }
            _siteSessions[(device, cmd.Site)] = login;
            if (cmd.Site == 12)
                session.BadgeDirty = true;
            if (cmd.Site == 13)
                session.TubeBadgeDirty = true;
            session.SeenSiteLogins.Add(login.Id);
            ReplySite(device, session, cmd.Request, new { ok = true });
        }
        catch (Exception ex)
        {
            ReplySite(device, session, cmd.Request, SiteFailure(ex));
        }
        finally
        {
            session.Authenticating = false;
        }
    }
}
