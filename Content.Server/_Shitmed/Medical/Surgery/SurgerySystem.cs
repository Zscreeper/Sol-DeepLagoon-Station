using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Server.Atmos.Rotting;
using Content.Server.Body.Systems;
using Content.Server.Chat.Systems;
using Content.Server.Popups;
using Content.Shared._Shitmed.CCVar;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Effects.Step;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Prototypes;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.Linq;


namespace Content.Server._Shitmed.Medical.Surgery;

public sealed partial class SurgerySystem : SharedSurgerySystem
{
    [Dependency] private ISharedAdminLogManager _adminLogs = default!;
    [Dependency] private BodySystem _body = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private WoundSystem _wounds = default!;
    [Dependency] private TraumaSystem _traumas = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private RottingSystem _rot = default!;
    [Dependency] private BlindableSystem _blindableSystem = default!;

    private readonly List<EntProtoId> _surgeries = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SurgeryToolComponent, GetVerbsEvent<UtilityVerb>>(OnUtilityVerb);
        SubscribeLocalEvent<SurgeryTargetComponent, SurgeryStepDamageEvent>(OnSurgeryStepDamage);
        SubscribeLocalEvent<SurgeryTargetComponent, BoundUIOpenedEvent>(OnSurgeryOpened);
        // You might be wondering "why aren't we using StepEvent for these two?" reason being that StepEvent fires off regardless of success on the previous functions
        // so this would heal entities even if you had a used or incorrect organ.
        SubscribeLocalEvent<SurgerySpecialDamageChangeEffectComponent, SurgeryStepDamageChangeEvent>(OnSurgerySpecialDamageChange);
        SubscribeLocalEvent<SurgeryDamageChangeEffectComponent, SurgeryStepDamageChangeEvent>(OnSurgeryDamageChange);
        SubscribeLocalEvent<SurgeryStepEmoteEffectComponent, SurgeryStepEvent>(OnStepScreamComplete);
        SubscribeLocalEvent<SurgeryStepSpawnEffectComponent, SurgeryStepEvent>(OnStepSpawnComplete);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        LoadPrototypes();
    }

    private void OnSurgeryOpened(Entity<SurgeryTargetComponent> target, ref BoundUIOpenedEvent args)
    {
        if (args.UiKey is SurgeryUIKey.Key)
            RefreshUI(target.Owner);
    }

    protected override void RefreshUI(EntityUid body)
    {
        var surgeries = new Dictionary<NetEntity, List<EntProtoId>>();
        foreach (var surgery in _surgeries)
        {
            if (GetSingleton(surgery) is not { } surgeryEnt)
                continue;

            foreach (var part in _body.GetBodyChildren(body))
            {
                var ev = new SurgeryValidEvent(body, part.Id);
                RaiseLocalEvent(surgeryEnt, ref ev);

                if (ev.Cancelled)
                    continue;

                surgeries.GetOrNew(GetNetEntity(part.Id)).Add(surgery);
            }

        }
        _ui.SetUiState(body, SurgeryUIKey.Key, new SurgeryBuiState(surgeries));
        /*
            Reason we do this is because when applying a BUI State, it rolls back the state on the entity temporarily,
            which just so happens to occur right as we're checking for step completion, so we end up with the UI
            not updating at all until you change tools or reopen the window. I love shitcode.
        */
        _ui.ServerSendUiMessage(body, SurgeryUIKey.Key, new SurgeryBuiRefreshMessage());
    }
    private void SetDamage(EntityUid body,
        DamageSpecifier damage,
        float partMultiplier,
        EntityUid user,
        EntityUid part)
    {
        if (!TryComp<BodyPartComponent>(part, out var partComp))
            return;

        _damageable.TryChangeDamage(body,
            damage,
            true,
            origin: user,
            canSever: false,
            partMultiplier: partMultiplier,
            targetPart: _body.GetTargetBodyPart(partComp),
            treatmentPart: part);
    }

    private void AttemptStartSurgery(Entity<SurgeryToolComponent> ent, EntityUid user, EntityUid target)
    {
        if (!IsLyingDown(target, user))
            return;

        if (user == target && !_config.GetCVar(SurgeryCVars.CanOperateOnSelf))
        {
            _popup.PopupEntity(Loc.GetString("surgery-error-self-surgery"), user, user);
            return;
        }

        if (_ui.IsUiOpen(target, SurgeryUIKey.Key, user))
            RefreshUI(target);
        else
            _ui.OpenUi(target, SurgeryUIKey.Key, user);
    }

    private void OnUtilityVerb(Entity<SurgeryToolComponent> ent, ref GetVerbsEvent<UtilityVerb> args)
    {
        if (!args.CanInteract
            || !args.CanAccess
            || !HasComp<SurgeryTargetComponent>(args.Target))
            return;

        var user = args.User;
        var target = args.Target;

        var verb = new UtilityVerb()
        {
            Act = () => AttemptStartSurgery(ent, user, target),
            Icon = new SpriteSpecifier.Rsi(new("/Textures/Objects/Specific/Medical/Surgery/scalpel.rsi/"), "scalpel"),
            Text = Loc.GetString("surgery-verb-text"),
            Message = Loc.GetString("surgery-verb-message"),
            DoContactInteraction = true
        };

        args.Verbs.Add(verb);
    }

    private void OnSurgeryStepDamage(Entity<SurgeryTargetComponent> ent, ref SurgeryStepDamageEvent args)
    {
        if (!args.RepairTissue)
        {
            SetDamage(args.Body, args.Damage, args.PartMultiplier, args.User, args.Part);
            return;
        }

        if (!TryComp<BodyPartComponent>(args.Part, out var part) || part.Body != args.Body)
            return;

        const DamageableSystem.DamageOriginFlag treatment = DamageableSystem.DamageOriginFlag.SurgicalTissueRepair;
        var repair = _damageable.ApplyUniversalAllModifiers(args.Damage * args.PartMultiplier);
        _traumas.PruneObsoleteTraumas(args.Part);
        var ordinaryRequest = _damageable.ApplyUniversalAllModifiers(new DamageSpecifier(args.Damage));

        if (!TryComp<DamageableComponent>(args.Body, out var bodyDamage))
            return;

        foreach (var (type, requested) in repair.DamageDict)
        {
            if (requested >= 0)
                continue;

            var (rawBefore, woundsBefore) = _wounds.GetTissueDamage(args.Part, type);
            var before = FixedPoint2.Max(rawBefore, woundsBefore);
            var bodyBefore = _wounds.GetBodyTissueDamage(args.Body, type);
            var ordinaryBefore = bodyDamage.Damage.DamageDict.GetValueOrDefault(type);

            // A real wound can only heal as far as its remaining traumas allow.
            if (woundsBefore > 0)
            {
                _wounds.TryHealWoundsOnWoundable(args.Part, -requested, type, out _, ignoreMultipliers: true);
            }

            var (_, woundsAfter) = _wounds.GetTissueDamage(args.Part, type);
            var rawHeal = woundsBefore > 0
                ? rawBefore * Math.Clamp((woundsBefore - woundsAfter).Float() / woundsBefore.Float(), 0f, 1f)
                : FixedPoint2.Clamp(-requested, FixedPoint2.Zero, rawBefore);

            if (rawHeal > 0)
            {
                _damageable.TryChangeDamage(args.Part,
                    new DamageSpecifier { DamageDict = { [type] = -rawHeal } },
                    ignoreResistances: true, ignoreGlobalModifiers: true,
                    canSever: false, originFlag: treatment);
            }

            var (rawAfter, currentWounds) = _wounds.GetTissueDamage(args.Part, type);
            var actual = FixedPoint2.Max(FixedPoint2.Zero, before - FixedPoint2.Max(rawAfter, currentWounds));

            // Allocate the existing ordinary damage to the repaired local injury.
            // An explosion can damage many parts, so summing raw limb damage into HP would double count.
            var bodyHeal = FixedPoint2.Zero;
            if (bodyBefore > 0 && actual > 0)
            {
                bodyHeal = ordinaryBefore * Math.Clamp(actual.Float() / bodyBefore.Float(), 0f, 1f);
            }
            else if (bodyBefore <= 0 && !args.PartOnly && part.PartType == BodyPartType.Torso)
            {
                // Preserve treatment for damage without a corresponding local wound.
                bodyHeal = FixedPoint2.Clamp(-ordinaryRequest.DamageDict.GetValueOrDefault(type),
                    FixedPoint2.Zero, ordinaryBefore);
            }

            bodyHeal = FixedPoint2.Clamp(bodyHeal, FixedPoint2.Zero,
                FixedPoint2.Max(FixedPoint2.Zero, -ordinaryRequest.DamageDict.GetValueOrDefault(type)));

            if (bodyHeal > 0)
            {
                _damageable.TryChangeDamage(args.Body,
                    new DamageSpecifier { DamageDict = { [type] = -bodyHeal } },
                    ignoreResistances: true, ignoreGlobalModifiers: true,
                    origin: args.User, canSever: false, originFlag: treatment);
            }
        }
    }

    protected override void LogSurgeryStep(EntityUid step, SurgeryStepEvent args, EntityUid? operatorUid)
    {
        // Step handlers may reject an individual effect (e.g. an incompatible organ).
        // Report the intervention, without claiming the entire procedure succeeded.
        if (operatorUid is { } user)
        {
            _adminLogs.Add(LogType.Surgery, LogImpact.Medium,
                $"Оператор {ToPrettyString(user):operator} через автодок {ToPrettyString(args.User):machine} применил этап {ToPrettyString(step):step} операции {ToPrettyString(args.Surgery):surgery} к пациенту {ToPrettyString(args.Body):patient}, участок {ToPrettyString(args.Part):part}.");
            return;
        }

        _adminLogs.Add(LogType.Surgery, LogImpact.Medium,
            $"Хирург {ToPrettyString(args.User):surgeon} применил этап {ToPrettyString(step):step} операции {ToPrettyString(args.Surgery):surgery} к пациенту {ToPrettyString(args.Body):patient}, участок {ToPrettyString(args.Part):part}.");
    }

    protected override void TraceIntegrity(EntityUid step, SurgeryStepEvent args, bool before)
    {
        if (!_config.GetCVar(SurgeryCVars.TraceIntegrity))
            return;

        var stepId = MetaData(step).EntityPrototype?.ID;
        var stage = before ? "before" : stepId is "SurgeryStepCloseIncision" or "SurgeryStepSealTendWound"
            ? "after closure" : "after";
        if (TryComp<SurgeryTendWoundsEffectComponent>(step, out var effect) && effect.WholeBody)
        {
            foreach (var (part, _) in _body.GetBodyChildren(args.Body))
                TracePart(stage, stepId, args.Body, part);
        }
        else
            TracePart(stage, stepId, args.Body, args.Part);
    }

    private void TracePart(string stage, string? step, EntityUid body, EntityUid part)
    {
        if (!_wounds.TryGetPartIntegrity(part, out var current, out var maximum))
            return;

        var wounds = string.Join(", ", _wounds.GetWoundableWounds(part)
            .Where(wound => !wound.Comp.IsScar)
            .Select(wound => $"{wound.Comp.DamageType}={wound.Comp.WoundIntegrityDamage}"));
        var traumas = _traumas.TryGetWoundableTrauma(part, out var active)
            ? string.Join(", ", active.Select(trauma => trauma.Comp.TraumaType.Id)) : "none";
        var severity = CompOrNull<Content.Shared._Shitmed.Medical.Surgery.Wounds.Components.WoundableComponent>(part)
            ?.WoundableSeverity;
        Log.Info($"Integrity [{stage}] step={step} body={body} part={part} wounds=[{wounds}] traumas=[{traumas}] "
            + $"surgery={current}/{maximum}, severity={severity}, incision={HasComp<IncisionOpenComponent>(part)} "
            + $"analyzer={current}/{maximum}, fraction={current.Float() / maximum.Float():F3}");
    }

    private void OnSurgeryDamageChange(Entity<SurgeryDamageChangeEffectComponent> ent, ref SurgeryStepDamageChangeEvent args)
    {
        var damageChange = ent.Comp.Damage;
        if (HasComp<ForcedSleepingComponent>(args.Body))
            damageChange = damageChange * ent.Comp.SleepModifier;

        SetDamage(args.Body, damageChange, 1f, args.User, args.Part); // 0.5-> 1.0f part damage - Mono
    }

    private void OnSurgerySpecialDamageChange(Entity<SurgerySpecialDamageChangeEffectComponent> ent, ref SurgeryStepDamageChangeEvent args)
    {
        // Im killing this shit soon too, inshallah.
        if (ent.Comp.DamageType == "Rot")
            _rot.ReduceAccumulator(args.Body, TimeSpan.FromSeconds(2147483648)); // BEHOLD, SHITCODE THAT I JUST COPY PASTED. I'll redo it at some point, pinky swear :)
        /*else if (ent.Comp.DamageType == "Eye"
            && TryComp(ent, out BlindableComponent? blindComp)
            && blindComp.EyeDamage > 0)
            _blindableSystem.AdjustEyeDamage((args.Body, blindComp), -blindComp!.EyeDamage);*/
    }

    private void OnStepScreamComplete(Entity<SurgeryStepEmoteEffectComponent> ent, ref SurgeryStepEvent args)
    {
        if (HasComp<ForcedSleepingComponent>(args.Body))
            return;

        _chat.TryEmoteWithChat(args.Body, ent.Comp.Emote);
    }
    private void OnStepSpawnComplete(Entity<SurgeryStepSpawnEffectComponent> ent, ref SurgeryStepEvent args) =>
        SpawnAtPosition(ent.Comp.Entity, Transform(args.Body).Coordinates);

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<EntityPrototype>())
            return;

        LoadPrototypes();
    }

    private void LoadPrototypes()
    {
        _surgeries.Clear();
        foreach (var entity in _prototypes.EnumeratePrototypes<EntityPrototype>())
            if (entity.HasComponent<SurgeryComponent>())
                _surgeries.Add(new EntProtoId(entity.ID));
    }
}
