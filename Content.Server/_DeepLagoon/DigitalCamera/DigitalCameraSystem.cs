using Content.Server.Administration.Logs;
using Content.Server.GameTicking;
using Content.Server.Interaction;
using Content.Server.Power.Components;
using Content.Server.PowerCell;
using Content.Shared._DeepLagoon.Apartments;
using Content.Shared._DeepLagoon.Art;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.ActionBlocker;
using Content.Shared.GameTicking;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.PowerCell.Components;
using Content.Shared.UserInterface;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem : EntitySystem
{
    [Dependency] private readonly CameraMediaSystem _media = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private readonly InteractionSystem _interaction = default!;
    [Dependency] private readonly PowerCellSystem _powerCell = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly ActivatableUISystem _activation = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const DigitalCameraUiKey UiKey = DigitalCameraUiKey.Key;
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan BatteryUpdateInterval = TimeSpan.FromSeconds(1);

    private sealed partial class UiSession(EntityUid actor, ICommonSession player, TimeSpan now)
    {
        public readonly EntityUid Actor = actor;
        public readonly ICommonSession Player = player;
        public EntityUid? PairedCamera;
        public Capture? Capture;
        public int DownloadId;
        public (bool Mounted, bool Ready, string? Title) StreamAvailability;
        public string StreamIssue = "";
        public int DownloadFileId;
        public int ScannedArtwork;
        public int Battery = -1;
        public TimeSpan LastCharge = now;
        public TimeSpan NextBatteryUpdate = now;
        public TimeSpan NextRefresh;
    }

    private readonly Dictionary<EntityUid, UiSession> _sessions = new();
    private readonly List<EntityUid> _sessionDevices = new();
    private TimeSpan _nextUpdate;
    private int _nextOperationId;
    private bool _roundEnded;

    public override void Initialize()
    {
        InitializeTripods();
        InitializeLaptops();
        InitializeNotes();
        InitializeDrive();
        InitializeBrowser();
        InitializeSites();

        Subs.BuiEvents<DigitalCameraGalleryComponent>(UiKey, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpen);
            subs.Event<BoundUIClosedEvent>(OnClose);
            subs.Event<CameraCommandMessage>(OnCommand);
            subs.Event<LagoonAppearanceCommand>(OnAppearance);
        });

        SubscribeLocalEvent<DigitalCameraGalleryComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<DigitalCameraGalleryComponent, BoundUserInterfaceMessageAttempt>(OnMessageAttempt);
        SubscribeLocalEvent<DigitalCameraGalleryComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<DigitalCameraGalleryComponent, PowerChangedEvent>(OnComputerPowerChanged);
        SubscribeLocalEvent<DigitalCameraGalleryComponent, ComponentShutdown>(OnGalleryShutdown);

        SubscribeLocalEvent<DigitalCameraComponent, GotUnequippedHandEvent>(OnHandUnequipped);
        SubscribeLocalEvent<DigitalCameraComponent, HandDeselectedEvent>(OnHandDeselected);
        SubscribeLocalEvent<DigitalCameraComponent, PowerCellChangedEvent>(OnCellChanged);
        SubscribeLocalEvent<RoundEndedEvent>(_ => EndRound());
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ResetRound());
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevelChanged);
    }

    public override void Shutdown()
    {
        ResetTubeSources();
        ShutdownBrowser();
        ShutdownSites();
        base.Shutdown();
    }

    private bool CanControl(EntityUid actor, EntityUid device)
    {
        return !_roundEnded && !TerminatingOrDeleted(device) && HasComp<ActorComponent>(actor) &&
            _actionBlocker.CanComplexInteract(actor) && _actionBlocker.CanInteract(actor, device);
    }

    private bool IsActiveHand(EntityUid actor, EntityUid item)
        => _hands.TryGetActiveItem(actor, out var held) && held == item;

    private bool CanUseCamera(EntityUid camera, EntityUid actor)
        => CanControl(actor, camera) && IsActiveHand(actor, camera) && HasCameraPower(camera);

    private bool CanUseDevice(EntityUid device, EntityUid actor)
    {
        if (HasComp<DigitalCameraComponent>(device))
            return CanUseCamera(device, actor);

        if (HasComp<LagoonLaptopComponent>(device))
            return HasComputerPower(device) && CanControlLaptop(device, actor);

        if (HasComp<ApartmentTerminalComponent>(device))
            return CanUseApartmentWorkshop(device, actor);

        return CanControl(actor, device) && HasComputerPower(device) &&
            _interaction.InRangeUnobstructed(actor, device) &&
            (RoomKind(device) == LagoonRoomMediaKind.None || CanUseRoomSurface(device, actor));
    }

    private bool HasComputerPower(EntityUid device)
        => TryComp<LagoonLaptopComponent>(device, out var laptop)
            ? laptop.Open && HasCameraPower(device)
            : TryComp<ApcPowerReceiverComponent>(device, out var receiver) && receiver.Powered;

    private bool HasCameraPower(EntityUid camera)
        => _powerCell.TryGetBatteryFromSlot(camera, out var battery) && battery.CurrentCharge > 0;

    private int GetBattery(EntityUid camera)
    {
        if (!_powerCell.TryGetBatteryFromSlot(camera, out var battery) || battery.MaxCharge <= 0)
            return 0;

        return Math.Clamp((int) Math.Ceiling(100 * battery.CurrentCharge / battery.MaxCharge), 0, 100);
    }

    private void OnOpenAttempt(EntityUid device, DigitalCameraGalleryComponent component, ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (HasComp<LagoonLaptopComponent>(device))
        {
            if (TrySetLaptopLid(device, args.User, true))
            {
                if (HasCameraPower(device))
                    return;

                _popup.PopupEntity(Loc.GetString("dl-laptop-no-power"), device, args.User);
            }

            args.Cancel();
            return;
        }

        if (CanUseDevice(device, args.User))
            return;

        if (HasComp<DigitalCameraComponent>(device) && !HasCameraPower(device))
            _popup.PopupEntity(Loc.GetString("dl-camera-no-power"), device, args.User);
        args.Cancel();
    }

    private void OnMessageAttempt(Entity<DigitalCameraGalleryComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (!Equals(args.UiKey, UiKey))
            return;

        if (RoomKind(ent.Owner) != LagoonRoomMediaKind.None &&
            args.Message is not (LagoonSiteMessage or CameraCommandMessage { Action: CameraAction.Refresh }))
        {
            args.Cancel();
            return;
        }

        _sessions.TryGetValue(ent, out var session);
        if (CanUseDevice(ent, args.Actor) && (session == null || session.Actor == args.Actor))
            return;

        if (session != null && session.Actor == args.Actor &&
            args.Message is CameraCommandMessage { Action: CameraAction.Photo or CameraAction.Record } &&
            HasComp<DigitalCameraComponent>(ent) && CanControl(args.Actor, ent) && IsActiveHand(args.Actor, ent) &&
            !HasCameraPower(ent))
            Notice(ent, session, "dl-camera-no-power");

        args.Cancel();
    }

    private void OnOpen(Entity<DigitalCameraGalleryComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (!TryComp<ActorComponent>(args.Actor, out var actor) || actor.PlayerSession.AttachedEntity != args.Actor ||
            !CanUseDevice(ent, args.Actor) ||
            _sessions.TryGetValue(ent, out var existing) && existing.Actor != args.Actor)
        {
            _ui.CloseUi(ent.Owner, UiKey, args.Actor);
            return;
        }

        if (HasComp<DigitalCameraComponent>(ent))
            UnpairCamera(ent);

        if (existing != null && existing.Player != actor.PlayerSession)
        {
            RemoveSession(ent);
            existing = null;
        }

        var session = existing ?? new UiSession(args.Actor, actor.PlayerSession, _timing.CurTime);
        _sessions[ent] = session;
        if (TryComp<ActivatableUIComponent>(ent, out var activatable) &&
            activatable.SingleUser && activatable.CurrentSingleUser != args.Actor)
            _activation.SetCurrentSingleUser(ent, args.Actor, activatable);

        SendState(ent, session);
    }

    private void OnClose(Entity<DigitalCameraGalleryComponent> ent, ref BoundUIClosedEvent args)
    {
        if (_sessions.TryGetValue(ent, out var session) && session.Actor == args.Actor)
            RemoveSession(ent);
    }

    private void OnInteractUsing(Entity<DigitalCameraGalleryComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || HasComp<DigitalCameraComponent>(ent) || RoomKind(ent.Owner) != LagoonRoomMediaKind.None)
            return;

        if (TryComp<ArtCanvasComponent>(args.Used, out var art))
        {
            args.Handled = true;
            ScanArtwork(ent, args.Used, art, args.User);
            return;
        }

        if (!HasComp<DigitalCameraComponent>(args.Used))
            return;

        args.Handled = true;
        if (!CanUseDevice(ent, args.User) || !CanUseCamera(args.Used, args.User))
        {
            var message = HasComp<LagoonLaptopComponent>(ent) ? "dl-laptop-pair-unavailable" : "dl-camera-pair-unavailable";
            _popup.PopupEntity(Loc.GetString(message), ent, args.User);
            return;
        }

        if (_sessions.TryGetValue(ent, out var existing) && existing.Actor != args.User)
        {
            _popup.PopupEntity(Loc.GetString("machine-already-in-use", ("machine", ent.Owner)), ent, args.User);
            return;
        }

        if (!_ui.TryOpenUi(ent.Owner, UiKey, args.User) || !_sessions.TryGetValue(ent, out var session))
            return;

        _ui.CloseUi(args.Used, UiKey, args.User);
        UnpairCamera(args.Used, ent);
        session.PairedCamera = args.Used;
        LinkCamera(ent, args.Used);
        session.LastCharge = _timing.CurTime;
        SendState(ent, session, openImport: true);
    }

    private void OnHandUnequipped(Entity<DigitalCameraComponent> ent, ref GotUnequippedHandEvent args)
        => LoseCameraAccess(ent);

    private void OnHandDeselected(Entity<DigitalCameraComponent> ent, ref HandDeselectedEvent args)
        => LoseCameraAccess(ent);

    private void OnCellChanged(EntityUid camera, DigitalCameraComponent component, PowerCellChangedEvent args)
    {
        if (args.Ejected)
        {
            LoseCameraAccess(camera);
            CancelTripodForCamera(camera);
        }

        RefreshCameraLink(camera);
    }

    private void OnComputerPowerChanged(Entity<DigitalCameraGalleryComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered && !HasComp<DigitalCameraComponent>(ent) && !HasComp<LagoonLaptopComponent>(ent))
        {
            StopLinkedTube(ent, "computer_power");
            CloseSession(ent);
        }
    }

    private void OnGalleryShutdown(Entity<DigitalCameraGalleryComponent> ent, ref ComponentShutdown args)
    {
        RemoveSession(ent);
        RemoveGallery(ent);
        ClearNotes(ent.Owner);
        _browserBookmarks.Remove(ent.Owner);
        _networkDisabled.Remove(ent.Owner);
        _guestBookmarks.Remove(ent.Owner);
        ForgetDevice(ent.Owner, true);
        UnpairCamera(ent);
        UnlinkComputer(ent);
        UnlinkCamera(ent);
        CancelTripodForCamera(ent);
    }

    private void LoseCameraAccess(EntityUid camera)
    {
        CloseSession(camera);
        UnpairCamera(camera);
    }

    private void CloseSession(EntityUid device)
    {
        if (_sessions.TryGetValue(device, out var session))
        {
            RemoveSession(device);
            _ui.CloseUi(device, UiKey, session.Actor);
        }
    }

    private void RemoveSession(EntityUid device)
    {
        if (!_sessions.Remove(device, out var session))
            return;

        ForgetAppearance(session);
        ResetDrive(session);
        session.SiteEpoch++;
        DropArcade(session);
        DropTrade(device, session, false);
        DropTubePermissions(session);
        ForgetDevice(device, false);
        CancelCapture(device, session, sendState: false);
        CancelDownload(session);
    }

    private void UnpairCamera(EntityUid camera, EntityUid? except = null)
    {
        foreach (var (device, session) in _sessions)
        {
            if (session.PairedCamera != camera || device == except)
                continue;

            session.PairedCamera = null;
            SendState(device, session);
        }
    }

    private void OnRunLevelChanged(GameRunLevelChangedEvent args)
    {
        if (args.New == GameRunLevel.PostRound)
            EndRound();
        else if (args.New == GameRunLevel.InRound)
            _roundEnded = false;
    }

    private void EndRound()
    {
        _roundEnded = true;
        ResetRound();
    }

    private void ResetRound()
    {
        ResetTubeSources();
        ResetTripods();
        _computerLinks.Clear();
        _cameraLinks.Clear();
        // CloseSession mutates the session table and also cancels transfers.
        foreach (var device in new List<EntityUid>(_sessions.Keys))
            CloseSession(device);

        foreach (var device in new List<EntityUid>(_galleries.Keys))
            RemoveGallery(device);

        ClearAllNotes();
        _browserBookmarks.Clear();
        _networkDisabled.Clear();
        _guestBookmarks.Clear();
        foreach (var login in _siteSessions.Values)
            login.Revoked = true;
        _siteSessions.Clear();
        _sitePostLimits.Clear();
    }

    public override void Update(float frameTime)
    {
        // Arcade simulation uses the normal game tick, not the slower device
        // maintenance interval. Background devices never produce game frames.
        if (_arcadePlayers.Count != 0)
        {
            foreach (var (device, session) in _sessions)
            {
                if (session.Arcade != null)
                    UpdateArcade(device, session, frameTime);
            }
        }

        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;
        MaintainSites();
        MaintainTradeHistory();
        UpdateTripods(now);
        UpdateLaptops(now);
        _sessionDevices.Clear();
        _sessionDevices.AddRange(_sessions.Keys);
        foreach (var device in _sessionDevices)
        {
            if (!_sessions.TryGetValue(device, out var session))
                continue;

            if (!SessionPlayerMatches(session) || !CanUseDevice(device, session.Actor) ||
                !_ui.IsUiOpen(device, UiKey, session.Actor))
            {
                CloseSession(device);
                continue;
            }

            if (session.StreamAvailability != GetStreamAvailability(device) ||
                session.StreamAvailability.Mounted && now >= session.NextCoverageCheck &&
                session.StreamIssue != TubeStartIssue(device, session.Actor))
                SendState(device, session);

            if (HasComp<LagoonLaptopComponent>(device) && now >= session.NextBatteryUpdate)
                SendBattery(device, session);

            var isCamera = TryComp<DigitalCameraComponent>(device, out var settings);
            if (!isCamera)
            {
                CheckAppearance(device, session);
                CheckDrive(device, session);
            }
            if (!isCamera && now >= session.NextCoverageCheck)
                RefreshCoverage(device, session);
            if (session.Trade != null)
                CheckTradeLifetime(device, session);
            if (session.NetworkConnected && session.BadgeDirty && !session.BadgePending)
                UpdateTwinkerBadge(device, session);
            if (session.NetworkConnected && session.TubeBadgeDirty && !session.TubeBadgePending)
                UpdateTubeBadge(device, session);
            if (session.NetworkConnected && session.ChatBadgeDirty && !session.ChatBadgePending &&
                session.NextChatBadge <= _timing.RealTime)
                UpdateDLChatBadge(device, session);

            var camera = isCamera ? device : session.PairedCamera;
            if (camera is not { } chargedDevice)
                continue;

            if (!isCamera && (!TryComp(chargedDevice, out settings) || !CanUseCamera(chargedDevice, session.Actor)))
            {
                session.PairedCamera = null;
                SendState(device, session);
                continue;
            }

            var elapsed = (float) (now - session.LastCharge).TotalSeconds;
            session.LastCharge = now;
            var draw = session.Capture is { Recording: true }
                ? settings!.RecordingChargePerSecond : settings!.BrowsingChargePerSecond;

            if (elapsed > 0 && (!_powerCell.TryUseCharge(chargedDevice, elapsed * draw) || !HasCameraPower(chargedDevice)))
            {
                _popup.PopupEntity(Loc.GetString("dl-camera-no-power"), chargedDevice, session.Actor);
                LoseCameraAccess(chargedDevice);
                continue;
            }

            TickCapture(device, session, now);
            if (isCamera && now >= session.NextBatteryUpdate)
                SendBattery(device, session);
        }
    }

    private void SendBattery(EntityUid device, UiSession session)
    {
        session.NextBatteryUpdate = _timing.CurTime + BatteryUpdateInterval;
        var level = GetBattery(device);
        if (session.Battery == level)
            return;

        session.Battery = level;
        _ui.ServerSendUiMessage(device, UiKey, new CameraBatteryMessage(level), session.Actor);
    }

    private void SendState(EntityUid device, UiSession session, bool openImport = false)
    {
        if (!TryComp<DigitalCameraGalleryComponent>(device, out var gallery))
            return;

        var computer = !HasComp<DigitalCameraComponent>(device);
        var laptop = HasComp<LagoonLaptopComponent>(device);
        var pairedCamera = session.PairedCamera;
        session.Battery = computer && !laptop ? 0 : GetBattery(device);
        session.StreamAvailability = GetStreamAvailability(device);
        session.StreamIssue = session.StreamAvailability.Title != null ? TubeStartIssue(device, session.Actor) : "";
        var state = new DigitalCameraState(
            computer,
            _media.Enabled,
            session.Battery,
            GetUsed(device),
            gallery.CapacityBytes,
            pairedCamera.HasValue,
            pairedCamera is { } source ? GetUsed(source) : 0,
            GetFiles(device),
            pairedCamera is { } camera ? GetFiles(camera) : [],
            session.Capture?.Id ?? 0,
            session.Capture is { Recording: true },
            session.Capture is { Recording: false },
            session.StreamAvailability.Title != null,
            session.StreamAvailability.Mounted,
            session.StreamAvailability.Ready && session.StreamIssue == "",
            session.StreamAvailability.Title ?? string.Empty,
            laptop,
            openImport,
            computer && RefreshCoverage(device, session, includeInState: true),
            session.StreamIssue,
            session.ScannedArtwork,
            TryComp<DigitalCameraComponent>(device, out var cameraSettings) && cameraSettings.CanRecord,
            RoomKind(device),
            NetworkEnabled(device, session),
            session.Capture?.DurationMs ?? 0);
        _ui.ServerSendUiMessage(device, UiKey, new CameraStateMessage(state), session.Actor);
    }

    private void RefreshGallery(EntityUid gallery)
    {
        foreach (var (device, session) in _sessions)
        {
            if (device == gallery || session.PairedCamera == gallery)
                SendState(device, session);
        }
    }

    private void Notice(EntityUid device, UiSession session, LocId message)
        => _ui.ServerSendUiMessage(device, UiKey, new CameraNoticeMessage(Loc.GetString(message)), session.Actor);
}
