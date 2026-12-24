using System.Numerics;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared.Buckle.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Research.Components;
using Content.Shared.Research.Systems;
using Content.Shared.Research.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._DeepLagoon.Medical;

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonSurgeryConsoleComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonSurgerySurfaceComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonSurgeryResearchConditionComponent : Component
{
    [DataField(required: true)]
    public ProtoId<TechnologyPrototype> Technology;

    [DataField]
    public bool Inverse;

    [DataField]
    public ProtoId<TechnologyPrototype>? ReplacedBy;
}

/// <summary>
/// Local surgery research access, checked when offering a procedure and on the server when starting
/// and completing its steps. Uses the existing research database synchronization; no polling.
/// </summary>
public sealed class DeepLagoonSurgeryResearchSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedResearchSystem _research = default!;
    [Dependency] private INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DeepLagoonSurgeryResearchConditionComponent, SurgeryValidEvent>(OnSurgeryValid);
        SubscribeLocalEvent<SurgeryComponent, SurgeryValidEvent>(OnComplexSurgeryValid);
    }

    private void OnComplexSurgeryValid(Entity<SurgeryComponent> surgery, ref SurgeryValidEvent args)
    {
        if (!args.Cancelled && surgery.Comp.Complex && !HasComplexAccess(args.Body))
            args.Cancelled = true;
    }

    public bool HasComplexAccess(EntityUid body) =>
        HasTechnology(body, "DeepLagoonAdvancedSurgery", requireOperatingTable: true);

    private void OnSurgeryValid(Entity<DeepLagoonSurgeryResearchConditionComponent> ent, ref SurgeryValidEvent args)
    {
        if (args.Cancelled)
            return;

        var researched = HasTechnology(args.Body, ent.Comp.Technology);
        if (researched == ent.Comp.Inverse ||
            ent.Comp.ReplacedBy is { } replacement && HasTechnology(args.Body, replacement))
            args.Cancelled = true;
    }

    public bool HasTechnology(EntityUid body, ProtoId<TechnologyPrototype> technology, bool requireOperatingTable = false)
    {
        if (TerminatingOrDeleted(body) || !TryComp<TransformComponent>(body, out var bodyXform))
            return false;

        var position = _transform.GetMapCoordinates(body, bodyXform);
        // Use the table center for the adjacency check: buckling can offset the patient.
        var tablePosition = position;
        var nearest = 0.75f * 0.75f;
        var hasTable = false;
        foreach (var (table, _) in _lookup.GetEntitiesInRange<DeepLagoonSurgerySurfaceComponent>(position, 0.75f))
        {
            if (TerminatingOrDeleted(table) || !Transform(table).Anchored)
                continue;
            if (requireOperatingTable && (!HasComp<OperatingTableComponent>(table)
                || !TryComp<BuckleComponent>(body, out var buckle) || buckle.BuckledTo != table))
                continue;
            var candidate = _transform.GetMapCoordinates(table);
            if (candidate.MapId != position.MapId)
                continue;
            var distance = Vector2.DistanceSquared(candidate.Position, position.Position);
            if (distance > nearest)
                continue;
            nearest = distance;
            tablePosition = candidate;
            hasTable = true;
        }
        if (!hasTable)
            return false;

        const float radius = 1.05f;
        foreach (var (console, _) in _lookup.GetEntitiesInRange<DeepLagoonSurgeryConsoleComponent>(tablePosition, radius))
        {
            if (TerminatingOrDeleted(console) || !Transform(console).Anchored || !_power.IsPowered(console))
                continue;
            var consolePosition = _transform.GetMapCoordinates(console);
            if (consolePosition.MapId != tablePosition.MapId ||
                Vector2.DistanceSquared(consolePosition.Position, tablePosition.Position) > radius * radius)
                continue;

            // Never trust an old cached technology list after a research server disconnects.
            if (_net.IsServer)
            {
                if (TryComp<ResearchClientComponent>(console, out var client) && client.Server is { } server &&
                    !TerminatingOrDeleted(server) && _research.IsTechnologyUnlocked(server, technology.Id))
                    return true;
            }
            else if (_research.IsTechnologyUnlocked(console, technology.Id))
                return true;
        }
        return false;
    }
}
