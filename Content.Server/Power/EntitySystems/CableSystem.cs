using Content.Server.Administration.Logs;
using Content.Server.Electrocution;
using Content.Server.Power.Components;
using Content.Server.Stack;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using CableCuttingFinishedEvent = Content.Shared.Tools.Systems.CableCuttingFinishedEvent;
using SharedToolSystem = Content.Shared.Tools.Systems.SharedToolSystem;

namespace Content.Server.Power.EntitySystems;

public sealed partial class CableSystem : EntitySystem
{
    private readonly HashSet<EntityUid> _relocatingCables = new();

    /// <summary>Move an installed cable without treating its temporary unanchoring as cutting.</summary>
    public bool ReanchorCable(Entity<CableComponent, TransformComponent> cable, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var added = _relocatingCables.Add(cable.Owner);
        try { return _transform.AnchorEntity((cable.Owner, cable.Comp2, MetaData(cable.Owner)), grid, tile); }
        finally { if (added) _relocatingCables.Remove(cable.Owner); }
    }

    [Dependency] private ITileDefinitionManager _tileManager = default!;
    [Dependency] private SharedToolSystem _toolSystem = default!;
    [Dependency] private StackSystem _stack = default!;
    [Dependency] private ElectrocutionSystem _electrocutionSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        InitializeCablePlacer();

        SubscribeLocalEvent<CableComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<CableComponent, CableCuttingFinishedEvent>(OnCableCut);
        // Shouldn't need re-anchoring.
        SubscribeLocalEvent<CableComponent, AnchorStateChangedEvent>(OnAnchorChanged);
    }

    private void OnInteractUsing(EntityUid uid, CableComponent cable, InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (cable.CuttingQuality != null)
        {
            args.Handled = _toolSystem.UseTool(args.Used, args.User, uid, cable.CuttingDelay, cable.CuttingQuality, new CableCuttingFinishedEvent());
        }
    }

    private void OnCableCut(EntityUid uid, CableComponent cable, DoAfterEvent args)
    {
        if (args.Cancelled)
            return;

        var xform = Transform(uid);
        var ev = new CableAnchorStateChangedEvent(xform);
        RaiseLocalEvent(uid, ref ev);

        if (_electrocutionSystem.TryDoElectrifiedAct(uid, args.User))
            return;

        _adminLogger.Add(LogType.CableCut, LogImpact.Medium, $"The {ToPrettyString(uid)} at {xform.Coordinates} was cut by {ToPrettyString(args.User)}.");

        var salvage = EntityManager.System<Content.Server._DeepLagoon.Cleanup.AgeCleanupSystem>();
        salvage.SalvageActivity(uid);
        salvage.InheritDroneStock(uid, Spawn(cable.CableDroppedOnCutPrototype, xform.Coordinates));
        QueueDel(uid);
    }

    private void OnAnchorChanged(EntityUid uid, CableComponent cable, ref AnchorStateChangedEvent args)
    {
        var ev = new CableAnchorStateChangedEvent(args.Transform, args.Detaching);
        RaiseLocalEvent(uid, ref ev);

        if (args.Anchored || _relocatingCables.Contains(uid))
            return;

        // anchor state can change as a result of deletion (detach to null).
        // We don't want to spawn an entity when deleted.
        if (TerminatingOrDeleted(uid))
            return;

        // This entity should not be un-anchorable. But this can happen if the grid-tile is deleted (RCD, explosion,
        // etc). In that case: behave as if the cable had been cut.
        var dropped = Spawn(cable.CableDroppedOnCutPrototype, Transform(uid).Coordinates);
        EntityManager.System<Content.Server._DeepLagoon.Cleanup.AgeCleanupSystem>().InheritDroneStock(uid, dropped);
        QueueDel(uid);
    }
}
