using Content.Shared.Standing;
using Content.Shared.Item;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared._DeepLagoon.BodyCustomization;
using Content.Shared.Sprite;
using Content.Server.Holosign;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using System.Numerics;
using System.Linq;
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

    [Dependency] private SharedPointLightSystem _lights = default!;
    [Dependency] private SharedBuckleSystem _buckles = default!;
    [Dependency] private SharedScaleVisualsSystem _scale = default!;
    [Dependency] private SharedAudioSystem _studioAudio = default!;
    [Dependency] private SharedItemSystem _studioItems = default!;
    [Dependency] private ClothingSystem _studioClothing = default!;

    private readonly Dictionary<EntityUid, (EntityUid Item, Vector2 Original, Vector2 Applied)> _scales = new();

    public void ConfigureStudio(EntityUid item, int variant, string inscription)
    {
        if (!TryComp<LustWishStudioComponent>(item, out var c) || Wearer(item) != null) return;
        if ((uint)variant < c.Variants.Length) c.Variant = variant;
        if (c.IsCollar && inscription is { Length: > 0 and <= 28 }) c.Label = CleanLabel(inscription);
        if (c.Kind == Bindings && TryComp<LustWishAccessoryComponent>(item, out var rope))
        {
            rope.Slot = c.Labels[c.Variant];
            rope.RestrictHands = rope.Slot == "wrists";
            rope.RestrictLegs = rope.Slot == "ankles";
        }
        if (c.Kind == Privacy && TryComp<HolosignProjectorComponent>(item, out var projector))
            projector.SignProto = variant == 1 ? "DLLustWishAdvisory" : "DLLustWishPrivate";
        SyncStudio(item, c);
    }

    private void SyncStudio(EntityUid uid, LustWishStudioComponent c)
    {
        var gear = CompOrNull<LustWishAccessoryComponent>(uid);
        var shape = c.Shape;
        c.State = c.Kind switch
        {
            PortalHandset when c.Peer != null => "paired",
            Test when c.Open => c.State,
            StageDisk when _containers.TryGetContainer(uid, Wardrobe, out var rack) && rack.ContainedEntities.Count > 0 => "remove",
            Wax when c.Enabled => "lit",
            Lipstick when c.Open => "open",
            Massager when c.Enabled => "active",
            Sleepbag when c.Enabled => "inflated",
            Sleepbag when c.Open => "open",
            FilterMask when c.Enabled => "active",
            Signal when gear?.Active == true => SpeedState(gear.Intensity),
            VibroRing when gear?.Active == true => c.Variant == 0 ? "active" : "teal-active",
            Collector when c.Enabled => SpeedState(c.Level),
            Horse when Socket(uid, "motor") != null => "motor",
            Handle => "handle",
            Motor => "motor",
            StudioKind.Filter => "filter",
            _ => shape,
        };
        c.Worn = c.Kind switch
        {
            Collector => VesselLevel(uid),
            PortalBriefs => Comp<LustWishPortalDeviceComponent>(uid).Disguise,
            PortalHandset when Socket(uid, "cover") is { } cover => MetaData(cover).EntityPrototype?.ID ?? "",
            Sybian or Drive or Horse when c.Participant != null => "over",
            Binder => c.Variant == 0 ? "worn" : "classic-worn",
            TailPlug or StudioKind.Double => "worn",
            Massager => c.Enabled ? "worn-active" : "worn",
            Sleepbag => c.State,
            Bindings => gear?.Slot ?? "",
            Clips when gear?.Wearer is { } body => ClipFit(body),
            _ => "",
        };
        if (c.Kind is Poly or Binder or Sleepbag or Pillow)
            _studioItems.SetHeldPrefix(uid, c.State == "icon" && c.Kind != Pillow ? null : c.State);
        if (c.Kind is Crop or TagCollar or FilterMask or Strap)
            _studioClothing.SetEquippedPrefix(uid, c.Kind == Crop ? (c.Variant >= 2 ? "crop" : null) :
                c.State == "icon" ? null : c.State);
        Dirty(uid, c);
        if (c.ItemActions.Count > 0 && !Terminating(uid)) RefreshHandActions(uid, c);
    }

    private string VesselLevel(EntityUid uid)
    {
        if (Socket(uid, "vessel") is not { } vessel ||
            !_solutions.TryGetRefillableSolution(vessel, out _, out var solution) ||
            solution.Volume <= 0 || solution.MaxVolume <= 0) return "";
        return ((float)solution.Volume / (float)solution.MaxVolume) switch
        {
            < .34f => "level1", < .67f => "level2", _ => "level3"
        };
    }

    private static string SpeedState(int level) => level switch { 1 => "low", 2 => "medium", _ => "high" };

    private string ClipFit(EntityUid wearer)
    {
        if (!_arousal.CanExposePart(wearer, "breasts") || !TryComp<HumanoidAppearanceComponent>(wearer, out var body) ||
            body.BodyFeatures.FirstOrDefault(b => b.Enabled && b.Part == "breasts") is not { } feature) return "";
        var sizes = BodyCustomizationCatalog.Sizes(feature.Part, feature.Shape);
        var index = Array.IndexOf(sizes, feature.Size);
        return index < 0 || sizes.Length == 0 ? "medium" : (index * 3 / sizes.Length) switch
        {
            0 => "small", 1 => "medium", _ => "large"
        };
    }

    private bool CanWearStudio(EntityUid uid, EntityUid target, EntityUid? user = null)
    {
        if (!TryComp<LustWishStudioComponent>(uid, out var c)) return true;
        return c.Kind switch
        {
            Sleepbag => c.Open,
            PortalHandset or PortalBriefs => CanWearPortal(uid, target),
            Clips => ClipFit(target) != "",
            TailPlug => CanWearTail(target, user),
            VibroRing => _arousal.CanExposePart(target, "penis"),
            _ => true,
        };
    }

    private bool CanWearTail(EntityUid target, EntityUid? user)
    {
        if (!HasComp<HumanoidAppearanceComponent>(target)) return false;
        if (_inventory.TryGetSlotEntity(target, "jumpsuit", out var uniform))
        {
            if (user is { } actor)
                _popup.PopupEntity(Loc.GetString("dl-studio-tail-uniform", ("item", Name(uniform.Value))), target, actor);
            return false;
        }

        if (!_inventory.TryGetSlotEntity(target, "outerClothing", out var outer) ||
            MetaData(outer.Value).EntityPrototype is not { } prototype ||
            !_studioPrototypes.EnumerateAllParents<Robust.Shared.Prototypes.EntityPrototype>(prototype.ID, includeSelf: true).Any(p =>
                p.id is "ClothingOuterHardsuitBase" or "ClothingOuterHardsuitBaseNoPlateholder" or
                    "ClothingOuterEVASuitBase" or "ClothingModsuitChestplateBase"))
            return true;

        if (user is { } wearer)
            _popup.PopupEntity(Loc.GetString("dl-studio-tail-suit", ("item", Name(outer.Value))), target, wearer);
        return false;
    }

    private void ScaleWearer(EntityUid uid, EntityUid wearer, float factor)
    {
        var original = _scale.GetSpriteScale(wearer);
        if (_scales.TryGetValue(wearer, out var old))
        {
            if (old.Item != uid) return;
            _scales.Remove(wearer);
            if (old.Applied == original) original = old.Original;
        }
        if (factor != 1f) _scales[wearer] = (uid, original, original * factor);
        _scale.SetSpriteScale(wearer, original * factor);
    }

    private void JoinPair(EntityUid uid, LustWishStudioComponent c, EntityUid wearer, EntityUid other)
    {
        if (wearer == other || Wearer(uid) != wearer || c.Participant != null || !Accessible(wearer, other) ||
            !_blocker.CanInteract(wearer, other) || !_blocker.CanConsciouslyPerformAction(other)) return;
        c.Participant = other;
        c.Controller = wearer;
        if (c.Kind == DualHarness)
        {
            if (HasComp<StrapComponent>(wearer) || CompOrNull<StandingStateComponent>(wearer)?.Standing == false)
            {
                c.Participant = c.Controller = null;
                return;
            }
            EnsureComp<LustWishParticipantComponent>(wearer).Harness = uid;
            EnsureComp<StrapComponent>(wearer);
            if (!_buckles.TryBuckle(other, other, wearer)) { StopStudio(uid, c); return; }
            Comp<LustWishAccessoryComponent>(uid).RestrictLegs = true;
            Refresh(wearer);
        }
        c.Enabled = true;
        _popup.PopupEntity(L("linked"), other, other);
        _popup.PopupEntity(L("linked"), wearer, wearer);
    }

    private void TakeHandle(EntityUid uid, LustWishStudioComponent c, EntityUid user)
    {
        if (Wearer(uid) != user || !_hands.TryGetEmptyHand(user, out _) || c.Peer != null || !_blocker.CanInteract(user, uid)) return;
        var handle = Spawn("DLLustWishHandle", Transform(user).Coordinates);
        if (!_hands.TryPickupAnyHand(user, handle)) { QueueDel(handle); return; }
        c.Peer = handle;
        var h = Comp<LustWishStudioComponent>(handle);
        h.Peer = uid;
        h.Controller = user;
        h.Level = c.Variant + 1;
    }

    private void ReturnHandle(EntityUid uid, LustWishStudioComponent c)
    {
        var handle = c.Kind == Handle ? uid : c.Peer;
        if (handle == null || !TryComp<LustWishStudioComponent>(handle, out var h)) return;
        if (TryComp<LustWishStudioComponent>(h.Peer, out var belt) && belt.Peer == handle) belt.Peer = null;
        h.Peer = null;
        if (!Terminating(handle.Value)) QueueDel(handle.Value);
    }

    private void StudioRemoved(EntityUid uid, EntityUid wearer)
    {
        if (TryComp<LustWishAccessoryComponent>(uid, out var gear)) gear.WearRevision++;
        if (!TryComp<LustWishStudioComponent>(uid, out var c))
        {
            if (!TerminatingOrDeleted(wearer)) _actions.RemoveProvidedActions(wearer, uid);
            return;
        }
        if (c.Kind == LatexJacket && _jacketEscapes.Remove(uid, out var escape) && _doAfter.IsRunning(escape))
            _doAfter.Cancel(escape);
        StopStudio(uid, c);
        if (c.Kind == Strap) ReturnHandle(uid, c);
        if (c.Kind == SynTech && _scales.ContainsKey(wearer) && !Terminating(wearer)) ScaleWearer(uid, wearer, 1f);
        if (c.Kind == Sleepbag) c.Armed = false;
        if (c.Kind == TagCollar) UnlinkClicker(uid, c);
        if (!Terminating(uid)) SyncStudio(uid, c);
        if (!TerminatingOrDeleted(wearer)) _actions.RemoveProvidedActions(wearer, uid);
    }

    private void ShutdownStudio(EntityUid uid, LustWishStudioComponent c, ComponentShutdown args)
    {
        if (c.Kind == Handle) ReturnHandle(uid, c);
        if (c.Kind is Clicker or TagCollar) UnlinkClicker(uid, c);
        if (Wearer(uid) is { } wearer) StudioRemoved(uid, wearer);
        else StopStudio(uid, c);
    }

    private void StopStudio(EntityUid uid, LustWishStudioComponent c)
    {
        if (c.Kind is DualHarness or StudioKind.Double && c.Controller is { } carrier &&
            TryComp<LustWishParticipantComponent>(carrier, out var actor) && actor.Harness == uid)
        {
            actor.Harness = null;
            if (c.Participant is { } other && TryComp<BuckleComponent>(other, out var buckle) && buckle.BuckledTo == carrier)
                _buckles.Unbuckle((other, buckle), null);
            RemCompDeferred<StrapComponent>(carrier);
            if (TryComp<LustWishAccessoryComponent>(uid, out var worn)) worn.RestrictLegs = false;
            if (!Terminating(carrier)) Refresh(carrier);
        }
        if (c.Kind is PortalBriefs or PortalHandset && TryComp<LustWishPortalDeviceComponent>(uid, out var device))
        {
            device.Vibrating = false;
            if (c.Kind == PortalBriefs)
                foreach (var handset in device.Links)
                    if (TryComp<LustWishStudioComponent>(handset, out var linked) && !Terminating(handset))
                        StopStudio(handset, linked);
        }
        if (c.Kind == Drive)
            foreach (var slot in Sockets(Drive))
                if (Socket(uid, slot) is { } tool && TryComp<LustWishStudioComponent>(tool, out var head) && head.Kind == PortalHandset)
                    StopStudio(tool, head);
        if (!c.Furniture) c.Participant = null;
        c.Controller = c.Remote = null;
        c.Enabled = false;
        c.Ticks = 0;
        if (TryComp<LustWishAccessoryComponent>(uid, out var gear))
        {
            gear.Active = false;
            gear.ActiveController = null;
        }
        if (Terminating(uid)) return;
        if (c.Kind is Wax or TagCollar) _lights.SetEnabled(uid, false);
        SyncStudio(uid, c);
    }
}
