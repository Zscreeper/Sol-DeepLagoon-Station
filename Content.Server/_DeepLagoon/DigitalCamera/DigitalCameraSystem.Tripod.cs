using System.Linq;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Database;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ViewSubscriberSystem _views = default!;

    private const DigitalCameraUiKey TripodKey = DigitalCameraUiKey.Tripod;
    private const string TripodSlot = "digital-camera";
    private const int MaxTripodJobs = 8;

    private sealed class TripodJob(int id, EntityUid camera, EntityUid actor, ICommonSession session,
        bool video, TimeSpan triggerAt)
    {
        public readonly int Id = id;
        public readonly EntityUid Camera = camera;
        public readonly EntityUid Actor = actor;
        public readonly ICommonSession Session = session;
        public readonly bool Video = video;
        public readonly TimeSpan TriggerAt = triggerAt;
        public TripodPhase Phase = TripodPhase.Countdown;
        public TimeSpan Started;
        public TimeSpan LastCharge;
        public TimeSpan ViewExpires;
        public int DurationMs;
        public int Seconds = -1;
        public int Battery = -1;
        public bool Subscribed;
        public VideoSaveTrace? Trace;
    }

    private readonly Dictionary<EntityUid, TripodJob> _tripodJobs = new();
    private readonly Dictionary<EntityUid, EntityUid> _mountedTripods = new();
    private readonly List<EntityUid> _tripodTicks = new();
    private readonly HashSet<EntityUid> _openTripods = new();

    private void InitializeTripods()
    {
        Subs.BuiEvents<DigitalCameraTripodComponent>(TripodKey, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnTripodOpen);
            subs.Event<BoundUIClosedEvent>(OnTripodClose);
            subs.Event<TripodCommandMessage>(OnTripodCommand);
        });

        InitializeTubeSources();
        SubscribeLocalEvent<DigitalCameraTripodComponent, ComponentInit>(OnTripodInit);
        SubscribeLocalEvent<DigitalCameraTripodComponent, ComponentShutdown>(OnTripodShutdown);
        SubscribeLocalEvent<DigitalCameraTripodComponent, InteractHandEvent>(OnTripodHand, before: [typeof(SharedItemSystem)]);
        SubscribeLocalEvent<DigitalCameraTripodComponent, GetVerbsEvent<InteractionVerb>>(OnTripodVerbs);
        SubscribeLocalEvent<DigitalCameraTripodComponent, ActivateInWorldEvent>(OnTripodActivate);
        SubscribeLocalEvent<DigitalCameraTripodComponent, InteractUsingEvent>(OnMountCamera);
        SubscribeLocalEvent<DigitalCameraTripodComponent, EntInsertedIntoContainerMessage>(OnCameraMounted);
        SubscribeLocalEvent<DigitalCameraTripodComponent, EntRemovedFromContainerMessage>(OnCameraUnmounted);
        SubscribeLocalEvent<DigitalCameraTripodComponent, AnchorStateChangedEvent>(OnTripodAnchorChanged);
        SubscribeLocalEvent<DigitalCameraTripodComponent, BoundUserInterfaceMessageAttempt>(OnTripodMessageAttempt);
    }

    private void OnTripodInit(Entity<DigitalCameraTripodComponent> ent, ref ComponentInit args)
    {
        _containers.EnsureContainer<ContainerSlot>(ent, TripodSlot);
        UpdateTripodAppearance(ent);
    }

    private bool CanControlTripod(EntityUid tripod, EntityUid actor) =>
        CanControl(actor, tripod) && !_containers.IsEntityInContainer(tripod) &&
        Transform(tripod).MapID != MapId.Nullspace && _interaction.InRangeUnobstructed(actor, tripod);

    private bool TryGetTripodSlot(EntityUid tripod, out ContainerSlot slot)
    {
        if (_containers.TryGetContainer(tripod, TripodSlot, out var container) && container is ContainerSlot typed)
        {
            slot = typed;
            return true;
        }

        slot = default!;
        return false;
    }

    private EntityUid? MountedCamera(EntityUid tripod) =>
        TryGetTripodSlot(tripod, out var slot) ? slot.ContainedEntity : null;

    private void OnTripodHand(Entity<DigitalCameraTripodComponent> ent, ref InteractHandEvent args)
    {
        // A folded tripod is picked up through the ordinary item interaction.
        if (!args.Handled && Transform(ent).Anchored)
            args.Handled = UseTripod(ent, args.User);
    }

    private void OnTripodActivate(Entity<DigitalCameraTripodComponent> ent, ref ActivateInWorldEvent args)
    {
        if (!args.Handled)
            args.Handled = UseTripod(ent, args.User);
    }

    private void OnTripodVerbs(Entity<DigitalCameraTripodComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !CanControlTripod(ent, args.User))
            return;

        var anchored = Transform(ent).Anchored;
        if (anchored && (MountedCamera(ent) != null || _tripodJobs.ContainsKey(ent)))
            return;

        var user = args.User;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString(anchored ? "dl-camera-tripod-fold" : "dl-camera-tripod-deploy"),
            Act = () => UseTripod(ent, user),
        });
    }

    private bool UseTripod(EntityUid tripod, EntityUid user)
    {
        if (!CanControlTripod(tripod, user))
            return false;

        if (!Transform(tripod).Anchored)
            return _transform.AnchorEntity(tripod);

        if (MountedCamera(tripod) == null)
        {
            if (_tripodJobs.TryGetValue(tripod, out var job))
            {
                if (job is { Video: true, Phase: TripodPhase.Uploading })
                {
                    _popup.PopupEntity(Loc.GetString("dl-tripod-saving-busy"), tripod, user);
                    return true;
                }
                return false;
            }

            _transform.Unanchor(tripod);
            return true;
        }

        if (_ui.IsUiOpen(tripod, TripodKey, user))
            SendTripodState(tripod, user, showControls: true);
        else
            _ui.TryOpenUi(tripod, TripodKey, user);
        return true;
    }

    private void OnMountCamera(Entity<DigitalCameraTripodComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<DigitalCameraComponent>(args.Used) || !Transform(ent).Anchored ||
            !CanControlTripod(ent, args.User) || !IsActiveHand(args.User, args.Used) ||
            !TryGetTripodSlot(ent, out var slot) || slot.ContainedEntity != null)
            return;

        // Ejection leaves the upload attached to the original tripod and camera.
        if (_tripodJobs.TryGetValue(ent, out var job))
        {
            if (job is not { Video: true, Phase: TripodPhase.Uploading })
                return;
            if (job.Camera != args.Used)
            {
                _popup.PopupEntity(Loc.GetString("dl-tripod-saving-other"), ent, args.User);
                args.Handled = true;
                return;
            }
        }

        args.Handled = _hands.TryDropIntoContainer(args.User, args.Used, slot);
    }

    private void OnCameraMounted(Entity<DigitalCameraTripodComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != TripodSlot || !HasComp<DigitalCameraComponent>(args.Entity))
            return;

        _mountedTripods[args.Entity] = ent;
        UpdateTripodAppearance(ent);
        RefreshCameraLink(args.Entity);
    }

    private void OnCameraUnmounted(Entity<DigitalCameraTripodComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != TripodSlot)
            return;

        _mountedTripods.Remove(args.Entity);
        _tubeFrames.Remove(ent);
        if (_tubeTripods.TryGetValue(ent, out var source))
            EndTubeSource(source, "unmounted");
        if (_tripodJobs.TryGetValue(ent, out var job) && job.Phase != TripodPhase.Uploading)
            ClearTripodJob(ent, job, closeUi: true, "camera_unmounted");
        else if (job is { Video: true })
            RemoveTripodView(ent, job);
        else if (job == null)
            _ui.CloseUi(ent.Owner, TripodKey);

        UpdateTripodAppearance(ent);
        RefreshCameraLink(args.Entity);
    }

    private void OnTripodAnchorChanged(Entity<DigitalCameraTripodComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored)
        {
            _tubeFrames.Remove(ent);
            if (_tubeTripods.TryGetValue(ent, out var source))
                EndTubeSource(source, "unmounted");
            if (_tripodJobs.TryGetValue(ent, out var job))
                ClearTripodJob(ent, job, closeUi: true, "tripod_unanchored");

            if (!args.Detaching && !TerminatingOrDeleted(ent) && TryGetTripodSlot(ent, out var slot) &&
                slot.ContainedEntity is { } camera && !TerminatingOrDeleted(camera))
                _containers.Remove(camera, slot);

            _ui.CloseUi(ent.Owner, TripodKey);
        }

        UpdateTripodAppearance(ent);
    }

    private void OnTripodShutdown(Entity<DigitalCameraTripodComponent> ent, ref ComponentShutdown args)
    {
        _openTripods.Remove(ent);
        _tubeFrames.Remove(ent);
        if (_tubeTripods.TryGetValue(ent, out var source))
            EndTubeSource(source, "unmounted");
        if (_tripodJobs.TryGetValue(ent, out var job))
            ClearTripodJob(ent, job, closeUi: false, "tripod_removed");
        if (MountedCamera(ent) is { } camera)
        {
            _mountedTripods.Remove(camera);
            RefreshCameraLink(camera);
        }
    }

    private void OnTripodOpen(Entity<DigitalCameraTripodComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (!CanControlTripod(ent, args.Actor) || !Transform(ent).Anchored || MountedCamera(ent) == null)
        {
            _ui.CloseUi(ent.Owner, TripodKey, args.Actor);
            return;
        }

        _openTripods.Add(ent);
        SendTripodState(ent, args.Actor, showControls: true);
    }

    private void OnTripodClose(Entity<DigitalCameraTripodComponent> ent, ref BoundUIClosedEvent args)
    {
        if (_tripodJobs.TryGetValue(ent, out var job) && job.Actor == args.Actor)
            ClearTripodJob(ent, job, closeUi: false, job.Session.Channel.IsConnected ? "interface_closed" : "disconnected");
    }

    private void OnTripodMessageAttempt(Entity<DigitalCameraTripodComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (!Equals(args.UiKey, TripodKey) || CanControlTripod(ent, args.Actor))
            return;

        if (args.Message is TripodCommandMessage command &&
            _tripodJobs.TryGetValue(ent, out var job) && job.Actor == args.Actor && job.Id == command.Id &&
            (command.Action == TripodAction.Cancel || CanRemotelyStopTripod(ent, job, command)))
            return;

        args.Cancel();
    }

    private void OnTripodCommand(Entity<DigitalCameraTripodComponent> ent, ref TripodCommandMessage args)
    {
        var tripod = ent.Owner;
        if (!_ui.IsUiOpen(tripod, TripodKey, args.Actor))
            return;

        _tripodJobs.TryGetValue(tripod, out var job);
        if (args.Action == TripodAction.Cancel && job != null && job.Actor == args.Actor && job.Id == args.Id)
        {
            job.Trace?.ClientFailed(args.Failure);
            ClearTripodJob(tripod, job, closeUi: true);
            return;
        }

        if (job != null && job.Actor == args.Actor && job.Id == args.Id && CanRemotelyStopTripod(tripod, job, args))
        {
            StopTripodJob(tripod, job);
            return;
        }

        if (!CanControlTripod(tripod, args.Actor) || !Transform(tripod).Anchored)
            return;

        switch (args.Action)
        {
            case TripodAction.SetTubeFrame when job == null:
                if (MountedCamera(tripod) is { } mounted &&
                    TryComp<DigitalCameraComponent>(mounted, out var cameraSettings) && cameraSettings.CanBroadcast)
                    SetTubeFrame(tripod, args);
                break;
            case TripodAction.Stop when _tubeTripods.TryGetValue(tripod, out var source):
                EndTubeSource(source, "stopped");
                break;
            case TripodAction.Photo or TripodAction.Record when job == null && !_tubeTripods.ContainsKey(tripod):
                StartTripodJob(tripod, args.Actor, args.Action == TripodAction.Record, args.Delay);
                break;
            case TripodAction.Stop when job != null && job.Id == args.Id:
                StopTripodJob(tripod, job);
                break;
            case TripodAction.Eject:
                if (job != null)
                    StopTripodJob(tripod, job);
                if (MountedCamera(tripod) is { } camera && TryGetTripodSlot(tripod, out var slot) &&
                    _containers.Remove(camera, slot))
                    _hands.TryPickupAnyHand(args.Actor, camera);
                break;
            case TripodAction.Refresh:
                SendTripodState(tripod, args.Actor);
                break;
        }
    }

    private bool CanRemotelyStopTripod(EntityUid tripod, TripodJob job, TripodCommandMessage command) =>
        command.Action == TripodAction.Stop && job.Phase == TripodPhase.Capturing && CanRunTripod(tripod, job);

    private void StartTripodJob(EntityUid tripod, EntityUid actor, bool video, int delay)
    {
        if (delay is < 0 or > 60 || MountedCamera(tripod) is not { } camera ||
            !TryComp<DigitalCameraGalleryComponent>(camera, out var gallery) ||
            !TryComp<DigitalCameraComponent>(camera, out var settings) ||
            !TryComp<ActorComponent>(actor, out var player))
            return;

        if (video && !settings.CanRecord)
        {
            TripodNotice(tripod, actor, "dl-camera-record-unsupported");
            return;
        }

        if (!_media.Enabled)
        {
            TripodNotice(tripod, actor, "dl-camera-transport-offline");
            return;
        }

        if (SavingTripodVideo(actor, camera))
        {
            TripodNotice(tripod, actor, "dl-tripod-saving-busy");
            return;
        }

        if (ActorHasCapture(actor) || _tripodJobs.Count >= MaxTripodJobs)
        {
            TripodNotice(tripod, actor, "dl-camera-transfer-failed");
            return;
        }

        if (GetUsed(camera) >= gallery.CapacityBytes)
        {
            TripodNotice(tripod, actor, "dl-camera-memory-full");
            return;
        }

        if (!HasCameraPower(camera) || !video && !_powerCell.HasCharge(camera, settings.PhotoCharge))
        {
            TripodNotice(tripod, actor, "dl-camera-no-power");
            return;
        }

        var job = new TripodJob(++_nextOperationId, camera, actor, player.PlayerSession, video,
            _timing.CurTime + TimeSpan.FromSeconds(delay));
        _tripodJobs.Add(tripod, job);
        if (!job.Session.ViewSubscriptions.Contains(tripod))
        {
            job.Subscribed = true;
            _views.AddViewSubscriber(tripod, job.Session);
        }
        if (delay == 0)
            TriggerTripod(tripod, job, _timing.CurTime);
        else
            BroadcastTripodState(tripod);
    }

    private void TriggerTripod(EntityUid tripod, TripodJob job, TimeSpan now)
    {
        if (!TryComp<DigitalCameraComponent>(job.Camera, out var settings) ||
            !HasCameraPower(job.Camera) || !job.Video && !_powerCell.TryUseCharge(job.Camera, settings.PhotoCharge))
        {
            TripodNotice(tripod, job.Actor, "dl-camera-no-power");
            ClearTripodJob(tripod, job, closeUi: false);
            return;
        }

        // A rigged cell can destroy or eject the device while drawing charge.
        if (!_tripodJobs.TryGetValue(tripod, out var current) || current != job)
            return;

        PlayCaptureSound(job.Camera, job.Video);
        if (job.Video)
        {
            job.Trace = new VideoSaveTrace(_timing, message => Log.Warning(message), job.Id,
                job.Session.Name, job.Actor, job.Camera, tripod);
            job.Phase = TripodPhase.Capturing;
            job.Started = job.LastCharge = now;
            SetTripodRecording(tripod, job.Camera, true);
            BroadcastTripodState(tripod);
            return;
        }

        RegisterTripodUpload(tripod, job, 0);
    }

    private void StopTripodJob(EntityUid tripod, TripodJob job)
    {
        if (job.Phase == TripodPhase.Countdown)
            ClearTripodJob(tripod, job, closeUi: true);
        else if (job.Phase == TripodPhase.Capturing)
            EndTripodRecording(tripod, job, _timing.CurTime);
    }

    private bool DrawTripodRecordingCharge(EntityUid tripod, TripodJob job, TimeSpan now)
    {
        if (!TryComp<DigitalCameraComponent>(job.Camera, out var settings) || !HasCameraPower(job.Camera))
            return false;

        var end = job.Started + TimeSpan.FromMilliseconds(DigitalCameraLimits.MaxDurationMs);
        var chargeThrough = now < end ? now : end;
        var elapsed = (float) (chargeThrough - job.LastCharge).TotalSeconds;
        job.LastCharge = chargeThrough;
        if (elapsed > 0 && (!_powerCell.TryUseCharge(job.Camera, elapsed * settings.RecordingChargePerSecond) ||
            !HasCameraPower(job.Camera)))
            return false;

        return _tripodJobs.TryGetValue(tripod, out var current) && current == job;
    }

    private void EndTripodRecording(EntityUid tripod, TripodJob job, TimeSpan now)
    {
        if (!DrawTripodRecordingCharge(tripod, job, now))
        {
            ClearTripodJob(tripod, job, closeUi: true, "power_lost");
            return;
        }

        var duration = Math.Clamp((int) (now - job.Started).TotalMilliseconds, 1, DigitalCameraLimits.MaxDurationMs);
        RegisterTripodUpload(tripod, job, duration);
    }

    private void RegisterTripodUpload(EntityUid tripod, TripodJob job, int duration)
    {
        if (!_media.ExpectUpload(job.Actor, job.Id, job.Video, duration,
            bytes => CompleteTripod(tripod, job, duration, bytes), trace: job.Trace))
        {
            TripodNotice(tripod, job.Actor, "dl-camera-transfer-failed");
            ClearTripodJob(tripod, job, closeUi: job.Video);
            return;
        }

        job.DurationMs = duration;
        job.Phase = TripodPhase.Uploading;
        job.ViewExpires = _timing.CurTime + TimeSpan.FromSeconds(5);
        SetTripodRecording(tripod, job.Camera, false);
        BroadcastTripodState(tripod);

        // A photo still needs its remote view until the client has encoded the frame.
        if (job.Video)
            RemoveTripodView(tripod, job);
    }

    private void CompleteTripod(EntityUid tripod, TripodJob job, int duration, byte[]? bytes)
    {
        if (!_tripodJobs.TryGetValue(tripod, out var current) || current != job)
        {
            job.Trace?.Fail("job_replaced");
            return;
        }

        if (bytes != null && CanRunTripod(tripod, job) &&
            TryComp<DigitalCameraGalleryComponent>(job.Camera, out var gallery))
        {
            var id = AddCapture((job.Camera, gallery), bytes, job.Video, duration, trace: job.Trace);
            if (id > 0)
            {
                _adminLog.Add(LogType.Action, LogImpact.Low,
                    $"Digital camera capture {id} ({(job.Video ? "video" : "photo")}, {bytes.Length} bytes) by {ToPrettyString(job.Actor):user} on {ToPrettyString(job.Camera):device} with {ToPrettyString(tripod):tripod}");
                RefreshGallery(job.Camera);
            }
            else
                TripodNotice(tripod, job.Actor, "dl-camera-memory-full");
        }
        else
        {
            job.Trace?.Fail(bytes == null ? "upload_failed" : "tripod_access_lost");
            TripodNotice(tripod, job.Actor, "dl-camera-transfer-failed");
        }

        ClearTripodJob(tripod, job, closeUi: true);
    }

    private bool CanRunTripod(EntityUid tripod, TripodJob job) =>
        !_roundEnded && _media.Enabled && !TerminatingOrDeleted(tripod) && !TerminatingOrDeleted(job.Camera) &&
        Transform(tripod).Anchored && Transform(tripod).MapID != MapId.Nullspace &&
        job.Session.Channel.IsConnected && job.Session.AttachedEntity == job.Actor &&
        TryComp<ActorComponent>(job.Actor, out var actor) && actor.PlayerSession == job.Session &&
        _ui.IsUiOpen(tripod, TripodKey, job.Actor) &&
        (job.Phase == TripodPhase.Uploading || MountedCamera(tripod) == job.Camera);

    private bool IsTripodRecording(EntityUid tripod, TripodJob job) =>
        job.Phase == TripodPhase.Capturing && CanRunTripod(tripod, job) &&
        HasCameraPower(job.Camera) && (_timing.CurTime - job.Started).TotalMilliseconds < DigitalCameraLimits.MaxDurationMs;

    private TripodJob? FindTripodRecording(EntityUid actor)
    {
        foreach (var (tripod, job) in _tripodJobs)
        {
            if (job.Actor == actor && IsTripodRecording(tripod, job))
                return job;
        }

        return null;
    }

    private bool SavingTripodVideo(EntityUid actor, EntityUid camera) =>
        _tripodJobs.Values.Any(job => job is { Video: true, Phase: TripodPhase.Uploading } &&
            (job.Actor == actor || job.Camera == camera));

    private bool ActorHasCapture(EntityUid actor) =>
        _tubeSources.Values.Any(source => source.Actor == actor) ||
        _tripodJobs.Values.Any(job => job.Actor == actor) ||
        _sessions.Values.Any(session => session.Actor == actor && session.Capture != null);

    private void UpdateTripods(TimeSpan now)
    {
        _tripodTicks.Clear();
        UpdateTubeSources(now);
        _tripodTicks.AddRange(_openTripods);
        foreach (var tripod in _tripodTicks)
        {
            _tripodJobs.TryGetValue(tripod, out var job);
            foreach (var actor in _ui.GetActors(tripod, TripodKey).ToArray())
            {
                if (job?.Actor != actor && !CanControlTripod(tripod, actor))
                    _ui.CloseUi(tripod, TripodKey, actor);
            }

            if (job == null)
            {
                if (!_ui.GetActors(tripod, TripodKey).Any())
                    _openTripods.Remove(tripod);
                continue;
            }

            if (!CanRunTripod(tripod, job))
            {
                ClearTripodJob(tripod, job, closeUi: true, !_media.Enabled ? "transport_disabled" :
                    !job.Session.Channel.IsConnected ? "disconnected" :
                    job.Session.AttachedEntity != job.Actor ? "session_changed" : "tripod_access_lost");
                continue;
            }

            if (job.Phase == TripodPhase.Uploading && now >= job.ViewExpires)
                RemoveTripodView(tripod, job);

            if (job.Phase == TripodPhase.Countdown && now >= job.TriggerAt)
            {
                TriggerTripod(tripod, job, now);
                continue;
            }

            if (job.Phase == TripodPhase.Capturing)
            {
                if (now - job.Started >= TimeSpan.FromMilliseconds(DigitalCameraLimits.MaxDurationMs))
                {
                    EndTripodRecording(tripod, job, now);
                    continue;
                }

                if (!DrawTripodRecordingCharge(tripod, job, now))
                {
                    ClearTripodJob(tripod, job, closeUi: true, "power_lost");
                    continue;
                }
            }

            var seconds = TripodSeconds(job, now);
            var battery = GetBattery(job.Camera);
            if (job.Seconds != seconds || job.Battery != battery)
            {
                job.Seconds = seconds;
                job.Battery = battery;
                BroadcastTripodState(tripod);
            }
        }
    }

    private static int TripodSeconds(TripodJob job, TimeSpan now)
    {
        return job.Phase switch
        {
            TripodPhase.Countdown => Math.Clamp((int) Math.Ceiling((job.TriggerAt - now).TotalSeconds), 0, 60),
            TripodPhase.Capturing => Math.Clamp((int) (now - job.Started).TotalSeconds, 0, 60),
            _ => 0,
        };
    }

    private void CancelTripodForCamera(EntityUid camera)
    {
        if (_mountedTripods.TryGetValue(camera, out var liveTripod) && _tubeTripods.TryGetValue(liveTripod, out var source))
            EndTubeSource(source, "camera_power");
        foreach (var (tripod, job) in _tripodJobs)
        {
            if (job.Camera != camera)
                continue;

            ClearTripodJob(tripod, job, closeUi: true, TerminatingOrDeleted(camera) ? "camera_removed" : "cell_ejected");
            break;
        }
    }

    private void ResetTripods()
    {
        foreach (var (tripod, job) in _tripodJobs.ToArray())
            ClearTripodJob(tripod, job, closeUi: true, "round_ended");
        foreach (var tripod in _openTripods.ToArray())
            _ui.CloseUi(tripod, TripodKey);
        _openTripods.Clear();
    }

    private void RemoveTripodView(EntityUid tripod, TripodJob job)
    {
        if (!job.Subscribed)
            return;

        job.Subscribed = false;
        _views.RemoveViewSubscriber(tripod, job.Session);
    }

    private void ClearTripodJob(EntityUid tripod, TripodJob job, bool closeUi, string? failure = null)
    {
        if (!_tripodJobs.TryGetValue(tripod, out var current) || current != job)
            return;

        if (failure != null)
            job.Trace?.Fail(failure);
        _tripodJobs.Remove(tripod);
        RemoveTripodView(tripod, job);
        _media.Cancel(job.Actor, job.Id);
        if (TerminatingOrDeleted(tripod))
            return;

        if (job.Phase == TripodPhase.Capturing)
            SetTripodRecording(tripod, job.Camera, false);

        if (closeUi)
            _ui.CloseUi(tripod, TripodKey);
        else
            BroadcastTripodState(tripod);
    }

    private void SetTripodRecording(EntityUid tripod, EntityUid camera, bool recording)
    {
        if (!TerminatingOrDeleted(camera))
            _appearance.SetData(camera, DigitalCameraVisuals.Recording, recording);

        UpdateTripodAppearance(tripod);
    }

    private void UpdateTripodAppearance(EntityUid tripod)
    {
        if (TerminatingOrDeleted(tripod))
            return;

        var state = !Transform(tripod).Anchored ? TripodVisualState.Folded :
            MountedCamera(tripod) == null ? TripodVisualState.Empty :
            _tubeTripods.ContainsKey(tripod) || _tripodJobs.TryGetValue(tripod, out var job) && job.Phase == TripodPhase.Capturing
                ? TripodVisualState.Recording : TripodVisualState.Mounted;
        _appearance.SetData(tripod, DigitalCameraTripodVisuals.State, state);
    }

    private void BroadcastTripodState(EntityUid tripod)
    {
        foreach (var actor in _ui.GetActors(tripod, TripodKey).ToArray())
        {
            if (CanControlTripod(tripod, actor) ||
                _tripodJobs.TryGetValue(tripod, out var job) && job.Actor == actor)
                SendTripodState(tripod, actor);
            else
                _ui.CloseUi(tripod, TripodKey, actor);
        }
    }

    private void SendTripodState(EntityUid tripod, EntityUid actor, bool showControls = false)
    {
        _tripodJobs.TryGetValue(tripod, out var job);
        var camera = MountedCamera(tripod) ?? job?.Camera;
        TryComp<DigitalCameraComponent>(camera, out var settings);
        var phase = _tubeTripods.ContainsKey(tripod) ? TripodPhase.Broadcasting :
            job == null ? TripodPhase.Ready : job.Actor == actor ? job.Phase : TripodPhase.Busy;
        _ui.ServerSendUiMessage(tripod, TripodKey,
            new TripodStateMessage(camera is { } uid ? GetNetEntity(uid) : NetEntity.Invalid, phase,
                job?.Video ?? false, job != null ? TripodSeconds(job, _timing.CurTime) : 0,
                camera is { } device ? GetBattery(device) : 0, job?.Id ?? 0, showControls,
                settings?.CanRecord == true, settings?.CanBroadcast == true,
                phase == TripodPhase.Uploading ? job!.DurationMs : 0), actor);
    }

    private void TripodNotice(EntityUid tripod, EntityUid actor, LocId message)
        => _ui.ServerSendUiMessage(tripod, TripodKey, new CameraNoticeMessage(Loc.GetString(message)), actor);
}
