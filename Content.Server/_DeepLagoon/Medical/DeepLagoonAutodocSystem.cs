using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared.Body.Part;
using Content.Shared.Body.Organ;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared._Shitmed.Body.Events;
using Robust.Shared.Containers;
using System.Linq;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.Medical;

/// <summary>One bounded treatment cycle, driven by the existing do-after system.</summary>
public sealed class DeepLagoonAutodocSystem : EntitySystem
{
    [Dependency] private ISharedAdminLogManager _adminLogs = default!;
    [Dependency] private SharedSurgerySystem _surgery = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private DeepLagoonNerveEffectsSystem _anatomy = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;

    private int _revision;
    private readonly Dictionary<EntityUid, Menu> _menus = new();
    private sealed record Choice(EntityUid Part, EntProtoId Surgery, string Label, EntityUid? Donor = null, bool Replan = false);
    private sealed record Menu(int Revision, EntityUid Patient, Choice[] Choices);
    private const int MaxChoices = 24;


    private const float Range = 1.1f;
    private const int MaxStepsPerProcedure = 32;
    private const int MaxStepsPerSession = 256;
    private readonly Dictionary<EntityUid, Treatment> _active = new();
    private readonly HashSet<EntityUid> _patients = new();

    private sealed record Operation(EntProtoId Id, bool TorsoOnly = false,
        ProtoId<TraumaTypePrototype>? MultiSite = null, bool UnblocksHealing = false);

    private static readonly Operation[] TreatmentOrder =
    [
        new("DLSurgeryRestoreAllVessels", TorsoOnly: true, MultiSite: new("VeinsDamage")),
        new("DLSurgeryStopInternalBleeding", UnblocksHealing: true),
        new("DLSurgeryExtractForeignBody", UnblocksHealing: true),
        new("DLSurgeryHealAllOrgans", TorsoOnly: true, MultiSite: new("OrganDamage")),
        new("DLSurgeryHealOrgans", UnblocksHealing: true),
        new("DLSurgeryRepairCyberneticOrgans", UnblocksHealing: true),
        new("DLSurgeryCleanStomach", TorsoOnly: true),
        new("DLSurgeryRestoreLiver", TorsoOnly: true),
        new("DLSurgeryMendAllBones", TorsoOnly: true, MultiSite: new("BoneDamage")),
        new("DLSurgeryMendBones", UnblocksHealing: true),
        new("DLSurgeryRepairJaw"),
        new("DLSurgeryRepairHearing"),
        new("DeepLagoonSurgeryTendWoundsExperimental", TorsoOnly: true),
        new("DeepLagoonSurgeryTendWoundsAdvanced", TorsoOnly: true),
        new("DeepLagoonSurgeryTendWoundsBurnAdvanced", TorsoOnly: true),
        new("DeepLagoonSurgeryTendWounds"),
        new("DeepLagoonSurgeryTendWoundsBurn"),
    ];

    private static readonly (EntProtoId Id, string Label)[] Enhancements =
    [
        ("DLSurgeryReinforceBones", "dl-autodoc-reinforce-bones"),
        ("DLSurgeryReinforceNerves", "dl-autodoc-reinforce-nerves"),
        ("DLSurgeryReinforceVessels", "dl-autodoc-reinforce-vessels"),
        ("DLSurgeryGroundNerves", "dl-autodoc-ground-nerves"),
        ("DLSurgeryReducePainSensitivity", "dl-autodoc-reduce-pain"),
        ("DLSurgeryReinforceLigaments", "dl-autodoc-reinforce-ligaments"),
        ("DLSurgeryReinforceOrgans", "dl-autodoc-reinforce-organs"),
    ];

