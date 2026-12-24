using System.Numerics;
using Content.Server.Popups;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Events;
using Content.Shared.Climbing.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Placeable;
using Content.Shared.Standing;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.LustWish;

public sealed class LustWishDancePoleSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private ClimbSystem _climb = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private PopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<LustWishDancePoleComponent, InteractHandEvent>(OnClick);
        SubscribeLocalEvent<LustWishDancePoleComponent, ComponentShutdown>(OnPoleShutdown);
        SubscribeLocalEvent<LustWishPoleDancerComponent, ComponentShutdown>(OnDancerShutdown);
        SubscribeLocalEvent<LustWishPoleDancerComponent, MoveInputEvent>(OnMoveInput);
    }

    // Only the surface on the actual build tile is allowed, even at the edge of a table.
    public bool CanInstall(EntityUid user)
    {
        var xform = Transform(user);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return false;

        foreach (var other in _maps.GetAnchoredEntities(grid, mapGrid, xform.Coordinates))
        {
            if (HasComp<LustWishDancePoleComponent>(other) || HasComp<StrapComponent>(other))
                return false;
            if (IsTable(other))
            {
                if (CompOrNull<ClimbingComponent>(user) is not { IsClimbing: true, NextTransition: null })
                    return false;
            }
            else if (TryComp<PhysicsComponent>(other, out var physics) && physics.CanCollide)
                return false;
        }

        return true;
    }

    private bool IsTable(EntityUid uid) => HasComp<ClimbableComponent>(uid) && HasComp<PlaceableSurfaceComponent>(uid);

    private bool CanDance(EntityUid user) =>
        TryComp<MobStateComponent>(user, out var mob) && mob.CurrentState == MobState.Alive &&
        !_standing.IsDown(user) && !Transform(user).Anchored && !_containers.IsEntityInContainer(user) &&
        CompOrNull<BuckleComponent>(user)?.Buckled != true &&
        TryComp<InputMoverComponent>(user, out var mover) && _blocker.CanMove(user, mover) &&
        (mover.HeldMoveButtons & MoveButtons.AnyDirection) == 0;

    private void OnClick(EntityUid uid, LustWishDancePoleComponent pole, InteractHandEvent args)
    {
        var user = args.User;
        var xform = Transform(uid);
        if (args.Handled || !xform.Anchored || !CanDance(user) || _hands.GetActiveItem(user) != null ||
            !_blocker.CanInteract(user, uid) || !_interaction.InRangeAndAccessible(user, uid) ||
            xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return;

        args.Handled = true;
        if (pole.Dancer != null)
        {
            _popup.PopupEntity(Loc.GetString("dl-lustwish-pole-busy"), uid, user);
            return;
        }

        if (HasComp<LustWishPoleDancerComponent>(user))
            return;

        EntityUid? table = null;
        foreach (var other in _maps.GetAnchoredEntities(grid, mapGrid, xform.Coordinates))
        {
            if (IsTable(other))
            {
                table = other;
                break;
            }
        }

        var origin = Transform(user).Coordinates;
        if (table is { } surface && CompOrNull<ClimbingComponent>(user)?.IsClimbing != true)
        {
            if (!_climb.CanVault(Comp<ClimbableComponent>(surface), user, surface, out _))
                return;

            var attempt = new AttemptClimbEvent(user, user, surface);
            RaiseLocalEvent(surface, ref attempt);
            if (attempt.Cancelled)
                return;

            // Start the standard climb in place, without a second movement across the table.
            _transform.SetCoordinates(user, xform.Coordinates);
            _climb.Climb(user, user, surface, silent: true);
            if (CompOrNull<ClimbingComponent>(user)?.IsClimbing != true)
            {
                _transform.SetCoordinates(user, origin);
                return;
            }

            if (!CanDance(user))
                return;
        }
        else
            _transform.SetCoordinates(user, xform.Coordinates);

        // Setting zero velocity alone does not wake a stationary body to process table contacts.
        if (TryComp<PhysicsComponent>(user, out var physics))
        {
            _physics.SetAwake((user, physics), true);
            _physics.SetLinearVelocity(user, Vector2.Zero, body: physics);
        }
        _transform.SetLocalRotation(user, Direction.South.ToAngle());
        pole.Dancer = user;
        var dance = AddComp<LustWishPoleDancerComponent>(user);
        dance.Pole = uid;
        dance.Started = _timing.CurTime;
        Dirty(user, dance);
        _popup.PopupEntity(Loc.GetString("dl-lustwish-pole-dance", ("user", Identity.Entity(user, EntityManager))), user);
    }

    private void OnMoveInput(Entity<LustWishPoleDancerComponent> ent, ref MoveInputEvent args)
    {
        if (args.HasDirectionalMovement)
            RemComp<LustWishPoleDancerComponent>(ent.Owner);
    }

    private void OnDancerShutdown(EntityUid uid, LustWishPoleDancerComponent dance, ComponentShutdown args)
    {
        if (TryComp<LustWishDancePoleComponent>(dance.Pole, out var pole) && pole.Dancer == uid)
            pole.Dancer = null;
    }

    private void OnPoleShutdown(EntityUid uid, LustWishDancePoleComponent pole, ComponentShutdown args)
    {
        if (pole.Dancer is { } user && !TerminatingOrDeleted(user))
            RemComp<LustWishPoleDancerComponent>(user);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<LustWishPoleDancerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var dance, out var body))
        {
            if (!CanDance(uid) || !TryComp<TransformComponent>(dance.Pole, out var pole) || !pole.Anchored ||
                body.ParentUid != pole.ParentUid || Vector2.DistanceSquared(body.LocalPosition, pole.LocalPosition) > .01f * .01f)
            {
                if (TryComp<PhysicsComponent>(uid, out var physics))
                    _physics.SetAwake((uid, physics), true);
                RemCompDeferred<LustWishPoleDancerComponent>(uid);
                continue;
            }

            var elapsed = (float) (_timing.CurTime - dance.Started).TotalSeconds;
            var direction = elapsed switch
            {
                < 2f => Direction.South,
                < 3.2f => Direction.East,
                < 3.8f => Direction.West,
                < 4.4f => Direction.East,
                < LustWishPoleDancerComponent.Duration => Direction.North,
                _ => Direction.South,
            };
            if (body.LocalRotation != direction.ToAngle())
                _transform.SetLocalRotation(uid, direction.ToAngle(), body);
            if (elapsed >= LustWishPoleDancerComponent.Duration)
                RemCompDeferred<LustWishPoleDancerComponent>(uid);
        }
    }
}
