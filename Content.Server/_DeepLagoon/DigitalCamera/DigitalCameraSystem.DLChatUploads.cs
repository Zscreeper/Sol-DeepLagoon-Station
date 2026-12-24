using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.DiscordLink;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private SharedDiscordBoostSystem _chatSupporters = default!;
    private int _nextExternalPhoto = int.MaxValue;
    private sealed record StagedPhoto(TwinkerPhoto Photo, TimeSpan Until);

    private sealed partial class UiSession
    {
        public readonly Dictionary<int, StagedPhoto> ChatStaging = new();
        public TimeSpan NextChatUpload;
    }

    private bool MayUploadDLChat(UiSession session) =>
        SecureCredentials && _chatSupporters.GetSupporterTier(session.Player) > 0;

    private TwinkerPhoto? StagedDLChatPhoto(UiSession session, int id)
    {
        if (!session.ChatStaging.TryGetValue(id, out var staged))
            return null;
        if (_timing.RealTime <= staged.Until && MayUploadDLChat(session))
            return staged.Photo;
        session.ChatStaging.Remove(id);
        return null;
    }

    private async void CompleteDLChatUpload(CredentialGrant grant, CameraMediaBlock block)
    {
        var (device, session, cmd, _, expires) = grant;
        var epoch = session.SiteEpoch;
        var login = _siteSessions.GetValueOrDefault((device, 15));
        bool Allowed() => session.SiteEpoch == epoch && login is { Revoked: false } &&
            login == _siteSessions.GetValueOrDefault((device, 15)) && HasSiteAccess(device, session) &&
            MayUploadDLChat(session) && _timing.RealTime <= expires;
        try
        {
            if (!Allowed())
                throw new ArgumentException("forbidden");
            if (!_twinkerCodecs.Wait(0))
                throw new ArgumentException("busy");
            TwinkerPhoto photo;
            try
            {
                photo = await Task.Run(() => TwinkerPhoto.PrepareExternal(block.Data.ToArray()));
            }
            finally
            {
                _twinkerCodecs.Release();
            }
            var store = Sites;
            if (!await store.Run(() => store.IsCurrent(login!.Account)) || !Allowed())
                throw new ArgumentException("forbidden");
            // Session-local handles only. No raw file, filename or local path
            // goes to the WebView, device gallery or persistent database.
            while (session.ChatStaging.Count >= 4)
                session.ChatStaging.Remove(session.ChatStaging.Keys.Max());
            var id = _nextExternalPhoto--;
            session.ChatStaging.Add(id, new StagedPhoto(photo, _timing.RealTime + TimeSpan.FromMinutes(10)));
            ReplySite(device, session, cmd.Request, new { ok = true, id });
        }
        catch (Exception ex)
        {
            if (session.SiteEpoch == epoch)
                ReplySite(device, session, cmd.Request, SiteFailure(ex));
        }
    }

    private async Task<TwinkerPhoto[]> PrepareDLChatImages(EntityUid device, UiSession session, int[] ids)
    {
        if (!_twinkerCodecs.Wait(0))
            throw new ArgumentException("busy");
        try
        {
            var staged = ids.Select(id => StagedDLChatPhoto(session, id)).ToArray();
            var sources = ids.Select((id, i) => staged[i] == null ? GallerySource(device, session, id) : null).ToArray();
            var photos = await Task.Run(() => sources.Select((bytes, i) =>
                staged[i] ?? TwinkerPhoto.Prepare(bytes!)).ToArray());
            if (!HasSiteAccess(device, session))
                throw new ArgumentException("forbidden");
            for (var i = 0; i < ids.Length; i++)
            {
                if (staged[i] == null)
                    GallerySource(device, session, ids[i]);
                else if (StagedDLChatPhoto(session, ids[i]) != staged[i])
                    throw new ArgumentException("invalid_photo");
            }
            return photos;
        }
        finally
        {
            _twinkerCodecs.Release();
        }
    }
}
