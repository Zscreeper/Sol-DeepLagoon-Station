using System.Numerics;
using Content.Shared.Damage.Components;
using Content.Shared.Mech.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Rotation;
using Robust.Shared.Physics.Components;

namespace Content.Server.Physics.Controllers;

public sealed partial class MoverController
{
    // Keep references only. Input, physics and gameplay fields can all change during this substep.
    private sealed record SleepingMover(PhysicsComponent Body, TransformComponent Transform,
        PullableComponent? Pullable, StaminaComponent? Stamina, AppearanceComponent? TiltAppearance);

    private readonly Dictionary<EntityUid, SleepingMover> _sleepingMovers = new();
    [Dependency] private SharedAppearanceSystem _sleepAppearance = default!;
    private static readonly Enum TiltKey = RotationVisuals.Tilt;

    private void OnSleepComponentAdded(AddedComponentEventArgs args) => ForgetSleepingMover(args.BaseArgs);
    private void OnSleepComponentRemoved(RemovedComponentEventArgs args) => ForgetSleepingMover(args.BaseArgs);

    private void ForgetSleepingMover(ComponentEventArgs args)
    {
        if (args.Component is InputMoverComponent or PhysicsComponent or PullableComponent or StaminaComponent
            or AppearanceComponent or RotationVisualsComponent or MechComponent or RelayInputMoverComponent
            or MovementRelayTargetComponent or ActiveInputMoverComponent or TransformComponent)
            _sleepingMovers.Remove(args.Owner);
    }

    private bool IsSleepingWithoutInput(InputMoverComponent mover, PhysicsComponent body)
    {
        return !body.Awake && body.LinearVelocity == Vector2.Zero && body.AngularVelocity == 0f
               && mover.HeldMoveButtons == MoveButtons.None && mover.WishDir == Vector2.Zero && !mover.SpeedBoostActive
               && (Timing.CurTick > mover.LastInputTick
                   || mover.CurTickWalkMovement == Vector2.Zero && mover.CurTickSprintMovement == Vector2.Zero
                   && mover.CurTickSpeedBoostTime == 0f);
    }

    protected override bool ShouldSkipSleepingMovement(Entity<InputMoverComponent> entity,
        PhysicsComponent body, EntityUid? relaySource)
    {
        if (relaySource != null || !IsSleepingWithoutInput(entity.Comp, body))
            return false;

        if (!_sleepingMovers.ContainsKey(entity) && !HasComp<MechComponent>(entity)
            && !RelayQuery.HasComp(entity) && !RelayTargetQuery.HasComp(entity))
        {
            _sleepingMovers.Add(entity, new SleepingMover(body, XformQuery.GetComponent(entity),
                PullableQuery.CompOrNull(entity), CompOrNull<StaminaComponent>(entity),
                HasComp<RotationVisualsComponent>(entity) ? CompOrNull<AppearanceComponent>(entity) : null));
        }

        return true;
    }

    private bool CanRemainSleeping(Entity<InputMoverComponent> entity)
    {
        if (!_sleepingMovers.TryGetValue(entity, out var sleep))
            return false;

        var mover = entity.Comp;
        if (!IsSleepingWithoutInput(mover, sleep.Body))
        {
            _sleepingMovers.Remove(entity);
            return false;
        }

        // The ordinary handler updates the relative frame, tilt and boost recovery even at rest.
        return mover.CanMove && mover.GridVelocityRotation == null && mover.RelativeRotation == mover.TargetRelativeRotation
               && mover.RelativeEntity == (sleep.Transform.GridUid ?? sleep.Transform.MapUid)
               && sleep.Pullable?.BeingPulled != true && sleep.Stamina?.SpeedBoostExhausted != true
               && (sleep.TiltAppearance == null
                   || !_sleepAppearance.TryGetData<int>(entity, TiltKey, out var tilt, sleep.TiltAppearance) || tilt == 0);
    }
}
