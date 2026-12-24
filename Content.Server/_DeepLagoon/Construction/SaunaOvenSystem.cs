using System.Linq;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Construction;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Toggleable;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.Construction;

/// <summary>BlueMoon's sauna oven, with the same two-second object processing interval.</summary>
public sealed partial class SaunaOvenSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private OpenableSystem _openable = default!;
    [Dependency] private SealableSystem _sealable = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedStackSystem _stacks = default!;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private const int WoodFuel = 150;
    private const int PaperFuel = 5;
    private const int WoodLimit = 3000;

    public override void Initialize()
    {
        SubscribeLocalEvent<SaunaOvenComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SaunaOvenComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<SaunaOvenComponent, InteractHandEvent>(OnHand);
        SubscribeLocalEvent<SaunaOvenComponent, InteractUsingEvent>(OnUse, after: new[] { typeof(ConstructionSystem) });
    }

    private void OnStartup(Entity<SaunaOvenComponent> ent, ref ComponentStartup args)
    {
        _appearance.SetData(ent, ToggleableVisuals.Enabled, ent.Comp.Lit);
    }

    private void OnExamine(Entity<SaunaOvenComponent> ent, ref ExaminedEvent args)
    {
        args.PushText(Loc.GetString(ent.Comp.Water > 0 ? "dl-sauna-wet" : "dl-sauna-dry"));
        args.PushText(Loc.GetString(ent.Comp.Fuel > 0 ? "dl-sauna-fuel" : "dl-sauna-ash"));
    }

    private void OnHand(Entity<SaunaOvenComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled || ent.Comp.Fuel <= 0)
            return;

        args.Handled = true;
        ent.Comp.Lit = !ent.Comp.Lit;
        ent.Comp.NextCycle = _timing.CurTime + Interval;
        _appearance.SetData(ent, ToggleableVisuals.Enabled, ent.Comp.Lit);
        if (ent.Comp.Lit)
            Notify(ent, args.User, "dl-sauna-light", "dl-sauna-light-other");
        else
            Notify(ent, args.User, "dl-sauna-stop", "dl-sauna-stop-other");
    }

    private void OnUse(Entity<SaunaOvenComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || TerminatingOrDeleted(args.Used))
            return;

        var oven = ent.Comp;
        if (TryComp<StackComponent>(args.Used, out var stack) && stack.StackTypeId == "WoodPlank")
        {
            args.Handled = true;
            // BlueMoon checks the old reserve before accepting the entire stack, even at exactly 3000.
            if (oven.Fuel > WoodLimit)
            {
                _popup.PopupEntity(Loc.GetString("dl-sauna-full"), ent, args.User);
                return;
            }

            var count = stack.Count;
            if (count > 0 && _stacks.Use(args.Used, count, stack))
            {
                oven.Fuel += WoodFuel * count;
                Notify(ent, args.User, "dl-sauna-wood", "dl-sauna-wood-other");
            }
        }
        else if (HasComp<BinComponent>(args.Used) && IsPrototype(args.Used, "PaperBin") &&
                 _containers.TryGetContainer(args.Used, BinSystem.BinContainerId, out var bin))
        {
            args.Handled = true;
            oven.Fuel += PaperFuel * bin.ContainedEntities.Count;
            QueueDel(args.Used);
            Notify(ent, args.User, "dl-sauna-bin", "dl-sauna-bin-other");
        }
        else if (HasComp<PaperComponent>(args.Used) && IsPrototype(args.Used, "Paper"))
        {
            args.Handled = true;
            oven.Fuel += PaperFuel;
            QueueDel(args.Used);
            Notify(ent, args.User, "dl-sauna-paper", "dl-sauna-paper-other");
        }
        else if (TryComp<SolutionTransferComponent>(args.Used, out var transfer) && transfer.CanSend &&
                 _openable.IsOpen(args.Used) && !_sealable.IsSealed(args.Used) &&
                 _solutions.TryGetDrainableSolution(args.Used, out var solution, out _))
        {
            args.Handled = true;
            // Even the last partial measure wets the stones for a full 25 cycles.
            if (!_solutions.RemoveReagent(solution.Value, "Water", 5))
            {
                _popup.PopupEntity(Loc.GetString("dl-sauna-no-water"), ent, args.User);
                return;
            }

            oven.Water += 25;
            Notify(ent, args.User, "dl-sauna-pour", "dl-sauna-pour-other");
        }
    }

    // Books also have PaperComponent, and several dispensers use BinComponent.
    private bool IsPrototype(EntityUid uid, EntProtoId parent) =>
        Prototype(uid) is { } prototype &&
        _prototypes.EnumerateParents(prototype, includeSelf: true).Any(p => p.ID == parent.Id);

    private void Notify(EntityUid oven, EntityUid user, string personal, string others)
    {
        _popup.PopupEntity(Loc.GetString(personal), oven, user);
        _popup.PopupEntity(Loc.GetString(others, ("user", user)), oven, Filter.PvsExcept(user), true);
    }

    // BlueMoon's small_smoke/halfsecond chooses a fresh cardinal direction for each puff.
    private void SpawnPuff(EntityUid oven)
    {
        SpawnAttachedTo("DLSaunaSteam", Transform(oven).Coordinates, rotation: Angle.FromDegrees(90 * _random.Next(4)));
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<SaunaOvenComponent>();
        while (query.MoveNext(out var uid, out var oven))
        {
            if (!oven.Lit || now < oven.NextCycle)
                continue;

            oven.NextCycle = now + Interval;
            if (oven.Water > 0)
            {
                oven.Water--;
                SpawnPuff(uid);
                var air = _atmos.GetContainingMixture(uid, excite: true);
                if (air is { Immutable: false } && air.Pressure < 2 * Atmospherics.OneAtmosphere)
                {
                    var steam = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C + 50 };
                    steam.SetMoles(Gas.WaterVapor, 25);
                    _atmos.Merge(air, steam);
                }
            }

            if (--oven.Fuel > 0)
                continue;

            oven.Lit = false;
            _appearance.SetData(uid, ToggleableVisuals.Enabled, false);
            SpawnPuff(uid);
        }
    }
}
