using Content.Server._DeepLagoon.DigitalCamera;
using Content.Shared.Gateway;
using Content.Shared.Power;
using Content.Shared.Teleportation.Components;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.Physics.Systems;

namespace Content.Server._DeepLagoon.Reserved;

/// <summary>Added to the hotel's main grid by the Reserved station configuration.</summary>
[RegisterComponent]
public sealed partial class DLReservedHotelGridComponent : Component;

/// <summary>A dedicated endpoint, deliberately outside the public gateway directory.</summary>
[RegisterComponent]
public sealed partial class DLReservedGatewayComponent : Component
{
    [DataField]
    public bool Central;
}

public sealed partial class ReservedGatewaySystem : EntitySystem
{
    [Dependency] private LinkedEntitySystem _links = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    private (EntityUid Hotel, EntityUid Central)? _current;
    private bool _dirty;

    public override void Initialize()
    {
        base.Initialize();
        // Station grid components may be installed after the mapped gateways initialize.
        Watch<DLReservedHotelGridComponent>();
        Watch<LagoonNetworkRelayOriginComponent>();
        Watch<DLReservedGatewayComponent>();
        SubscribeLocalEvent<DLReservedGatewayComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DLReservedGatewayComponent, AnchorStateChangedEvent>(
            (Entity<DLReservedGatewayComponent> _, ref AnchorStateChangedEvent _) => _dirty = true);
        SubscribeLocalEvent<DLReservedGatewayComponent, EntityPausedEvent>(
            (Entity<DLReservedGatewayComponent> _, ref EntityPausedEvent _) => _dirty = true);
        SubscribeLocalEvent<DLReservedGatewayComponent, EntityUnpausedEvent>(
            (Entity<DLReservedGatewayComponent> _, ref EntityUnpausedEvent _) => _dirty = true);
    }

    private void Watch<T>() where T : IComponent
    {
        SubscribeLocalEvent<T, ComponentStartup>((Entity<T> _, ref ComponentStartup _) => _dirty = true);
        SubscribeLocalEvent<T, ComponentShutdown>((Entity<T> _, ref ComponentShutdown _) => _dirty = true);
        SubscribeLocalEvent<T, EntParentChangedMessage>((Entity<T> _, ref EntParentChangedMessage _) => _dirty = true);
    }

    private void OnMapInit(Entity<DLReservedGatewayComponent> ent, ref MapInitEvent args)
    {
        // Links in a saved grid may point outside that grid. Rebuild them from live endpoints.
        Close(ent.Owner);
        _dirty = true;
    }

    public override void Update(float frameTime)
    {
        if (!_dirty)
            return;

        _dirty = false;
        var desired = FindPair();
        if (desired == _current)
            return;

        if (_current is { } previous)
        {
            Close(previous.Hotel);
            Close(previous.Central);
            _current = null;
        }

        if (desired is not { } pair)
            return;

        if (!_physics.SetCanCollide(pair.Hotel, true) ||
            !_physics.SetCanCollide(pair.Central, true) ||
            !_links.TryLink(pair.Hotel, pair.Central))
        {
            Close(pair.Hotel);
            Close(pair.Central);
            return;
        }

        _current = pair;
        SetVisuals(pair.Hotel, true);
        SetVisuals(pair.Central, true);
    }

    private (EntityUid Hotel, EntityUid Central)? FindPair()
    {
        EntityUid? hotel = null;
        EntityUid? central = null;
        var query = EntityQueryEnumerator<DLReservedGatewayComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var gate, out var xform))
        {
            if (LifeStage(uid) != EntityLifeStage.MapInitialized || !xform.Anchored ||
                xform.GridUid is not { } grid || xform.ParentUid != grid || TerminatingOrDeleted(grid))
                continue;

            if (gate.Central && HasComp<LagoonNetworkRelayOriginComponent>(grid))
            {
                if (central != null)
                    return null;
                central = uid;
            }
            else if (!gate.Central && HasComp<DLReservedHotelGridComponent>(grid))
            {
                if (hotel != null)
                    return null;
                hotel = uid;
            }
        }

        if (hotel is not { } a || central is not { } b ||
            Transform(a).GridUid == Transform(b).GridUid ||
            Transform(a).MapUid is not { } map || Transform(b).MapUid != map)
            return null;

        return (a, b);
    }

    private void Close(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        // Removing the link also clears its reciprocal entry. An inactive gate
        // must not intercept movement or break a passerby's pull.
        RemComp<LinkedEntityComponent>(uid);
        _physics.SetCanCollide(uid, false);
        SetVisuals(uid, false);
    }

    private void SetVisuals(EntityUid uid, bool active)
    {
        _appearance.SetData(uid, GatewayVisuals.Active, active);
        _appearance.SetData(uid, PowerDeviceVisuals.Powered, active);
    }
}
