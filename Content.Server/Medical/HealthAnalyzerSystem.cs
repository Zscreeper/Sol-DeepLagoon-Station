using Content.Server.Body.Components;
using Content.Server.Medical.Components;
using Content.Server.PowerCell;
using Content.Server.Temperature.Components;
using Content.Shared.Traits.Assorted;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.DoAfter;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.MedicalScanner;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;
using Content.Server._NF.Traits.Assorted; // Frontier

// Shitmed Change
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared._Shitmed.Targeting;
using System.Linq;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Components;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Components;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Systems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Body.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Server.Medical;

public sealed partial class HealthAnalyzerSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private PowerCellSystem _cell = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedBodySystem _bodySystem = default!; // Shitmed Change
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private UserInterfaceSystem _uiSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    [Dependency] private TraumaSystem _diagnosticTrauma = default!;
    [Dependency] private ConsciousnessSystem _diagnosticConsciousness = default!;
    [Dependency] private IPrototypeManager _diagnosticPrototypes = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<HealthAnalyzerComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<HealthAnalyzerComponent, HealthAnalyzerDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<HealthAnalyzerComponent, EntGotInsertedIntoContainerMessage>(OnInsertedIntoContainer);
        SubscribeLocalEvent<HealthAnalyzerComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<HealthAnalyzerComponent, DroppedEvent>(OnDropped);
        SubscribeLocalEvent<HealthAnalyzerComponent, BoundUIOpenedEvent>(OnAnalyzerOpened);
        // Shitmed Change Start
        Subs.BuiEvents<HealthAnalyzerComponent>(HealthAnalyzerUiKey.Key, subs =>
        {
            subs.Event<HealthAnalyzerPartMessage>(OnHealthAnalyzerPartSelected);
        });
        // Shitmed Change End
    }

    private void OnAnalyzerOpened(Entity<HealthAnalyzerComponent> analyzer, ref BoundUIOpenedEvent args)
    {
        if (args.UiKey is HealthAnalyzerUiKey.Key && analyzer.Comp.ScannedEntity is { } patient && !Deleted(patient))
            UpdateScannedUser(analyzer.Owner, patient, true, analyzer.Comp.CurrentBodyPart);
    }

    public override void Update(float frameTime)
    {
        var analyzerQuery = EntityQueryEnumerator<HealthAnalyzerComponent, TransformComponent>();
        while (analyzerQuery.MoveNext(out var uid, out var component, out var transform))
        {
            //Update rate limited to 1 second
            if (component.NextUpdate > _timing.CurTime)
                continue;

            if (component.ScannedEntity is not {} patient)
                continue;

            if (Deleted(patient))
            {
                StopAnalyzingEntity((uid, component), patient);
                continue;
            }

            // Shitmed Change Start
            if (component.CurrentBodyPart != null
                && (Deleted(component.CurrentBodyPart)
                    || TryComp(component.CurrentBodyPart, out BodyPartComponent? bodyPartComponent)
                    && bodyPartComponent.Body != patient))
            {
                BeginAnalyzingEntity((uid, component), patient, null);
                continue;
            }
            // Shitmed Change End

            component.NextUpdate = _timing.CurTime + component.UpdateInterval;

            //Get distance between health analyzer and the scanned entity
            var patientCoordinates = Transform(patient).Coordinates;
            if (!_transformSystem.InRange(patientCoordinates, transform.Coordinates, component.MaxScanRange))
            {
                //Range too far, disable updates
                StopAnalyzingEntity((uid, component), patient);
                continue;
            }

            UpdateScannedUser(uid, patient, true, component.CurrentBodyPart); // Shitmed Change
        }
    }

    /// <summary>
    /// Trigger the doafter for scanning
    /// </summary>
    private void OnAfterInteract(Entity<HealthAnalyzerComponent> uid, ref AfterInteractEvent args)
    {
        if (args.Target == null || !args.CanReach || !HasComp<MobStateComponent>(args.Target) || !_cell.HasDrawCharge(uid, user: args.User))
            return;

        _audio.PlayPvs(uid.Comp.ScanningBeginSound, uid);

        var doAfterCancelled = !_doAfterSystem.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, uid.Comp.ScanDelay, new HealthAnalyzerDoAfterEvent(), uid, target: args.Target, used: uid)
        {
            NeedHand = true,
            BreakOnMove = true,
        });

        if (args.Target == args.User || doAfterCancelled || uid.Comp.Silent)
            return;

        var msg = Loc.GetString("health-analyzer-popup-scan-target", ("user", Identity.Entity(args.User, EntityManager)));
        _popupSystem.PopupEntity(msg, args.Target.Value, args.Target.Value, PopupType.Medium);
    }

    private void OnDoAfter(Entity<HealthAnalyzerComponent> uid, ref HealthAnalyzerDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target == null || !_cell.HasDrawCharge(uid, user: args.User))
            return;

        if (!uid.Comp.Silent)
            _audio.PlayPvs(uid.Comp.ScanningEndSound, uid);

        OpenUserInterface(args.User, uid);
        BeginAnalyzingEntity(uid, args.Target.Value);
        args.Handled = true;
    }

    /// <summary>
    /// Turn off when placed into a storage item or moved between slots/hands
    /// </summary>
    private void OnInsertedIntoContainer(Entity<HealthAnalyzerComponent> uid, ref EntGotInsertedIntoContainerMessage args)
    {
        if (uid.Comp.ScannedEntity is { } patient)
            _toggle.TryDeactivate(uid.Owner);
    }

    /// <summary>
    /// Disable continuous updates once turned off
    /// </summary>
    private void OnToggled(Entity<HealthAnalyzerComponent> ent, ref ItemToggledEvent args)
    {
        if (!args.Activated && ent.Comp.ScannedEntity is { } patient)
            StopAnalyzingEntity(ent, patient);
    }

    /// <summary>
    /// Turn off the analyser when dropped
    /// </summary>
    private void OnDropped(Entity<HealthAnalyzerComponent> uid, ref DroppedEvent args)
    {
        if (uid.Comp.ScannedEntity is { } patient)
            _toggle.TryDeactivate(uid.Owner);
    }

    private void OpenUserInterface(EntityUid user, EntityUid analyzer)
    {
        if (!_uiSystem.HasUi(analyzer, HealthAnalyzerUiKey.Key))
            return;

        _uiSystem.OpenUi(analyzer, HealthAnalyzerUiKey.Key, user);
    }

    /// <summary>
    /// Mark the entity as having its health analyzed, and link the analyzer to it
    /// </summary>
    /// <param name="healthAnalyzer">The health analyzer that should receive the updates</param>
    /// <param name="target">The entity to start analyzing</param>
    /// <param name="part">Shitmed Change: The body part to analyze, if any</param>
    public void BeginAnalyzingEntity(Entity<HealthAnalyzerComponent> healthAnalyzer, EntityUid target, EntityUid? part = null)
    {
        //Link the health analyzer to the scanned entity
        healthAnalyzer.Comp.ScannedEntity = target;
        healthAnalyzer.Comp.CurrentBodyPart = part; // Shitmed Change

        _toggle.TryActivate(healthAnalyzer.Owner);

        UpdateScannedUser(healthAnalyzer, target, true, part); // Shitmed Change
    }

    /// <summary>
    /// Remove the analyzer from the active list, and remove the component if it has no active analyzers
    /// </summary>
    /// <param name="healthAnalyzer">The health analyzer that's receiving the updates</param>
    /// <param name="target">The entity to analyze</param>
    public void StopAnalyzingEntity(Entity<HealthAnalyzerComponent> healthAnalyzer, EntityUid target)
    {
        //Unlink the analyzer
        healthAnalyzer.Comp.ScannedEntity = null;
        healthAnalyzer.Comp.CurrentBodyPart = null; // Shitmed Change

        _toggle.TryDeactivate(healthAnalyzer.Owner);

        UpdateScannedUser(healthAnalyzer, target, false);
    }

    // Shitmed Change Start
    /// <summary>
    /// Shitmed Change: Handle the selection of a body part on the health analyzer
    /// </summary>
    /// <param name="healthAnalyzer">The health analyzer that's receiving the updates</param>
    /// <param name="args">The message containing the selected part</param>
    private void OnHealthAnalyzerPartSelected(Entity<HealthAnalyzerComponent> healthAnalyzer, ref HealthAnalyzerPartMessage args)
    {
        if (!TryGetEntity(args.Owner, out var owner)
            || owner != healthAnalyzer.Comp.ScannedEntity
            || !_transformSystem.InRange(Transform(owner.Value).Coordinates,
                Transform(healthAnalyzer.Owner).Coordinates, healthAnalyzer.Comp.MaxScanRange))
            return;

        if (args.BodyPart == null)
        {
            BeginAnalyzingEntity(healthAnalyzer, owner.Value, null);
        }
        else
        {
            var (targetType, targetSymmetry) = _bodySystem.ConvertTargetBodyPart(args.BodyPart.Value);
            if (_bodySystem.GetBodyChildrenOfType(owner.Value, targetType, symmetry: targetSymmetry) is { } part)
                BeginAnalyzingEntity(healthAnalyzer, owner.Value, part.FirstOrDefault().Id);
        }
    }
    // Shitmed Change End

    /// <summary>
    /// Send an update for the target to the healthAnalyzer
    /// </summary>
    /// <param name="healthAnalyzer">The health analyzer</param>
    /// <param name="target">The entity being scanned</param>
    /// <param name="scanMode">True makes the UI show ACTIVE, False makes the UI show INACTIVE</param>
    /// <param name="part">Shitmed Change: The body part being scanned, if any</param>
    public void UpdateScannedUser(EntityUid healthAnalyzer, EntityUid target, bool scanMode, EntityUid? part = null)
    {
        if (!_uiSystem.HasUi(healthAnalyzer, HealthAnalyzerUiKey.Key))
            return;

        if (!HasComp<DamageableComponent>(target))
            return;

        var bodyTemperature = float.NaN;

        if (TryComp<TemperatureComponent>(target, out var temp))
            bodyTemperature = temp.CurrentTemperature;

        var bloodAmount = float.NaN;
        var bleeding = false;
        var unrevivable = false;
        var uncloneable = false; // Frontier

        if (TryComp<BloodstreamComponent>(target, out var bloodstream) &&
            _solutionContainerSystem.ResolveSolution(target, bloodstream.BloodSolutionName,
                ref bloodstream.BloodSolution, out var bloodSolution))
        {
            bloodAmount = bloodSolution.FillFraction;
            bleeding = bloodstream.BleedAmount > 0;
        }

        // Shitmed Change Start
        Dictionary<TargetBodyPart, TargetIntegrity>? body = null;
        if (HasComp<TargetingComponent>(target))
            body = _bodySystem.GetBodyPartStatus(target);
        // Shitmed Change End

        if (TryComp<UnrevivableComponent>(target, out var unrevivableComp) && unrevivableComp.Analyzable)
            unrevivable = true;

        if (TryComp<UncloneableComponent>(target, out var uncloneableComp) && uncloneableComp.Analyzable) // Frontier
            uncloneable = true; // Frontier

        var message = new HealthAnalyzerScannedUserMessage(
            GetNetEntity(target),
            bodyTemperature,
            bloodAmount,
            scanMode,
            bleeding,
            unrevivable,
            uncloneable, // Frontier
            // Shitmed Change
            body,
            part != null ? GetNetEntity(part) : null
        );

        if (scanMode)
            PopulateDiagnostics(target, part, message);

        _uiSystem.ServerSendUiMessage(healthAnalyzer, HealthAnalyzerUiKey.Key, message);
    }

    // Only runs on an existing scan update; no additional entity-wide Update loop.
    internal void PopulateDiagnostics(EntityUid target, EntityUid? selectedPart, HealthAnalyzerScannedUserMessage message)
    {
        if (TryComp<ConsciousnessComponent>(target, out var consciousness))
        {
            message.ConsciousnessDiagnostic = $"{consciousness.Consciousness} / {consciousness.Cap}";
            message.ConsciousnessFraction = consciousness.Cap > 0
                ? (float) consciousness.Consciousness / (float) consciousness.Cap : 0f;
        }

        if (_diagnosticConsciousness.TryGetNerveSystem(target, out var nerveSystem))
        {
            var nerves = nerveSystem.Value.Comp;
            message.PainDiagnostic = $"{nerves.Pain} / {nerves.PainCap}";
            message.PainFraction = nerves.PainCap > 0 ? (float) nerves.Pain / (float) nerves.PainCap : 0f;
        }

        if (!HasComp<BodyComponent>(target))
            return;

        var wounds = EntityManager.System<WoundSystem>();
        foreach (var (partId, _) in _bodySystem.GetBodyChildren(target))
        {
            if (selectedPart != null && selectedPart != partId)
                continue;

            if (!wounds.TryGetPartIntegrity(partId, out var current, out var maximum))
                continue;

            message.HasWoundableDiagnostics = true;
            var details = new List<string>();
            if (current < maximum || selectedPart != null)
                AddLocalDamageDiagnostics(wounds, partId, details);
            if (HasComp<global::Content.Shared._DeepLagoon.Medical.DeepLagoonJawFractureComponent>(partId))
                details.Add(Loc.GetString("dl-analyzer-jaw-fracture"));
            if (HasComp<global::Content.Shared._DeepLagoon.Medical.DeepLagoonHearingTraumaComponent>(partId))
                details.Add(Loc.GetString("dl-analyzer-hearing-trauma"));
            if (TryComp<WoundableComponent>(partId, out var woundable) && woundable.Bleeds > 0)
                details.Add(Loc.GetString("dl-analyzer-local-bleeding", ("amount", woundable.Bleeds.ToString())));

            if (TryComp<NerveComponent>(partId, out var nerve) && nerve.PainFeels != 1)
                details.Add(Loc.GetString("dl-analyzer-nerve-sensitivity", ("amount", ((float) nerve.PainFeels * 100f).ToString("F0"))));

            if (_diagnosticTrauma.TryGetWoundableTrauma(partId, out var traumas))
            {
                foreach (var trauma in traumas)
                {
                    var type = trauma.Comp.TraumaType.ToString();
                    var description = Loc.GetString($"dl-analyzer-trauma-{type}");
                    if (trauma.Comp.TraumaTarget is { } bone
                        && TryComp<BoneComponent>(bone, out var boneComp))
                        description += $" — {Loc.GetString($"dl-analyzer-bone-{boneComp.BoneSeverity}")}";

                    details.Add(description);
                }
            }

            var name = MetaData(partId).EntityName;
            message.TraumaDiagnostics.Add($"{name}: {current} / {maximum}");
            message.TraumaDiagnosticFractions.Add((float) current / (float) maximum);
            foreach (var detail in details.Distinct())
            {
                message.TraumaDiagnostics.Add(detail);
                message.TraumaDiagnosticFractions.Add(-1f);
            }
        }

        var anatomy = EntityManager.System<global::Content.Shared._DeepLagoon.Medical.DeepLagoonNerveEffectsSystem>();
        foreach (var (organId, organ) in _bodySystem.GetBodyOrgans(target))
        {
            var percentage = organ.IntegrityCap > 0
                ? (float) organ.OrganIntegrity / (float) organ.IntegrityCap * 100f
                : 0f;
            var name = MetaData(organId).EntityName;
            if (anatomy.IsOrganicOrgan(organId))
                message.OrganDiagnostics.Add($"{name}: {percentage:F0}% ({organ.OrganIntegrity} / {organ.IntegrityCap})");
            else
            {
                var condition = Loc.GetString(organ.OrganIntegrity <= 0 ? "dl-cyber-organ-destroyed"
                    : organ.OrganIntegrity < organ.IntegrityCap ? "dl-cyber-organ-damaged" : "dl-cyber-organ-intact");
                message.OrganDiagnostics.Add(Loc.GetString("dl-cyber-organ-analyzer", ("name", name),
                    ("condition", condition), ("percent", MathF.Round(percentage)),
                    ("current", organ.OrganIntegrity.ToString()), ("max", organ.IntegrityCap.ToString())));
            }
            message.OrganDiagnosticFractions.Add(percentage / 100f);
        }

        // Inspect the patient's solutions, including the separate chemical solution.
        // Do not enumerate world entities or internal temporary/printing buffers.
        if (TryComp<SolutionContainerManagerComponent>(target, out var container))
        {
            foreach (var (solutionName, solution) in _solutionContainerSystem.EnumerateSolutions((target, container)))
            {
                if (solutionName is null || solutionName == BloodstreamComponent.DefaultBloodTemporarySolutionName || solutionName == "print")
                    continue;

                var contents = solution.Comp.Solution.Contents;
                foreach (var reagent in contents)
                {
                    var name = _diagnosticPrototypes.TryIndex(reagent.Reagent.Prototype, out ReagentPrototype? proto)
                        ? proto.LocalizedName : reagent.Reagent.Prototype.ToString();
                    message.ChemicalDiagnostics.Add($"{name}: {reagent.Quantity}");
                }
            }
        }
    }

    private void AddLocalDamageDiagnostics(WoundSystem wounds, EntityUid part, List<string> details)
    {
        var localWounds = new HashSet<string>();
        foreach (var (id, wound) in wounds.GetWoundableWounds(part))
        {
            if (wound.IsScar || wound.WoundIntegrityDamage <= 0 || TerminatingOrDeleted(id)
                || EntityManager.IsQueuedForDeletion(id))
                continue;

            localWounds.Add(wound.DamageType);
        }

        if (!TryComp<DamageableComponent>(part, out var damageable))
            return;

        foreach (var (type, amount) in damageable.Damage.DamageDict)
            if (amount > 0 && !localWounds.Contains(type))
                details.Add(Loc.GetString("dl-analyzer-local-damage", ("type", GetDamageName(type)), ("amount", amount.ToString())));
    }

    private string GetDamageName(string type) => _diagnosticPrototypes.TryIndex<DamageTypePrototype>(type, out var prototype)
        ? prototype.LocalizedName
        : type;
}
