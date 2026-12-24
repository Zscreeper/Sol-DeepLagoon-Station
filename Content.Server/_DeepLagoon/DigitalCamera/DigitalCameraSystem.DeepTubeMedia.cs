using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    // Do not let a burst of HDD reads pin an unbounded queue of full-length WebMs.
    private readonly SemaphoreSlim _tubeReads = new(8);

    private bool FindTubeMedia(EntityUid pc, UiSession session, int id, out MediaBlob blob)
    {
        if (TryGetMedia(pc, id, out blob))
            return true;
        return session.PairedCamera is { } camera && CanUseCamera(camera, session.Actor) &&
            TryGetMedia(camera, id, out blob);
    }

    private MediaBlob TubeVideoFile(EntityUid pc, UiSession session, int file)
    {
        if (file <= 0 || !FindTubeMedia(pc, session, file, out var item) || !item.Video)
            throw new ArgumentException("invalid_video");
        return item;
    }

    private void SendTubeGallery(EntityUid pc, UiSession session, int request)
    {
        var rows = new List<object>();
        void Add(EntityUid source, bool camera)
        {
            foreach (var file in GetFiles(source))
                rows.Add(new { id = file.Id, video = file.Video, size = file.Size, ms = file.DurationMs, camera });
        }
        Add(pc, false);
        if (session.PairedCamera is { } paired && CanUseCamera(paired, session.Actor))
            Add(paired, true);
        var issue = TubeStartIssue(pc, session.Actor);
        ReplySite(pc, session, request, new
        {
            ok = true, rows, ready = issue == "", issue,
            stream_title = _computerLinks.GetValueOrDefault(pc)?.Title ?? "",
            active_id = _tubeBroadcasts.FirstOrDefault(x => x.Value.Device == pc).Key,
        });
    }

    private async Task GrantTubeStill(EntityUid pc, UiSession session, SiteRequest req, SiteLogin login)
    {
        var epoch = session.SiteEpoch;
        if (!SecureCredentials || session.Capture != null || (req.Id > 0) == (req.File > 0))
            throw new ArgumentException("invalid_video");
        var store = Sites;
        var actorUid = session.Player.UserId.UserId.ToString();
        if (!await store.Run(() => !store.TubeBlocked(login.Account, actorUid) &&
                (req.File > 0 || store.TubeCanWatch(req.Id, false, false))) ||
            !CurrentTubeUser(pc, session, login, epoch))
            throw new ArgumentException("forbidden");
        if (req.File > 0)
            TubeVideoFile(pc, session, req.File);
        if (session.Frame is { } old)
            _media.Cancel(session.Actor, old.Grant);
        var grant = ++_nextOperationId;
        var pending = new TubeStill(grant, login.Id, req.File, req.Id, _timing.RealTime + TimeSpan.FromSeconds(60), null);
        if (!_media.ExpectUpload(session.Actor, grant, false, 0, bytes =>
            {
                if (session.Frame != pending)
                    return;
                session.Frame = bytes != null && pending.Until >= _timing.RealTime &&
                    CurrentTubeUser(pc, session, login, epoch) ? pending with { Bytes = bytes } : null;
            }))
            throw new ArgumentException("busy");
        session.Frame = pending;
        _ui.ServerSendUiMessage(pc, UiKey, new DeepTubeFrameGrant(req.Request, grant), session.Actor);
    }

    private async Task<TubeAssets> PrepareTubeAssets(SiteRequest req, EntityUid pc, UiSession session, SiteLogin login)
    {
        if (req.Action is not ("publish" or "start" or "edit" or "channel_save"))
            return new TubeAssets();
        var video = req.Action == "publish" ? TubeVideoFile(pc, session, req.File) : null;
        var channel = req.Action == "channel_save";
        var avatar = channel && req.Avatar > 0 ? GallerySource(pc, session, req.Avatar) : null;
        byte[]? cover = req.Cover > 0 ? GallerySource(pc, session, req.Cover) : null;
        if (req.Cover == -2)
        {
            if (session.Frame is not { Bytes: { } frame } still || still.Login != login.Id ||
                still.Until < _timing.RealTime || (req.Action == "publish"
                    ? still.File != req.File || still.Video != 0
                    : req.Action != "edit" || still.Video != req.Id || still.File != 0))
                throw new ArgumentException("invalid_photo");
            cover = frame;
        }
        if (avatar == null && cover == null)
            return new TubeAssets(video?.Bytes, video?.DurationMs ?? 0);

        if (!_twinkerCodecs.Wait(0))
            throw new ArgumentException("busy");
        try
        {
            var assets = await Task.Run(() =>
            {
                byte[]? photo = null;
                if (cover != null && channel)
                    photo = TwinkerPhoto.Prepare(cover, "cover", req.CoverX, req.CoverY, req.CoverZoom).Original;
                else if (cover != null)
                    photo = PrepareTubeCover(cover);
                var portrait = avatar == null ? null :
                    TwinkerPhoto.Prepare(avatar, "avatar", req.AvatarX, req.AvatarY, req.AvatarZoom).Original;
                return new TubeAssets(video?.Bytes, video?.DurationMs ?? 0, portrait, photo);
            });
            if (!HasSiteAccess(pc, session))
                throw new ArgumentException("forbidden");
            if (video != null)
                TubeVideoFile(pc, session, req.File);
            if (avatar != null)
                GallerySource(pc, session, req.Avatar);
            if (req.Cover > 0)
                GallerySource(pc, session, req.Cover);
            return assets;
        }
        finally
        {
            _twinkerCodecs.Release();
        }
    }

    internal static byte[] PrepareTubeCover(byte[] cover)
    {
        // Gallery photos and captured frames have already been validated and normalized.
        var size = new Size(CameraMediaLimits.Width, CameraMediaLimits.Height);
        if (Image.Identify(cover).Size == size)
            return cover;

        using var image = Image.Load(cover);
        image.Mutate(op => op.Resize(new ResizeOptions { Mode = ResizeMode.Crop, Size = size }));
        using var output = new System.IO.MemoryStream();
        image.Save(output, new JpegEncoder { Quality = 90, SkipMetadata = true });
        return ArtworkCredits.Combine(output.ToArray(), [cover]);
    }

    internal static TimeSpan DeepTubeViewDelay(int ms) =>
        TimeSpan.FromMilliseconds(Math.Clamp(ms, 1, 20000) / 2.0);

    // Every transfer stays on the channel on which it was requested. Stop offering
    // further blocks when an admin loses permission, the device changes hands or
    // a source is removed. No viewer is added to the tripod's PVS.
    private async Task ServeTubeMedia(SiteRequest req, EntityUid pc, UiSession? session, SiteLogin? login,
        LagoonAdminBrowserEui? admin)
    {
        var user = admin?.Player ?? session!.Player;
        var epoch = session?.SiteEpoch ?? 0;
        var store = Sites;
        var generation = store.TubeGeneration;
        var artGeneration = _artGeneration;
        var live = req.Target == "segment";
        var gallery = req.Target == "gallery";
        var video = req.Target == "video" || live;
        var sequence = 0;
        var size = 0;
        var transfer = 0;
        var status = "unavailable";
        bool Current()
        {
            if (_siteShutdown || !SecureCredentials)
                return false;
            if (admin != null)
                return MayModerate(admin) && !gallery;
            if (session == null || session.SiteEpoch != epoch || !session.NetworkConnected ||
                _sessions.GetValueOrDefault(pc) != session || !SessionPlayerMatches(session) ||
                !_ui.IsUiOpen(pc, UiKey, session.Actor) || login is { Revoked: true } ||
                _siteSessions.GetValueOrDefault((pc, 13)) != login)
                return false;
            if (gallery)
                return login != null && req.Id is > 0 and <= int.MaxValue &&
                    FindTubeMedia(pc, session, (int) req.Id, out _);
            return true;
        }

        bool Permitted() => Current() && (video || admin != null || _artGeneration == artGeneration) && (live ? TubeSignal(req.Id) : gallery || store.TubeGeneration == generation);
        try
        {
            if (req.Id <= 0 || !Current() || req.After > int.MaxValue)
                throw new ArgumentException("not_found");
            byte[]? bytes = null;
            var duration = 0;
            if (!_media.CanOfferTube(user))
                status = "busy";
            else if (live)
            {
                if (!_tubeBroadcasts.ContainsKey(req.Id))
                    status = "ended";
                else if (!TubeSignal(req.Id))
                    status = "signal";
                else
                {
                    (sequence, bytes) = LatestTubeSegment(req.Id, (int) req.After);
                    status = "wait";
                    if (admin != null && bytes != null && req.After == 0)
                    {
                        var moderator = "admin:" + user.UserId.UserId;
                        await store.Run(() => store.AuditTubePreview(moderator, req.Id, true));
                    }
                }
            }
            else if (gallery)
            {
                if (session != null && FindTubeMedia(pc, session, (int) req.Id, out var file))
                {
                    bytes = file.Bytes;
                    video = file.Video;
                }
            }
            else if (!_tubeReads.Wait(0))
                status = "busy";
            else
            {
                try
                {
                    var moderator = admin == null ? null : "admin:" + user.UserId.UserId;
                    var data = await store.Run(() =>
                    {
                        var buffer = store.TubeMedia(req.Target, req.Id, admin != null);
                        if (moderator != null && req.Target == "video")
                            store.AuditTubePreview(moderator, req.Id, false);
                        return (buffer, duration: req.Target == "video" && admin == null ? store.TubeDuration(req.Id) : 0,
                            generation: store.TubeGeneration);
                    });
                    (bytes, duration, generation) = data;
                }
                finally
                {
                    _tubeReads.Release();
                }
            }
            if (bytes != null && (session == null || HasSiteAccess(pc, session)) && Permitted())
            {
                var id = ++_nextOperationId;
                void Delivered(bool ok)
                {
                    if (ok && session != null && duration > 0 && Permitted())
                    {
                        var now = _timing.RealTime;
                        session.Ticket = new TubeTicket(req.Id, now + DeepTubeViewDelay(duration), now + TimeSpan.FromMinutes(10));
                    }
                }
                if (_media.OfferTube(user, id, bytes, video, Permitted, duration > 0 ? Delivered : null))
                {
                    transfer = id;
                    size = bytes.Length;
                    status = "ok";
                }
                else
                    status = "busy";
            }
        }
        catch (Exception ex)
        {
            SiteFailure(ex);
        }
        var offer = new DeepTubeOffer(req.Request, transfer, size, video, sequence, status);
        if (admin != null && MayModerate(admin))
            admin.SendMessage(new DeepTubeAdminOffer(offer));
        else if (session != null && CurrentTubeUser(pc, session, login, epoch))
            _ui.ServerSendUiMessage(pc, UiKey, offer, session.Actor);
    }
}
