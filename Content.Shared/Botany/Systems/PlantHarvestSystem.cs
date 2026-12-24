using Content.Shared.Administration.Logs;
using Content.Shared.Botany.Components;
using Content.Shared.Botany.Events;
using Content.Shared.Botany.Traits.Components;
using Content.Shared.Botany.Traits.Systems;
using Content.Shared.Burial.Components;
using Content.Shared.Database;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tag;
using JetBrains.Annotations;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared.Botany.Systems;

/// <summary>
/// Manages harvest readiness and execution for plants, including repeat/self-harvest
/// logic and produce spawning, responding to growth and interaction events.
/// </summary>
public sealed partial class PlantHarvestSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        _holderQuery = GetEntityQuery<PlantHolderComponent>();
        _harvestQuery = GetEntityQuery<PlantHarvestComponent>();
        _plantQuery = GetEntityQuery<PlantComponent>();
        _dataQuery = GetEntityQuery<PlantDataComponent>();
        SubscribeLocalEvent<PlantHolderComponent, PlantGrowEvent>(OnPlantGrow);
        SubscribeLocalEvent<PlantHolderComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<PlantTrayComponent, InteractUsingEvent>(OnTrayInteractUsing, before: [typeof(PlantHolderSystem)]);
        SubscribeLocalEvent<PlantHarvestComponent, InteractUsingEvent>(OnPlantInteractUsing, before: [typeof(PlantHolderSystem)]);
    }

    private static readonly ProtoId<TagPrototype> Scythe = "BotanyScythe";

    [Dependency] private INetManager _net = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private PlantTraitLigneousSystem _ligneous = default!;
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private PlantSystem _plant = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private PlantHolderSystem _plantHolder = default!;

     private EntityQuery<PlantHolderComponent> _holderQuery;
     private EntityQuery<PlantHarvestComponent> _harvestQuery;
     private EntityQuery<PlantComponent> _plantQuery;
     private EntityQuery<PlantDataComponent> _dataQuery;

    private void OnPlantGrow(Entity<PlantHolderComponent> ent, ref PlantGrowEvent args)
    {
        if (ent.Comp.Dead || !_harvestQuery.TryComp(ent.Owner, out var harvest)
            || !_plantQuery.TryComp(ent.Owner, out var plant))
            return;

        // If the plant is not mature, set the last harvest to the current age.
        if (ent.Comp.Age < plant.Maturation)
            ent.Comp.LastHarvest = ent.Comp.Age;

        if (harvest.HarvestRepeat == HarvestType.SelfHarvest && ent.Comp.ReadyForHarvest)
            DoHarvest(ent.AsNullable(), ent.Owner);

        // Update whether the plant is ready for harvest.
        var timeLastHarvest = ent.Comp.Age - ent.Comp.LastHarvest;
        if (timeLastHarvest > plant.Production && !ent.Comp.ReadyForHarvest)
        {
            ent.Comp.ReadyForHarvest = true;
            ent.Comp.LastHarvest = ent.Comp.Age;
        }

        Dirty(ent);
    }

    private void OnInteractHand(Entity<PlantHolderComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled)
            return;

        if (_plantHolder.IsDead(ent.Owner))
        {
            args.Handled = true;
            _plant.RemovePlant(ent.Owner);
            return;
        }

        if (TryHandleHarvest(ent, args.User))
            args.Handled = true;
    }

    private void OnPlantInteractUsing(Entity<PlantHarvestComponent> ent, ref InteractUsingEvent args)
    {
        if (!args.Handled)
            TryHarvestWithTool(ent.Owner, args);
    }

    private void OnTrayInteractUsing(Entity<PlantTrayComponent> ent, ref InteractUsingEvent args)
    {
        // Clicking the tray with a shovel uproots the plant, even if the tool can also saw.
        if (!args.Handled && ent.Comp.PlantEntity is { } plant && !HasComp<ShovelComponent>(args.Used))
            TryHarvestWithTool(plant, args);
    }

    private void TryHarvestWithTool(EntityUid plant, InteractUsingEvent args)
    {
        if (!_holderQuery.TryComp(plant, out var holder) || !holder.ReadyForHarvest || holder.Dead)
            return;

        var canHarvest = TryComp<PlantTraitLigneousComponent>(plant, out var trait)
            ? _ligneous.CanHarvest(trait, args.Used)
            : _tags.HasTag(args.Used, Scythe);
        if (canHarvest && !EntityManager.IsQueuedForDeletion(plant))
            args.Handled = TryHandleHarvest(plant, args.User, args.Used);
    }

    /// <summary>
    /// Attempts to harvest the plant, raising <see cref="PlantHarvestAttemptEvent"/> and harvesting if not cancelled.
    /// </summary>
    /// <returns>True if the harvest was handled, even if cancelled.</returns>
    [PublicAPI]
    public bool TryHandleHarvest(EntityUid plant, EntityUid user, EntityUid? used = null)
    {
        if (!_holderQuery.TryComp(plant, out var holder) || !holder.ReadyForHarvest || holder.Dead)
            return false;

        var ev = new PlantHarvestAttemptEvent(user, plant, used);
        RaiseLocalEvent(plant, ref ev);
        if (ev.Cancelled)
            return true;

        DoHarvest(plant, user);
        return true;
    }

    /// <summary>
    /// Harvests the plant and produces the produce.
    /// </summary>
    [PublicAPI]
    public void DoHarvest(Entity<PlantHolderComponent?> ent, EntityUid user)
    {
        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        if (!_plantQuery.TryComp(ent.Owner, out var plant)
            || !_dataQuery.TryComp(ent.Owner, out var plantData)
            || !_harvestQuery.TryComp(ent.Owner, out var harvest))
            return;

        // The client cannot predict a grid-wide limit outside its PVS. The server replicates
        // the resulting items and readiness, including for automatic and tool harvests.
        if (_net.IsClient || !ent.Comp.ReadyForHarvest || ent.Comp.Dead || EntityManager.IsQueuedForDeletion(ent.Owner))
            return;

        var totalYield = 0;
        if (plant.Yield > 0)
        {
            totalYield = ent.Comp.YieldMod < 0 ? plant.Yield : plant.Yield * ent.Comp.YieldMod;
            totalYield = Math.Max(1, totalYield);
        }

        var batch = new PlantHarvestBatchEvent(user, totalYield, harvest.HarvestRepeat);
        RaiseLocalEvent(ent.Owner, ref batch);
        if (batch.Issued == 0)
            return;

        var name = Loc.GetString(plantData.Name);
        if (plantData.HarvestLogImpact is { } impact)
        {
            if (user == ent.Owner)
                _adminLogger.Add(LogType.Botany, impact, $"Auto-harvested {batch.Issued} {name:seed} at Pos:{Transform(ent).Coordinates}.");
            else
                _adminLogger.Add(LogType.Botany, impact, $"{ToPrettyString(user):player} harvested {batch.Issued} {name:seed} at Pos:{Transform(user).Coordinates}.");
        }

        if (batch.Remaining > 0)
            return;

        ent.Comp.ReadyForHarvest = false;
        ent.Comp.LastHarvest = ent.Comp.Age;
        Dirty(ent);

        if (user != ent.Owner)
            _popup.PopupCursor(Loc.GetString("botany-harvest-success-message", ("name", name)), user, PopupType.Medium);

        if (batch.Repeat == HarvestType.NoRepeat)
            _plant.RemovePlant(ent.Owner);

        var ev = new PlantHarvestedEvent(user, ent.Owner);
        RaiseLocalEvent(ent.Owner, ref ev);
    }

    /// <summary>
    /// Resets harvest progress to the plant's current age.
    /// </summary>
    [PublicAPI]
    public void ResetHarvestProgress(Entity<PlantHolderComponent?> ent)
    {
        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        ent.Comp.LastHarvest = ent.Comp.Age;
        Dirty(ent);
    }

    /// <summary>
    /// Affects the growth of a plant by modifying its age or production timing.
    /// </summary>
    [PublicAPI]
    public void AffectGrowth(Entity<PlantHolderComponent?> ent, int amount)
    {
        if (amount == 0)
            return;

        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        if (!_plantQuery.TryComp(ent.Owner, out var plant))
            return;

        if (amount > 0)
        {
            if (ent.Comp.Age < plant.Maturation)
                _plantHolder.AdjustsAge(ent.Owner, amount);
            else if (!ent.Comp.ReadyForHarvest && plant.Yield <= 0f)
                ent.Comp.LastHarvest -= amount;
        }
        else
        {
            if (ent.Comp.Age < plant.Maturation)
                _plantHolder.AdjustsSkipAging(ent.Owner, 1);
            else if (!ent.Comp.ReadyForHarvest && plant.Yield <= 0f)
                ent.Comp.LastHarvest += amount;
        }

        Dirty(ent);
    }

    /// <summary>
    /// Changes the harvest repeat of a plant.
    /// </summary>
    [PublicAPI]
    public void ChangeHarvestRepeat(Entity<PlantHarvestComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        ent.Comp.HarvestRepeat = ent.Comp.HarvestRepeat switch
        {
            HarvestType.NoRepeat => HarvestType.Repeat,
            HarvestType.Repeat => HarvestType.SelfHarvest,
            _ => ent.Comp.HarvestRepeat,
        };

        Dirty(ent);
    }
}
