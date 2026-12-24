using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.Art;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    internal int RoomFrameGeneration => unchecked((_siteStore?.DriveGeneration ?? 0) + _artGeneration + (_artVisibility.Ready ? 1 : 0));

    private LagoonRoomMediaKind RoomKind(EntityUid device) =>
        TryComp<LagoonRoomMediaComponent>(device, out var surface) ? surface.Kind : LagoonRoomMediaKind.None;

    private bool CanUseRoomSurface(EntityUid device, EntityUid actor) =>
        Transform(device).Anchored && Transform(device).GridUid is { } grid &&
        HasComp<ApartmentGridComponent>(grid) && Transform(actor).GridUid == grid;

    private async Task<bool> RouteRoomMedia(EntityUid device, UiSession session, SiteRequest req)
    {
        if (!TryComp<LagoonRoomMediaComponent>(device, out var surface))
        {
            if (req.Action.StartsWith("room_", StringComparison.Ordinal))
                throw new ArgumentException("forbidden");
            return false;
        }
        if (!HasSiteAccess(device, session) || !CanUseRoomSurface(device, session.Actor))
            throw new ArgumentException("forbidden");

        // A wall television may use the regular DeepTube viewer with its
        // normal visibility checks and playback tickets. No publishing or
        // uploads can originate from a wall surface.
        if (surface.Kind == LagoonRoomMediaKind.Television && req.Site == 13 &&
            req.Action is "page" or "channel" or "watch" or "viewed" or "media" or "login" or "logout" or "report")
        {
            if (req.Action == "media" && req.Target == "gallery")
                throw new ArgumentException("forbidden");
            return false;
        }
        if (req.Site != 20 || !req.Action.StartsWith("room_", StringComparison.Ordinal))
            throw new ArgumentException("forbidden");

        var apartments = EntityManager.System<ApartmentSystem>();
        var user = session.Player.UserId.UserId;
        var profile = GuestProfile(session);
        var epoch = session.SiteEpoch;
        var store = Sites;
        bool Current() => session.SiteEpoch == epoch && HasSiteAccess(device, session) &&
            CanUseRoomSurface(device, session.Actor);
        bool MayConfigure() => Current() && profile > 0 && GuestProfile(session) == profile &&
            surface.Owner == user && apartments.CanDecorate(session.Actor, device);
        var owner = MayConfigure();
        object response;
        switch (req.Action)
        {
            case "room_home":
                response = surface.Kind == LagoonRoomMediaKind.Frame
                    ? new { ok = true, owner, photo = surface.Photo, choices = owner
                        ? await store.Run(() => store.DriveFrames(new DriveOwner(user, profile))) : null }
                    : new { ok = true, owner, lists = await ReadRoomPlaylists(store, surface) };
                break;
            case "room_photo" when surface.Kind == LagoonRoomMediaKind.Frame:
                await SendRoomPhoto(device, session, surface, req.Request, Current);
                return true;
            case "room_set_photo" when surface.Kind == LagoonRoomMediaKind.Frame && owner:
                await SetRoomPhoto(device, surface, req.Id, new DriveOwner(user, profile), MayConfigure);
                response = new { ok = true };
                break;
            case "room_list_add" or "room_list_remove" or "room_track_add" or "room_track_remove"
                when surface.Kind == LagoonRoomMediaKind.Television && owner:
                await SetRoomMusic(device, surface, req, MayConfigure);
                response = new { ok = true };
                break;
            default:
                throw new ArgumentException("forbidden");
        }

        if (Current() && (!owner || MayConfigure()))
            ReplySite(device, session, req.Request, response);
        return true;
    }

    private static Task<object[]> ReadRoomPlaylists(LagoonSitesStore store, LagoonRoomMediaComponent surface)
    {
        var lists = surface.Playlists.Take(4).Select(list => (list.Name, Videos: list.Videos.Take(12).ToArray())).ToArray();
        return store.Run(() => lists.Select(list => (object) new
        {
            name = list.Name,
            videos = store.RoomMusicTracks(list.Videos),
        }).ToArray());
    }

    private async Task SetRoomMusic(EntityUid device, LagoonRoomMediaComponent surface, SiteRequest req, Func<bool> current)
    {
        if (surface.Busy)
            throw new ArgumentException("busy");
        if (!LagoonNoteLimits.IsValidTitle(req.Title))
            throw SiteRequest.Invalid();
        var name = req.Title.Trim();
        surface.Busy = true;
        try
        {
            var store = Sites;
            if (req.Action == "room_track_add" && (req.Id <= 0 ||
                !await store.Run(() => store.TubeCanWatch(req.Id, false, false))))
                throw new ArgumentException("not_found");
            if (!current())
                throw new ArgumentException("forbidden");

            var apartments = EntityManager.System<ApartmentSystem>();
            using var edit = apartments.BeginDecorationChange(device);
            if (edit == null)
                throw new ArgumentException("busy");

            var original = surface.Playlists;
            var lists = original.Select(list => new LagoonRoomPlaylist { Name = list.Name, Videos = list.Videos.ToList() }).ToList();
            var target = lists.FirstOrDefault(list => string.Equals(list.Name, name, StringComparison.OrdinalIgnoreCase));
            switch (req.Action)
            {
                case "room_list_add" when lists.Count < 4 && target == null:
                    lists.Add(new LagoonRoomPlaylist { Name = name });
                    break;
                case "room_list_remove" when target != null:
                    lists.Remove(target);
                    break;
                case "room_track_add" when target != null && target.Videos.Count < 12 && !target.Videos.Contains(req.Id):
                    target.Videos.Add(req.Id);
                    break;
                case "room_track_remove" when target != null && target.Videos.Remove(req.Id):
                    break;
                default:
                    throw SiteRequest.Invalid();
            }

            surface.Playlists = lists;
            if (!await apartments.SaveDecorationAsync(device))
            {
                surface.Playlists = original;
                throw new ArgumentException("busy");
            }
        }
        finally
        {
            surface.Busy = false;
        }
    }

    private async Task SetRoomPhoto(EntityUid device, LagoonRoomMediaComponent surface, long photo,
        DriveOwner owner, Func<bool> current)
    {
        if (surface.Busy)
            throw new ArgumentException("busy");
        surface.Busy = true;
        try
        {
            var room = EntityManager.System<LagoonRoomMediaSystem>();
            var apartments = EntityManager.System<ApartmentSystem>();
            var store = Sites;
            var epoch = RoomFrameGeneration;
            (string Preview, ArtworkCredit[] Credits) prepared = photo == 0 ? ("", []) :
                await PrepareRoomPhoto(store, owner, photo);
            if (!current() || epoch != RoomFrameGeneration)
                throw new ArgumentException("forbidden");
            using var edit = apartments.BeginDecorationChange(device);
            if (edit == null)
                throw new ArgumentException("busy");
            var previous = (surface.Photo, surface.PhotoProfile);
            surface.Photo = photo;
            surface.PhotoProfile = owner.Profile;
            if (!await apartments.SaveDecorationAsync(device))
            {
                (surface.Photo, surface.PhotoProfile) = previous;
                throw new ArgumentException("busy");
            }
            if (!TerminatingOrDeleted(device) && HasComputerPower(device) && epoch == RoomFrameGeneration)
                room.ShowFrame(device, surface, prepared.Preview, prepared.Credits);
        }
        finally
        {
            surface.Busy = false;
        }
    }

    internal async Task RefreshRoomFrame(EntityUid device, LagoonRoomMediaComponent surface)
    {
        if (Transform(device).GridUid is not { } grid || !HasComp<ApartmentGridComponent>(grid) ||
            !HasComputerPower(device) || !_network.HasCoverage(device))
            return;
        var id = surface.Photo;
        var profile = surface.PhotoProfile;
        var generation = RoomFrameGeneration;
        var room = EntityManager.System<LagoonRoomMediaSystem>();
        var store = Sites;
        try
        {
            var preview = await PrepareRoomPhoto(store, new DriveOwner(surface.Owner, profile), id);
            if (!TerminatingOrDeleted(device) && HasComputerPower(device) && !surface.Busy && surface.Photo == id && generation == RoomFrameGeneration)
                room.ShowFrame(device, surface, preview.Preview, preview.Credits);
        }
        catch (ArgumentException)
        {
            if (!TerminatingOrDeleted(device) && !surface.Busy && surface.Photo == id)
                room.ShowFrame(device, surface, "", []);
        }
    }

    private async Task<(string Preview, ArtworkCredit[] Credits)> PrepareRoomPhoto(LagoonSitesStore store, DriveOwner owner, long id)
    {
        var photo = await store.Run(() => ReadRoomPhoto(store, owner, id));
        if (!_drivePrintCodecs.Wait(0))
            throw new ArgumentException("busy");
        try
        {
            var result = await Task.Run(() => ArtSystem.RenderPrint(photo.Bytes));
            return (result.Preview, photo.Credits);
        }
        finally
        {
            _drivePrintCodecs.Release();
        }
    }

    private static DriveData ReadRoomPhoto(LagoonSitesStore store, DriveOwner owner, long id)
    {
        var photo = store.ReadDrive(owner, id);
        return photo.Entry.Owned && photo.Entry.Kind is "photo" or "wallpaper" ? photo : throw new ArgumentException("not_found");
    }

    private async Task SendRoomPhoto(EntityUid device, UiSession session, LagoonRoomMediaComponent surface, int request, Func<bool> current)
    {
        var id = surface.Photo;
        var profile = surface.PhotoProfile;
        if (id <= 0 || profile <= 0)
            throw new ArgumentException("not_found");
        var store = Sites;
        var generation = RoomFrameGeneration;
        var photo = await store.Run(() => ReadRoomPhoto(store, new DriveOwner(surface.Owner, profile), id));
        var transfer = ++_nextOperationId;
        bool Allowed() => current() && generation == RoomFrameGeneration && surface.Photo == id && surface.PhotoProfile == profile;
        if (!_media.OfferDrive(session.Player, transfer, photo.Bytes, Allowed))
            throw new ArgumentException("media_unavailable");
        ReplySite(device, session, request, new { ok = true, transfer });
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            ok = true,
            transfer,
            entry = new { photo.Entry.Name },
            credits = photo.Credits.Select(credit => new { key = $"{credit.Work:D}:{credit.Hash}", credit.Title, credit.Author }),
        }, SiteJson);
        _ui.ServerSendUiMessage(device, UiKey, new LagoonDriveOffer(request, transfer, photo.Bytes.Length, json), session.Actor);
    }
}
