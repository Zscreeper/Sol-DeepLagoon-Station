using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Network;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    // This is a local OS feature, independent of browser login and LagoonNet coverage.
    private readonly Dictionary<INetChannel, CredentialGrant> _wallpaperPrompts = new();

    private sealed partial class UiSession
    {
        public int AppearanceProfile = -1;
        public int AppearanceTier;
        public int AppearanceEpoch;
        public bool AppearanceBusy;
        public bool AppearanceOpened;
        public int AppearanceRequests;
        public TimeSpan AppearanceWindow;
        public TimeSpan NextAppearanceCheck;
        public TimeSpan NextWallpaperImport;
        public StagedPhoto? Wallpaper;
    }

    private int DesktopTier(UiSession session) =>
        GuestProfile(session) > 0 ? _chatSupporters.GetProductTier(session.Player) : 0;

    private void ForgetAppearance(UiSession session)
    {
        Interlocked.Increment(ref session.AppearanceEpoch);
        session.AppearanceOpened = false;
        session.Wallpaper = null;
        foreach (var (channel, prompt) in _wallpaperPrompts)
        {
            if (prompt.Session == session)
                _wallpaperPrompts.Remove(channel);
        }
    }

    private void CheckAppearance(EntityUid device, UiSession session)
    {
        // The character binding can change on an existing body. Invalidate queued
        // work immediately. Only the more expensive entitlement check is periodic.
        if (session.AppearanceProfile < 0)
            return;
        var profile = GuestProfile(session);
        if (profile == session.AppearanceProfile && _timing.RealTime < session.NextAppearanceCheck)
            return;
        session.NextAppearanceCheck = _timing.RealTime + TimeSpan.FromSeconds(1);
        if (session.Wallpaper is { } stage && stage.Until <= _timing.RealTime)
            session.Wallpaper = null;
        var tier = DesktopTier(session);
        if (tier == session.AppearanceTier && profile == session.AppearanceProfile)
            return;
        ForgetAppearance(session);
        session.AppearanceProfile = profile;
        session.AppearanceTier = tier;
        ReplyAppearance(device, session, 0, new { reset = true });
    }

    private bool MayStyle(EntityUid device, UiSession session) =>
        !_siteShutdown && _sessions.GetValueOrDefault(device) == session && SessionPlayerMatches(session) &&
        !HasComp<DigitalCameraComponent>(device) && _ui.IsUiOpen(device, UiKey, session.Actor) &&
        CanUseDevice(device, session.Actor);

    private void ReplyAppearance(EntityUid device, UiSession session, int request, object value)
    {
        if (MayStyle(device, session))
            _ui.ServerSendUiMessage(device, UiKey,
                new LagoonAppearanceReply(request, JsonSerializer.Serialize(value, SiteJson)), session.Actor);
    }

    private void OnAppearance(Entity<DigitalCameraGalleryComponent> ent, ref LagoonAppearanceCommand args)
    {
        if (!_sessions.TryGetValue(ent.Owner, out var session) || session.Actor != args.Actor ||
            !MayStyle(ent.Owner, session) || args.Request <= 0)
            return;
        var now = _timing.RealTime;
        if (now >= session.AppearanceWindow)
        {
            session.AppearanceWindow = now + TimeSpan.FromSeconds(1);
            session.AppearanceRequests = 0;
        }
        if (++session.AppearanceRequests > 8)
            return;
        if (session.AppearanceBusy)
        {
            ReplyAppearance(ent.Owner, session, args.Request, new { error = "busy" });
            return;
        }
        var tier = DesktopTier(session);
        var profile = GuestProfile(session);
        if (profile != session.AppearanceProfile || tier != session.AppearanceTier)
        {
            ForgetAppearance(session);
            session.AppearanceProfile = profile;
            session.AppearanceTier = tier;
            if (args.Action != LagoonAppearanceAction.Open)
            {
                ReplyAppearance(ent.Owner, session, 0, new { reset = true });
                return;
            }
        }
        if (!args.Valid(tier) || !session.AppearanceOpened && args.Action != LagoonAppearanceAction.Open)
        {
            ReplyAppearance(ent.Owner, session, args.Request, new { error = "forbidden" });
            return;
        }
        HandleAppearance(ent.Owner, session, args, new AppearanceOwner(session.Player.UserId.UserId, profile), tier);
    }

    private byte[] WallpaperSource(EntityUid device, UiSession session, int file)
    {
        if (file == -1)
        {
            if (session.Wallpaper is { } staged && staged.Until > _timing.RealTime)
                return staged.Photo.Original;
            throw new ArgumentException("missing");
        }
        return GallerySource(device, session, file);
    }

    private async void HandleAppearance(EntityUid device, UiSession session, LagoonAppearanceCommand cmd,
        AppearanceOwner owner, int tier)
    {
        session.AppearanceBusy = true;
        var epoch = session.AppearanceEpoch;
        bool Alive() => Volatile.Read(ref session.AppearanceEpoch) == epoch;
        bool Current() => Alive() && MayStyle(device, session) && GuestProfile(session) == owner.Profile &&
                          DesktopTier(session) == tier;
        try
        {
            if (cmd.Action == LagoonAppearanceAction.Import)
            {
                if (!SecureCredentials) throw new ArgumentException("offline");
                if (_timing.RealTime < session.NextWallpaperImport) throw new ArgumentException("busy");
                session.NextWallpaperImport = _timing.RealTime + TimeSpan.FromSeconds(2);
                var grant = new CredentialGrant(device, session, new SiteRequest("external", cmd.Request),
                    ++_nextGrant, _timing.RealTime + TimeSpan.FromMinutes(3));
                _wallpaperPrompts[session.Player.Channel] = grant;
                _ui.ServerSendUiMessage(device, UiKey,
                    new LagoonSitePrompt(cmd.Request, 0, "external", grant.Id), session.Actor);
                return;
            }

            if (cmd.Action == LagoonAppearanceAction.Open && owner.Profile <= 0)
            {
                session.AppearanceOpened = true;
                ReplyAppearance(device, session, cmd.Request, new
                {
                    tier, state = new DesktopAppearance(0, 0, false, []), secure = SecureCredentials, writable = false,
                });
                return;
            }
            var store = Sites;
            if (cmd.Action == LagoonAppearanceAction.Image)
            {
                if (!SecureCredentials) throw new ArgumentException("offline");
                if (!_media.CanOfferSitePhoto(session.Player)) throw new ArgumentException("busy");
                var photo = cmd.File != 0 ? WallpaperSource(device, session, cmd.File)
                    : await store.Run(() => store.Wallpaper(owner, tier, cmd));
                if (!Current()) return;
                if (IsRemovedArtwork(photo)) throw new ArgumentException("missing");
                var artEpoch = _artGeneration;
                bool Allowed() => Current() && SecureCredentials && artEpoch == _artGeneration;
                var transfer = ++_nextOperationId;
                if (!_media.OfferSitePhoto(session.Player, transfer, photo, Allowed))
                    throw new ArgumentException("busy");
                _ui.ServerSendUiMessage(device, UiKey, new LagoonAppearanceReply(cmd.Request, "{}", transfer, photo.Length),
                    session.Actor);
                return;
            }

            DesktopAppearance state;
            if (cmd.Action == LagoonAppearanceAction.Open)
                state = await store.Run(() => store.GetAppearance(owner, tier));
            else
            {
                var source = cmd.Action == LagoonAppearanceAction.Save && cmd.File != 0
                    ? WallpaperSource(device, session, cmd.File) : null;
                // Only the epoch may be read on the SQLite worker. Closing the UI,
                // changing owner or losing access increments it on the game thread.
                state = await store.Run(() => store.SaveAppearance(owner, tier, cmd, source, Alive));
                if (Current() && cmd.File == -1)
                    session.Wallpaper = null;
            }

            (object? Collection, DesktopCollectionOverride? Overrides) design = default;
            if (tier > 0)
                design = await store.Run(() => (store.DesktopCollection(owner.User.ToString(), owner.Profile), store.AppearanceOverrides(owner)));
            if (Current())
            {
                session.AppearanceOpened = true;
                ReplyAppearance(device, session, cmd.Request, new { tier, state, collection = design.Collection, appearanceOverrides = design.Overrides, secure = SecureCredentials });
            }
        }
        catch (Exception ex)
        {
            if (Current())
                ReplyAppearance(device, session, cmd.Request, new
                {
                    error = ex is ArgumentException && ex.Message is "quota" or "stale" or "missing" or "busy" or "offline" or "forbidden"
                        ? ex.Message : "unavailable",
                });
        }
        finally
        {
            session.AppearanceBusy = false;
        }
    }

    private async void CompleteWallpaperUpload(CredentialGrant grant, CameraMediaBlock block)
    {
        var (device, session, cmd, _, expires) = grant;
        var epoch = session.AppearanceEpoch;
        bool Allowed() => epoch == session.AppearanceEpoch && _timing.RealTime <= expires && SecureCredentials &&
                          MayStyle(device, session) && session.AppearanceProfile == GuestProfile(session) &&
                          session.AppearanceTier >= 2 && DesktopTier(session) == session.AppearanceTier;
        if (!Allowed())
            return;
        if (!_twinkerCodecs.Wait(0))
        {
            ReplyAppearance(device, session, cmd.Request, new { error = "busy" });
            return;
        }
        try
        {
            var photo = await Task.Run(() => TwinkerPhoto.PrepareExternal(block.Data.ToArray()));
            if (!Allowed()) return;
            session.Wallpaper = new StagedPhoto(photo, _timing.RealTime + TimeSpan.FromMinutes(10));
            ReplyAppearance(device, session, cmd.Request, new { imported = true });
        }
        catch (Exception)
        {
            if (Allowed())
                ReplyAppearance(device, session, cmd.Request, new { error = "invalid_photo" });
        }
        finally
        {
            _twinkerCodecs.Release();
        }
    }
}
