using Content.Shared.Actions;
using Content.Shared.Clothing;
using Content.Shared.Gravity;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Events;
using Robust.Shared.Physics.Events;
using Content.Shared.Mech.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared.Mech.EntitySystems;

public abstract partial class SharedMechSystem
{
    [Dependency] private SharedGravitySystem _flightGravity = default!;
    [Dependency] private SharedMapSystem _flightMap = default!;
    [Dependency] private SharedPhysicsSystem _flightPhysics = default!;

    private void InitializeFlight()
    {
        SubscribeLocalEvent<MechComponent, PreventCollideEvent>(OnMechPreventCollide);
        SubscribeLocalEvent<MechSpaceFlightComponent, MechToggleFlightCameraEvent>(OnToggleFlightCamera);
        SubscribeLocalEvent<MechSpaceFlightComponent, MapInitEvent>(OnFlightMapInit);
        SubscribeLocalEvent<MechSpaceFlightComponent, GravityChangedEvent>(OnFlightGravityChanged);
        SubscribeLocalEvent<MechSpaceFlightComponent, EntParentChangedMessage>(OnFlightParentChanged);
        SubscribeLocalEvent<MechSpaceFlightComponent, IsWeightlessEvent>(OnFlightIsWeightless,
            before: new[] { typeof(SharedMagbootsSystem) });
        SubscribeLocalEvent<MechSpaceFlightComponent, PullStartedMessage>(OnFlightPullChanged);
        SubscribeLocalEvent<MechSpaceFlightComponent, PullStoppedMessage>(OnFlightPullChanged);
    }

    private void OnFlightMapInit(EntityUid uid, MechSpaceFlightComponent flight, MapInitEvent args)
    {
        UpdateGravityRotation(uid, flight);
    }

    private void OnFlightGravityChanged(Entity<MechSpaceFlightComponent> entity, ref GravityChangedEvent args)
    {
        UpdateGravityRotation(entity, entity.Comp);
    }

    private void OnFlightParentChanged(Entity<MechSpaceFlightComponent> entity, ref EntParentChangedMessage args)
    {
        UpdateGravityRotation(entity, entity.Comp);
    }

    private void OnFlightIsWeightless(Entity<MechSpaceFlightComponent> entity, ref IsWeightlessEvent args)
    {
        var xform = Transform(entity);
        if (args.Handled || !IsUnsupportedInSpace(xform) || _flightGravity.EntityGridOrMapHaveGravity((entity.Owner, xform)))
            return;

        // Built-in magboots still provide traction on tiles, but cannot grip in open space.
        args.IsWeightless = true;
        args.Handled = true;
    }

    private void OnFlightPullChanged(EntityUid uid, MechSpaceFlightComponent flight, PullMessage args)
    {
        // Pulling changes the body's rotation lock when the joint starts or ends.
        if (uid == args.PulledUid)
            UpdateGravityRotation(uid, flight);
    }

    private void UpdateGravityRotation(EntityUid uid, MechSpaceFlightComponent flight)
    {
        if (!_net.IsServer || TerminatingOrDeleted(uid) || !TryComp<PhysicsComponent>(uid, out var body)
            || !TryComp<MechComponent>(uid, out var mech))
            return;

        UpdateFlightForSurface(uid, mech, flight, body, IsUnsupportedInSpace(Transform(uid)));
    }

    private void OnMechPreventCollide(EntityUid uid, MechComponent mech, ref PreventCollideEvent args)
    {
        if (HasComp<MechComponent>(args.OtherEntity))
        {
            var ourFlight =
                TryComp<MechSpaceFlightComponent>(uid, out var flight)
                && flight.Active;

            var otherFlight =
                TryComp<MechSpaceFlightComponent>(
                    args.OtherEntity, out var other)
                && other.Active;

            if (!ourFlight && !otherFlight)
                args.Cancelled = true;

            return;
        }

        if (HasComp<MobMoverComponent>(args.OtherEntity))
            args.Cancelled = true;
    }

    private void OnToggleFlightCamera(EntityUid uid, MechSpaceFlightComponent flight, MechToggleFlightCameraEvent args)
    {
        if (args.Handled || !TryComp<MechComponent>(uid, out var mech) ||
            mech.PilotSlot.ContainedEntity != args.Performer)
            return;

        args.Handled = true;
        flight.CameraUnlocked = !flight.CameraUnlocked;
        DirtyField(uid, flight, nameof(flight.CameraUnlocked));
        _actions.SetToggled(flight.CameraActionEntity, flight.LockCamera != flight.CameraUnlocked);
    }

    private void SetFlightMode(EntityUid uid, MechSpaceFlightComponent flight, bool active)
    {
        if (flight.Active != active || flight.HeldButtons != ShuttleButtons.None)
        {
            flight.Active = active;
            flight.HeldButtons = ShuttleButtons.None;
            Dirty(uid, flight);
        }
    }

    public bool IsUnsupportedInSpace(TransformComponent transform)
    {
        if (transform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var gridComp) &&
            _flightMap.TryGetTileRef(grid, gridComp, transform.Coordinates, out var tile) && !tile.Tile.IsEmpty)
            return false;

        // Grid gravity alone supplies no footing over a missing tile.
        // A planetary map can still support ordinary movement off-grid.
        return transform.MapUid is { } map && !_flightGravity.EntityGridOrMapHaveGravity(map);
    }

    public bool UpdateFlightForSurface(EntityUid uid, MechComponent mech, MechSpaceFlightComponent flight,
        PhysicsComponent body, bool unsupported)
    {
        if (!_net.IsServer)
            return false;

        var grounded = !unsupported && _flightGravity.EntityGridOrMapHaveGravity(uid);
        if (body.FixedRotation != grounded)
            _flightPhysics.SetFixedRotation(uid, grounded, body: body);
        if (grounded)
        {
            if (body.AngularVelocity != 0f)
                _flightPhysics.SetAngularVelocity(uid, 0f, body: body);
            if (body.BodyStatus != BodyStatus.OnGround)
                _flightPhysics.SetBodyStatus(uid, body, BodyStatus.OnGround);
        }

        if (flight.Active == unsupported || mech.Broken ||
            mech.PilotSlot?.ContainedEntity is not { } pilot)
            return false;

        SetFlightMode(uid, flight, unsupported);
        UpdateMechZoom(pilot, mech, flight);
        return true;
    }

    public void UseFlightEnergy(EntityUid uid, MechComponent mech, MechSpaceFlightComponent flight, float frameTime)
    {
        if (!_net.IsServer)
            return;

        flight.PendingEnergyUse += flight.EnergyPerSecond * frameTime * 0.1f;
        if (flight.PendingEnergyUse < MathF.Min(5f, mech.Energy.Float()))
            return;

        var charge = (int) flight.PendingEnergyUse;
        if (mech.Energy < 1)
        {
            flight.PendingEnergyUse = 0;
            TryChangeEnergy(uid, -mech.Energy, mech);
            return;
        }

        flight.PendingEnergyUse -= charge;
        TryChangeEnergy(uid, -Content.Shared.FixedPoint.FixedPoint2.Min(mech.Energy, charge), mech);
    }
}

public sealed partial class MechToggleFlightCameraEvent : InstantActionEvent;
