using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server._DV.Mail.Components;
using Content.Server.Explosion.Components;
using Content.Server.Power.Components;
using Content.Server.StationEvents.Components;
using Content.Server.Store.Components;
using Content.Server.Storage.Components;
using Content.Shared._DeepLagoon.Art;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Actions;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Botany.Items.Components;
using Content.Shared.CartridgeLoader;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Explosion.Components;
using Content.Shared.Interaction.Components;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Light.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Paper;
using Content.Shared.PDA;
using Content.Shared.PowerCell;
using Content.Shared.Projectiles;
using Content.Shared.Radiation.Components;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Store.Components;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Spawners;

namespace Content.Server._DeepLagoon.LostFound;

public sealed partial class LostFoundStorageSystem
{
    [Dependency] private DroneEjectedCargoSystem _cargo = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private ItemSlotsSystem _slots = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    public bool CanStore(EntityUid item) => Inspect(item, out _);

    private bool Inspect(EntityUid item, out HashSet<EntityUid> graph)
    {
        graph = [];
        if (!TryComp<ItemComponent>(item, out var portable) || !TryComp(item, out TransformComponent? x) ||
            TryComp<PhysicsComponent>(item, out var body) && body.BodyType == BodyType.Static && !portable.PickupStatic ||
            x.GridUid is not { } grid || grid != x.ParentUid || x.Anchored ||
            !TryComp<MapGridComponent>(grid, out var deck) || !_maps.TryGetTileRef(grid, deck, x.Coordinates, out var tile) ||
            tile.Tile.IsEmpty || HasComp<AdminCleanupProtectedComponent>(grid) || _retirement.IsPending(grid) ||
            MetaData(item).EntityPrototype == null || (MetaData(item).Flags & MetaDataFlags.InContainer) != 0 ||
            HasComp<UnremoveableComponent>(item) || HasComp<EntityStorageComponent>(item))
            return false;

        // The same whole-tree checks as space cleanup protect players, ropes,
        // personal storage reservations, lifecycle links and retiring objects.
        var members = new List<EntityUid>();
        if (!_cargo.ManagerCargoSafe(item, members, maxMembers: 128)) return false;
        foreach (var uid in members)
        {
            if (!graph.Add(uid) || PersonalStorageCapture.Forbidden(EntityManager, uid) || _ui.IsAnyUiOpen(uid) ||
                MetaData(uid).EntityPrototype?.MapSavable == false && (uid == item || !IsAction(uid)) ||
                Transform(uid).Anchored ||
                HasComp<BodyComponent>(uid) || HasComp<BodyPartComponent>(uid) || HasComp<OrganComponent>(uid) ||
                HasComp<LinkedLifecycleGridChildComponent>(uid) || HasComp<MailComponent>(uid) ||
                TryComp<ShuttleDeedComponent>(uid, out var deed) &&
                (Exists(deed.ShuttleUid) || deed.DeedHolder != uid && Exists(deed.DeedHolder)) ||
                HasComp<DigitalCameraGalleryComponent>(uid) || HasComp<PersonalStorageVoucherComponent>(uid) ||
                HasComp<RecoveryShipVoucherComponent>(uid) || TryComp<ArtCanvasComponent>(uid, out var art) && art.Artist != null ||
                TryComp<StoreRefundComponent>(uid, out var refund) && Exists(refund.StoreEntity) ||
                TryComp<StoreComponent>(uid, out var store) && store.BoughtEntities.Exists(bought => Exists(bought)) ||
                HasComp<TimedDespawnComponent>(uid) || HasComp<ThrownItemComponent>(uid) ||
                HasComp<ProjectileComponent>(uid) || HasComp<ActiveTimerTriggerComponent>(uid) ||
                HasComp<ActiveTriggerOnTimedCollideComponent>(uid) || HasComp<RadiationSourceComponent>(uid) ||
                HasComp<ExplosiveComponent>(uid) && !HasComp<PowerCellComponent>(uid) ||
                TryComp<RiggableComponent>(uid, out var rig) && rig.IsRigged ||
                TryComp<TriggerOnProximityComponent>(uid, out var proximity) && proximity.Enabled ||
                TryComp<FlammableComponent>(uid, out var fire) && fire.OnFire ||
                TryComp<ItemToggleComponent>(uid, out var toggle) && toggle.Activated ||
                TryComp<HandheldLightComponent>(uid, out var light) && light.Activated ||
                TryComp<PullableComponent>(uid, out var pull) && pull.BeingPulled ||
                TryComp<PaperComponent>(uid, out var page) && page.Writer != null ||
                TryComp<StackComponent>(uid, out var stack) && (stack.Count <= 0 || stack.Lingering || stack.Unlimited) ||
                TryComp<StorageComponent>(uid, out var bag) && (bag.StoredItems.Count > 0 || bag.Container.Count > 0) ||
                uid != item && !IsPart(uid))
                return false;
        }
        return true;
    }

    private bool IsAction(EntityUid uid) => !HasComp<ItemComponent>(uid) && Transform(uid).ChildCount == 0 &&
        (HasComp<InstantActionComponent>(uid) || HasComp<EntityTargetActionComponent>(uid) ||
         HasComp<WorldTargetActionComponent>(uid) || HasComp<EntityWorldTargetActionComponent>(uid));

    private bool IsPart(EntityUid uid)
    {
        var owner = Transform(uid).ParentUid;
        if (!HasComp<ItemComponent>(uid) &&
            (CompOrNull<ProduceComponent>(owner)?.PlantData == uid || CompOrNull<SeedComponent>(owner)?.PlantData == uid))
            return true;
        if (HasComp<ContainedSolutionComponent>(uid) && HasComp<SolutionComponent>(uid) && !HasComp<ItemComponent>(uid))
            return true;
        if (!_containers.TryGetContainingContainer(uid, out var container) || container.Owner != Transform(uid).ParentUid)
            return false;
        var parent = container.Owner;
        // Never treat arbitrary cargo inside a bag / case as equipment.
        if (HasComp<StorageComponent>(parent) || HasComp<EntityStorageComponent>(parent)) return false;
        return container.ID switch
        {
            PdaComponent.PdaPaiSlotId => false,
            ActionsContainerComponent.ContainerId => HasComp<ActionsContainerComponent>(parent) && IsAction(uid),
            SharedCartridgeLoaderSystem.InstalledContainerId =>
                HasComp<CartridgeLoaderComponent>(parent) && HasComp<CartridgeComponent>(uid),
            "ballistic-ammo" => HasComp<BallisticAmmoProviderComponent>(parent),
            "revolver-ammo" => HasComp<RevolverAmmoProviderComponent>(parent),
            _ => container is ContainerSlot && _slots.GetItemOrNull(parent, container.ID) == uid,
        };
    }
}