    private sealed class Treatment(EntityUid patient, EntityUid table, EntityUid user, bool automatic = false)
    {
        public readonly EntityUid Patient = patient;
        public readonly EntityUid Table = table;
        public readonly EntityUid User = user;
        public readonly Queue<Choice> Plan = new();
        public readonly HashSet<Choice>? AttemptedReplanningOperations = automatic ? new() : null;
        public EntityUid? Donor;
        public EntityUid? Old;
        public bool Swapping;
        public bool OpenedForSwap;
        public EntityUid SwapPart;
        public EntProtoId Preparation = "SurgeryOpenIncision";

        public DoAfterId? Pending;
        public string? StepLabel;
        public TimeSpan StepStartedAt;
        public TimeSpan StepDuration;
        public EntProtoId ActualSurgery;
        public EntProtoId ActualStep;
        public int ProcedureSteps;
        public int TotalSteps;
        public int Blocked;
        public int Performed;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DeepLagoonAutodocComponent, DeepLagoonAutodocStepEvent>(OnStepFinished);
        SubscribeLocalEvent<DeepLagoonAutodocComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<DeepLagoonAutodocComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DeepLagoonAutodocComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<DeepLagoonAutodocComponent, ExaminedEvent>(OnExamined);
        Subs.BuiEvents<DeepLagoonAutodocComponent>(DeepLagoonAutodocUiKey.Key, subs =>
        {
            subs.Event<DeepLagoonAutodocRefreshMessage>(OnRefresh);
            subs.Event<DeepLagoonAutodocRunMessage>(OnRun);
            subs.Event<DeepLagoonAutodocStopMessage>(OnUiStop);
            subs.Event<DeepLagoonAutodocStorageMessage>(OnOpenStorage);
        });
    }

