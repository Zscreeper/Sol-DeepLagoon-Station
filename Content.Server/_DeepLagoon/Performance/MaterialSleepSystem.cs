using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.Economy;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server.Power.Components;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Construction.Components;
using Content.Shared.Conveyor;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Content.Shared.Fluids.Components;
using Content.Shared.GameTicking;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Materials;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Projectiles;
using Content.Shared.Radiation.Components;
using Content.Shared.Stacks;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Misc;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Server._DeepLagoon.Performance;

[CVarDefs]
public sealed class MaterialSleepCVars
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("physics.material_sleep", true, CVar.SERVERONLY);
}

/// <summary>
/// A stack squeezed between static fixtures can exceed the engine's sleep threshold indefinitely:
/// its island never solves the penetration. Only intervene in this case. Keep the dynamic body
/// and contacts intact so an impulse, a new collision or removing a wall wakes it normally.
/// </summary>
public sealed partial class MaterialSleepSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _clock = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private IndustrialPartStackSystem _parts = default!;
    [Dependency] private PersonalStorageSystem _storage = default!;
    [Dependency] private SpaceChunkSystem _chunks = default!;
    [Dependency] private StagedMapDeletionSystem _retiring = default!;

    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(30);
    private const float MaxDriftSquared = .05f * .05f;
    private readonly Dictionary<EntityUid, Watch> _watching = new();
    private readonly SortedSet<(TimeSpan Due, EntityUid Uid)> _checks = new();
    private readonly Dictionary<EntityUid, EntityUid> _resting = new();
    private bool _enabled;

    private sealed class Watch(EntityUid grid, Vector2 position, TimeSpan due)
    {
        public readonly EntityUid Grid = grid;
        public Vector2 Position = position;
        public TimeSpan Due = due;
        public TimeSpan Scheduled = due;
    }

    public int RestingCount => _resting.Count;
    public long AssistedSleeps { get; private set; }
    internal bool IsResting(EntityUid uid) => _resting.ContainsKey(uid);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StackComponent, StartCollideEvent>(OnContact);
        SubscribeLocalEvent<StackComponent, PhysicsWakeEvent>(OnWake);
        SubscribeLocalEvent<StackComponent, PhysicsSleepEvent>((Entity<StackComponent> ent, ref PhysicsSleepEvent _) => Forget(ent));
        SubscribeLocalEvent<StackComponent, MoveEvent>(OnMove);
        SubscribeLocalEvent<StackComponent, ComponentRemove>((uid, _, _) => Forget(uid));
        SubscribeLocalEvent<StackComponent, PullStartedMessage>((uid, _, _) => Disturb(uid));
        SubscribeLocalEvent<ItemComponent, StackCountChangedEvent>((uid, _, _) => Disturb(uid));
        // Loose cargo has no body parts. It receives BeforeExplode even when this blast
        // has exhausted its item throw budget and cannot supply a physics impulse.
        SubscribeLocalEvent<StackComponent, BeforeExplodeEvent>(
            (Entity<StackComponent> ent, ref BeforeExplodeEvent _) => Disturb(ent));
        SubscribeLocalEvent<StackComponent, EntGotInsertedIntoContainerMessage>((uid, _, _) => Forget(uid));
        SubscribeLocalEvent<PostGridSplitEvent>(OnSplit);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _checks.Clear();
            _watching.Clear();
            _resting.Clear();
            AssistedSleeps = 0;
        });
        Subs.CVar(_cfg, MaterialSleepCVars.Enabled, SetEnabled, true);
    }

    private void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        if (!enabled)
        {
            _checks.Clear();
            _watching.Clear();
            foreach (var uid in _resting.Keys.ToArray())
                Disturb(uid);
            return;
        }

        // A live toggle may find existing contacts. Ordinary play only handles events.
        foreach (var (uid, body, _) in _physics.AwakeBodies)
            if (body.ContactCount > 0 && HasComp<StackComponent>(uid))
                WatchContact(uid, body);
    }

    private void OnContact(Entity<StackComponent> ent, ref StartCollideEvent args)
    {
        if (!_enabled || !args.OurFixture.Hard || !args.OtherFixture.Hard) return;
        Disturb(ent);
        if (args.OtherBody.BodyType == BodyType.Static)
            WatchContact(ent, args.OurBody);
    }

    private void OnWake(Entity<StackComponent> ent, ref PhysicsWakeEvent args)
    {
        _resting.Remove(ent);
        if (_enabled && args.Body.ContactCount > 0)
            WatchContact(ent, args.Body);
    }

    private void WatchContact(EntityUid uid, PhysicsComponent body)
    {
        if (!body.Awake || body.BodyType != BodyType.Dynamic || _watching.ContainsKey(uid) ||
            !TryComp(uid, out TransformComponent? x) || x.Anchored || x.GridUid is not { } grid ||
            x.ParentUid != grid || !IsMaterial(uid))
            return;

        var due = _clock.CurTime + Delay;
        _watching.Add(uid, new Watch(grid, x.LocalPosition, due));
        _checks.Add((due, uid));
    }

    private bool IsMaterial(EntityUid uid) => HasComp<ItemComponent>(uid) &&
        (HasComp<MaterialComponent>(uid) || HasComp<MachinePartComponent>(uid) ||
         HasComp<IndustrialPartStackComponent>(uid) || HasComp<CablePlacerComponent>(uid));

    private void Forget(EntityUid uid)
    {
        if (_watching.Remove(uid, out var watch))
            _checks.Remove((watch.Scheduled, uid));
        _resting.Remove(uid);
    }

    private void Disturb(EntityUid uid)
    {
        if (_watching.TryGetValue(uid, out var watch))
            watch.Due = _clock.CurTime + Delay;
        if (!_resting.Remove(uid) || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            !TryComp(uid, out TransformComponent? x) || x.MapUid == null ||
            x.ParentUid != x.MapUid && x.ParentUid != x.GridUid || (MetaData(uid).Flags & MetaDataFlags.InContainer) != 0)
            return;
        _physics.WakeBody(uid);
    }

    private void OnMove(Entity<StackComponent> ent, ref MoveEvent args)
    {
        if (!_enabled) return;
        if (args.ParentChanged)
        {
            // Includes losing the floor and transfer to the other half of a split.
            Disturb(ent);
            Forget(ent);
            if (TryComp<PhysicsComponent>(ent, out var body) && body.ContactCount > 0)
                WatchContact(ent, body);
            return;
        }

        if (_resting.Count > 0 && _resting.ContainsKey(ent))
            Disturb(ent);
        if (!_watching.TryGetValue(ent, out var watch) ||
            Vector2.DistanceSquared(watch.Position, args.NewPosition.Position) <= MaxDriftSquared)
            return;
        watch.Position = args.NewPosition.Position;
        watch.Due = _clock.CurTime + Delay;
    }

    private void OnSplit(ref PostGridSplitEvent args)
    {
        if (!_enabled) return;
        // The transferred children have already changed parent. Release the original side too.
        var grid = args.OldGrid;
        foreach (var (uid, owner) in _resting)
            if (owner == grid)
                Disturb(uid);
        foreach (var watch in _watching.Values)
            if (watch.Grid == grid)
                watch.Due = _clock.CurTime + Delay;
    }

    public override void Update(float frameTime) => ProcessDue(_clock.CurTime);

    internal void ProcessDue(TimeSpan now)
    {
        if (_checks.Count == 0 || _checks.Min.Due > now) return;
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < 32 && _checks.Count != 0; i++)
        {
            var next = _checks.Min;
            if (next.Due > now || i != 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= .25)
                return;
            _checks.Remove(next);
            var uid = next.Uid;
            var watch = _watching[uid];
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !TryComp<PhysicsComponent>(uid, out var body) || !body.Awake || body.ContactCount == 0 ||
                !TryComp(uid, out TransformComponent? x) || x.GridUid != watch.Grid || x.ParentUid != watch.Grid)
            {
                _watching.Remove(uid);
                continue;
            }

            if (watch.Due <= now && CanSleep(uid, watch.Grid, x, body))
            {
                _watching.Remove(uid);
                _physics.SetAwake((uid, body), false);
                if (!body.Awake)
                {
                    _resting[uid] = watch.Grid;
                    AssistedSleeps++;
                }
                continue;
            }
            // A movement only pushes the local deadline forward. Do not edit the sorted set
            // on every position correction. Retry temporary exclusions at most once per 30 s.
            if (watch.Due <= now)
                watch.Due = now + Delay;
            watch.Scheduled = watch.Due;
            _checks.Add((watch.Due, uid));
        }
    }

    private bool CanSleep(EntityUid uid, EntityUid grid, TransformComponent x, PhysicsComponent body)
    {
        if (!_cfg.GetCVar(CVars.SleepAllowed) || !body.SleepingAllowed || body.IgnorePaused || !body.CanCollide ||
            body.SleepTime < Delay.TotalSeconds || body.BodyType != BodyType.Dynamic || body.BodyStatus != BodyStatus.OnGround ||
            body.Force != Vector2.Zero || body.Torque != 0 || body.LinearVelocity.LengthSquared() > .0001f ||
            MathF.Abs(body.AngularVelocity) > .0053f || x.Anchored || x.MapUid is not { } map ||
            !TryComp<MapGridComponent>(grid, out var deck) || !_maps.TryGetTileRef(grid, deck, x.Coordinates, out var tile) ||
            tile.Tile.IsEmpty || IsPaused(uid) || IsPaused(grid) || _chunks.IsStagingMap(map) ||
            _chunks.IsRetiring(grid) || _retiring.IsPending(grid) || _storage.IsReserved(uid) ||
            HasComp<ApartmentElevatorReservedComponent>(uid) || (MetaData(uid).Flags & MetaDataFlags.InContainer) != 0 ||
            !TryComp<StackComponent>(uid, out var stack) || stack.Count <= 0 || stack.Lingering || stack.Unlimited ||
            !IsMaterial(uid) || !_parts.CanStack(uid))
            return false;

        if (HasComp<ActorComponent>(uid) || HasComp<MindContainerComponent>(uid) || HasComp<MobStateComponent>(uid) ||
            HasComp<InputMoverComponent>(uid) || HasComp<ProjectileComponent>(uid) || HasComp<ThrownItemComponent>(uid) ||
            HasComp<MeleeWeaponComponent>(uid) || HasComp<GunComponent>(uid) || HasComp<CartridgeAmmoComponent>(uid) ||
            HasComp<ExplosiveComponent>(uid) || HasComp<ActiveTimerTriggerComponent>(uid) || HasComp<RadiationSourceComponent>(uid) ||
            HasComp<ConveyedComponent>(uid) || HasComp<ConveyorComponent>(uid) || HasComp<PuddleComponent>(uid) ||
            TryComp<FlammableComponent>(uid, out var fire) && fire.OnFire ||
            TryComp<ItemToggleComponent>(uid, out var toggle) && toggle.Activated ||
            TryComp<PullableComponent>(uid, out var pull) && pull.BeingPulled ||
            HasComp<TetheredComponent>(uid) || HasComp<JointComponent>(uid) || HasComp<JointRelayTargetComponent>(uid))
            return false;

        foreach (var other in _maps.GetAnchoredEntities(grid, deck, tile.GridIndices))
            if (HasComp<ConveyorComponent>(other) || HasComp<PuddleComponent>(other))
                return false;

        // Raw ore and cable coils carry an intrinsic chemical composition. Extra cargo,
        // nested inventory or a transferable liquid are not inert material.
        var children = x.ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (!HasComp<ContainedSolutionComponent>(child) || !TryComp<SolutionComponent>(child, out var solution) ||
                Transform(child).ChildCount != 0 || HasComp<ItemComponent>(child) ||
                solution.Solution.Volume > 0 && (HasComp<SpillableComponent>(uid) || HasComp<SolutionTransferComponent>(uid)))
                return false;
        }

        var touching = false;
        var contacts = _physics.GetContacts(uid);
        if (contacts == ContactEnumerator.Empty) return false;
        while (contacts.MoveNext(out var contact))
        {
            if (!contact.IsTouching || !contact.Enabled) continue;
            var other = contact.OtherEnt(uid);
            if (contact.OtherBody(uid).BodyType != BodyType.Static || Transform(other).ParentUid != grid ||
                HasComp<ConveyorComponent>(other) || HasComp<PuddleComponent>(other))
                return false;
            touching |= contact.FixtureA?.Hard == true && contact.FixtureB?.Hard == true;
        }
        return touching;
    }
}
