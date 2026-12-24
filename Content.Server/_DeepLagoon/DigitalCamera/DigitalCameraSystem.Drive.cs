using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._DeepLagoon.ShuttleParking;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.SpaceEnvironment;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private sealed partial class UiSession
    {
        public int DriveProfile;
        public int DriveTier;
        public volatile int DriveEpoch;
        public int DriveUpload;
        public int DriveProjectGeneration;
        public bool DriveBusy;
        public bool DriveDesktopReady;
        public bool DriveDesktopDirty;
        public bool DriveDesktopPending;
        public TimeSpan NextDriveTierCheck;
    }

    private void InitializeDrive() => SubscribeLocalEvent<PlayerDetachedEvent>(OnDriveActorDetached);

    private void OnDriveActorDetached(PlayerDetachedEvent args)
    {
        foreach (var session in _sessions.Values)
            if (session.Player == args.Player && session.DriveProfile > 0)
                ResetDrive(session);
    }

    private void ResetDrive(UiSession session)
    {
        session.DriveEpoch++;
        session.DriveDesktopDirty = true;
        if (session.DriveUpload > 0)
        {
            var id = session.DriveUpload;
            session.DriveUpload = 0;
            _media.Cancel(session.Actor, id);
        }
    }

    private void CheckDrive(EntityUid device, UiSession session)
    {
        if (session.DriveDesktopReady && session.DriveDesktopDirty && session.NetworkConnected && !session.DriveDesktopPending)
            PublishDriveDesktop(device, session);
        if (session.DriveProfile <= 0)
            return;
        var profile = GuestProfile(session);
        if (profile == session.DriveProfile && _timing.RealTime < session.NextDriveTierCheck)
            return;

        session.NextDriveTierCheck = _timing.RealTime + TimeSpan.FromSeconds(1);
        var tier = DesktopTier(session);
        if (profile == session.DriveProfile && tier == session.DriveTier)
            return;

        ResetDrive(session);
        session.Editor = null;
        session.DriveProfile = profile;
        session.DriveTier = tier;
        ReplySite(device, session, 0, new { drive_reset = true });
    }

    private async void PublishDriveDesktop(EntityUid device, UiSession session)
    {
        session.DriveDesktopDirty = false;
        session.DriveDesktopPending = true;
        var profile = GuestProfile(session);
        var epoch = session.DriveEpoch;
        var siteEpoch = session.SiteEpoch;
        try
        {
            if (profile <= 0)
                return;
            var owner = new DriveOwner(session.Player.UserId.UserId, profile);
            var store = Sites;
            var tier = DesktopTier(session);
            var settings = await store.Run(() => store.DriveDesktop(owner, tier));
            if (epoch != session.DriveEpoch || siteEpoch != session.SiteEpoch || GuestProfile(session) != profile ||
                !HasSiteAccess(device, session))
                return;
            session.DriveProfile = profile;
            session.DriveTier = DesktopTier(session);
            ReplySite(device, session, 0, new { drive_desktop = settings });
        }
        catch (Exception ex)
        {
            Log.Warning($"Lagoon desktop settings failed ({ex.GetType().Name}).");
        }
        finally
        {
            session.DriveDesktopPending = false;
        }
    }

    private async Task HandleDrive(EntityUid device, UiSession session, SiteRequest cmd)
    {
        var profile = GuestProfile(session);
        var tier = DesktopTier(session);
        if (profile <= 0)
        {
            ReplySite(device, session, cmd.Request, new { ok = false, error = "drive_profile" });
            return;
        }
        CheckDrive(device, session);
        session.DriveProfile = profile;
        session.DriveTier = tier;
        var exclusive = cmd.Action is "drive_read" or "drive_to_notes" or "drive_to_gallery" or "drive_open_project"
            or "drive_save_project" or "drive_print";
        if (exclusive && (session.DriveBusy || session.DriveUpload != 0))
        {
            ReplySite(device, session, cmd.Request, new { ok = false, error = "busy" });
            return;
        }

        if (exclusive)
            session.DriveBusy = true;
        var epoch = session.DriveEpoch;
        var siteEpoch = session.SiteEpoch;
        var owner = new DriveOwner(session.Player.UserId.UserId, profile);
        var ownerName = Name(session.Actor);
        var store = Sites;
        bool Alive() => !_siteShutdown && session.DriveEpoch == epoch && session.SiteEpoch == siteEpoch;
        bool Current() => Alive() && HasSiteAccess(device, session) && GuestProfile(session) == profile;
        bool Writable() => Current() && DesktopTier(session) == tier;
        void Reply(object result)
        {
            if (Current())
                ReplySite(device, session, cmd.Request, result);
        }

        try
        {
            object response;
            switch (cmd.Action)
            {
                case "drive_settings":
                    response = new { ok = true, state = await store.Run(() => store.DriveDesktop(owner, tier)) };
                    break;
                case "drive_settings_save":
                    response = new { ok = true, state = await store.Run(() => store.SetDriveDesktop(owner, tier, cmd, Alive)) };
                    break;
                case "drive_print_credits":
                    response = await store.Run(() => store.DrivePrintCredits(owner));
                    break;
                case "drive_print":
                    response = await PrintDriveFile(device, session, owner, ownerName, cmd, Current, Alive);
                    break;
                case "drive_gallery" or "drive_exhibit":
                    response = await store.Run(() => store.ManageDriveExhibit(owner, tier, cmd, Alive));
                    break;
                case "drive_frames":
                    response = new { ok = true, rows = await store.Run(() => store.DriveFrames(owner)) };
                    break;
                case "drive_widgets":
                    if ((uint) cmd.Offset > 255)
                        throw SiteRequest.Invalid();
                    var headlines = (cmd.Offset & 4) != 0 ? await store.Run(store.DriveNews) : null;
                    var readsTwinker = (cmd.Offset & 8) != 0;
                    session.ReadingTwinker |= readsTwinker;
                    var twinker = readsTwinker ? await store.Run(store.DriveWidgetTwinker) : null;
                    var notes = (cmd.Offset & 32) != 0 ? await store.Run(() => store.DriveWidgetNotes(owner)) : null;
                    var market = (cmd.Offset & 2) != 0
                        ? await DeepTradeMarket(new SiteRequest("market", Asset: "contrib", Units: 1, Period: 0), null, false) : null;
                    var events = (cmd.Offset & 16) != 0 ? await store.Run(store.PublishedEventAnnouncements) : null;
                    var ships = (cmd.Offset & 64) != 0 && Current()
                        ? await EntityManager.System<ParkingSystem>().WidgetVessels(owner.User, owner.Profile) : null;
                    var weather = (cmd.Offset & 128) != 0 && Current() &&
                                  TryComp<SpaceExposureComponent>(Transform(session.Actor).GridUid, out var weatherSensor)
                        ? new { dust = weatherSensor.Dust > 0f, plasma = weatherSensor.Plasma > 0f, radiation = weatherSensor.Radiation > 0f } : null;
                    response = new { ok = true, headlines, market, twinker, notes, events, ships, weather,
                        date = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                    break;
                case "drive_list":
                    response = await store.Run(() => store.ListDrive(owner, tier, cmd.Id, cmd.Before));
                    break;
                case "drive_shared":
                    response = await store.Run(() => store.DriveShared(owner, cmd.Before));
                    break;
                case "drive_lookup":
                    response = await store.Run(() => store.LookupDriveLink(owner, cmd.Token));
                    break;
                case "drive_text":
                    response = await store.Run(() => store.StoreDriveText(owner, ownerName, tier, cmd, Alive));
                    break;
                case "drive_folder":
                {
                    var id = await store.Run(() => store.WriteDrive(owner, ownerName, tier, cmd.Before, 0, cmd.Title,
                        "folder", [], 0, false, [], Alive));
                    response = new { ok = true, id };
                    break;
                }
                case "drive_import_note":
                {
                    if (!TryGetNote(device, cmd.File, out var title, out var body))
                        throw new ArgumentException("not_found");
                    response = await store.Run(() => store.StoreDriveText(owner, ownerName, tier,
                        cmd with { Kind = "note", Id = 0, Title = title, Text = body }, Alive));
                    break;
                }
                case "drive_import_media":
                {
                    if (!FindTubeMedia(device, session, cmd.File, out var media))
                        throw new ArgumentException("not_found");
                    var kind = media.Video ? "video" : cmd.Kind == "wallpaper" ? "wallpaper" : "photo";
                    var id = await store.Run(() => store.WriteDrive(owner, ownerName, tier, cmd.Before, 0, cmd.Title,
                        kind, media.Bytes, media.DurationMs, media.ArtworkSize,
                        media.HasArtworkCredits ? ArtworkCredits.Read(media.Bytes) : [], Alive));
                    response = new { ok = true, id };
                    break;
                }
                case "drive_read":
                case "drive_to_notes":
                case "drive_to_gallery":
                case "drive_open_project":
                {
                    var generation = store.DriveGeneration;
                    var artEpoch = _artGeneration;
                    var entry = await store.Run(() => store.ReadDrive(owner, cmd.Id, cmd.Token));
                    if (!Current() || generation != store.DriveGeneration || artEpoch != _artGeneration)
                        throw new ArgumentException("media_unavailable");
                    if (cmd.Action == "drive_to_notes")
                    {
                        if (entry.Entry.Kind is not ("document" or "note" or "template") ||
                            !_sessions.ContainsKey(device) ||
                            _noteCount >= LagoonNoteLimits.MaxTotalNotes ||
                            _deviceNotes.TryGetValue(device, out var existing) && existing.Count >= LagoonNoteLimits.MaxNotesPerDevice)
                            throw new ArgumentException("drive_device_full");
                        var note = ApplyNoteCommand(device, session, new LagoonNoteCommandMessage(
                            LagoonNoteAction.Create, 1, 0, entry.Entry.Name, LagoonSitesStore.DecodeDriveText(entry.Bytes)));
                        if (note.Result != LagoonNoteResult.Success)
                            throw new ArgumentException("drive_device_full");
                        response = new { ok = true, id = note.Id, title = note.Title };
                    }
                    else if (cmd.Action == "drive_to_gallery")
                    {
                        if (entry.Entry.Kind is not ("photo" or "video" or "wallpaper") ||
                            !TryComp<DigitalCameraGalleryComponent>(device, out var gallery))
                            throw new ArgumentException("invalid_request");
                        var id = AddCapture((device, gallery), entry.Bytes, entry.Entry.Kind == "video",
                            entry.Entry.Duration, entry.Entry.Artwork, entry.Credits.Length > 0, entry.Entry.Name);
                        if (id == 0)
                            throw new ArgumentException("drive_device_full");
                        RefreshGallery(device);
                        response = new { ok = true, id };
                    }
                    else if (entry.Entry.Kind is "document" or "note" or "template")
                        response = new { ok = true, entry = entry.Entry, text = LagoonSitesStore.DecodeDriveText(entry.Bytes) };
                    else
                    {
                        if (cmd.Action == "drive_open_project" && entry.Entry.Kind != "project")
                            throw new ArgumentException("forbidden");
                        var transfer = ++_nextOperationId;
                        // Asset delivery shares the credit-driven media channel.
                        // Revocation and ownership changes stop every later block.
                        bool Allowed() => Alive() && session.NetworkConnected && SessionPlayerMatches(session) &&
                            GuestProfile(session) == profile && _ui.IsUiOpen(device, UiKey, session.Actor) &&
                            generation == store.DriveGeneration && artEpoch == _artGeneration;
                        if (!_media.OfferDrive(session.Player, transfer, entry.Bytes, Allowed))
                            throw new ArgumentException("busy");
                        if (cmd.Action == "drive_open_project")
                        {
                            session.Editor = new EditorSession(entry.Entry.Artwork, entry.Credits);
                            session.DriveProjectGeneration = generation;
                        }
                        var json = System.Text.Json.JsonSerializer.Serialize(new { ok = true, transfer, entry = entry.Entry,
                            credits = entry.Credits.Select(credit => new { key = $"{credit.Work:D}:{credit.Hash}", credit.Title, credit.Author }) }, SiteJson);
                        Reply(new { ok = true, transfer });
                        _ui.ServerSendUiMessage(device, UiKey, new LagoonDriveOffer(cmd.Request, transfer, entry.Bytes.Length, json),
                            session.Actor);
                        return;
                    }
                    break;
                }
                case "drive_notes":
                    response = new { ok = true, rows = GetNotes(device).Select(note => new { note.Id, note.Title }) };
                    break;
                case "drive_save_project":
                {
                    if (tier < 3 || !SecureCredentials || session.Capture != null || session.Editor is not { } editor ||
                        !EditorSourcesCurrent(device, session, editor))
                        throw new ArgumentException("forbidden");
                    var upload = ++_nextOperationId;
                    var artGeneration = _artGeneration;
                    session.DriveUpload = upload;
                    if (!_media.ExpectDriveUpload(session.Actor, upload, bytes =>
                    {
                        if (session.DriveUpload != upload)
                            return;
                        session.DriveUpload = 0;
                        if (bytes == null || !Writable() || artGeneration != _artGeneration ||
                            session.Editor != editor || !EditorSourcesCurrent(device, session, editor))
                        {
                            DriveUploadResult(device, session, upload, false, "media_unavailable");
                            return;
                        }
                        SaveDriveProject(device, session, cmd, owner, ownerName, tier, editor, upload, bytes,
                            () => Alive() && artGeneration == _artGeneration, Writable);
                    }, () => Alive() && session.NetworkConnected && SessionPlayerMatches(session) &&
                        GuestProfile(session) == profile))
                    {
                        session.DriveUpload = 0;
                        throw new ArgumentException("busy");
                    }
                    _ui.ServerSendUiMessage(device, UiKey, new LagoonDriveGrant(cmd.Request, upload), session.Actor);
                    return;
                }
                case "drive_delete" or "drive_rename" or "drive_move" or "drive_link" or "drive_share" or "drive_shares":
                    response = await store.Run(() => store.MutateDrive(owner, tier, cmd, Alive));
                    break;
                default:
                    throw SiteRequest.Invalid();
            }
            Reply(response);
        }
        catch (ArgumentException ex) when (ex.Message.StartsWith("drive_", StringComparison.Ordinal))
        {
            Reply(new { ok = false, error = ex.Message });
        }
        finally
        {
            if (exclusive)
                session.DriveBusy = false;
        }
    }

    private async void SaveDriveProject(EntityUid device, UiSession session, SiteRequest cmd, DriveOwner owner,
        string ownerName, int tier, EditorSession editor, int upload, byte[] bytes, Func<bool> alive, Func<bool> current)
    {
        session.DriveBusy = true;
        try
        {
            var store = Sites;
            var sources = EditorCredits(editor);
            await Task.Run(() => DriveProject.Validate(bytes));
            if (!current() || !EditorSourcesCurrent(device, session, editor))
                return;
            var id = await store.Run(() => store.WriteDrive(owner, ownerName, tier, cmd.Before, cmd.Id,
                cmd.Title, "project", bytes, 0, editor.ArtworkSize, sources, alive));
            if (current())
            {
                if (editor.FromProject)
                    session.DriveProjectGeneration = store.DriveGeneration;
                DriveUploadResult(device, session, upload, true, "", id);
            }
        }
        catch (ArgumentException ex)
        {
            if (current())
                DriveUploadResult(device, session, upload, false, ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error($"Lagoon Drive project save failed ({ex.GetType().Name}).");
            if (current())
                DriveUploadResult(device, session, upload, false, "busy");
        }
        finally
        {
            session.DriveBusy = false;
        }
    }

    private void DriveUploadResult(EntityUid device, UiSession session, int transfer, bool ok, string error, long id = 0)
    {
        if (HasSiteAccess(device, session))
            _ui.ServerSendUiMessage(device, UiKey, new LagoonDriveUploadResult(transfer, ok, error, id), session.Actor);
    }
}
