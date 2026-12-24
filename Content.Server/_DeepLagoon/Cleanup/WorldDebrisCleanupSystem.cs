using Content.Server._DeepLagoon.Performance;
using Content.Server._DeepLagoon.SpaceChunks;
using Content.Server.Gatherable;
using Content.Server.Gatherable.Components;
using Content.Server.Materials;
using Content.Server.Worldgen.Components.Debris;
using Content.Server.Worldgen.Systems.Debris;
using Content.Shared.Destructible;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Hands;
using Content.Shared.Mining.Components;
using Content.Shared.Stacks;
using Robust.Server.Physics;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Server._DeepLagoon.Cleanup;

[CVarDefs]
public sealed class WorldDebrisCleanupCVars
{
    public static readonly CVarDef<bool> Enabled = CVarDef.Create("cleanup.world_debris_enabled", true, CVar.SERVERONLY);
}

public enum DebrisCleanupKind : byte { Asteroid, Depleted, Wreck, SmallFragment }

[RegisterComponent]
public sealed partial class WorldDebrisCleanupComponent : Component
{
    [DataField] public Guid Origin;
    [DataField] public bool Asteroid;
    [DataField] public bool Mined;
    [DataField] public bool Populated;
    [DataField] public bool Fragment;
    [DataField] public int OriginalRocks;
    [DataField] public int RemainingRocks;
    // Same-round game clock. A cold snapshot does not restart the lifetime.
    [DataField] public TimeSpan LastActivity;
    [DataField] public TimeSpan ClearAfter;
    [DataField] public TimeSpan ActivityUntil;
    public TimeSpan Scheduled;
    public string? Blocked;
}

[RegisterComponent]
public sealed partial class WorldDebrisStockComponent : Component
{
    [DataField] public Guid Origin;
}

/// <summary>Only grids explicitly registered at generation, and their proven fragments, opt in.</summary>
public sealed partial class WorldDebrisCleanupSystem : EntitySystem
{
    [Dependency] private IGameTiming _clock = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private AgeCleanupSystem _age = default!;
    [Dependency] private StagedMapDeletionSystem _retirement = default!;
    [Dependency] private SpaceChunkSystem _chunks = default!;