    private bool Available(EntityUid uid) => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid);

    private bool Adjacent(EntityUid machine, EntityUid table)
    {
        if (!Available(machine) || !Available(table) || !Transform(machine).Anchored || !Transform(table).Anchored
            || Transform(machine).GridUid != Transform(table).GridUid)
            return false;
        return _interaction.InRangeUnobstructed(machine, table, range: Range);
    }

    private bool FindPatient(EntityUid machine, out EntityUid patient, out EntityUid table)
    {
        patient = default;
        table = default;
        var count = 0;
        foreach (var (candidate, _) in _lookup.GetEntitiesInRange<OperatingTableComponent>(
                     _transform.GetMapCoordinates(machine), Range))
        {
            if (!Adjacent(machine, candidate) || !TryComp<StrapComponent>(candidate, out var strap))
                continue;
            foreach (var buckled in strap.BuckledEntities)
            {
                if (!Available(buckled) || !HasComp<SurgeryTargetComponent>(buckled))
                    continue;
                if (++count > 1)
                    return false; // Do not pick an arbitrary patient when two tables are occupied.
                patient = buckled;
                table = candidate;
            }
        }
        return count == 1;
    }

    private bool Ready(EntityUid machine, Treatment session)
    {
        var body = session.Patient;
        return Available(body) && Adjacent(machine, session.Table) && _power.IsPowered(machine)
            && TryComp<SurgeryTargetComponent>(body, out var target) && target.CanOperate
            && TryComp<BuckleComponent>(body, out var buckle) && buckle.BuckledTo == session.Table
            && HasComp<OperatingTableComponent>(session.Table);
    }

    private void Start(EntityUid machine, EntityUid user, Choice[]? selectedChoices = null, EntityUid? expectedPatient = null)
    {
        if (!Available(machine) || _active.ContainsKey(machine) || !_interaction.InRangeUnobstructed(user, machine))
            return;
        if (!FindPatient(machine, out var patient, out var table) || _patients.Contains(patient)
            || expectedPatient is { } expected && expected != patient)
        {
            _popup.PopupEntity(Loc.GetString("dl-autodoc-no-patient"), machine, user);
            return;
        }
        var session = new Treatment(patient, table, user, automatic: selectedChoices == null);
        if (!Ready(machine, session))
        {
            _popup.PopupEntity(Loc.GetString("dl-autodoc-not-ready"), machine, user);
            return;
        }

        if (selectedChoices != null)
        {
            // Limbs before hands/feet so a later distal replacement resolves the new parent.
            foreach (var choice in selectedChoices.OrderBy(c => ReplacementOrder(c.Donor)))
            {
                session.Plan.Enqueue(choice);
                if (choice.Donor == null && choice.Surgery != "SurgeryCloseIncision")
                    session.Plan.Enqueue(new Choice(choice.Part, "SurgeryCloseIncision", ""));
            }
        }
        else if (!BuildAutomaticPlan(machine, session))
        {
            _popup.PopupEntity(Loc.GetString("dl-autodoc-no-parts"), machine, user);
            return;
        }
        if (session.Plan.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("dl-autodoc-no-treatment"), machine, user);
            return;
        }
        _active.Add(machine, session);
        _patients.Add(patient);
        _popup.PopupEntity(Loc.GetString("dl-autodoc-started"), machine, user);
        Advance(machine, session);
    }

    private bool BuildAutomaticPlan(EntityUid machine, Treatment session)
    {
        var patient = session.Patient;
        var parts = _body.GetBodyChildren(patient)
            .Where(part => part.Component.Body == patient && Available(part.Id) && _anatomy.IsOrganicPart(part.Id))
            .ToArray();
        session.Plan.Clear();
        var sitesToClose = new HashSet<EntityUid>();
        foreach (var operation in TreatmentOrder)
        {
            if (operation.MultiSite is { } trauma && _surgery.CountDlTraumaSites(patient, trauma) < 1)
                continue;

            foreach (var (part, comp) in parts)
            {
                if (operation.TorsoOnly && comp.PartType != BodyPartType.Torso)
                    continue;

                var choice = new Choice(part, operation.Id, "", Replan: operation.TorsoOnly || operation.UnblocksHealing);
                if (session.AttemptedReplanningOperations?.Contains(choice) == true)
                    continue;

                var available = _surgery.TryGetAutodocStep(machine, patient, part, operation.Id,
                    out _, out var nextStep, out _, out var blocked);
                // Tissue repair may still offer its closing step after another operation left an incision.
                // A newly planned treatment should use the regular incision closure in that case.
                if (nextStep == "SurgeryStepSealTendWound")
                    continue;

                if (operation.MultiSite != null)
                {
                    // Validate the treatment tool before opening a torso incision for the mass procedure.
                    if (!available || _surgery.GetSingleton(operation.Id) is not { } root
                        || !TryComp<SurgeryComponent>(root, out var surgery)
                        || surgery.Steps.Count != 1 || _surgery.GetSingleton(surgery.Steps[0]) is not { } treatmentStep
                        || !_surgery.CanPerformStep(machine, patient, part, treatmentStep, false))
                        continue;
                }
                else if (!available && !blocked)
                    continue;

                session.Plan.Enqueue(choice);
                sitesToClose.Add(part);
            }
        }

        foreach (var (part, _) in parts)
            if (sitesToClose.Contains(part) || _surgery.TryGetAutodocStep(machine, patient, part,
                    "SurgeryCloseIncision", out _, out _, out _, out var blocked) || blocked)
                session.Plan.Enqueue(new Choice(part, "SurgeryCloseIncision", ""));

        return parts.Length > 0;
    }

    private void Advance(EntityUid machine, Treatment session)
    {
        if (!_active.TryGetValue(machine, out var current) || !ReferenceEquals(current, session))
            return;
        if (!Ready(machine, session))
        {
            Stop(machine, "dl-autodoc-interrupted");
            return;
        }
        if (session.TotalSteps >= MaxStepsPerSession)
        {
            Stop(machine, "dl-autodoc-limit");
            return;
        }
        while (session.Plan.TryPeek(out var item))
        {
            if (session.ProcedureSteps >= MaxStepsPerProcedure)
            {
                session.Blocked++;
                Next(session);
                continue;
            }
            if (item.Donor is { } donor)
            {
                if (!PrepareSwap(machine, session, donor))
                {
                    Stop(machine, "dl-autodoc-interrupted");
                    return;
                }
                // The replacement itself is one timed stage. Preparation and closure use
                // the ordinary surgery API. No donor is removed before this stage completes.
                if (session.OpenedForSwap)
                {
                    session.Swapping = true;
                    if (!BeginWait(machine, session, 7.5f, item.Label))
                        Stop(machine, "dl-autodoc-interrupted");
                    return;
                }
            }
            var part = item.Donor == null ? item.Part : session.SwapPart;
            var root = item.Donor == null ? item.Surgery : session.Preparation;
            if (!_surgery.TryGetAutodocStep(machine, session.Patient, part, root,
                    out var actual, out var step, out var duration, out var blocked, useTools: true))
            {
                if (item.Donor != null)
                {
                    if (blocked || !_surgery.IsAutodocIncisionPrepared(session.Patient, part, session.Preparation))
                    {
                        Stop(machine, "dl-autodoc-interrupted");
                        return;
                    }
                    session.OpenedForSwap = true;
                    continue;
                }
                if (blocked)
                    session.Blocked++;
                Next(session);
                continue;
            }
            session.ActualSurgery = actual;
            session.ActualStep = step;
            if (!BeginWait(machine, session, duration, SurgeryLabel(step)))
                Stop(machine, "dl-autodoc-interrupted");
            return;
        }
        Stop(machine, session.Blocked > 0 ? "dl-autodoc-partial" :
            session.Performed > 0 ? "dl-autodoc-complete" : "dl-autodoc-no-treatment");
    }

    private bool BeginWait(EntityUid machine, Treatment session, float duration, string label)
    {
        duration *= 0.55f;

        var stepEvent = new DeepLagoonAutodocStepEvent();
        var args = new DoAfterArgs(EntityManager, machine, TimeSpan.FromSeconds(duration),
                stepEvent, machine, session.Patient, showTo: session.User)
            {
                NeedHand = false,
                RequireCanInteract = false,
                BreakOnMove = false, // a flying shuttle must not cancel surgery
                DistanceThreshold = 2f,
                MultiplyDelay = false,
                CancelDuplicate = false,
                DuplicateCondition = DuplicateConditions.SameEvent,
            };
        if (!_doAfter.TryStartDoAfter(args, out session.Pending))
            return false;

        // Instant actions raise the completion event during TryStartDoAfter.
        if (stepEvent.Handled)
        {
            session.Pending = null;
            return true;
        }

        session.StepLabel = label;
        session.StepStartedAt = stepEvent.DoAfter.StartTime;
        session.StepDuration = args.Delay;
        Refresh(machine);
        return true;
    }

    private static void Next(Treatment session)
    {
        var choice = session.Plan.Dequeue();
        if (choice.Replan)
            session.AttemptedReplanningOperations?.Add(choice);
        session.ProcedureSteps = 0;
        session.Donor = null;
        session.Old = null;
        session.OpenedForSwap = false;
        session.Swapping = false;
    }

    private void OnStepFinished(EntityUid uid, DeepLagoonAutodocComponent component, DeepLagoonAutodocStepEvent args)
    {
        if (args.Handled || !_active.TryGetValue(uid, out var session))
            return;
        args.Handled = true;
        session.Pending = null;
        session.StepLabel = null;
        var machine = uid;
        if (args.Cancelled || args.Target != session.Patient || !Ready(machine, session)
            || !session.Plan.TryPeek(out var item))
        {
            Stop(machine, "dl-autodoc-interrupted");
            return;
        }
        session.ProcedureSteps++;
        session.TotalSteps++;
        if (session.Swapping)
        {
            if (item.Donor is not { } donor || !PrepareSwap(machine, session, donor)
                || !_surgery.IsAutodocIncisionPrepared(session.Patient, session.SwapPart, session.Preparation)
                || !_surgery.CanAutodocAccessIncision(machine, session.Patient, session.SwapPart)
                || !Swap(machine, session, donor))
            {
                Stop(machine, "dl-autodoc-interrupted");
                return;
            }
            _adminLogs.Add(LogType.Surgery, LogImpact.High,
                $"Оператор {ToPrettyString(session.User):operator} через автодок {ToPrettyString(machine):machine} пересадил {ToPrettyString(donor):donor} пациенту {ToPrettyString(session.Patient):patient}, участок {ToPrettyString(session.SwapPart):part}.");
            // Close the prepared site before the next queued job.
            var site = session.SwapPart;
            Next(session);
            var rest = session.Plan.ToArray();
            session.Plan.Clear();
            session.Plan.Enqueue(new Choice(site, "SurgeryCloseIncision", ""));
            foreach (var queued in rest)
                session.Plan.Enqueue(queued);
            session.Performed++;
        }
        else if (!_surgery.CompleteAutodocStep(machine, session.Patient,
                item.Donor == null ? item.Part : session.SwapPart,
                item.Donor == null ? item.Surgery : session.Preparation,
                session.ActualSurgery, session.ActualStep, out var complete, session.User))
        {
            if (item.Donor != null)
            {
                Stop(machine, "dl-autodoc-interrupted");
                return;
            }
            session.Blocked++;
            Next(session);
        }
        else
        {
            session.Performed++;
            if (complete && item.Donor != null)
                session.OpenedForSwap = true;
            else if (complete)
            {
                Next(session);
                if (item.Replan)
                    BuildAutomaticPlan(machine, session);
            }
        }
        // The current do-after is still being processed. Start the next one on a later tick.
        // This one-shot callback exists only for active treatment; the identity check prevents stale callbacks.
        Robust.Shared.Timing.Timer.Spawn(TimeSpan.FromMilliseconds(50), () => Advance(machine, session));
    }

    private void OnPowerChanged(Entity<DeepLagoonAutodocComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            Stop(ent.Owner, "dl-autodoc-interrupted");
    }

    private void OnShutdown(EntityUid uid, DeepLagoonAutodocComponent component, ComponentShutdown args)
    {
        Stop(uid, null);
        _menus.Remove(uid);
    }

    private void Stop(EntityUid machine, string? message)
    {
        if (!_active.Remove(machine, out var session))
            return;
        _patients.Remove(session.Patient);
        if (session.Pending is { } pending)
            _doAfter.Cancel(pending);
        if (message != null && Available(machine))
        {
            if (Available(session.User))
                _popup.PopupEntity(Loc.GetString(message), machine, session.User);
            Refresh(machine, Loc.GetString(message));
        }
    }

    private void OnUiOpened(Entity<DeepLagoonAutodocComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (args.UiKey is DeepLagoonAutodocUiKey.Key)
            Refresh(ent.Owner);
    }

    private void OnExamined(Entity<DeepLagoonAutodocComponent> ent, ref ExaminedEvent args)
    {
        if (_itemSlots.TryGetSlot(ent.Owner, DeepLagoonAutodocComponent.SurgicalAccessSlot, out var slot)
            && slot.HasItem)
            args.PushMarkup(Loc.GetString("dl-autodoc-surgical-access-installed"));
    }

    private void OnRefresh(Entity<DeepLagoonAutodocComponent> ent, ref DeepLagoonAutodocRefreshMessage args)
    {
        if (_interaction.InRangeUnobstructed(args.Actor, ent.Owner))
            Refresh(ent.Owner);
    }

    private void OnOpenStorage(Entity<DeepLagoonAutodocComponent> ent, ref DeepLagoonAutodocStorageMessage args)
    {
        if (_interaction.InRangeUnobstructed(args.Actor, ent.Owner))
            _storage.OpenStorageUI(ent.Owner, args.Actor);
    }

    private void OnUiStop(Entity<DeepLagoonAutodocComponent> ent, ref DeepLagoonAutodocStopMessage args)
    {
        if (_interaction.InRangeUnobstructed(args.Actor, ent.Owner))
            Stop(ent.Owner, "dl-autodoc-stopped");
    }

    private void OnRun(Entity<DeepLagoonAutodocComponent> ent, ref DeepLagoonAutodocRunMessage args)
    {
        var uid = ent.Owner;
        if (!_interaction.InRangeUnobstructed(args.Actor, uid) || _active.ContainsKey(uid))
            return;
        if (!_menus.TryGetValue(uid, out var menu) || menu.Revision != args.Revision
            || args.Choices == null || args.Choices.Length > MaxChoices
            || !FindPatient(uid, out var patient, out _) || patient != menu.Patient)
        {
            Refresh(uid);
            return;
        }
        if (args.Automatic)
        {
            Start(uid, args.Actor, expectedPatient: patient);
            return;
        }
        if (args.Choices.Length == 0 || args.Choices.Distinct().Count() != args.Choices.Length
            || args.Choices.Any(i => i < 0 || i >= menu.Choices.Length))
            return;
        var choices = args.Choices.Select(i => menu.Choices[i]).ToArray();
        var donors = new HashSet<EntityUid>();
        var slots = new HashSet<string>();
        foreach (var choice in choices)
        {
            if (choice.Donor is not { } donor)
                continue;
            if (!donors.Add(donor) || !FindSwap(uid, patient, donor, out _, out _, out var slot)
                || !slots.Add(slot))
            {
                Refresh(uid, Loc.GetString("dl-autodoc-invalid-donor"));
                return;
            }
        }
        Start(uid, args.Actor, choices, patient);
    }

    private void Refresh(EntityUid machine, string? status = null)
    {
        if (!Available(machine))
            return;
        var choices = new List<Choice>();
        var busy = _active.TryGetValue(machine, out var session);
        var ready = false;
        EntityUid patient = default;
        if (!busy && FindPatient(machine, out patient, out var table))
        {
            ready = !_patients.Contains(patient) && Ready(machine, new Treatment(patient, table, machine));
            status ??= Name(patient) + " — " + Loc.GetString(ready ? "dl-autodoc-ready" : "dl-autodoc-not-ready");
            if (ready)
            {
                foreach (var (part, comp) in _body.GetBodyChildren(patient))
                {
                    if (comp.Body != patient || !_anatomy.IsOrganicPart(part))
                        continue;
                    var operations = TreatmentOrder.Where(op => !op.TorsoOnly || comp.PartType == BodyPartType.Torso)
                        .Select(op => op.Id).Append("SurgeryCloseIncision");
                    if (comp.PartType == BodyPartType.Torso)
                        operations = operations.Concat(Enhancements.Select(e => e.Id));
                    foreach (var surgery in operations)
                    {
                        if (_surgery.TryGetAutodocStep(machine, patient, part, surgery,
                                out _, out _, out _, out _) && _surgery.GetSingleton(surgery) is { } proto)
                            choices.Add(new Choice(part, surgery, Name(part) + " — " + Name(proto)));
                    }
                }
                if (TryComp<StorageComponent>(machine, out var storage))
                    foreach (var donor in storage.Container.ContainedEntities)
                        if (FindSwap(machine, patient, donor, out var site, out _, out _)
                            && _surgery.CanAutodocAccessIncision(machine, patient, site))
                            choices.Add(new Choice(site, default, Loc.GetString("dl-autodoc-replace") + ": " + Name(donor), donor));
            }
        }
        status ??= Loc.GetString(busy ? "dl-autodoc-started" : "dl-autodoc-no-patient");
        var array = choices.ToArray();
        // An unchanged refresh from another viewer must preserve queued selections.
        if (!_menus.TryGetValue(machine, out var menu) || menu.Patient != patient
            || !menu.Choices.SequenceEqual(array))
        {
            menu = new Menu(++_revision, patient, array);
            _menus[machine] = menu;
        }
        _ui.SetUiState(machine, DeepLagoonAutodocUiKey.Key,
            new DeepLagoonAutodocUiState(menu.Revision, status, ready, array.Select(c => c.Label).ToArray(),
                session == null ? null : new DeepLagoonAutodocProgress(
                    session.Plan.Select(PlanLabel).ToArray(), session.StepLabel, session.TotalSteps + 1,
                    session.StepStartedAt, session.StepDuration)));
    }

    private string PlanLabel(Choice choice)
    {
        if (choice.Label.Length > 0)
            return choice.Label;

        var operation = SurgeryLabel(choice.Surgery);
        return Available(choice.Part) ? $"{Name(choice.Part)} — {operation}" : operation;
    }

    private string SurgeryLabel(EntProtoId surgery)
    {
        return _surgery.GetSingleton(surgery) is { } entity ? Name(entity) : surgery.Id;
    }

    private int ReplacementOrder(EntityUid? donor)
    {
        if (donor is not { } id)
            return 0;
        if (!TryComp<BodyPartComponent>(id, out var part))
            return 1;
        return part.PartType is BodyPartType.Arm or BodyPartType.Leg ? 1 : 2;
    }

    // Resolve anatomical slot at execution, not from a stale client entity id.
    // No brain/head/torso replacement: those change player identity or destroy vital body structure.
    private bool FindSwap(EntityUid machine, EntityUid body, EntityUid donor,
        out EntityUid site, out EntityUid? old, out string slot)
    {
        site = default;
        old = null;
        slot = "";
        if (_body.GetRootPartOrNull(body) is not { } root || !_anatomy.IsOrganicPart(root.Entity)
            || !Available(donor) || !TryComp<StorageComponent>(machine, out var storage)
            || !storage.Container.ContainedEntities.Contains(donor))
            return false;
        if (TryComp<OrganComponent>(donor, out var organ))
        {
            if (organ.Body != null || organ.SlotId is not ("heart" or "lungs" or "liver" or "stomach" or "eyes" or "kidneys"))
                return false;
            if (organ.SlotId == "lungs" && !_body.CanTransplantLungs(body, donor))
                return false;
            slot = "organ:" + organ.SlotId;
            foreach (var (part, bp) in _body.GetBodyChildren(body))
            {
                if (bp.Body != body || !bp.Organs.ContainsKey(organ.SlotId)
                    || !_anatomy.IsOrganicPart(part)
                    || !_containers.TryGetContainer(part, SharedBodySystem.GetOrganContainerId(organ.SlotId), out _))
                    continue;
                site = part;
                foreach (var (id, existing) in _body.GetPartOrgans(part))
                    if (existing.SlotId == organ.SlotId)
                    {
                        if (!existing.Removable || existing.Body != body)
                            return false;
                        old = id;
                        break;
                    }
                return true;
            }
            return false;
        }
        if (!TryComp<BodyPartComponent>(donor, out var limb) || limb.Body != null
            || limb.PartType is not (BodyPartType.Arm or BodyPartType.Leg or BodyPartType.Hand or BodyPartType.Foot)
            || limb.Symmetry == BodyPartSymmetry.None)
            return false;
        var key = _body.GetSlotFromBodyPart(limb);
        slot = "limb:" + key;
        foreach (var (part, bp) in _body.GetBodyChildren(body))
        {
            if (bp.Body != body || !bp.Children.TryGetValue(key, out var expected)
                || expected.Type != limb.PartType)
                continue;
            if (!_containers.TryGetContainer(part, SharedBodySystem.GetPartSlotContainerId(key), out var container))
                return false;
            if (container.ContainedEntities.Count > 1)
                return false;
            foreach (var id in container.ContainedEntities)
            {
                if (!TryComp<BodyPartComponent>(id, out var existing) || existing.Body != body
                    || existing.IsVital || existing.Symmetry != limb.Symmetry)
                    return false;
                old = id;
            }
            site = part;
            return true;
        }
        return false;
    }

    private bool PrepareSwap(EntityUid machine, Treatment session, EntityUid donor)
    {
        if (!FindSwap(machine, session.Patient, donor, out var site, out var old, out _))
            return false;
        if (session.Donor != null && (session.Donor != donor || session.SwapPart != site || session.Old != old))
            return false;
        session.Donor = donor;
        session.SwapPart = site;
        session.Old = old;
        session.Preparation = TryComp<OrganComponent>(donor, out var organ) && organ.SlotId != "eyes"
            ? "SurgeryOpenRibcage" : "SurgeryOpenIncision";
        return _surgery.CanAutodocAccessIncision(machine, session.Patient, site)
            && (old is not { } oldLimb || !HasComp<BodyPartComponent>(oldLimb)
                || _surgery.CanAutodocAccessIncision(machine, session.Patient, oldLimb));
    }

    private bool Swap(EntityUid machine, Treatment session, EntityUid donor)
    {
        var site = session.SwapPart;
        var old = session.Old;
        if (TryComp<OrganComponent>(donor, out var organ))
        {
            if (old is { } previous && !_body.RemoveOrgan(previous))
                return false;
            if (!_body.InsertOrgan(site, donor, organ.SlotId))
            {
                if (old is { } removed)
                    _body.InsertOrgan(site, removed, organ.SlotId);
                return false;
            }
            _body.TrySetOrganUsed(donor, true, organ);
        }
        else if (TryComp<BodyPartComponent>(donor, out var limb))
        {
            var slot = _body.GetSlotFromBodyPart(limb);
            // Standard body events detach children on removal. Save them so a replacement
            // arm/leg without a hand/foot can keep the patient's original distal part.
            var children = new List<(string Slot, EntityUid Id)>();
            if (old is { } previous && TryComp<BodyPartComponent>(previous, out var existing))
            {
                foreach (var child in existing.Children.Keys)
                    if (_containers.TryGetContainer(previous, SharedBodySystem.GetPartSlotContainerId(child), out var container))
                        foreach (var id in container.ContainedEntities)
                            children.Add((child, id));
                if (!_body.DetachPart(site, slot, previous))
                    return false;
            }
            if (!_body.AttachPart(site, slot, donor))
            {
                if (old is { } removed && _body.AttachPart(site, slot, removed))
                    RestoreChildren(removed, children, machine);
                return false;
            }
            RestoreChildren(donor, children, machine);
            var attached = new BodyPartAttachedEvent((donor, limb));
            RaiseLocalEvent(session.Patient, ref attached);
            var enabled = new BodyPartEnableChangedEvent(true);
            RaiseLocalEvent(donor, ref enabled);
        }
        else
            return false;
        if (old is { } removedItem && Available(removedItem))
            _storage.Insert(machine, removedItem, out _); // If the grid is full, the removed item remains on the floor.
        return true;
    }

    private void RestoreChildren(EntityUid parent, List<(string Slot, EntityUid Id)> children, EntityUid machine)
    {
        foreach (var (slot, child) in children)
        {
            if (!Available(child) || !TryComp<BodyPartComponent>(child, out var part) || part.Body != null)
                continue;
            if (_body.AttachPart(parent, slot, child))
            {
                if (part.Body is { } body)
                {
                    var attached = new BodyPartAttachedEvent((child, part));
                    RaiseLocalEvent(body, ref attached);
                }
                var enabled = new BodyPartEnableChangedEvent(true);
                RaiseLocalEvent(child, ref enabled);
            }
            else
                _storage.Insert(machine, child, out _);
        }
    }
}
