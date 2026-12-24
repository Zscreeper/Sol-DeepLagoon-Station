using System.Linq;
using Content.Server.Chat.Systems;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Hands.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory.Events;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Device = Content.Server._DeepLagoon.LustWish.LustWishPortalDeviceComponent;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    [Dependency] private IRobustRandom _portalRandom = default!;
    private readonly Dictionary<Guid, EntityUid> _devices = new();
    private readonly Dictionary<Guid, PortalGroup> _groups = new();

    private void InitializePortalDevices()
    {
        SubscribeLocalEvent<Device, MapInitEvent>((uid, d, _) => _devices[d.Id] = uid);
        SubscribeLocalEvent<Device, ComponentShutdown>((uid, d, _) =>
        {
            _devices.Remove(d.Id);
            DisconnectAll(uid, d);
            LeaveGroup(uid, d);
        });
        SubscribeLocalEvent<Device, BeingEquippedAttemptEvent>((uid, d, ev) =>
        {
            if (IsBriefs(uid) && (d.Mount || (ev.Slot == "mask") != (d.Target == "mouth") ||
                !CanWearPortal(uid, ev.EquipTarget)))
                ev.Cancel();
        });
        SubscribeLocalEvent<EntitySpokeEvent>(OnPortalSpeech);
        SubscribeNetworkEvent<PortalDeviceActionEvent>(OnPortalInput);
    }

    private EntityUid? Operator(EntityUid uid)
    {
        if (Wearer(uid) is { } wearer) return wearer;
        var parent = Transform(uid).ParentUid;
        if (HasComp<HandsComponent>(parent) && _hands.IsHolding(parent, uid, out _)) return parent;
        return TryComp<LustWishStudioComponent>(parent, out var host) && host.Kind == StudioKind.Drive
            ? host.Participant : null;
    }

    private bool IsBriefs(EntityUid uid) => CompOrNull<LustWishStudioComponent>(uid)?.Kind == StudioKind.PortalBriefs;
    private bool Blocked(Device d) => d.BlockUntil > _timing.CurTime || d.Dnd || d.Mode == "disabled";
    private static bool Accepts(Device d, Device other) =>
        !d.Blocked.Contains(other.Alias) && (d.Allowed.Count == 0 || d.Allowed.Contains(other.Alias)) &&
        (d.Mode != "group" || d.Group != null && d.Group == other.Group);

    private bool CanPair(EntityUid handset, EntityUid briefs, bool physical)
    {
        if (handset == briefs || !SameMap(handset, briefs) || !IsBriefs(briefs) || IsBriefs(handset) ||
            !TryComp<Device>(handset, out var h) || !TryComp<Device>(briefs, out var b) ||
            Blocked(h) || Blocked(b) || !Accepts(b, h) || !Accepts(h, b)) return false;
        if (Wearer(handset) is { } mounted && Wearer(briefs) == mounted) return false;
        if (!physical && (b.Mode == "private" || Wearer(briefs) == null)) return false;
        return h.Links.Count == 0 && (b.Mode != "private" || b.Links.Count == 0);
    }

    private bool PairPortal(EntityUid handset, EntityUid briefs, bool physical)
    {
        if (!TryComp<Device>(handset, out var h) || !TryComp<Device>(briefs, out var b)) return false;
        if (physical && h.Links.Contains(briefs))
        {
            Disconnect(handset, h, briefs);
            return true;
        }
        if (!CanPair(handset, briefs, physical)) return false;
        h.Links.Add(briefs);
        b.Links.Add(handset);
        var c = Comp<LustWishStudioComponent>(handset);
        c.Peer = briefs;
        LogConnection(h, b, "Подключение");
        SyncStudio(handset, c);
        UpdateSleeve(handset, c);
        return true;
    }

    private void LogConnection(Device a, Device b, string action)
    {
        foreach (var (d, other) in new[] { (a, b), (b, a) })
        {
            d.History.Insert(0, (_timing.CurTime, other.Alias, action));
            if (d.History.Count > 20) d.History.RemoveAt(20);
        }
    }

    private void Disconnect(EntityUid uid, Device d, EntityUid other)
    {
        if (!d.Links.Remove(other)) return;
        if (TryComp<Device>(other, out var peer))
        {
            peer.Links.Remove(uid);
            LogConnection(d, peer, "Отключение");
        }
        foreach (var id in new[] { uid, other })
        {
            if (TerminatingOrDeleted(id) || !TryComp<LustWishStudioComponent>(id, out var c) ||
                c.Kind != StudioKind.PortalHandset) continue;
            c.Peer = null;
            StopStudio(id, c);
            UpdateSleeve(id, c);
        }
    }

    private void DisconnectAll(EntityUid uid, Device d)
    {
        foreach (var other in d.Links.ToArray()) Disconnect(uid, d, other);
    }

    private void LeaveGroup(EntityUid uid, Device d)
    {
        if (d.Group is not { } group) return;
        d.Group = null;
        group.Members.Remove(uid);
        if (d.Mode == "group") d.Mode = "private";
        if (group.Members.Count == 0) _groups.Remove(group.Id);
        else if (group.Owner == uid) group.Owner = group.Members.First();
        if (d.Mode == "private" && IsBriefs(uid) && d.Links.Count > 1) DisconnectAll(uid, d);
        ValidateLinks(uid, d);
    }

    private void ValidateLinks(EntityUid uid, Device d)
    {
        foreach (var other in d.Links.ToArray())
            if (!TryComp<Device>(other, out var peer) || Blocked(d) || Blocked(peer) ||
                !Accepts(d, peer) || !Accepts(peer, d) || !SameMap(uid, other))
                Disconnect(uid, d, other);
    }

    private IEnumerable<string> PortalTargets(EntityUid uid, Device d)
    {
        if (!IsBriefs(uid) || d.Mount) return Wearer(uid) == null ? Targets.Keys.Where(p => p != "mouth") : [d.Target];
        if (Passive(uid, d)) return [d.Target];
        if (Wearer(uid) is not { } wearer) return Targets.Keys;
        if (d.Target == "mouth") return ["mouth"];
        return Targets.Keys.Where(t => t != "mouth" && AvailableTarget(wearer, t));
    }

    private bool Passive(EntityUid uid, Device d) => d.RemoteControl && IsBriefs(uid) && Wearer(uid) != null;

    private bool CanWearPortal(EntityUid uid, EntityUid target)
    {
        var d = Comp<Device>(uid);
        if (d.Links.Any(link => Wearer(link) == target)) return false;
        if (IsBriefs(uid) && !d.Mount) return AvailableTarget(target, d.Target);
        return PortalZoneOpen(target, d.Target);
    }

    // Only relay the original panel interaction. Received pulses must not be relayed again.
    public void RelayPortalContact(EntityUid body, string? part, float amount)
    {
        if (part == null || amount <= 0 || !TryComp<LustWishWornEffectsComponent>(body, out var worn)) return;
        foreach (var slot in new[] { "plug", "ring", "underwearbottom", "mask" })
        {
            if (!worn.Items.TryGetValue(slot, out var net) || !TryGetEntity(net, out var id) || id is not { } uid ||
                !TryComp<Device>(uid, out var d) || (d.Target == "urethra" ? "penis" : d.Target) != part) continue;
            foreach (var other in d.Links)
            {
                if (Wearer(other) is not { } wearer || wearer == body || !Alive(wearer) ||
                    !(IsBriefs(uid) ? PortalReady(other, uid) : PortalReady(uid, other))) continue;
                PortalStimulate(other, body, wearer, Math.Min(amount, 10) * Comp<Device>(other).Relay / 100f);
            }
        }
    }

    private void SetPortalTarget(EntityUid uid, Device d, string part)
    {
        if (IsBriefs(uid) && (d.Mount || (d.Target == "mouth") != (part == "mouth"))) d.Disguise = "";
        d.Target = part;
        if (Wearer(uid) == null && TryComp<LustWishAccessoryComponent>(uid, out var gear))
        {
            if (IsBriefs(uid))
                gear.InventorySlots = d.Mount ? [] : ["underwearbottom", "mask"];
            gear.Slot = IsBriefs(uid) && !d.Mount ? part == "mouth" ? "mask" : "underwearbottom"
                : part is "penis" or "urethra" ? "ring" : "plug";
        }
        SyncStudio(uid, Comp<LustWishStudioComponent>(uid));
        if (IsBriefs(uid))
            foreach (var link in d.Links)
                UpdateSleeve(link, Comp<LustWishStudioComponent>(link));
    }

    private bool AvailableTarget(EntityUid wearer, string part)
    {
        if (part is "mouth" or "anus") return true;
        var organ = part == "urethra" ? "penis" : part;
        return _arousal.HasFeature(wearer, organ) || organ == "penis" && _panels.WearingStrap(wearer);
    }

    private bool PortalReady(EntityUid handset, EntityUid briefs) =>
        TryComp<Device>(handset, out var h) && TryComp<Device>(briefs, out var b) &&
        h.Links.Contains(briefs) && b.Links.Contains(handset) && !Blocked(b) && !Blocked(h) &&
        Accepts(b, h) && Accepts(h, b) && SameMap(handset, briefs) && Wearer(briefs) is { } wearer &&
        Alive(wearer) && Wearer(handset) != wearer && AvailableTarget(wearer, b.Target);

    private void UpdateSleeve(EntityUid uid, LustWishStudioComponent c)
    {
        var sleeve = "";
        var tip = "";
        var tint = Color.White;
        var detail = Color.White;
        if (c.Peer is { } briefs && PortalReady(uid, briefs) && Wearer(briefs) is { } wearer &&
            TryComp<HumanoidAppearanceComponent>(wearer, out var body))
        {
            var part = Comp<Device>(briefs).Target;
            var feature = body.BodyFeatures.FirstOrDefault(f => f.Enabled && f.Part == (part == "urethra" ? "penis" : part));
            var shape = feature?.Shape.ToLowerInvariant() ?? "";
            tint = body.SkinColor;
            detail = feature is { MatchSkin: false } && Color.TryFromHex(feature.Color, out var custom) ? custom : tint;
            sleeve = body.Species.Id switch
            {
                "Reptilian" or "Unathi" => "sleeve_lizard",
                "SlimePerson" => "sleeve_slime",
                "Vox" or "Avali" or "Avian" => "sleeve_avian",
                "Shark" or "Akula" => "sleeve_akula",
                "Vulpkanin" or "Felinid" or "Tajaran" => "sleeve_fluff",
                _ => "sleeve_normal",
            };
            tip = part switch
            {
                "mouth" => "mouth_lips",
                "vagina" => shape switch
                {
                    "puffy" or "gaping" or "spade" or "feline" or "equine" or "cervine" or "sergal" or "hemi" => "vag_" + shape,
                    "cloaca" or "cloacal" => "vag_cloacal",
                    _ => "vag",
                },
                "penis" => shape switch
                {
                    "thick" or "humanthick" => "humanthick",
                    "barbknot" or "knotted" => "knotted",
                    "hemi" or "hemiknot" => "hemi",
                    "flared" or "tapered" or "tentacle" => shape,
                    _ => "penis",
                },
                _ => "anus",
            };
            if (part == "penis") sleeve = "";
            if (part == "urethra") { sleeve = "sleeve_normal"; tint = detail; }
        }
        if (c.PortalSleeve == sleeve && c.PortalTip == tip && c.SleeveTint == tint && c.TipTint == detail) return;
        c.PortalSleeve = sleeve;
        c.PortalTip = tip;
        c.SleeveTint = tint;
        c.TipTint = detail;
        Dirty(uid, c);
    }

    private void OnPortalSpeech(EntitySpokeEvent ev)
    {
        foreach (var uid in _devices.Values)
            if (TryComp<Device>(uid, out var d) && d.Listen && Operator(uid) == ev.Source &&
                ev.Message.Contains(d.Safeword, StringComparison.OrdinalIgnoreCase))
                StopPortal(uid, d);
    }

    private void StopPortal(EntityUid uid, Device d)
    {
        d.BlockUntil = _timing.CurTime + TimeSpan.FromMinutes(5);
        d.Vibrating = false;
        d.RemoteControl = false;
        DisconnectAll(uid, d);
        LeaveGroup(uid, d);
        StopStudio(uid, Comp<LustWishStudioComponent>(uid));
        if (Operator(uid) is { } user) _popup.PopupEntity(L("stopped"), user, user);
    }

    private Device? EffectiveVibration(EntityUid uid, Device d)
    {
        if (Blocked(d)) return null;
        if (!d.RemoteControl) return d.Vibrating ? d : null;
        Device? strongest = null;
        foreach (var link in d.Links)
            if (TryComp<Device>(link, out var h) && h.Vibrating && PortalReady(link, uid) &&
                Operator(link) != null && h.Intensity > (strongest?.Intensity ?? 0)) strongest = h;
        return strongest;
    }

    private float Wave(Device d, float ratio)
    {
        var n = d.Seconds++;
        return d.Intensity * (d.Pattern switch
        {
            "pulse" => n % 4 < 2 ? 1f : 0f,
            "wave" => .5f + .5f * MathF.Sin(n * 1.05f),
            "random" => _portalRandom.NextFloat(),
            "escalate" => Math.Min(1f, (n + 1) / 30f),
            "heartbeat" => n % (ratio > .6f ? 3 : 5) < 2 ? 1f : .1f,
            "tease" => _portalRandom.Prob(.25f) ? 1f : 0f,
            _ => 1f,
        });
    }

    private bool PortalStimulate(EntityUid uid, EntityUid from, EntityUid wearer, float amount, string? destination = null, string? contactPart = null)
    {
        if (!TryComp<Device>(uid, out var d) || !AvailableTarget(wearer, d.Target) || Blocked(d)) return false;
        var arousal = CompOrNull<InteractionPanelArousalComponent>(wearer);
        var max = _arousal.Maximum(wearer);
        var zone = contactPart ?? d.Target;
        var part = zone == "urethra" ? "penis" : zone;
        if (d.Edging) amount = Math.Min(amount, max * .9f - (arousal?.Current ?? 0));
        if (amount <= 0) return false;
        // The portal touches its wearer from the inside. Other garments still count as coverage.
        var overflow = _arousal.AdjustArousal(from, wearer, amount, bodyPart: part, interaction: !d.Edging,
            fluidDestination: destination, throughItem: uid);
        if (amount >= 4) _jitter.DoJitter(wearer, TimeSpan.FromSeconds(.35), true);
        // A handset click already has its own public action and private, anonymous sensation.
        if (contactPart == null && d.PublicEmotes && amount >= 7 && d.NextEmote <= _timing.CurTime)
        {
            d.NextEmote = _timing.CurTime + TimeSpan.FromSeconds(30);
            _popup.PopupEntity(Loc.GetString("dl-studio-portal-emote", ("name", Name(wearer))), wearer);
        }
        return overflow;
    }

    private void TickBriefs(EntityUid uid, Device d, EntityUid wearer)
    {
        if (Blocked(d) || !Alive(wearer) || !AvailableTarget(wearer, d.Target)) return;
        var a = CompOrNull<InteractionPanelArousalComponent>(wearer);
        var ratio = (a?.Current ?? 0) / Math.Max(1f, _arousal.Maximum(wearer));
        var active = EffectiveVibration(uid, d);
        var strength = active == null ? 0f : Wave(active, ratio);
        if (strength > 0) PortalStimulate(uid, wearer, wearer, strength);
        var climax = a != null && a.RecoveryUntil > d.LastRecovery && a.RecoveryUntil > _timing.CurTime;
        d.LastRecovery = a?.RecoveryUntil ?? TimeSpan.Zero;
        var edge = d.Edging && ratio >= .88f;
        if (d.Group == null || !climax && (d.NextRelay > _timing.CurTime || !edge && strength < 5)) return;
        d.NextRelay = _timing.CurTime + TimeSpan.FromSeconds(2);
        foreach (var id in d.Group.Members)
        {
            if (uid == id || !SameMap(uid, id) || !TryComp<Device>(id, out var receiver) || Blocked(receiver) ||
                !Accepts(receiver, d) || !Accepts(d, receiver) || Wearer(id) is not { } partner || partner == wearer ||
                !Alive(partner) || !(climax ? receiver.RelayClimax : edge ? receiver.RelayEdging : receiver.RelayVibration)) continue;
            PortalStimulate(id, wearer, partner, (climax ? 10f : edge ? 4f : strength) * receiver.Relay / 100f);
        }
    }

    private void UpdatePortalDevices()
    {
        foreach (var uid in _devices.Values)
        {
            if (TerminatingOrDeleted(uid) || !TryComp<Device>(uid, out var d)) continue;
            if (d.Links.Count != 0) ValidateLinks(uid, d);
            if (IsBriefs(uid))
            {
                if (Wearer(uid) is { } wearer) TickBriefs(uid, d, wearer);
            }
            else
            {
                if (Operator(uid) == null) d.Vibrating = false;
                UpdateSleeve(uid, Comp<LustWishStudioComponent>(uid));
            }
        }
        foreach (var (user, view) in _portalViews.ToArray()) SendPortal(user, view);
    }
}
