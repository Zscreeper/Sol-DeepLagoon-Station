using System.Linq;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.DragDrop;
using Content.Shared.Humanoid;
using Content.Shared.Stunnable;
using Robust.Shared.Audio;
using Robust.Shared.Random;
using static Content.Shared._DeepLagoon.LustWish.StudioKind;
using Device = Content.Server._DeepLagoon.LustWish.LustWishPortalDeviceComponent;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    [Dependency] private SharedStunSystem _wandStun = default!;

    private void InitializeHandTools()
    {
        SubscribeLocalEvent<LustWishStudioComponent, DragDropDraggedEvent>(
            (Entity<LustWishStudioComponent> ent, ref DragDropDraggedEvent ev) =>
            {
                if (ev.Handled || ent.Comp.Kind != Massager || !HasComp<HumanoidAppearanceComponent>(ev.Target) ||
                    !CanOperate(ev.User, ent.Owner)) return;
                ev.Handled = true;
                UseStudioTool(ev.User, ev.Target, ent.Owner, ent.Comp);
            }, before: [typeof(Content.Shared.Strip.SharedStrippableSystem)]);
    }

    private static bool IsPortalTool(StudioKind kind) => kind is Poly or Strap or StudioKind.Double or Massager;

    private bool UseThroughPortal(EntityUid uid, LustWishStudioComponent portal, EntityUid user, EntityUid used)
    {
        if (portal.Kind is not (PortalBriefs or PortalHandset) ||
            !TryComp<LustWishStudioComponent>(used, out var item) || !IsPortalTool(item.Kind)) return false;

        // Worn devices live in the wearer's inventory. Check reach to the wearer, just as
        // for the other equipment interactions, before resolving the far end of the link.
        var endpoint = Wearer(uid) ?? uid;
        if (!CanOperate(user, used) || item.NextUse > _timing.CurTime ||
            !_interaction.InRangeAndAccessible(user, endpoint) || !_blocker.CanInteract(user, endpoint)) return true;
        var briefs = portal.Kind == PortalBriefs ? uid : portal.Peer;
        if (briefs is not { } pair || Wearer(pair) is not { } target ||
            !TryComp<Device>(pair, out var device) ||
            !(portal.Kind == PortalHandset ? PortalReady(uid, pair) : device.Links.Any(h => PortalReady(h, pair))))
        {
            _popup.PopupEntity(L("no-peer"), user, user);
            return true;
        }

        ApplyHandTool(user, target, used, item, device.Target, pair);
        return true;
    }

    private string? SelectToolZone(EntityUid user, EntityUid target, bool massage)
    {
        var aim = CompOrNull<TargetingComponent>(user)?.Target ?? TargetBodyPart.Torso;
        if (massage)
        {
            if (aim == TargetBodyPart.Torso) return "breasts";
            if (aim != TargetBodyPart.Groin) return null;
            return _arousal.CanExposePart(target, "penis") || !_arousal.HasFeature(target, "vagina") ? "penis" : "vagina";
        }

        return aim switch
        {
            TargetBodyPart.Head => "mouth",
            TargetBodyPart.Torso or TargetBodyPart.Groin =>
                _arousal.CanExposePart(target, "vagina") ? "vagina" : "anus",
            _ => null,
        };
    }

    private void ApplyHandTool(EntityUid user, EntityUid target, EntityUid uid, LustWishStudioComponent item,
        string? zone = null, EntityUid? through = null)
    {
        var massage = item.Kind == Massager;
        if (massage && !item.Enabled)
        {
            _popup.PopupEntity(L("wand-off"), user, user);
            return;
        }

        zone ??= SelectToolZone(user, target, massage);
        if (zone == null)
        {
            _popup.PopupEntity(L(massage ? "wand-aim" : "tool-aim"), user, user);
            return;
        }

        var present = AvailableTarget(target, zone);
        if (!present || !PortalZoneOpen(target, zone, through))
        {
            _popup.PopupEntity(Loc.GetString(present ? "dl-studio-portal-covered" : "dl-studio-portal-missing",
                ("zone", zone == "breasts" ? L("breasts") : ContactZoneName(zone))), user, user);
            return;
        }

        item.NextUse = _timing.CurTime + TimeSpan.FromSeconds(massage ? 1 : 2);
        if (massage)
        {
            Massage(user, target, item, zone, false, through);
            return;
        }

        var gain = _panels.PlayToolContact(user, target, zone);
        if (through is { } briefs)
            PortalStimulate(briefs, user, target, gain);
        else
            _arousal.AdjustArousal(user, target, gain, bodyPart: zone);
        _popup.PopupEntity(Loc.GetString("dl-studio-tool-contact", ("user", Name(user)), ("item", Name(uid)),
            ("tool", item.Kind.ToString()), ("zone", zone)), target, target);
    }

    private void TickMassager(EntityUid item, LustWishStudioComponent c)
    {
        if (Wearer(item) is not { } wearer || !Alive(wearer) || ++c.Ticks < 5) return;
        c.Ticks = 0;
        var zone = _arousal.HasFeature(wearer, "penis") ? "penis" : "vagina";
        if (_arousal.HasFeature(wearer, zone))
            Massage(wearer, wearer, c, zone, true, null);
    }

    private void Massage(EntityUid user, EntityUid target, LustWishStudioComponent c, string zone, bool worn, EntityUid? through)
    {
        var track = c.Level switch
        {
            1 => "devicevibrator" + _portalRandom.Next(1, 4),
            2 => "magicwand" + _portalRandom.Next(1, 3),
            _ => "magicwand3",
        };
        var sound = new SoundPathSpecifier($"/Audio/_DeepLagoon/LustWish/{track}.ogg");
        if (through != null && user != target && !_interaction.InRangeAndAccessible(user, target))
            _studioAudio.PlayGlobal(sound, _arousal.Participants(user, target), false);
        else
            _studioAudio.PlayPvs(sound, target);
        if (!worn && through is { } briefs)
            PortalStimulate(briefs, user, target, 6 * c.Level);
        else
            _arousal.AdjustArousal(user, target, 6 * c.Level, bodyPart: zone, underClothing: worn);
        if (!worn)
        {
            _popup.PopupEntity(Loc.GetString("dl-studio-wand-hit", ("user", Name(user))), target, target);
            return;
        }

        _jitter.DoJitter(target, TimeSpan.FromSeconds(c.Level == 3 ? 3 : 1), refresh: true);
        if (c.Level != 3) return;
        _emotes.TryEmoteWithChat(target, "ExtendedMoan");
        if (_portalRandom.Prob(.5f)) _wandStun.TryStun(target, TimeSpan.FromSeconds(.5), true);
    }
}
