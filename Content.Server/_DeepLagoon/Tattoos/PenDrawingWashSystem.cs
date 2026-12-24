using Content.Server.Fluids.EntitySystems;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Fluids.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Content.Shared.GameTicking;

namespace Content.Server._DeepLagoon.Tattoos;

/// <summary>Washable ink lives exclusively on the current body, independently of profile tattoos.</summary>
public sealed class PenDrawingWashSystem : EntitySystem
{
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private ReactiveSystem _reactive = default!;
    [Dependency] private PuddleSystem _puddles = default!;
    [Dependency] private OpenableSystem _openable = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<HumanoidAppearanceComponent, SolutionTouchEvent>(OnLiquidContact);
        SubscribeLocalEvent<WashPenInkSinkComponent, GetVerbsEvent<InteractionVerb>>(OnSinkVerb);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(ev =>
        {
            var bodies = EntityQueryEnumerator<HumanoidAppearanceComponent>();
            while (bodies.MoveNext(out var uid, out _)) Wash(uid);
        });
    }

    public bool Wash(EntityUid uid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) || humanoid.PenDrawings.Count == 0) return false;
        humanoid.PenDrawings.Clear(); Dirty(uid, humanoid);
        EntityManager.System<TattooMachineSystem>().RefreshEditors(uid, washable: true);
        return true;
    }

    private void OnLiquidContact(EntityUid uid, HumanoidAppearanceComponent humanoid, ref SolutionTouchEvent args)
    {
        if (args.Volume > 0) Wash(uid);
    }

    private void OnSinkVerb(EntityUid uid, WashPenInkSinkComponent component, GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !TryComp<HumanoidAppearanceComponent>(args.User, out var body)
            || body.PenDrawings.Count == 0 || !_solutions.TryGetDrainableSolution(uid, out _, out var water) || water.Volume < 1) return;
        var user = args.User;
        args.Verbs.Add(new InteractionVerb { Text = Loc.GetString("dl-pen-wash-sink-verb"), Act = () => WashAtSink(uid, user) });
    }

    public bool WashAtSink(EntityUid sink, EntityUid user)
    {
        if (!HasComp<WashPenInkSinkComponent>(sink) || !_interaction.InRangeUnobstructed(user, sink)
            || !TryComp<HumanoidAppearanceComponent>(user, out var body) || body.PenDrawings.Count == 0
            || !_solutions.TryGetDrainableSolution(sink, out var source, out var water) || water.Volume < 1) return false;
        _solutions.SplitSolution(source.Value, 1);
        return Wash(user);
    }

    public void AddPourVerb(EntityUid uid, GetVerbsEvent<InteractionVerb> args)
    {
        if (args.User != uid || !args.CanAccess || !args.CanInteract || args.Using is not { } bucket
            || !CanPour(uid, bucket)) return;
        args.Verbs.Add(new InteractionVerb { Text = Loc.GetString("dl-pen-pour-self-verb"), Act = () => PourOnSelf(uid, bucket) });
    }

    private bool CanPour(EntityUid user, EntityUid bucket) => _hands.IsHolding(user, bucket, out _)
        && HasComp<SpillableComponent>(bucket) && !_openable.IsClosed(bucket)
        && _solutions.TryGetDrainableSolution(bucket, out _, out var liquid) && liquid.Volume > 0;

    public bool PourOnSelf(EntityUid user, EntityUid bucket)
    {
        if (!CanPour(user, bucket) || !_solutions.TryGetDrainableSolution(bucket, out var source, out var liquid)) return false;
        var spilled = _solutions.SplitSolution(source.Value, liquid.Volume);
        _reactive.DoEntityReaction(user, spilled, ReactionMethod.Touch);
        _puddles.TrySpillAt(user, spilled, out _);
        return true;
    }
}

/// <summary>A sink's faucet can wash pen ink, using its actual liquid supply.</summary>
[RegisterComponent]
public sealed partial class WashPenInkSinkComponent : Component;
