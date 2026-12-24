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
        public bool ReadingNews;
        public TimeSpan NewsWriteWindow;
        public int NewsWrites;
        public TimeSpan NextNewsSearch;
    }

    private int _newsVisibility;

    // News uses the authenticated SS14 editor assignment, never a site login.
    private async Task HandleNews(EntityUid device, UiSession session, SiteRequest req, SiteActor actor)
    {
        var epoch = session.SiteEpoch;
        var store = Sites;
        session.ReadingNews = true;
        if (req.Action == "image")
        {
            await ServeTwinkerPhoto(device, session, req, null);
            return;
        }

        var now = _timing.RealTime;
        if (req.Action == "search")
        {
            if (session.NextNewsSearch > now)
                throw new ArgumentException("rate_limited");
            session.NextNewsSearch = now + TimeSpan.FromMilliseconds(150);
        }
        if (req.Action is "save" or "publish" or "withdraw" or "discard" or "pin" or "category" or "photo" or "report"
            or "collection_save" or "collection_delete" or "collection_article")
        {
            // Save followed immediately by publish is a normal editor gesture.
            if (now >= session.NewsWriteWindow)
            {
                session.NewsWriteWindow = now + TimeSpan.FromSeconds(1);
                session.NewsWrites = 0;
            }
            if (++session.NewsWrites > 8 || req.Action == "report" && _sitePostLimits.GetValueOrDefault(actor.Uid) > now)
                throw new ArgumentException("rate_limited");
            if (req.Action == "report")
                _sitePostLimits[actor.Uid] = now + TimeSpan.FromSeconds(1);
        }

        TwinkerPhoto? photo = null;
        if (req.Action is "gallery" or "photo")
        {
            if (!await store.Run(() => store.IsNewsEditor(actor.Uid)) ||
                !HasSiteAccess(device, session) || session.SiteEpoch != epoch)
                throw new ArgumentException("forbidden");
            if (req.Action == "gallery")
            {
                ReplySiteGallery(device, session, req.Request);
                return;
            }

            // Same bounded codec pool and source revalidation as Twinker.
            var images = await PrepareTwinkerImages(device, session,
                new SiteRequest("post", Photos: [req.File]));
            photo = images.Posts[0];
        }

        var release = req.Action is "publish" or "withdraw";
        var searchWeb = req.Action == "search" && req.Target == "web";
        var result = await store.Run(() =>
        {
            if (session.SiteEpoch != epoch)
                throw new ArgumentException("forbidden");
            var data = req.Action == "report" ? store.ReportNews(req, actor) : store.News(req, actor, photo);
            if (release)
            {
                Interlocked.Increment(ref _newsVisibility);
                Interlocked.Increment(ref _twinkerVisibility);
            }
            return (Json: JsonSerializer.Serialize(data, SiteJson), Generation: Volatile.Read(ref _newsVisibility),
                Twinker: searchWeb ? Volatile.Read(ref _twinkerVisibility) : 0,
                Tube: searchWeb ? store.TubeGeneration : 0);
        });
        if (_siteShutdown)
            return;
        if (release)
            RefreshReaders(device);
        if (release || req.Action == "pin")
            RefreshNewsReaders(device);
        if (session.SiteEpoch != epoch || !HasSiteAccess(device, session))
            return;
        if (result.Generation != Volatile.Read(ref _newsVisibility) || searchWeb &&
            (result.Twinker != Volatile.Read(ref _twinkerVisibility) || result.Tube != store.TubeGeneration))
            throw new ArgumentException("busy");
        _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(req.Request, result.Json), session.Actor);
    }

    private void RefreshNewsReaders(EntityUid? except = null, string? uid = null)
    {
        foreach (var (device, viewer) in _sessions)
        {
            if (device != except && viewer.ReadingNews &&
                (uid == null || string.Equals(viewer.Player.UserId.UserId.ToString(), uid, StringComparison.OrdinalIgnoreCase)))
                RefreshSiteWindow(device, 16, uid == null);
        }
    }
}
