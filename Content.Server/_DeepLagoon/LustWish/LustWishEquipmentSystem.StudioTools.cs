using Content.Shared.Item;
using Content.Shared.Clothing.Components;
using Content.Shared.Chemistry.Components;
using Content.Server.Body.Systems;
using Robust.Shared.Audio;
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

    [Dependency] private BloodstreamSystem _blood = default!;
    [Dependency] private Robust.Shared.Prototypes.IPrototypeManager _studioPrototypes = default!;
    private const string Wardrobe = "lustwish-wardrobe";

    private static string[] Sockets(StudioKind kind) => kind switch
    {
        Drive => ["left", "right"],
        PortalHandset => ["cover"],
        Horse => ["motor"],
        Collector => ["vessel"],
        FilterMask => ["filter"],
        Daki => ["pocket", "second", "third"],
        _ => [],
    };

    private EntityUid? Socket(EntityUid uid, string id) =>
        _containers.TryGetContainer(uid, "studio-" + id, out var slot) && slot.ContainedEntities.Count > 0
            ? slot.ContainedEntities[0] : null;

    private void InsertStudio(EntityUid uid, LustWishStudioComponent c, InteractUsingEvent e)
    {
        if (e.Handled || !_hands.IsHolding(e.User, e.Used, out _)) return;
        var part = CompOrNull<LustWishStudioComponent>(e.Used);
        if (c.Kind == TagCollar && part?.Kind == Clicker)
        {
            e.Handled = true;
            PairClicker(e.User, e.Used, part, uid, c);
            return;
        }
        if (UseThroughPortal(uid, c, e.User, e.Used))
        {
            e.Handled = true;
            return;
        }
        if (Wearer(uid) != null || c.Participant != null && c.Participant != e.User ||
            !_interaction.InRangeAndAccessible(e.User, uid) || !_blocker.CanInteract(e.User, uid)) return;
        if (c.Furniture && TryComp<LustWishRemoteComponent>(e.Used, out var remote))
        {
            PairChannel(remote, uid);
            _popup.PopupEntity(L("linked"), uid, e.User);
            e.Handled = true;
            return;
        }
        if (c.Kind == PortalBriefs && part?.Kind == PortalHandset)
        {
            e.Handled = true;
            if (!PairPortal(e.Used, uid, true)) _popup.PopupEntity(L("no-peer"), e.User, e.User);
            else _popup.PopupEntity(L(part.Peer != null ? "linked" : "stopped"), e.User, e.User);
            return;
        }
        var fits = c.Kind switch
        {
            Drive => part?.Kind is Poly or PortalHandset,
            PortalHandset => part?.Kind == Daki || MetaData(e.Used).EntityPrototype is { } proto &&
                _studioPrototypes.EnumerateParents(proto, includeSelf: true).Any(p => p.ID == "BasePlushie"),
            Horse => part?.Kind == Motor,
            FilterMask => part?.Kind == StudioKind.Filter,
            Collector => _solutions.TryGetRefillableSolution(e.Used, out _, out _),
            Daki => TryComp<ItemComponent>(e.Used, out var item) &&
                item.Size.Id is "Tiny" or "Small" && part?.Kind is not (Handle or Daki or TagCollar or StageDisk),
            _ => false
        };
        if (!fits) return;
        foreach (var id in Sockets(c.Kind))
        {
            if (Socket(uid, id) != null) continue;
            var slot = _containers.EnsureContainer<ContainerSlot>(uid, "studio-" + id);
            if (!_hands.TryDropIntoContainer(e.User, e.Used, slot)) return;
            StopStudio(uid, c);
            if (part?.Kind == PortalHandset) StopStudio(e.Used, part);
            e.Handled = true;
            _popup.PopupEntity(Name(e.Used), uid, e.User);
            return;
        }
    }

    private void EjectAttachment(EntityUid user, EntityUid item, string id)
    {
        if (Socket(item, id) is not { } part || !_containers.TryGetContainer(item, "studio-" + id, out var slot) ||
            !_containers.Remove(part, slot)) return;
        _hands.TryPickupAnyHand(user, part);
    }

    private void PackMachine(EntityUid user, EntityUid uid, LustWishStudioComponent c)
    {
        if (!c.Furniture || c.Participant != null || Terminating(uid) || !Transform(uid).Anchored) return;
        StopStudio(uid, c);
        foreach (var id in Sockets(c.Kind)) EjectAttachment(user, uid, id);
        if (Sockets(c.Kind).Any(s => Socket(uid, s) != null)) return;
        var kit = Spawn($"DLLustWish{c.Kind}Kit", Transform(uid).Coordinates);
        _hands.TryPickupAnyHand(user, kit);
        QueueDel(uid);
    }

    private static readonly string[] CostumeSlots =
        ["jumpsuit", "outerClothing", "head", "shoes", "gloves", "underwearbottom", "underweartop", "socks"];

    private void WardrobeAction(EntityUid user, EntityUid disk, LustWishStudioComponent c, string op)
    {
        var rack = _containers.EnsureContainer<Container>(disk, Wardrobe);
        if (op == "empty")
        {
            c.Outfit.Clear();
            foreach (var garment in rack.ContainedEntities.ToArray())
                if (_containers.Remove(garment, rack)) _hands.TryPickupAnyHand(user, garment);
            return;
        }
        if (op == "save" && rack.ContainedEntities.Count > 0) return;
        foreach (var slot in CostumeSlots)
        {
            var stored = rack.ContainedEntities.FirstOrDefault(e => c.Outfit.GetValueOrDefault(e) == slot);
            if (op == "change" && !stored.IsValid()) continue;
            _inventory.TryGetSlotEntity(user, slot, out var current);
            if (current is { } worn)
            {
                if (MetaData(worn).EntityPrototype?.ID.StartsWith("DLLustWish", StringComparison.Ordinal) != true ||
                    !HasComp<ClothingComponent>(worn) || HasComp<LustWishAccessoryComponent>(worn) ||
                    !_inventory.TryUnequip(user, slot)) continue;
                if (!_containers.Insert(worn, rack))
                {
                    _inventory.TryEquip(user, worn, slot);
                    continue;
                }
                c.Outfit[worn] = slot;
            }
            if (op != "change") continue;
            if (_containers.Remove(stored, rack) && _inventory.TryEquip(user, stored, slot))
                c.Outfit.Remove(stored);
            else
            {
                _containers.Insert(stored, rack);
                if (current is { } previous && _containers.Remove(previous, rack))
                {
                    _inventory.TryEquip(user, previous, slot);
                    c.Outfit.Remove(previous);
                }
            }
        }
        foreach (var id in c.Outfit.Keys.Where(e => !rack.Contains(e)).ToArray()) c.Outfit.Remove(id);
    }

    private static bool IsHandTool(StudioKind kind) => kind is Poly or Strap or Massager or Wax or Crop or Paddle or Handle or PortalHandset;

    private void UseStudioTool(EntityUid user, EntityUid target, EntityUid uid, LustWishStudioComponent c)
    {
        if (!_hands.IsHolding(user, uid, out _) || !Accessible(user, target) || !_blocker.CanInteract(user, target) ||
            c.NextUse > _timing.CurTime || c.Kind == Wax && (!c.Enabled || c.Remaining <= 0)) return;
        if (c.Kind is Poly or Strap or Massager)
        {
            ApplyHandTool(user, target, uid, c);
            return;
        }
        if (c.Kind == PortalHandset)
        {
            UseHandset(user, target, uid, c);
            return;
        }
        if (c.Kind == Clicker)
        {
            foreach (var (collar, _) in Attached(target))
            {
                if (!TryComp<LustWishStudioComponent>(collar, out var tag) || tag.Kind != TagCollar) continue;
                PairClicker(user, uid, c, collar, tag);
                break;
            }
            return;
        }
        RunWithParticipants(user, target, uid, () =>
        {
            if (!_hands.IsHolding(user, uid, out _) || !Accessible(user, target) || !_blocker.CanInteract(user, target) ||
                c.NextUse > _timing.CurTime || c.Kind == Handle && (c.Peer is not { } belt || Wearer(belt) != user)) return;
            c.NextUse = _timing.CurTime + TimeSpan.FromSeconds(2);
            float amount = c.Level + c.Variant + 1;
            var part = "anus";
            if (c.Kind == Wax)
            {
                if (!c.Enabled || c.Remaining <= 0) return;
                EnsureComp<LustWishParticipantComponent>(target).WaxUntil = _timing.CurTime + TimeSpan.FromMinutes(3);
                _popup.PopupEntity(L("wax-mark"), target, target);
                c.Remaining--;
                amount = 2;
                part = "breasts";
            }
            if (c.Kind == Crop)
            {
                amount = CropStrike(target, c.Variant);
                part = "butt";
            }
            else if (c.Kind == Paddle)
            {
                amount = c.Pattern + 2;
                _studioAudio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/Footsteps/meatslap.ogg"), target);
                c.NextUse = _timing.CurTime + TimeSpan.FromSeconds(3 - c.Pattern);
                part = "butt";
            }
            _arousal.AdjustArousal(user, target, amount, bodyPart: part);
            _popup.PopupEntity(c.Kind == Crop
                ? Loc.GetString("dl-studio-crop-hit", ("user", Name(user)))
                : $"{Name(user)} • {Name(uid)}", target, target);
        });
    }

    private void PairClicker(EntityUid user, EntityUid uid, LustWishStudioComponent c,
        EntityUid collar, LustWishStudioComponent tag)
    {
        var wearer = Wearer(collar);
        var endpoint = wearer ?? collar;
        if (!CanOperate(user, uid) || c.NextUse > _timing.CurTime ||
            !_interaction.InRangeAndAccessible(user, endpoint) || !_blocker.CanInteract(user, endpoint)) return;

        if (wearer is { } target) RunWithParticipants(user, target, collar, Link);
        else Link();

        void Link()
        {
            if (c.Peer != collar || tag.Peer != uid)
            {
                UnlinkClicker(uid, c);
                UnlinkClicker(collar, tag);
                c.Peer = collar;
                tag.Peer = uid;
                RefreshHandActions(uid, c);
                RefreshHandActions(collar, tag);
            }
            _popup.PopupEntity(L("linked"), endpoint, user);
        }
    }

    private void UnlinkClicker(EntityUid uid, LustWishStudioComponent c)
    {
        var peer = c.Peer;
        c.Peer = null;
        if (!TryComp<LustWishStudioComponent>(peer, out var other) || other.Peer != uid) return;
        other.Peer = null;
        RefreshHandActions(peer.Value, other);
    }

    private void RingClicker(EntityUid user, EntityUid uid, LustWishStudioComponent c)
    {
        if (c.NextUse > _timing.CurTime || c.Peer is not { } collar || !TryComp<LustWishStudioComponent>(collar, out var tag) ||
            tag.Peer != uid || Wearer(collar) is not { } wearer || tag.Pattern == 2 || !RemoteInRange(user, wearer, c.Open ? 3 : 12)) return;
        RunWithParticipants(user, wearer, collar, () =>
        {
            if (tag.Peer != uid || Wearer(collar) != wearer || !_hands.IsHolding(user, uid, out _) ||
                !RemoteInRange(user, wearer, c.Open ? 3 : 12) || tag.Pattern == 2) return;
            c.NextUse = _timing.CurTime + TimeSpan.FromSeconds(2);
            if (tag.Pattern == 0) _studioAudio.PlayPvs(new SoundCollectionSpecifier("FootstepBells"), wearer);
            else
            {
                _lights.SetEnabled(collar, true);
                tag.NextUse = _timing.CurTime + TimeSpan.FromSeconds(1);
            }
            _popup.PopupEntity(L("click"), wearer, wearer);
        });
    }

    public void OnStudioKiss(EntityUid user, EntityUid target)
    {
        if (user == target || !TryComp<LustWishParticipantComponent>(user, out var source) || source.Lipstick <= 0 ||
            !_arousal.CanExposePart(user, "mouth") || !_arousal.CanExposePart(target, "mouth") ||
            !_arousal.Preferences(target).Enabled) return;
        RunWithParticipants(user, target, user, () =>
        {
            if (!Accessible(user, target) || source.Lipstick <= 0 || !_arousal.CanExposePart(user, "mouth") ||
                !_arousal.CanExposePart(target, "mouth") || !_arousal.Preferences(target).Enabled) return;
            var dose = new Solution();
            dose.AddReagent("DLCrocin", 1);
            if (_blood.TryAddToChemicals(target, dose)) source.Lipstick--;
        });
    }

    private void WipeStudio(EntityUid target, LustWishParticipantComponent c, InteractUsingEvent e)
    {
        if (e.Handled || !TryComp<LustWishWipeComponent>(e.Used, out var wipe) || wipe.Used ||
            c.WaxUntil <= _timing.CurTime && c.Lipstick == 0) return;
        e.Handled = true;
        RunWithParticipants(e.User, target, e.Used, () =>
        {
            if (wipe.Used || !Accessible(e.User, target) || !_hands.IsHolding(e.User, e.Used, out _)) return;
            c.WaxUntil = TimeSpan.Zero;
            c.Lipstick = 0;
            wipe.Used = true;
            RemCompDeferred<Content.Shared.Fluids.AbsorbentComponent>(e.Used);
            EntityManager.System<MetaDataSystem>().SetEntityName(e.Used, Loc.GetString("dl-lustwish-wipe-used"));
        });
    }
}
