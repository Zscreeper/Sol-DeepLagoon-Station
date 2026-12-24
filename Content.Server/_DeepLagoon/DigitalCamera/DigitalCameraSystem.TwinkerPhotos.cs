using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    // Do not queue an unbounded number of decoded bitmaps behind a busy server.
    private readonly SemaphoreSlim _twinkerCodecs = new(2);

    private byte[] GallerySource(EntityUid device, UiSession session, int id)
    {
        if (id > 0 && (TryGetMedia(device, id, out var file) ||
                session.PairedCamera is { } camera && CanUseCamera(camera, session.Actor) &&
                TryGetMedia(camera, id, out file)) && !file.Video)
            return file.Bytes;
        throw new ArgumentException("invalid_photo");
    }

    private async Task<TwinkerImages> PrepareTwinkerImages(EntityUid device, UiSession session, SiteRequest req)
    {
        var ids = req.Action is "post" or "editor_post" or "draft_save" or "schedule_save" or "work_publish" ? req.Photos ?? [] : [];
        var avatar = req.Action == "profile_save" && req.Avatar > 0;
        var cover = req.Action == "profile_save" && req.Cover > 0;
        if (ids.Length == 0 && !avatar && !cover)
            return TwinkerImages.Empty;

        if (!_twinkerCodecs.Wait(0))
            throw new ArgumentException("busy");
        try
        {
            var photos = ids.Select(id => GallerySource(device, session, id)).ToArray();
            var avatarSource = avatar ? GallerySource(device, session, req.Avatar) : null;
            var coverSource = cover ? GallerySource(device, session, req.Cover) : null;
            var result = await Task.Run(() => new TwinkerImages(
                photos.Select(bytes => TwinkerPhoto.Prepare(bytes)).ToArray(),
                avatarSource == null ? null : TwinkerPhoto.Prepare(avatarSource, "avatar", req.AvatarX, req.AvatarY, req.AvatarZoom),
                coverSource == null ? null : TwinkerPhoto.Prepare(coverSource, "cover", req.CoverX, req.CoverY, req.CoverZoom)));

            // Moving away, disconnecting the camera or deleting a file during
            // conversion revokes this use, even if the player still has a PC.
            if (!HasSiteAccess(device, session))
                throw new ArgumentException("forbidden");
            foreach (var id in ids)
                GallerySource(device, session, id);
            if (avatar)
                GallerySource(device, session, req.Avatar);
            if (cover)
                GallerySource(device, session, req.Cover);
            return result;
        }
        finally
        {
            _twinkerCodecs.Release();
        }
    }

    private async Task<byte[]> GalleryPreview(EntityUid device, UiSession session, SiteRequest req, SiteLogin? login)
    {
        if (req.Id is <= 0 or > int.MaxValue)
            throw new ArgumentException("forbidden");
        if (req.Site == 15 && StagedDLChatPhoto(session, (int) req.Id) is { } staged)
            return req.Preview ? staged.Thumbnail : staged.Original;
        var source = GallerySource(device, session, (int) req.Id);
        var store = Sites;
        var uid = session.Player.UserId.UserId.ToString();
        if (!await store.Run(() => req.Site == 16 ? store.IsNewsEditor(uid) :
                req.Site == 14 && login == null ||
                login is { Revoked: false } && store.IsCurrent(login.Account)))
            throw new ArgumentException("forbidden");
        if (!req.Preview)
            return source;
        if (!_twinkerCodecs.Wait(0))
            throw new ArgumentException("busy");
        try
        {
            return await Task.Run(() => TwinkerPhoto.Prepare(source).Thumbnail);
        }
        finally
        {
            _twinkerCodecs.Release();
        }
    }

    private async Task ServeTwinkerPhoto(EntityUid device, UiSession session, SiteRequest req, SiteLogin? login)
    {
        var epoch = session.SiteEpoch;
        var uid = session.Player.UserId.UserId.ToString();
        int Visibility() => req.Site switch
        {
            14 => Volatile.Read(ref _bredditVisibility),
            15 => Volatile.Read(ref _dlChatVisibility),
            16 => Volatile.Read(ref _newsVisibility),
            _ => Volatile.Read(ref _twinkerVisibility),
        };
        var generation = Visibility();
        var artGeneration = _artGeneration;
        bool Allowed()
        {
            if (_siteShutdown || !SecureCredentials || session.SiteEpoch != epoch || !session.NetworkConnected ||
                _sessions.GetValueOrDefault(device) != session || !SessionPlayerMatches(session) ||
                !_ui.IsUiOpen(device, UiKey, session.Actor) || login is { Revoked: true } ||
                req.Site != 16 && _siteSessions.GetValueOrDefault((device, req.Site)) != login)
                return false;
            if (generation != Visibility() || artGeneration != _artGeneration)
                return false;
            if (req.Target != "gallery")
                return true;
            return req.Id is > 0 and <= int.MaxValue &&
                   (req.Site == 15 && StagedDLChatPhoto(session, (int) req.Id) != null ||
                    TryGetMedia(device, (int) req.Id, out _) ||
                    session.PairedCamera is { } camera && CanUseCamera(camera, session.Actor) &&
                    TryGetMedia(camera, (int) req.Id, out _));
        }

        int transfer = 0, size = 0;
        try
        {
            if (Allowed() && _media.CanOfferSitePhoto(session.Player))
            {
                var store = Sites;
                var bytes = req.Target == "gallery"
                    ? await GalleryPreview(device, session, req, login)
                    : await store.Run(() => req.Site switch
                    {
                        14 => store.BredditImage(req),
                        15 => store.DLChatImage(req, login!.Account),
                        16 => store.NewsImage(req, uid, false),
                        _ => store.ReadPhoto(req, login?.Account),
                    });
                if (HasSiteAccess(device, session) && Allowed())
                {
                    if (req.Target == "gallery" && (req.Site != 15 || StagedDLChatPhoto(session, (int) req.Id) == null))
                        GallerySource(device, session, (int) req.Id);
                    var id = ++_nextOperationId;
                    if (_media.OfferSitePhoto(session.Player, id, bytes, Allowed))
                    {
                        transfer = id;
                        size = bytes.Length;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Expose the same unavailable result for hidden and absent images.
            SiteFailure(ex);
        }
        if (session.SiteEpoch == epoch && HasSiteAccess(device, session))
            _ui.ServerSendUiMessage(device, UiKey, new TwinkerImageOffer(req.Request, transfer, size), session.Actor);
    }

    private async Task ServeModeratorPhoto(LagoonAdminBrowserEui browser, SiteRequest req)
    {
        var player = browser.Player;
        var moderator = "admin:" + player.UserId.UserId;
        bool Allowed() => SecureCredentials && MayModerate(browser);
        int transfer = 0, size = 0;
        try
        {
            if (req.Site is 12 or 14 or 15 or 16 && req.Target != "gallery" && Allowed() && _media.CanOfferSitePhoto(player))
            {
                var store = Sites;
                var bytes = await store.Run(() => req.Site switch
                {
                    14 => store.BredditImage(req, moderate: true),
                    15 => store.DLChatModeratorImage(req, moderator),
                    16 => store.ReadNewsModerationPhoto(req),
                    _ => store.ReadPhoto(req, null, moderate: true),
                });
                var id = ++_nextOperationId;
                if (_media.OfferSitePhoto(player, id, bytes, Allowed))
                {
                    transfer = id;
                    size = bytes.Length;
                }
            }
        }
        catch (Exception ex)
        {
            SiteFailure(ex);
        }
        if (MayModerate(browser))
            browser.SendMessage(new TwinkerAdminImageOffer(req.Request, transfer, size));
    }
}
