using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Buckle.Components;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using static Content.Shared._DeepLagoon.LustWish.StudioKind;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    [Dependency] private SharedMapSystem _pillowMaps = default!;
    [Dependency] private ChatSystem _emotes = default!;
    private const string Pillows = "pillows";

    private void InitializePillows()
    {
        SubscribeLocalEvent<LustWishStudioComponent, UseInHandEvent>(PlacePillow);
        SubscribeLocalEvent<LustWishPillowPileComponent, InteractUsingEvent>((uid, pile, ev) =>
        {
            if (ev.Handled || !TryComp<LustWishStudioComponent>(ev.Used, out var item) || item.Kind != Pillow) return;
            ev.Handled = true;
            if (CanOperate(ev.User, ev.Used)) AddPillow(uid, pile, ev.User, ev.Used, item);
        }, before: BeforeStorage);
        SubscribeLocalEvent<LustWishPillowPileComponent, GetVerbsEvent<AlternativeVerb>>((uid, pile, ev) =>
        {
            if (!ev.CanInteract || !ev.CanAccess || ev.Hands == null || !FreePile(uid)) return;
            var user = ev.User;
            ev.Verbs.Add(new AlternativeVerb
            {
                Text = L("pillow-take"),
                Priority = 5,
                Act = () =>
                {
                    if (!FreePile(uid) || !_blocker.CanInteract(user, uid) || !_interaction.InRangeAndAccessible(user, uid) ||
                        !_containers.TryGetContainer(uid, Pillows, out var contents) || contents.ContainedEntities.Count == 0) return;
                    var item = contents.ContainedEntities[^1];
                    if (!_hands.TryPickupAnyHand(user, item)) return;
                    UpdatePile(uid, pile, contents);
                },
            });
        });
    }

    private bool FreePile(EntityUid uid) => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
        TryComp<StrapComponent>(uid, out var strap) && strap.BuckledEntities.Count == 0;

    private void PlacePillow(EntityUid item, LustWishStudioComponent pillow, UseInHandEvent ev)
    {
        if (ev.Handled || pillow.Kind != Pillow || !CanOperate(ev.User, item)) return;
        ev.Handled = true;
        var xform = Transform(ev.User);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map)) return;
        var tile = _pillowMaps.GetTileRef(grid, map, xform.Coordinates);
        if (tile.Tile.IsEmpty) return;
        foreach (var existing in _pillowMaps.GetAnchoredEntities(grid, map, tile.GridIndices))
        {
            if (!TryComp<LustWishPillowPileComponent>(existing, out var pile)) continue;
            AddPillow(existing, pile, ev.User, item, pillow);
            return;
        }

        var uid = Spawn("DLLustWishPillowPile", xform.Coordinates);
        if (!AddPillow(uid, Comp<LustWishPillowPileComponent>(uid), ev.User, item, pillow))
            QueueDel(uid);
    }

    private bool AddPillow(EntityUid uid, LustWishPillowPileComponent pile, EntityUid user, EntityUid item,
        LustWishStudioComponent pillow)
    {
        if (!_interaction.InRangeAndAccessible(user, uid) || !_blocker.CanInteract(user, uid)) return false;
        var contents = _containers.EnsureContainer<Container>(uid, Pillows);
        var count = contents.ContainedEntities.Count;
        var error = !FreePile(uid) ? "occupied" : count >= 3 ? "full" :
            count > 0 && Comp<LustWishStudioComponent>(contents.ContainedEntities[0]).Variant / 2 != pillow.Variant / 2
                ? "mismatch" : null;
        if (error != null)
        {
            _popup.PopupEntity(L("pillow-" + error), uid, user);
            return false;
        }

        if (!_hands.TryDropIntoContainer(user, item, contents)) return false;
        UpdatePile(uid, pile, contents);
        return true;
    }

    private void UpdatePile(EntityUid uid, LustWishPillowPileComponent pile, BaseContainer contents)
    {
        var count = contents.ContainedEntities.Count;
        if (count == 0)
        {
            QueueDel(uid);
            return;
        }

        var variant = Comp<LustWishStudioComponent>(contents.ContainedEntities[0]).Variant;
        var color = variant < 2 ? "pink" : "teal";
        pile.State = count switch
        {
            1 => color + (variant % 2 == 0 ? "-round" : "-square"),
            2 => "small-" + color,
            _ => "large-" + color,
        };
        var seat = count == 2;
        _buckles.SetEmptyStrapPose((uid, Comp<StrapComponent>(uid)), seat ? StrapPosition.Stand : StrapPosition.Down,
            seat ? Angle.Zero : Angle.FromDegrees(-90), new Vector2(0, count == 1 ? 5 / 32f : 0));
        Dirty(uid, pile);
    }

    private void PillowHit(EntityUid user, EntityUid target, LustWishStudioComponent c)
    {
        if (c.NextUse > _timing.CurTime || !Accessible(user, target) || !_blocker.CanInteract(user, target)) return;
        c.NextUse = _timing.CurTime + TimeSpan.FromSeconds(1);
        Spawn("DLLustWishFeathers", Transform(target).Coordinates);
        _studioAudio.PlayPvs(new SoundPathSpecifier("/Audio/_DeepLagoon/LustWish/hug.ogg"), target);
        _popup.PopupEntity(Loc.GetString("dl-studio-pillow-hit", ("user", Name(user))), target, target);
        if (_portalRandom.Prob(.1f)) _emotes.TryEmoteWithChat(target, "Laugh");
    }
}
