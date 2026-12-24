using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private sealed partial class UiSession
    {
        public bool TubeBadgeDirty;
        public bool TubeBadgePending;
        public bool TubeReader;
        public TimeSpan NextTubeRead;
        public TimeSpan NextTubeWrite;
        public TimeSpan NextTubePost;
        public TubeStill? Frame;
        public TubeTicket? Ticket;
    }

    private sealed record TubeStream(EntityUid Device, long Login, SiteIdentity Account, string Actor);
    private sealed record TubeStill(int Grant, long Login, int File, long Video, TimeSpan Until, byte[]? Bytes);
    private sealed record TubeTicket(long Video, TimeSpan Ready, TimeSpan Until);
    private readonly Dictionary<long, TubeStream> _tubeBroadcasts = new();
    private readonly HashSet<EntityUid> _tubePreparing = new();

    private bool CurrentTubeUser(EntityUid device, UiSession session, SiteLogin? login, int epoch) =>
        session.SiteEpoch == epoch && login is not { Revoked: true } &&
        _siteSessions.GetValueOrDefault((device, 13)) == login && HasSiteAccess(device, session);

    private async Task HandleDeepTube(EntityUid device, UiSession session, SiteRequest req, SiteLogin? login, SiteActor actor)
    {
        var epoch = session.SiteEpoch;
        var store = Sites;
        var now = _timing.RealTime;
        if (req.Action == "media")
        {
            await ServeTubeMedia(req, device, session, login, null);
            return;
        }
        if (req.Action == "viewed")
        {
            var ticket = session.Ticket;
            if (ticket == null || ticket.Video != req.Id || now < ticket.Ready || now > ticket.Until)
                throw new ArgumentException("forbidden");
            session.Ticket = null;
            await store.Run(() =>
            {
                if (session.SiteEpoch == epoch)
                    store.TubeView(req.Id, actor.Uid);
                return true;
            });
            if (CurrentTubeUser(device, session, login, epoch))
                ReplySite(device, session, req.Request, new { ok = true });
            return;
        }

        session.TubeReader = true;
        if (req.Action is "page" or "watch" or "channel" or "notifications")
        {
            if (req.Target == "search")
            {
                if (now < session.NextTubeRead)
                    throw new ArgumentException("rate_limited");
                session.NextTubeRead = now + TimeSpan.FromMilliseconds(250);
            }
            await ReadTubePage(device, session, req, login, actor);
            return;
        }

        if (login == null || login.Revoked)
            throw new ArgumentException("forbidden");
        if (req.Action is "gallery" or "frame" or "stop")
        {
            if (!await store.Run(() => store.IsCurrent(login.Account)) || !CurrentTubeUser(device, session, login, epoch))
                throw new ArgumentException("forbidden");
            if (req.Action == "gallery")
            {
                SendTubeGallery(device, session, req.Request);
                return;
            }
            if (req.Action == "frame")
            {
                await GrantTubeStill(device, session, req, login);
                return;
            }
            if (!_tubeBroadcasts.TryGetValue(req.Id, out var source) ||
                source.Device != device && source.Account.Id != login.Account.Id)
                throw new ArgumentException("forbidden");
            StopTube(req.Id);
            ReplySite(device, session, req.Request, new { ok = true });
            return;
        }

        if (req.Action is "publish" or "edit" or "comment" or "report" or "channel_save" or "start")
        {
            if (now < session.NextTubePost)
                throw new ArgumentException("rate_limited");
            session.NextTubePost = now + TimeSpan.FromSeconds(1);
        }
        else
        {
            if (now < session.NextTubeWrite)
                throw new ArgumentException("rate_limited");
            session.NextTubeWrite = now + TimeSpan.FromMilliseconds(150);
        }

        if (req.Action == "start" && (!SecureCredentials || !CanStartTube(device, session.Actor) ||
            _tubeBroadcasts.Values.Any(x => x.Account.Id == login.Account.Id || x.Actor == actor.Uid) ||
            !_tubePreparing.Add(device)))
            throw new ArgumentException("not_ready");
        try
        {
            var assets = await PrepareTubeAssets(req, device, session, login);
            if (!CurrentTubeUser(device, session, login, epoch))
                throw new ArgumentException("forbidden");
            var notify = new HashSet<long>();
            var result = await store.Run(() =>
            {
                if (login.Revoked || session.SiteEpoch != epoch)
                    throw new ArgumentException("forbidden");
                var write = store.Tube(req, login.Account, actor, assets, notify);
                return JsonSerializer.SerializeToElement(write, SiteJson);
            });

            if (req.Action == "start")
            {
                var id = result.GetProperty("id").GetInt64();
                if (!CurrentTubeUser(device, session, login, epoch) || !SecureCredentials ||
                    _tubeBroadcasts.Values.Any(x => x.Account.Id == login.Account.Id || x.Actor == actor.Uid) ||
                    !StartTube(device, session.Actor, id))
                {
                    TubeEnded(id, "start_failed");
                    throw new ArgumentException("not_ready");
                }
                _tubeBroadcasts[id] = new TubeStream(device, login.Id, login.Account, actor.Uid);
            }
            if (req.Action is "publish" or "edit" && req.Cover == -2)
                session.Frame = null;
            if (req.Action is "mark_read" or "follow" or "unfollow")
                notify.Add(login.Account.Id);
            DirtyTubeBadges(notify);
            if (req.Action is "delete" or "delete_comment" or "edit" or "channel_save")
                RefreshTubeReaders(device);
            if (CurrentTubeUser(device, session, login, epoch))
                ReplySite(device, session, req.Request, result);
        }
        finally
        {
            if (req.Action == "start")
                _tubePreparing.Remove(device);
        }
    }

    private async Task ReadTubePage(EntityUid device, UiSession session, SiteRequest req, SiteLogin? login, SiteActor actor)
    {
        var epoch = session.SiteEpoch;
        var secure = SecureCredentials;
        var store = Sites;
        var restored = login?.Remember == true && session.SeenSiteLogins.Add(login.Id);
        var sessions = login == null ? [] : _siteSessions.Values
            .Where(s => !s.Revoked && s.Account == login.Account)
            .OrderByDescending(s => s == login).ThenByDescending(s => s.Id).Take(100)
            .Select(s => new { id = s.Id, device = s.Device, current = s == login, remember = s.Remember }).ToArray();
        var result = await store.Run(() =>
        {
            var account = login?.Account;
            if (account != null && !store.IsCurrent(account))
                account = null;
            if (session.SiteEpoch != epoch || login is { Revoked: true })
                throw new ArgumentException("forbidden");
            if (account != null && restored)
                store.Event(actor.Uid, "remembered", account);
            var creator = account != null && store.IsCreator(account, actor.Uid);
            var dto = store.Tube(req, account, actor, new TubeAssets(), []);
            var page = JsonSerializer.SerializeToNode(dto, SiteJson)!.AsObject();
            page["ok"] = true;
            page["account_id"] = account?.Id ?? 0;
            page["login"] = account?.Login ?? "";
            page["secure"] = secure;
            page["can_revoke"] = creator;
            page["sessions"] = JsonSerializer.SerializeToNode(sessions.Where(x => account != null && (creator || x.current)), SiteJson);
            page["unread"] = account == null ? 0 : store.TubeUnread(account.Id);
            return (json: page.ToJsonString(SiteJson), generation: store.TubeGeneration, account);
        });
        if (!CurrentTubeUser(device, session, login, epoch))
            return;
        if (result.generation != store.TubeGeneration)
            throw new ArgumentException("busy");
        if (result.account == null && login != null)
        {
            _siteSessions.Remove((device, 13));
            login.Revoked = true;
            ClearTubeLogin(device, login.Id);
        }
        _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(req.Request, result.json), session.Actor);
    }

    private void DirtyTubeBadges(HashSet<long>? recipients = null)
    {
        if (recipients is { Count: 0 })
            return;
        foreach (var (device, viewer) in _sessions)
        {
            if (viewer.NetworkConnected && _siteSessions.TryGetValue((device, 13), out var active) &&
                !active.Revoked && (recipients == null || recipients.Contains(active.Account.Id)))
                viewer.TubeBadgeDirty = true;
        }
    }

    private async void UpdateTubeBadge(EntityUid device, UiSession session)
    {
        session.TubeBadgeDirty = false;
        if (!_siteSessions.TryGetValue((device, 13), out var login) || login.Revoked)
            return;
        var epoch = session.SiteEpoch;
        session.TubeBadgePending = true;
        try
        {
            var store = Sites;
            var count = await store.Run(() => !login.Revoked && store.IsCurrent(login.Account)
                ? store.TubeUnread(login.Account.Id) : 0);
            if (CurrentTubeUser(device, session, login, epoch))
                _ui.ServerSendUiMessage(device, UiKey, new DeepTubeUnread(count), session.Actor);
        }
        catch (Exception ex)
        {
            Log.Warning($"DeepTube unread count unavailable ({ex.GetType().Name}).");
        }
        finally
        {
            session.TubeBadgePending = false;
        }
    }

    private void DropTubePermissions(UiSession session)
    {
        session.Ticket = null;
        var previous = session.Frame;
        session.Frame = null;
        if (previous != null)
            _media.Cancel(session.Actor, previous.Grant);
    }

    private void ClearTubeLogin(EntityUid device, long login)
    {
        foreach (var (id, source) in _tubeBroadcasts.ToArray())
            if (source.Login == login)
                StopTube(id);
        if (!_sessions.TryGetValue(device, out var session))
            return;
        DropTubePermissions(session);
        session.TubeBadgeDirty = false;
        _ui.ServerSendUiMessage(device, UiKey, new DeepTubeUnread(0), session.Actor);
    }

    private void RefreshTubeReaders(EntityUid? except = null)
    {
        foreach (var (device, viewer) in _sessions)
            if (viewer.TubeReader && device != except)
                RefreshSiteWindow(device, 13, true);
    }

    // A broadcast outlives the initiating window, but not the operator, equipment or round.
    private async void TubeEnded(long id, string reason)
    {
        _tubeBroadcasts.Remove(id);
        if (_siteShutdown || _siteStore is not { } store)
            return;
        try
        {
            await store.Run(() =>
            {
                store.EndTube(id, reason);
                return true;
            });
            if (!_siteShutdown)
                RefreshTubeReaders();
        }
        catch (Exception ex)
        {
            Log.Error($"DeepTube failed to close broadcast {id} ({ex.GetType().Name}).");
        }
    }
}