    private readonly SortedSet<(TimeSpan When, EntityUid Uid)> _schedule = new();
    public bool Enabled => _config.GetCVar(WorldDebrisCleanupCVars.Enabled);
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);
    public long CargoSeparated { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WorldDebrisCleanupComponent, ComponentStartup>((uid, state, _) => Schedule(uid, state, _clock.CurTime + CheckInterval));
        SubscribeLocalEvent<WorldDebrisCleanupComponent, ComponentRemove>((uid, state, _) =>
        {
            _schedule.Remove((state.Scheduled, uid));
            _managerTraffic.Remove(uid);
        });
        SubscribeLocalEvent<WorldDebrisCleanupComponent, PostGridSplitEvent>(OnSplit);
        SubscribeLocalEvent<WorldDebrisStockComponent, GatheredEvent>((uid, _, _) => MinedRock(uid));
        SubscribeLocalEvent<WorldDebrisStockComponent, DestructionEventArgs>((uid, _, _) => MinedRock(uid));
        SubscribeLocalEvent<WorldDebrisStockComponent, GotEquippedHandEvent>(OnPickup);
        SubscribeLocalEvent<WorldDebrisStockComponent, EntGotInsertedIntoContainerMessage>(OnStored);
        SubscribeLocalEvent<WorldDebrisStockComponent, StackCountChangedEvent>((_, stock, args) =>
        {
            if (args.NewCount > args.OldCount) stock.Origin = Guid.Empty;
        });
        SubscribeLocalEvent<ActorComponent, EntParentChangedMessage>(OnLanded);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _schedule.Clear();
            _traffic.Clear();
            _managerTraffic.Clear();
            _trafficTick = null;
            CargoSeparated = 0;
        });
    }

    public bool Handles(EntityUid grid) => Enabled && HasComp<WorldDebrisCleanupComponent>(grid);

    // Eligibility and ownership are separate. A disabled or incomplete debris
    // policy does not authorize the generic low-value-grid cleanup to take over.
    internal bool ReservedFromGenericCleanup(EntityUid grid) =>
        HasComp<WorldDebrisCleanupComponent>(grid) || HasComp<WorldgenAsteroidComponent>(grid) ||
        HasComp<WorldgenWreckComponent>(grid) || HasComp<MiningFragmentComponent>(grid) ||
        HasComp<OwnedDebrisComponent>(grid) && !HasComp<NpcDroneCleanupComponent>(grid);

    public bool WasMined(EntityUid grid) => TryComp<WorldDebrisCleanupComponent>(grid, out var state) && state.Mined;

    // Never rebuild provenance on load, on component startup, or by inspecting a player's grid.
    public void Register(EntityUid grid)
    {
        if (!HasComp<MapGridComponent>(grid) || HasComp<WorldDebrisCleanupComponent>(grid) ||
            HasComp<NpcDroneCleanupComponent>(grid) || TerminatingOrDeleted(grid)) return;
        var asteroid = HasComp<WorldgenAsteroidComponent>(grid);
        if (!asteroid && !HasComp<WorldgenWreckComponent>(grid)) return;
        var state = AddComp<WorldDebrisCleanupComponent>(grid);
        state.Origin = Guid.NewGuid();
        state.Asteroid = asteroid;
        state.LastActivity = _clock.CurTime;
        RegisterStock(grid, state, []);
    }

    public void RegisterGenerated(EntityUid grid, HashSet<EntityUid> previous)
    {
        if (!TryComp<WorldDebrisCleanupComponent>(grid, out var state) || state.Populated || state.Fragment) return;
        RegisterStock(grid, state, previous);
        state.Populated = true;
    }

    private void RegisterStock(EntityUid grid, WorldDebrisCleanupComponent state, HashSet<EntityUid> previous)
    {
        var pending = new Stack<EntityUid>();
        pending.Push(grid);
        while (pending.TryPop(out var uid))
        {
            if (previous.Contains(uid) || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid)) continue;
            var x = Transform(uid);
            if (uid != grid && IsCargo(uid, x))
            {
                EnsureComp<WorldDebrisStockComponent>(uid).Origin = state.Origin;
                if (state.Asteroid && IsRock(uid)) state.OriginalRocks++;
            }
            var children = x.ChildEnumerator;
            while (children.MoveNext(out var child)) pending.Push(child);
        }
        state.RemainingRocks = state.OriginalRocks;
    }

    private bool IsRock(EntityUid uid) => HasComp<GatherableComponent>(uid) || HasComp<OreVeinComponent>(uid);

    private void OnSplit(Entity<WorldDebrisCleanupComponent> source, ref PostGridSplitEvent args)
    {
        if (source.Owner != args.OldGrid || source.Comp.Origin == Guid.Empty ||
            HasComp<WorldDebrisCleanupComponent>(args.Grid) || HasComp<NpcDroneCleanupComponent>(args.Grid)) return;
        var state = AddComp<WorldDebrisCleanupComponent>(args.Grid);
        state.Origin = source.Comp.Origin;
        state.Asteroid = source.Comp.Asteroid;
        state.Fragment = true;
        state.ActivityUntil = source.Comp.ActivityUntil;
        state.ClearAfter = source.Comp.ClearAfter;
        state.LastActivity = _clock.CurTime;
        state.Mined = source.Comp.Mined;
        if (!state.Asteroid) return;
        // A fragment gets its own baseline, never a new worldgen slot.
        state.OriginalRocks = state.RemainingRocks = CountRocks(args.Grid, state.Origin);
        source.Comp.RemainingRocks = CountRocks(source.Owner, state.Origin);
        if (state.OriginalRocks > 0) MarkMined(source.Owner);
    }

    private int CountRocks(EntityUid grid, Guid origin)
    {
        var count = 0;
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var uid))
            if (!TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) && IsRock(uid) &&
                TryComp<WorldDebrisStockComponent>(uid, out var stock) && stock.Origin == origin) count++;
        return count;
    }

    private void MinedRock(EntityUid uid)
    {
        if (!IsRock(uid) || Transform(uid).GridUid is not { } grid ||
            !TryComp<WorldDebrisCleanupComponent>(grid, out var state) || !state.Asteroid) return;
        MarkMined(grid);
        // Recount at the next eligibility check, after deferred deletions and any splits.
        state.RemainingRocks = -1;
    }

    public void MarkMined(EntityUid grid)
    {
        if (!TryComp<WorldDebrisCleanupComponent>(grid, out var state) || !state.Asteroid) return;
        state.Mined = true;
        state.LastActivity = _clock.CurTime;
        state.ActivityUntil = _clock.CurTime + Grace;
        if (state.Scheduled > _clock.CurTime + CheckInterval)
            Schedule(grid, state, _clock.CurTime + CheckInterval);
    }

    private void Touch(EntityUid? grid, bool wreckOnly = false)
    {
        if (grid is { } uid && TryComp<WorldDebrisCleanupComponent>(uid, out var state) &&
            (!wreckOnly || !state.Asteroid) && !MetaData(uid).EntityPaused)
        {
            state.LastActivity = _clock.CurTime;
            state.ActivityUntil = _clock.CurTime + Grace;
        }
    }

    private void OnLanded(Entity<ActorComponent> actor, ref EntParentChangedMessage args)
    {
        if (!HasComp<GhostComponent>(actor)) Touch(args.Transform.GridUid);
    }

    internal void WreckActivity(EntityUid target)
    {
        if (TryComp(target, out TransformComponent? x)) Touch(x.GridUid, true);
    }

    private void OnPickup(Entity<WorldDebrisStockComponent> item, ref GotEquippedHandEvent args)
    {
        ClaimStock(item.Owner, item.Comp);
        Touch(Transform(args.User).GridUid, true);
    }

    private void OnStored(EntityUid uid, WorldDebrisStockComponent stock, EntGotInsertedIntoContainerMessage args)
    {
        if (MetaData(uid).EntityLifeStage != EntityLifeStage.MapInitialized || MetaData(uid).EntityPaused) return;
        if (!TryComp<WorldDebrisStockComponent>(args.Container.Owner, out var parent) || parent.Origin != stock.Origin)
            ClaimStock(uid, stock);
    }

    // Taking a complete bag also claims its contents. A player may later
    // remove just one item and put it back on the original hull.
    private void ClaimStock(EntityUid root, WorldDebrisStockComponent stock)
    {
        if (stock.Origin == Guid.Empty) return;
        var todo = new Stack<EntityUid>();
        todo.Push(root);
        while (todo.TryPop(out var uid))
        {
            if (TryComp<WorldDebrisStockComponent>(uid, out var member))
                member.Origin = Guid.Empty;
            var children = Transform(uid).ChildEnumerator;
            while (children.MoveNext(out var child)) todo.Push(child);
        }
    }

    public DebrisCleanupKind Kind(EntityUid uid, WorldDebrisCleanupComponent state)
    {
        if (state.Fragment && TryComp<MapGridComponent>(uid, out var grid))
        {
            var count = 0;
            foreach (var _ in _map.GetAllTiles(uid, grid))
                if (++count > 10) break;
            if (count <= 10) return DebrisCleanupKind.SmallFragment;
        }
        if (!state.Asteroid) return DebrisCleanupKind.Wreck;
        var remaining = state.RemainingRocks < 0 ? CountRocks(uid, state.Origin) : state.RemainingRocks;
        return state.OriginalRocks > 0 && remaining * 10 <= state.OriginalRocks
            ? DebrisCleanupKind.Depleted : DebrisCleanupKind.Asteroid;
    }

    public TimeSpan Due(EntityUid uid, WorldDebrisCleanupComponent state) =>
        state.LastActivity + TimeSpan.FromMinutes(Kind(uid, state) is DebrisCleanupKind.SmallFragment or DebrisCleanupKind.Depleted ? 5 : 15);

    private void Schedule(EntityUid uid, WorldDebrisCleanupComponent state, TimeSpan when)
    {
        _schedule.Remove((state.Scheduled, uid));
        state.Scheduled = when;
        _schedule.Add((when, uid));
    }

    // Shares the appraisal deadline and never scans the world for expired grids.
    internal void ProcessDue(long deadline)
    {
        if (!Enabled) return;
        var now = _clock.CurTime;
        for (var i = 0; i < 32 && _schedule.Count > 0 && Stopwatch.GetTimestamp() < deadline; i++)
        {
            var next = _schedule.Min;
            if (next.When > now) break;
            _schedule.Remove(next);
            var uid = next.Uid;
            if (!TryComp<WorldDebrisCleanupComponent>(uid, out var state) || TerminatingOrDeleted(uid)) continue;
            if (MetaData(uid).EntityPaused || _chunks.IsRetiring(uid) || _retirement.IsPending(uid))
            {
                Schedule(uid, state, now + CheckInterval);
                continue;
            }
            if (state.RemainingRocks < 0) state.RemainingRocks = CountRocks(uid, state.Origin);
            var due = Due(uid, state);
            Schedule(uid, state, TimeSpan.FromTicks(Math.Max((now + CheckInterval).Ticks, (due - Grace).Ticks)));
            if (due - Grace > now) continue;
            if (Nearby(uid))
            {
                state.ClearAfter = now + Grace + CheckInterval;
                state.Blocked = "nearby";
                continue;
            }
            if (now >= due && CanContinue(uid, false))
                _retirement.QueueGridCleanup(uid);
        }
    }
}
