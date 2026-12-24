using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private static string PropertyCrewKey(Guid account, int profile) => $"{account:N}/{profile}";

    private static object PropertyGalleryRows(LagoonVesselProfileComponent album, Guid viewer, int profile, bool owner) =>
        album.Photos.Select(photo => new { id = photo.Id, title = photo.Title, author = photo.AuthorName,
            removable = owner || photo.Author == viewer && photo.Profile == profile }).ToArray();

    private async Task HandlePropertyGallery(EntityUid device, UiSession session, SiteRequest cmd, LagoonSitesStore store,
        int profile, int tier, bool owner, Func<bool> current)
    {
        var viewer = session.Player.UserId.UserId;
        var grid = Transform(session.Actor).GridUid;
        if (!TryComp<ParkingShuttleComponent>(grid, out var ship) || ship.Parked ||
            !TryComp<LagoonVesselProfileComponent>(grid, out var album) || album.OwnerAccount != ship.OwnerAccount ||
            album.OwnerProfile != ship.ParkingProfile)
            throw new ArgumentException("forbidden");

        var key = PropertyCrewKey(viewer, profile);
        var identity = ship.Identity;
        var albumOwner = album.OwnerAccount;
        var albumProfile = album.OwnerProfile;
        var drive = new DriveOwner(viewer, profile);
        bool Allowed() => current() && !ship.Parked && ship.Identity == identity && ship.OwnerAccount == albumOwner &&
                          ship.ParkingProfile == albumProfile && album.OwnerAccount == albumOwner && album.OwnerProfile == albumProfile &&
                          (owner || album.Crew.ContainsKey(key));
        if (!Allowed())
            throw new ArgumentException("forbidden");

        switch (cmd.Action)
        {
            case "property_photo_pick" when tier >= 1:
            {
                var rows = await store.Run(() => store.DriveFrames(drive));
                if (Allowed()) ReplySite(device, session, cmd.Request, new { ok = true, rows });
                return;
            }
            case "property_photo_add" when tier >= 1:
            {
                var authorName = MetaData(session.Actor).EntityName;
                var entry = await store.Run(() => store.ReadDrive(drive, cmd.Id).Entry);
                if (!Allowed() || DesktopTier(session) < 1 || !entry.Owned || entry.Kind is not ("photo" or "wallpaper"))
                    throw new ArgumentException("forbidden");
                if (album.Photos.Any(photo => photo.Author == viewer && photo.Profile == profile && photo.File == cmd.Id))
                    throw new ArgumentException("conflict");
                if (album.Photos.Count >= 32)
                    throw new ArgumentException("property_limit");
                album.Photos.Add(new LagoonCrewPhoto { Id = ++album.NextPhotoId, Author = viewer, Profile = profile,
                    File = cmd.Id, Title = entry.Name, AuthorName = authorName });
                break;
            }
            case "property_photo_remove":
            {
                var photo = album.Photos.FirstOrDefault(entry => entry.Id == cmd.Id);
                if (photo == null || !owner && (photo.Author != viewer || photo.Profile != profile))
                    throw new ArgumentException("forbidden");
                album.Photos.Remove(photo);
                break;
            }
            case "property_photo_open":
            {
                var photo = album.Photos.FirstOrDefault(entry => entry.Id == cmd.Id) ?? throw new ArgumentException("not_found");
                var generation = store.DriveGeneration;
                var artEpoch = _artGeneration;
                bool CanTransfer() => Allowed() && generation == store.DriveGeneration && artEpoch == _artGeneration &&
                                      album.Photos.Contains(photo);
                var data = await store.Run(() => store.ReadDrive(new DriveOwner(photo.Author, photo.Profile), photo.File));
                if (!CanTransfer() || !data.Entry.Owned || data.Entry.Kind is not ("photo" or "wallpaper"))
                    throw new ArgumentException("media_unavailable");

                var transfer = ++_nextOperationId;
                if (!_media.OfferDrive(session.Player, transfer, data.Bytes, CanTransfer))
                    throw new ArgumentException("busy");
                var metadata = JsonSerializer.Serialize(new { ok = true, transfer,
                    entry = new { Name = photo.Title, data.Entry.Kind },
                    credits = data.Credits.Select(credit => new { key = $"{credit.Work:D}:{credit.Hash}", credit.Title, credit.Author }) }, SiteJson);
                ReplySite(device, session, cmd.Request, new { ok = true, transfer });
                _ui.ServerSendUiMessage(device, UiKey, new LagoonDriveOffer(cmd.Request, transfer, data.Bytes.Length, metadata), session.Actor);
                return;
            }
            default:
                throw SiteRequest.Invalid();
        }

        await store.Run(() => { store.AuditProperty(viewer.ToString(), cmd.Action); return true; });
        if (Allowed()) ReplySite(device, session, cmd.Request, new { ok = true });
    }
}
