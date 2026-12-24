using System.Linq;
using Content.Shared.Jittering;
using CollectionStatus = Content.Server._DeepLagoon.InteractionPanel.InteractionPanelArousalSystem.CollectionStatus;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using static Content.Shared._DeepLagoon.LustWish.StudioKind;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{

    private void PairChannel(LustWishRemoteComponent remote, EntityUid item)
    {
        remote.Channels.RemoveAll(id => !Exists(id) || id == item);
        if (remote.Channels.Count >= 12) remote.Channels.RemoveAt(0);
        remote.Channels.Add(item);
        remote.Device = item;
        if (TryComp<LustWishStudioComponent>(remote.Owner, out var studio)) RefreshHandActions(remote.Owner, studio);
    }

    private bool BoundToController(EntityUid user, EntityUid uid, EntityUid? remote)
    {
        if (!Alive(user)) return false;
        if (remote is not { } sender) return true;
        return TryComp<LustWishRemoteComponent>(sender, out var r) && r.Channels.Contains(uid) &&
            _hands.IsHolding(user, sender, out _) && RemoteInRange(user, uid, r.Range);
    }

    private bool SameMap(EntityUid a, EntityUid b) =>
        Transform(a).MapUid is { } map && Transform(b).MapUid == map;

    private void StartPortal(EntityUid user, EntityUid uid, LustWishStudioComponent c, EntityUid drive)
    {
        if (c.Peer is not { } paired || Wearer(paired) is not { } wearer || !PortalReady(uid, paired))
        {
            _popup.PopupEntity(L("no-peer"), user, user);
            return;
        }
        RunWithParticipants(user, wearer, uid, () =>
        {
            if (Wearer(paired) != wearer || !SameMap(uid, wearer) || !SameMap(user, wearer)) return;
            if (!TryComp<LustWishStudioComponent>(drive, out var motor) || !motor.Enabled || motor.Controller != user ||
                !Sockets(Drive).Any(id => Socket(drive, id) == uid)) return;
            c.Controller = user;
            c.Participant = wearer;
            c.Remote = drive;
            c.Enabled = true;
            c.Ticks = 0;
            _popup.PopupEntity(L("linked"), wearer, wearer);
        });
    }

    [Dependency] private SharedJitteringSystem _jitter = default!;

    private string? CollectorIssue(EntityUid uid, LustWishStudioComponent c)
    {
        if (!Transform(uid).Anchored) return "anchor";
        if (c.Participant is not { } target || !Alive(target)) return "seat";
        if (Socket(uid, "vessel") is not { } vessel) return "vessel";
        if (c.Part.Length == 0) return "choose-part";
        return _arousal.GetCollectionStatus(target, c.Part, vessel) switch
        {
            CollectionStatus.Ready => null,
            CollectionStatus.Waiting => "waiting",
            CollectionStatus.Covered => "covered",
            CollectionStatus.Full => "full",
            CollectionStatus.MissingVessel => "vessel",
            _ => "unavailable",
        };
    }

    private void StartDevice(EntityUid user, EntityUid uid, LustWishStudioComponent c, EntityUid? remote)
    {
        if (c.Kind == PortalHandset) return;
        if (c.Kind is Signal or VibroRing && TryComp<LustWishAccessoryComponent>(uid, out var gear))
        {
            if (gear.Wearer == null) return;
            gear.Active = true;
            gear.ActiveController = user;
            c.Remote = remote;
            c.Ticks = 0;
            SyncStudio(uid, c);
            SendWatchers(gear.Wearer.Value);
            return;
        }
        if (c.Kind == Collector && CollectorIssue(uid, c) is { } issue && issue != "waiting")
        {
            _popup.PopupEntity(L("collector-" + issue), user, user);
            return;
        }
        if (c.Participant is not { } rider || !Alive(rider) || !Transform(uid).Anchored) return;
        if (c.Kind == Drive && !Sockets(Drive).Any(id => Socket(uid, id) != null))
        {
            _popup.PopupEntity(L("missing"), user, user);
            return;
        }
        c.Enabled = true;
        c.Controller = user;
        c.Remote = remote;
        c.Ticks = 0;
        if (c.Kind == Drive)
            foreach (var slot in Sockets(Drive))
                if (Socket(uid, slot) is { } tool && TryComp<LustWishStudioComponent>(tool, out var part) && part.Kind == PortalHandset)
                    StartPortal(user, tool, part, uid);
        SyncStudio(uid, c);
    }

    private static int Pulse(LustWishStudioComponent c, int level) => c.Pattern switch
    {
        1 => c.Ticks % 4 < 2 ? level : 0,
        2 => Math.Min(level, 1 + Math.Abs(c.Ticks % 4 - 2)),
        _ => level,
    };

    private bool StudioPulse(EntityUid uid, LustWishAccessoryComponent gear, EntityUid wearer)
    {
        if (!TryComp<LustWishStudioComponent>(uid, out var c) || c.Kind is not (Signal or VibroRing)) return false;
        if (!gear.Active) return true;
        var controller = gear.ActiveController ?? wearer;
        if (c.Timer > 0 && c.Ticks >= c.Timer || !BoundToController(controller, uid, c.Remote) ||
            !CanRunStudio(controller, wearer, uid) || c.Kind == VibroRing && !CanWearStudio(uid, wearer))
        {
            StopStudio(uid, c);
            SendWatchers(wearer);
            return true;
        }
        var level = Pulse(c, gear.Intensity);
        c.Ticks++;
        if (level == 0) return true;
        if (!UsePower(uid, level)) { StopStudio(uid, c); SendWatchers(wearer); return true; }
        _arousal.AdjustArousal(controller, wearer, level * 2, bodyPart: c.Kind == VibroRing ? "penis" : null);
        return true;
    }

    private bool TickPair(EntityUid uid, LustWishStudioComponent c)
    {
        if (c.Participant is not { } target || c.Controller is not { } user ||
            !CanRunStudio(user, target, uid) || c.Timer > 0 && c.Ticks >= c.Timer) return false;
        if (c.Kind == PortalHandset)
        {
            if (c.Peer is not { } briefs || Wearer(briefs) != target || !PortalReady(uid, briefs) || !SameMap(user, target)) return false;
            if (c.Remote is not { } host || !TryComp<LustWishStudioComponent>(host, out var drive) ||
                !drive.Enabled || drive.Controller != user || !Sockets(Drive).Any(id => Socket(host, id) == uid)) return false;
            var strength = Pulse(drive, drive.Level);
            c.Ticks++;
            if (strength > 0) PortalStimulate(briefs, user, target, strength * 2);
            return true;
        }
        if (c.Kind is DualHarness or StudioKind.Double)
        {
            if (Wearer(uid) != user) return false;
            if (c.Kind == DualHarness)
                return CompOrNull<Content.Shared.Standing.StandingStateComponent>(user)?.Standing != false &&
                    CompOrNull<BuckleComponent>(target)?.BuckledTo == user;
            if (CompOrNull<BuckleComponent>(target)?.BuckledTo != user || !Accessible(user, target)) return false;
            _arousal.AdjustArousal(user, target, 2, bodyPart: "anus");
            _arousal.AdjustArousal(target, user, 2, bodyPart: "anus");
            return true;
        }
        if (!Transform(uid).Anchored || CompOrNull<BuckleComponent>(target)?.BuckledTo != uid ||
            !BoundToController(user, uid, c.Remote) || c.Remote == null && user != target && !_interaction.InRangeAndAccessible(user, uid)) return false;
        var level = Pulse(c, c.Level);
        c.Ticks++;
        if (c.Kind == Collector)
        {
            if (Socket(uid, "vessel") is not { } beaker) return false;
            if (_arousal.GetCollectionStatus(target, c.Part, beaker) == CollectionStatus.Waiting) return true;
            if (!_arousal.CollectFluid(target, c.Part, beaker)) return false;
            _jitter.DoJitter(uid, TimeSpan.FromSeconds(.35), true, amplitude: 5f, frequency: 8f);
            if (c.Worn != VesselLevel(uid)) SyncStudio(uid, c);
            return _solutions.TryGetRefillableSolution(beaker, out _, out var contents) && contents.AvailableVolume > 0;
        }
        if (c.Kind == Drive)
        {
            var installed = false;
            foreach (var slot in Sockets(Drive))
            {
                if (Socket(uid, slot) is not { } attachment || !TryComp<LustWishStudioComponent>(attachment, out var tool)) continue;
                installed = true;
                if (tool.Kind == Poly && level > 0)
                    _arousal.AdjustArousal(user, target, level + tool.Variant + 1, bodyPart: "anus");
            }
            return installed;
        }
        if (c.Kind == Horse && Socket(uid, "motor") == null) level = c.Ticks % 4 == 0 ? Math.Min(3, 1 + c.Ticks / 30) : 0;
        if (level > 0) _arousal.AdjustArousal(user, target, level * 2, bodyPart: "anus");
        return true;
    }

    private void UpdateStudio()
    {
        UpdateCropEffects();
        var query = EntityQueryEnumerator<LustWishStudioComponent>();
        while (query.MoveNext(out var uid, out var c))
        {
            if (Terminating(uid)) continue;
            if (c.Kind == Remote) RefreshHandActions(uid, c);
            if (c.Kind == Clips && Wearer(uid) is { } body && ClipFit(body) != c.Worn) SyncStudio(uid, c);
            if (c.Kind == Handle && (c.Controller is not { } holder || !_hands.IsHolding(holder, uid, out _) ||
                c.Peer is not { } belt || Wearer(belt) != holder)) ReturnHandle(uid, c);
            if (c.Kind == TagCollar && c.NextUse != TimeSpan.Zero && c.NextUse <= _timing.CurTime)
            {
                _lights.SetEnabled(uid, false);
                c.NextUse = TimeSpan.Zero;
            }
            if (!c.Enabled) continue;
            switch (c.Kind)
            {
                case Wax:
                    if (--c.Remaining <= 0) StopStudio(uid, c);
                    break;
                case FilterMask:
                    if (Wearer(uid) is not { } wearer || !Alive(wearer) || Socket(uid, "filter") is not { } filter ||
                        !TryComp<LustWishStudioComponent>(filter, out var cartridge) || cartridge.Remaining <= 0)
                    { StopStudio(uid, c); break; }
                    cartridge.Remaining--;
                    if (cartridge.Remaining % 5 == 0) _arousal.AdjustArousal(wearer, wearer, 1);
                    if (cartridge.Remaining == 0) { QueueDel(filter); StopStudio(uid, c); }
                    break;
                case Massager: TickMassager(uid, c); break;
                case Sleepbag or LatexJacket: break;
                default:
                    if (!TickPair(uid, c)) StopStudio(uid, c);
                    break;
            }
        }
    }
}
