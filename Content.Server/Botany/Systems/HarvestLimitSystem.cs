using System.Linq;
using System.Numerics;
using Content.Shared.Botany.Components;
using Content.Shared.Botany.Events;
using Content.Shared.Botany.Items.Components;
using Content.Shared.Botany.Systems;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Botany.Systems;

[CVarDefs]
public sealed class HarvestCVars
{
    /// <summary>Maximum number of loose grown items per grid. Zero pauses item harvests.</summary>
    public static readonly CVarDef<int> GridLimit = CVarDef.Create("botany.loose_produce_limit", 200, CVar.SERVERONLY);
}

/// <summary>Only actual harvests get this marker. A store-bought tomato has the same Produce prototype.</summary>
[RegisterComponent]
public sealed partial class GrownHarvestProductComponent : Component
{
    // Rebuilt on startup, never serialize the grid that happened to hold this item before storage.
    public EntityUid? CountedGrid;
}

/// <summary>Owned by the living plant, never copied into produce, seeds, or pollen.</summary>
[RegisterComponent]
public sealed partial class PendingHarvestComponent : Component
{
    [DataField] public EntityUid Genetics;
    [DataField] public EntProtoId PlantPrototype;
    [DataField] public HarvestType Repeat;
    [DataField] public List<EntProtoId> Products = [];
}

public sealed record HarvestMetrics(int Limit, int Loose, int LivePlants, double GrowthMilliseconds,
    long Partial, long Blocked, HarvestGridMetrics[] Grids);

public sealed record HarvestGridMetrics(EntityUid Grid, int Loose, int LivePlants, int Remaining, long Partial, long Blocked);

