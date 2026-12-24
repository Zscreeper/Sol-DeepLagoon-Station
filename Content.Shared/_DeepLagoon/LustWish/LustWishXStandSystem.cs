using Content.Shared.ActionBlocker;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.LustWish;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LustWishXStandComponent : Component
{
    [AutoNetworkedField] public bool Reinforced;
    public DoAfterId? Escape;
}

[Serializable, NetSerializable]
public sealed partial class LustWishStandEscapeEvent : SimpleDoAfterEvent;

/// <summary>Intercept normal unbuckling on both sides, including the alert and pulling.</summary>
public sealed class LustWishXStandSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedBuckleSystem _buckles = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<LustWishXStandComponent, UnstrapAttemptEvent>(OnAttempt);
        if (_net.IsClient) return;
        SubscribeLocalEvent<LustWishXStandComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<LustWishXStandComponent, LustWishStandEscapeEvent>(OnEscape);
        SubscribeLocalEvent<LustWishXStandComponent, UnstrappedEvent>(OnReleased);
    }

    private void OnAttempt(Entity<LustWishXStandComponent> ent, ref UnstrapAttemptEvent ev)
    {
        if (ev.Cancelled || !ent.Comp.Reinforced && ev.User != ev.Buckle.Owner) return;
        ev.Cancelled = true;
        if (_net.IsClient || ev.User is not { } user) return;
        if (ent.Comp.Reinforced)
        {
            if (ev.Popup) _popup.PopupEntity(Loc.GetString("dl-studio-stand-locked"), ent, user);
            return;
        }

        if (ent.Comp.Escape != null || !_blocker.CanConsciouslyPerformAction(user)) return;
        var args = new DoAfterArgs(EntityManager, user, TimeSpan.FromMinutes(2),
            new LustWishStandEscapeEvent(), ent.Owner, ent.Owner)
        {
            NeedHand = false,
            RequireCanInteract = false,
            MultiplyDelay = false,
            CancelDuplicate = false,
        };
        if (_doAfter.TryStartDoAfter(args, out var id))
            ent.Comp.Escape = id;
    }

    private void OnEscape(EntityUid uid, LustWishXStandComponent stand, LustWishStandEscapeEvent ev)
    {
        if (stand.Escape != ev.DoAfter.Id) return;
        stand.Escape = null;
        if (ev.Cancelled || ev.Handled || stand.Reinforced || !IsOccupant(uid, ev.User)) return;
        ev.Handled = true;
        _buckles.Unbuckle((ev.User, null), ev.User);
    }

    private bool IsOccupant(EntityUid stand, EntityUid user) =>
        TryComp<BuckleComponent>(user, out var buckle) && buckle.BuckledTo == stand;

    private void OnVerbs(EntityUid uid, LustWishXStandComponent stand, GetVerbsEvent<Verb> ev)
    {
        var user = ev.User;
        // Never gate the OOC exit on hands, consciousness or the ability to interact.
        if (IsOccupant(uid, user))
        {
            ev.Verbs.Add(new Verb
            {
                Text = Loc.GetString("dl-hypno-ooc-escape"),
                Act = () =>
                {
                    if (IsOccupant(uid, user))
                        _buckles.Unbuckle((user, null), user);
                },
            });
            return;
        }

        if (stand.Reinforced || !ev.CanAccess || !ev.CanInteract || ev.Hands == null ||
            !TryComp<StrapComponent>(uid, out var strap)) return;
        foreach (var occupant in strap.BuckledEntities)
        {
            ev.Verbs.Add(new Verb
            {
                Text = Loc.GetString("dl-studio-stand-tighten"),
                Act = () =>
                {
                    if (stand.Reinforced || !IsOccupant(uid, occupant) || IsOccupant(uid, user) ||
                        !_interaction.InRangeAndAccessible(user, uid) || !_blocker.CanInteract(user, uid)) return;
                    stand.Reinforced = true;
                    CancelEscape(stand);
                    Dirty(uid, stand);
                    _popup.PopupEntity(Loc.GetString("dl-studio-stand-locked"), uid, occupant);
                },
            });
        }
    }

    private void CancelEscape(LustWishXStandComponent stand)
    {
        if (stand.Escape is not { } id) return;
        stand.Escape = null;
        if (_doAfter.IsRunning(id)) _doAfter.Cancel(id);
    }

    private void OnReleased(Entity<LustWishXStandComponent> ent, ref UnstrappedEvent ev)
    {
        CancelEscape(ent.Comp);
        ent.Comp.Reinforced = false;
        Dirty(ent);
    }
}
