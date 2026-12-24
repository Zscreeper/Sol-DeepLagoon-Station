using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private sealed partial class UiSession
    {
        public bool ReadingBreddit;
        public long BredditThread;
        public TimeSpan NextBredditWrite;
    }

    private int _bredditVisibility;

    private static bool ChangesBredditVisibility(SiteRequest req) => req.Site == 14 && req.Action is
        "br_board_add" or "br_board_rename" or "br_board_disable" or "br_board_enable" or "br_board_style" or
        "br_pin" or "br_unpin" or "br_close" or "br_reopen" or "br_hide" or "br_restore" or
        "br_ban" or "br_unban";

    private async Task HandleBreddit(EntityUid device, UiSession session, SiteRequest req, SiteLogin? login, SiteActor actor)
    {
        var epoch = session.SiteEpoch;
        var store = Sites;
        bool Current() => session.SiteEpoch == epoch && login is not { Revoked: true };
        bool CanReply() => Current() && HasSiteAccess(device, session) &&
            _siteSessions.GetValueOrDefault((device, 14)) == login;
        switch (req.Action)
        {
            case "image":
                await ServeTwinkerPhoto(device, session, req, login);
                return;
            case "gallery":
                // Guests have access to their own computer and its paired camera only.
                ReplySiteGallery(device, session, req.Request);
                return;
            case "page" or "board" or "thread" or "search" or "collection" or "replies":
                session.ReadingBreddit = true;
                session.BredditThread = req.Action == "thread" ? req.Id : 0;
                await ReadSocialPage(device, session, req, login, actor);
                return;
            case "create" or "reply" or "report" or "delete" or "collect" or "collection_save" or "collection_delete" or "br_theme" or "replies_read":
                break;
            default:
                throw SiteRequest.Invalid();
        }

        // Limit rejected requests too. The durable per-player limits are checked
        // inside the write transaction, across logins, terminals and restarts.
        var now = _timing.RealTime;
        if (session.NextBredditWrite > now)
            throw new ArgumentException("rate_limited");
        session.NextBredditWrite = now + TimeSpan.FromMilliseconds(150);
        TwinkerPhoto[] photos = [];
        if (req.Photos is { Length: > 0 })
        {
            await store.Run(() =>
            {
                if (!Current())
                    throw new ArgumentException("forbidden");
                store.CheckBredditWrite(req, login?.Account, actor);
                return true;
            });
            if (!CanReply())
                return;
            photos = (await PrepareTwinkerImages(device, session, new SiteRequest("post", Photos: req.Photos))).Posts;
        }

        if (!CanReply())
            return;
        var json = await store.Run(() =>
        {
            if (!Current())
                throw new ArgumentException("forbidden");
            var result = store.Breddit(req, login?.Account, actor, photos);
            if (req.Action == "delete")
                Interlocked.Increment(ref _bredditVisibility);
            return JsonSerializer.Serialize(result, SiteJson);
        });
        if (_siteShutdown)
            return;
        if (req.Action == "reply")
            RefreshBredditReaders(device, req.Id);
        else if (req.Action is "create" or "delete")
            RefreshBredditReaders(device);
        if (CanReply())
            _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(req.Request, json), session.Actor);
    }

    // Only the active thread needs a push. No periodic polling and no post
    // text, player identifiers or photo data on the notification channel.
    private void RefreshBredditReaders(EntityUid? except = null, long thread = 0)
    {
        string? hint = null;
        foreach (var (device, viewer) in _sessions)
        {
            if (device == except || !viewer.ReadingBreddit || !viewer.NetworkConnected)
                continue;
            if (thread == 0)
                RefreshSiteWindow(device, 14, true);
            else if (viewer.BredditThread == thread)
            {
                hint ??= JsonSerializer.Serialize(new { site = 14, content = true, thread });
                _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(0, hint), viewer.Actor);
            }
        }
    }
}