/// <summary>Enforces a spawn budget only. Movement or lowering the limit never deletes existing goods.</summary>
public sealed partial class HarvestLimitSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private BotanySystem _botany = default!;
    [Dependency] private PlantSystem _plants = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private sealed class GridTotals
    {
        public int Loose;
        public long Partial;
        public long Blocked;
    }

    private readonly Dictionary<EntityUid, GridTotals> _grids = [];
    private readonly (long Second, TimeSpan Elapsed)[] _growth = new (long, TimeSpan)[10];
    private long _partial;
    private long _blocked;
    public int Limit { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_config, HarvestCVars.GridLimit, value => Limit = Math.Max(0, value), true);
        SubscribeLocalEvent<ProduceComponent, ProduceGrownEvent>(MarkGrown);
        SubscribeLocalEvent<ProduceComponent, ComponentStartup>(MarkGrown);
        SubscribeLocalEvent<GrownHarvestProductComponent, ComponentStartup>(Refresh);
        SubscribeLocalEvent<GrownHarvestProductComponent, EntParentChangedMessage>(Refresh);
        SubscribeLocalEvent<GrownHarvestProductComponent, AnchorStateChangedEvent>(Refresh);
        SubscribeLocalEvent<GrownHarvestProductComponent, EntGotInsertedIntoContainerMessage>(Refresh);
        SubscribeLocalEvent<GrownHarvestProductComponent, EntGotRemovedFromContainerMessage>(Refresh);
        SubscribeLocalEvent<GrownHarvestProductComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PlantHolderComponent, PlantHarvestBatchEvent>(OnHarvest);
        SubscribeLocalEvent<PendingHarvestComponent, PlantDiedEvent>(OnPlantDied);
        SubscribeLocalEvent<PendingHarvestComponent, ComponentShutdown>(OnPendingShutdown);
        SubscribeLocalEvent<PlantSpeciesChangedEvent>(OnSpeciesChanged);
        SubscribeLocalEvent<PlantHolderComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<PlantTrayComponent, ExamineHarvestEvent>(OnTrayExamined);
        SubscribeLocalEvent<GridRemovalEvent>(args => _grids.Remove(args.EntityUid));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _grids.Clear();
            Array.Clear(_growth);
            _partial = _blocked = 0;
        });
        _plants.UpdateMeasured += OnPlantUpdate;
    }

    public override void Shutdown()
    {
        _plants.UpdateMeasured -= OnPlantUpdate;
        base.Shutdown();
    }

    private void MarkGrown<T>(Entity<ProduceComponent> ent, ref T args)
    {
        // Old saved shuttles predate the marker. Only harvested goods have an owned genetics
        // snapshot, whereas prototypes for shops and map decoration only have PlantProtoId.
        if (ent.Comp.PlantData != null && HasComp<ItemComponent>(ent) &&
            !HasComp<SeedComponent>(ent) && !HasComp<MobStateComponent>(ent))
            EnsureComp<GrownHarvestProductComponent>(ent);
    }

    private GridTotals Totals(EntityUid grid)
    {
        if (!_grids.TryGetValue(grid, out var totals))
            _grids.Add(grid, totals = new GridTotals());
        return totals;
    }

    public int LooseOnGrid(EntityUid grid) => _grids.TryGetValue(grid, out var totals) ? totals.Loose : 0;

    private void Refresh<T>(Entity<GrownHarvestProductComponent> ent, ref T args)
    {
        var transform = Transform(ent);
        EntityUid? grid = !transform.Anchored && HasComp<MapGridComponent>(transform.ParentUid) &&
            (MetaData(ent).Flags & MetaDataFlags.InContainer) == 0 ? transform.ParentUid : null;
        if (grid == ent.Comp.CountedGrid)
            return;

        Uncount(ent.Comp);
        if (grid is not { } current)
            return;

        Totals(current).Loose++;
        ent.Comp.CountedGrid = current;
    }

    private void OnShutdown(Entity<GrownHarvestProductComponent> ent, ref ComponentShutdown args) => Uncount(ent.Comp);

    private void Uncount(GrownHarvestProductComponent product)
    {
        if (product.CountedGrid is { } grid && _grids.TryGetValue(grid, out var totals))
            totals.Loose--;
        product.CountedGrid = null;
    }

    private bool OccupiesSlot(EntProtoId product)
    {
        var prototype = ProtoMan.Index(product);
        return prototype.HasComp<ItemComponent>(Factory) && !prototype.HasComp<SeedComponent>(Factory) &&
               !prototype.HasComp<MobStateComponent>(Factory);
    }

    private void OnHarvest(Entity<PlantHolderComponent> ent, ref PlantHarvestBatchEvent args)
    {
        var grid = Transform(ent).GridUid;
        var automatic = args.User == ent.Owner;
        var pending = CompOrNull<PendingHarvestComponent>(ent);
        // A stored batch contains only products that previously needed a floor slot. Avoid rolling,
        // inspecting prototypes or transforming positions every cycle on a permanently full grid.
        if (pending != null && grid is { } full && LooseOnGrid(full) >= Limit)
        {
            args.Remaining = pending.Products.Count;
            ReportShortfall(full, automatic, args);
            return;
        }

        // A player standing on the other side of a docking port cannot bypass the grower's quota.
        var dropAt = !automatic && Transform(args.User).GridUid == grid ? args.User : ent.Owner;
        var parent = grid ?? Transform(ent).MapUid;
        if (parent == null)
            return;
        var position = _transform.ToCoordinates(parent.Value, _transform.GetMapCoordinates(dropAt));
        var floor = CompOrNull<MapGridComponent>(grid);
        var slots = grid is { } sourceGrid ? Math.Max(0, Limit - LooseOnGrid(sourceGrid)) : int.MaxValue;

        var genetics = pending?.Genetics ?? ent.Owner;
        if (!HasComp<PlantComponent>(genetics))
            return;
        EntProtoId source = pending?.PlantPrototype ?? MetaData(ent).EntityPrototype!.ID;
        List<EntProtoId> products;
        if (pending != null)
        {
            products = pending.Products;
            args.Repeat = pending.Repeat;
        }
        else
        {
            var choices = Comp<PlantDataComponent>(ent).ProductPrototypes;
            if (choices.Count == 0 || args.Amount <= 0)
                return;
            products = new List<EntProtoId>(args.Amount);
            for (var i = 0; i < args.Amount; i++)
                products.Add(_random.Pick(choices));
        }

        // Retain already rolled product types in order. Even a mixed crop can still yield
        // its non-item products, e.g. living tomatoes, while every floor slot is occupied.
        var retained = 0;
        for (var i = 0; i < products.Count; i++)
        {
            var product = products[i];
            if (floor != null && OccupiesSlot(product))
            {
                if (slots == 0)
                {
                    products[retained++] = product;
                    continue;
                }

                slots--;
            }

            var offset = new Vector2(_random.NextFloat(-0.25f, 0.25f), _random.NextFloat(-0.25f, 0.25f));
            // Random scatter across the last tile would immediately reparent products to space
            // or an adjacent ship. Keep them on the grower's floor and never reuse a slot mid-batch.
            if (floor != null && _maps.GetTileRef(parent.Value, floor, position.Offset(offset)).Tile.IsEmpty)
                offset = Vector2.Zero;
            _botany.SpawnGrownProduct(genetics, source, product, position, offset);
            args.Issued++;
        }

        if (retained == 0)
        {
            if (pending != null)
                RemComp<PendingHarvestComponent>(ent.Owner);
            return;
        }

        products.RemoveRange(retained, products.Count - retained);
        args.Remaining = retained;
        if (pending == null)
        {
            pending = AddComp<PendingHarvestComponent>(ent);
            pending.Genetics = _botany.ClonePlantSnapshotData(ent.Owner, ent.Owner)!.Value;
            pending.PlantPrototype = source;
            pending.Products = products;
            pending.Repeat = args.Repeat;
        }

        ReportShortfall(grid!.Value, automatic, args);
    }

    private void ReportShortfall(EntityUid grid, bool automatic, PlantHarvestBatchEvent args)
    {
        var totals = Totals(grid);
        if (args.Issued == 0)
        {
            _blocked++;
            totals.Blocked++;
        }
        else
        {
            _partial++;
            totals.Partial++;
        }

        if (!automatic)
        {
            var key = args.Issued == 0 ? "botany-grid-harvest-blocked" : "botany-grid-harvest-partial";
            _popup.PopupCursor(Loc.GetString(key, ("issued", args.Issued), ("remaining", args.Remaining),
                ("count", totals.Loose), ("limit", Limit)), args.User, PopupType.Medium);
        }
    }

    private void OnPlantDied(Entity<PendingHarvestComponent> ent, ref PlantDiedEvent args) =>
        RemComp<PendingHarvestComponent>(ent.Owner);

    private void OnPendingShutdown(Entity<PendingHarvestComponent> ent, ref ComponentShutdown args)
    {
        // Deleting/uprooting a plant recursively deletes its child. A species change transfers
        // the same child to its successor before removing this component from the old plant.
        if (!TerminatingOrDeleted(ent.Owner) &&
            TryComp(ent.Comp.Genetics, out TransformComponent? genetics) && genetics.ParentUid == ent.Owner)
            _botany.DeletePlantSnapshot(ent.Comp.Genetics);
    }

    private void OnSpeciesChanged(ref PlantSpeciesChangedEvent args)
    {
        if (!TryComp<PendingHarvestComponent>(args.OldPlant, out var previous))
            return;
        var next = EnsureComp<PendingHarvestComponent>(args.NewPlant);
        next.Genetics = previous.Genetics;
        next.PlantPrototype = previous.PlantPrototype;
        next.Products = previous.Products;
        next.Repeat = previous.Repeat;
        _transform.SetParent(next.Genetics, args.NewPlant);
        RemComp<PendingHarvestComponent>(args.OldPlant);
    }

    private void OnExamined(Entity<PlantHolderComponent> ent, ref ExaminedEvent args) =>
        Describe(ent.Owner, ent.Owner, args);

    private void OnTrayExamined(Entity<PlantTrayComponent> ent, ref ExamineHarvestEvent args) =>
        Describe(ent.Owner, ent.Comp.PlantEntity, args.Examine);

    private void Describe(EntityUid inspected, EntityUid? plant, ExaminedEvent examine)
    {
        if (!examine.IsInDetailsRange || Transform(inspected).GridUid is not { } grid)
            return;

        var remaining = CompOrNull<PendingHarvestComponent>(plant)?.Products.Count ?? 0;
        examine.PushMarkup(Loc.GetString("botany-grid-harvest-examine",
            ("count", LooseOnGrid(grid)), ("limit", Limit), ("remaining", remaining)));
    }

    private void OnPlantUpdate(TimeSpan elapsed)
    {
        var now = (long) _timing.CurTime.TotalSeconds;
        ref var bucket = ref _growth[now % _growth.Length];
        if (bucket.Second != now)
            bucket = (now, TimeSpan.Zero);
        bucket.Elapsed += elapsed;
    }

    /// <summary>Only diagnostics enumerate live plants. Harvest attempts use the event-maintained counts.</summary>
    public HarvestMetrics GetMetrics(int top = 10)
    {
        var live = 0;
        var plants = new Dictionary<EntityUid, (int Live, int Remaining)>();
        var query = EntityQueryEnumerator<PlantHolderComponent, PlantDataComponent>();
        while (query.MoveNext(out var uid, out var holder, out _))
        {
            if (holder.Dead || EntityManager.IsQueuedForDeletion(uid))
                continue;
            live++;
            if (Transform(uid).GridUid is not { } grid)
                continue;
            var counts = plants.GetValueOrDefault(grid);
            counts.Live++;
            counts.Remaining += CompOrNull<PendingHarvestComponent>(uid)?.Products.Count ?? 0;
            plants[grid] = counts;
        }

        var now = (long) _timing.CurTime.TotalSeconds;
        var ms = _growth.Where(b => b.Second <= now && now - b.Second < _growth.Length)
            .Sum(b => b.Elapsed.TotalMilliseconds);
        var rows = _grids.Keys.Union(plants.Keys).Select(grid =>
        {
            var counts = plants.GetValueOrDefault(grid);
            var totals = _grids.GetValueOrDefault(grid);
            return new HarvestGridMetrics(grid, totals?.Loose ?? 0, counts.Live, counts.Remaining,
                totals?.Partial ?? 0, totals?.Blocked ?? 0);
        }).Where(row => row.LivePlants > 0 || row.Loose > 0)
            .OrderByDescending(row => row.Loose).ThenByDescending(row => row.LivePlants)
            .Take(Math.Max(0, top)).ToArray();
        return new HarvestMetrics(Limit, _grids.Values.Sum(g => g.Loose), live, ms, _partial, _blocked, rows);
    }
}
