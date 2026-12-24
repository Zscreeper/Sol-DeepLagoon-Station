using Content.Shared._Shitmed.Targeting;
using Content.Shared._Shitmed.Medical.Surgery.Wounds;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.Controls;
using Content.Client._Shitmed.Xenonids.UI;
using Content.Client.Administration.UI.CustomControls;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using JetBrains.Annotations;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;

namespace Content.Client._Shitmed.Medical.Surgery;

[UsedImplicitly]
public sealed partial class SurgeryBui : BoundUserInterface
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _player = default!;

    private readonly SurgerySystem _system;
    [ViewVariables]
    private SurgeryWindow? _window;
    private EntityUid? _part;
    private bool _isBody;
    private (EntityUid Ent, EntProtoId Proto)? _surgery;
    private readonly List<EntProtoId> _previousSurgeries = new();
    private readonly Dictionary<TargetBodyPart, (EntityUid Entity, Action Select)> _dollChoices = new();
    private readonly Dictionary<EntProtoId, BoxContainer> _operationSteps = new();
    private BoxContainer? _activeSteps;
    private RichTextLabel? _stepInstructions;
    private readonly SpriteSystem _sprite;
    [Dependency] private IResourceCache _cache = default!;
    public SurgeryBui(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
        _system = _entities.System<SurgerySystem>();
        _sprite = _entities.System<SpriteSystem>();
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (_window is null
            || message is not SurgeryBuiRefreshMessage)
            return;

        RefreshUI();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not SurgeryBuiState s)
            return;

        Update(s);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Dispose();
    }

    private void Update(SurgeryBuiState state)
    {
        if (!_entities.TryGetComponent(_player.LocalEntity, out SurgeryTargetComponent? surgeryTargetComp)
            || !surgeryTargetComp.CanOperate)
            return;

        if (_window == null)
        {
            _window = new SurgeryWindow();
            _window.RefreshPart += RefreshDollAndPart;
            _window.OnClose += Close;
            _window.Title = Loc.GetString("surgery-ui-window-title");

            _window.PartsButton.OnPressed += _ =>
            {
                _part = null;
                _isBody = false;
                _surgery = null;
                _previousSurgeries.Clear();
                ClearOperationRows();
                View(ViewType.Parts);
            };

            _window.SurgeriesButton.OnPressed += _ =>
            {
                _surgery = null;
                _previousSurgeries.Clear();

                if (!_entities.TryGetNetEntity(_part, out var netPart)
                    || State is not SurgeryBuiState s
                    || !s.Choices.TryGetValue(netPart.Value, out var surgeries))
                    return;

                OnPartPressed(netPart.Value, surgeries);
            };

            _window.StepsButton.OnPressed += _ =>
            {
                if (!_entities.TryGetNetEntity(_part, out var netPart)
                    || _previousSurgeries.Count == 0)
                    return;

                var last = _previousSurgeries[^1];
                _previousSurgeries.RemoveAt(_previousSurgeries.Count - 1);

                if (_system.GetSingleton(last) is not { } previousId
                    || !_entities.TryGetComponent(previousId, out SurgeryComponent? previous))
                    return;

                OnSurgeryPressed((previousId, previous), netPart.Value, last);
            };
        }

        ClearOperationRows();
        _dollChoices.Clear();
        _window.Parts.DisposeAllChildren();
        var oldSurgery = _surgery;
        var oldPart = _part;
        _part = null;
        _surgery = null;
        View(ViewType.Parts);

        var options = new List<(NetEntity netEntity, EntityUid entity, string Name, BodyPartType? PartType)>();
        foreach (var choice in state.Choices.Keys)
            if (_entities.TryGetEntity(choice, out var ent))
            {
                if (_entities.TryGetComponent(ent, out BodyPartComponent? part))
                    options.Add((choice, ent.Value, _entities.GetComponent<MetaDataComponent>(ent.Value).EntityName, part.PartType));
                else if (_entities.TryGetComponent(ent, out BodyComponent? body))
                    options.Add((choice, ent.Value, _entities.GetComponent<MetaDataComponent>(ent.Value).EntityName, null));
            }

        options.Sort((a, b) =>
        {
            int GetScore(BodyPartType? partType)
            {
                return partType switch
                {
                    BodyPartType.Head => 1,
                    BodyPartType.Torso => 2,
                    BodyPartType.Arm => 3,
                    BodyPartType.Hand => 4,
                    BodyPartType.Leg => 5,
                    BodyPartType.Foot => 6,
                    // BodyPartType.Tail => 7, No tails yet!
                    BodyPartType.Other => 8,
                    _ => 9
                };
            }

            return GetScore(a.PartType) - GetScore(b.PartType);
        });

        foreach (var (netEntity, entity, partName, _) in options)
        {
            //var netPart = _entities.GetNetEntity(part.Owner);
            var surgeries = state.Choices[netEntity];
            if (_entities.TryGetComponent(entity, out BodyPartComponent? bodyPart)
                && GetDollSlot(bodyPart) is { } slot && !_dollChoices.ContainsKey(slot))
            {
                _dollChoices[slot] = (entity, () => OnPartPressed(netEntity, surgeries));
            }
            else
            {
                var partButton = new XenoChoiceControl();
                partButton.Set(partName, null);
                partButton.Button.OnPressed += _ => OnPartPressed(netEntity, surgeries);
                _window.Parts.AddChild(partButton);
            }

            if (oldPart != entity)
                continue;

            OnPartPressed(netEntity, surgeries);
            if (oldSurgery is { } previous && surgeries.Contains(previous.Proto)
                && _system.GetSingleton(previous.Proto) is { } surgery
                && _entities.TryGetComponent(surgery, out SurgeryComponent? surgeryComp))
                OnSurgeryPressed((surgery, surgeryComp), netEntity, previous.Proto);
        }


        if (!_window.IsOpen)
            _window.OpenCentered();

        RefreshUI();
    }

    private void AddStep(EntProtoId stepId, NetEntity netPart, EntProtoId surgeryId)
    {
        if (_window == null
            || _system.GetSingleton(stepId) is not { } step)
            return;

        var stepName = new FormattedMessage();
        stepName.AddText(_entities.GetComponent<MetaDataComponent>(step).EntityName);
        var stepButton = new SurgeryStepButton { Step = step };
        stepButton.Button.OnPressed += _ => SendMessage(new SurgeryStepChosenBuiMsg(netPart, surgeryId, stepId, _isBody));

        (_activeSteps ?? _window.Steps).AddChild(stepButton);
    }

    private void OnSurgeryPressed(Entity<SurgeryComponent> surgery, NetEntity netPart, EntProtoId surgeryId)
    {
        if (_window == null)
            return;

        _part = _entities.GetEntity(netPart);
        _isBody = _entities.HasComponent<BodyComponent>(_part);
        _surgery = (surgery, surgeryId);

        _activeSteps?.DisposeAllChildren();
        if (_operationSteps.TryGetValue(surgeryId, out var inlineSteps))
            _activeSteps = inlineSteps;
        else
            _activeSteps ??= _window.Steps;
        _activeSteps.DisposeAllChildren();
        _stepInstructions = new RichTextLabel();
        _activeSteps.AddChild(_stepInstructions);

        // This apparently does not consider if theres multiple surgery requirements in one surgery. Maybe thats fine.
        if (surgery.Comp.Requirement is { } requirementId && _system.GetSingleton(requirementId) is { } requirement)
        {
            var label = new XenoChoiceControl();
            label.Button.OnPressed += _ =>
            {
                _previousSurgeries.Add(surgeryId);

                if (_entities.TryGetComponent(requirement, out SurgeryComponent? requirementComp))
                    OnSurgeryPressed((requirement, requirementComp), netPart, requirementId);
            };

            var msg = new FormattedMessage();
            var surgeryName = _entities.GetComponent<MetaDataComponent>(requirement).EntityName;
            msg.AddMarkup($"[bold]{Loc.GetString("surgery-ui-window-require")}: {surgeryName}[/bold]");
            label.Set(msg, null);

            _activeSteps.AddChild(label);
            _activeSteps.AddChild(new HSeparator { Margin = new Thickness(0, 0, 0, 1) });
        }
        foreach (var stepId in surgery.Comp.Steps)
            AddStep(stepId, netPart, surgeryId);

        View(ViewType.Steps);
        RefreshUI();
    }

    private void OnPartPressed(NetEntity netPart, List<EntProtoId> surgeryIds)
    {
        if (_window == null)
            return;

        _part = _entities.GetEntity(netPart);
        _isBody = _entities.HasComponent<BodyComponent>(_part);
        _surgery = null;
        _previousSurgeries.Clear();
        ClearOperationRows();

        var surgeries = new List<(Entity<SurgeryComponent> Ent, EntProtoId Id, string Name)>();
        foreach (var surgeryId in surgeryIds)
        {
            if (_system.GetSingleton(surgeryId) is not { } surgery ||
                !_entities.TryGetComponent(surgery, out SurgeryComponent? surgeryComp))
            {
                continue;
            }

            var name = _entities.GetComponent<MetaDataComponent>(surgery).EntityName;
            surgeries.Add(((surgery, surgeryComp), surgeryId, name));
        }

        surgeries.Sort((a, b) =>
        {
            var priority = a.Ent.Comp.Priority.CompareTo(b.Ent.Comp.Priority);
            if (priority != 0)
                return priority;

            return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });

        foreach (var surgery in surgeries)
        {
            var surgeryButton = new XenoChoiceControl();
            surgeryButton.Set(surgery.Name, null);

            surgeryButton.Button.OnPressed += _ => OnSurgeryPressed(surgery.Ent, netPart, surgery.Id);
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
            var steps = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                Margin = new Thickness(12, 0, 0, 4),
            };
            row.AddChild(surgeryButton);
            row.AddChild(steps);
            _operationSteps[surgery.Id] = steps;
            _window.Surgeries.AddChild(row);
        }

        RefreshUI();
        View(ViewType.Surgeries);
    }

    private void RefreshUI()
    {
        RefreshDollAndPart();
        if (_window == null
            || !_window.IsOpen
            || _part == null
            || !_entities.HasComponent<SurgeryComponent>(_surgery?.Ent)
            || !_entities.TryGetComponent(_player.LocalEntity ?? EntityUid.Invalid, out SurgeryTargetComponent? surgeryComp)
            || !surgeryComp.CanOperate)
            return;

        var next = _system.GetNextStep(Owner, _part.Value, _surgery.Value.Ent);
        if (_stepInstructions is { } instructions)
        {
            var message = new FormattedMessage();
            var operation = _entities.GetComponent<MetaDataComponent>(_surgery.Value.Ent).EntityName;
            if (next is { } pending && _system.GetSingleton(pending.Surgery.Comp.Steps[pending.Step]) is { } step)
            {
                var action = _entities.GetComponent<MetaDataComponent>(step).EntityName;
                message.AddText(Loc.GetString("dl-surgery-current-step", ("operation", operation),
                    ("action", action), ("tools", _system.GetStepToolRequirements(step))));
            }
            else
                message.AddText(Loc.GetString("dl-surgery-operation-complete", ("operation", operation)));
            instructions.SetMessage(message);
        }

        var i = 0;
        foreach (var child in (_activeSteps ?? _window.Steps).Children)
        {
            if (child is not SurgeryStepButton stepButton)
                continue;

            var status = StepStatus.Incomplete;
            if (next == null)
                status = StepStatus.Complete;
            else if (next.Value.Surgery.Owner != _surgery.Value.Ent)
                status = StepStatus.Incomplete;
            else if (next.Value.Step == i)
                status = StepStatus.Next;
            else if (i < next.Value.Step)
                status = StepStatus.Complete;

            stepButton.Button.Disabled = status != StepStatus.Next;
            stepButton.ToolTip = null;

            var stepName = new FormattedMessage();
            stepName.AddText(_entities.GetComponent<MetaDataComponent>(stepButton.Step).EntityName);

            if (status == StepStatus.Complete)
                stepButton.Button.Modulate = Color.Green;
            else
            {
                stepButton.Button.Modulate = status == StepStatus.Next ? Color.Yellow : Color.White;
                if (_player.LocalEntity is { } player
                    && status == StepStatus.Next
                    && !_system.CanPerformStep(player, Owner, _part.Value, stepButton.Step, false, out var popup, out var reason, out _))
                    stepButton.ToolTip = popup;
            }

            var texture = _entities.GetComponentOrNull<SpriteComponent>(stepButton.Step)?.Icon?.Default;
            stepButton.Set(stepName, texture);
            i++;
        }
    }

    private void View(ViewType type)
    {
        if (_window == null)
            return;

        _window.Parts.Visible = true;
        RefreshDollAndPart();
        _window.PartsButton.Disabled = type == ViewType.Parts;

        _window.Surgeries.Visible = true;
        _window.OperationsHint.Visible = _part == null;
        _window.SurgeriesButton.Disabled = type != ViewType.Steps;

        _window.Steps.Visible = true;
        _window.StepsHint.Visible = _surgery == null;
        _window.StepsButton.Disabled = type != ViewType.Steps || _previousSurgeries.Count == 0;

        if (_entities.TryGetComponent(_part, out MetaDataComponent? partMeta) &&
            _entities.TryGetComponent(_surgery?.Ent, out MetaDataComponent? surgeryMeta))
            _window.Title = $"{Loc.GetString("surgery-ui-window-title")} — {partMeta.EntityName}, {surgeryMeta.EntityName}";
        else if (partMeta != null)
            _window.Title = $"{Loc.GetString("surgery-ui-window-title")} — {partMeta.EntityName}";
        else
            _window.Title = Loc.GetString("surgery-ui-window-title");
    }

    private void ClearOperationRows()
    {
        if (_window == null)
            return;
        _activeSteps = null;
        _stepInstructions = null;
        _operationSteps.Clear();
        _window.Steps.DisposeAllChildren();
        _window.Surgeries.DisposeAllChildren();
    }

    private static TargetBodyPart? GetDollSlot(BodyPartComponent part)
    {
        return (part.PartType, part.Symmetry) switch
        {
            (BodyPartType.Head, _) => TargetBodyPart.Head,
            (BodyPartType.Torso, _) => TargetBodyPart.Torso,
            (BodyPartType.Arm, BodyPartSymmetry.Left) => TargetBodyPart.LeftArm,
            (BodyPartType.Arm, BodyPartSymmetry.Right) => TargetBodyPart.RightArm,
            (BodyPartType.Hand, BodyPartSymmetry.Left) => TargetBodyPart.LeftHand,
            (BodyPartType.Hand, BodyPartSymmetry.Right) => TargetBodyPart.RightHand,
            (BodyPartType.Leg, BodyPartSymmetry.Left) => TargetBodyPart.LeftLeg,
            (BodyPartType.Leg, BodyPartSymmetry.Right) => TargetBodyPart.RightLeg,
            (BodyPartType.Foot, BodyPartSymmetry.Left) => TargetBodyPart.LeftFoot,
            (BodyPartType.Foot, BodyPartSymmetry.Right) => TargetBodyPart.RightFoot,
            _ => null,
        };
    }

    private Texture? GetDollTexture(TargetBodyPart slot, TargetIntegrity integrity)
    {
        var name = slot.ToString().ToLowerInvariant();
        var spec = new SpriteSpecifier.Rsi(new ResPath($"/Textures/_Shitmed/Interface/Targeting/Status/{name}.rsi"),
            $"{name}_{(int) integrity}");
        return _cache.TryGetResource<RSIResource>(spec.RsiPath, out var resource)
            && resource.RSI.TryGetState(spec.RsiState, out _) ? _sprite.Frame0(spec) : null;
    }

    private void RefreshDollAndPart()
    {
        if (_window == null)
            return;

        var parts = new Dictionary<TargetBodyPart, SurgeryDollControl.Part>();
        foreach (var (slot, choice) in _dollChoices)
        {
            if (!_entities.TryGetComponent(choice.Entity, out MetaDataComponent? meta))
                continue;
            _entities.TryGetComponent(choice.Entity, out WoundableComponent? wound);
            var integrityKnown = _entities.System<WoundSystem>().TryGetPartIntegrity(choice.Entity,
                out var current, out var maximum);
            var severity = integrityKnown && current >= maximum ? WoundableSeverity.Healthy
                : wound is { AllowWounds: true } ? wound.WoundableSeverity
                : integrityKnown ? WoundableSeverity.Moderate : WoundableSeverity.Healthy;
            var integrity = severity switch
            {
                WoundableSeverity.Minor => TargetIntegrity.LightlyWounded,
                WoundableSeverity.Moderate => TargetIntegrity.ModeratelyWounded,
                WoundableSeverity.Severe => TargetIntegrity.HeavilyWounded,
                WoundableSeverity.Critical or WoundableSeverity.Mangled => TargetIntegrity.CriticallyWounded,
                WoundableSeverity.Severed => TargetIntegrity.Severed,
                _ => TargetIntegrity.Healthy,
            };
            var color = severity switch
            {
                WoundableSeverity.Healthy => Color.FromHex("#68b5ed"),
                WoundableSeverity.Minor => Color.FromHex("#d4c454"),
                WoundableSeverity.Moderate => Color.FromHex("#e8ad54"),
                _ => Color.FromHex("#eb7777"),
            };
            var fractured = false;
            if (wound?.Bone != null)
            {
                foreach (var bone in wound.Bone.ContainedEntities)
                {
                    if (_entities.TryGetComponent(bone, out BoneComponent? boneComp)
                        && boneComp.BoneSeverity is BoneSeverity.Cracked or BoneSeverity.Broken)
                    {
                        fractured = true;
                        break;
                    }
                }
            }

            var trauma = _entities.System<TraumaSystem>();
            var internalBleeding = trauma.HasWoundableTrauma(choice.Entity, "VeinsDamage", wound);
            var shrapnel = trauma.HasWoundableTrauma(choice.Entity, "Shrapnel", wound);
            var part = new SurgeryDollControl.Part(
                GetDollTexture(slot, integrity),
                color,
                wound != null && wound.Bleeds > 0,
                _part == choice.Entity,
                meta.EntityName,
                choice.Select,
                IncisionOpen: _entities.HasComponent<IncisionOpenComponent>(choice.Entity),
                Fractured: fractured,
                InternalBleeding: internalBleeding,
                Shrapnel: shrapnel);
            parts[slot] = part;
            // In this fork the chest and lower torso are one entity.
            if (slot == TargetBodyPart.Torso)
                parts[TargetBodyPart.Groin] = part with { Texture = GetDollTexture(TargetBodyPart.Groin, integrity) };
        }
        _window.Doll.SetParts(parts);
        RefreshSelectedPart();
    }

    private void RefreshSelectedPart()
    {
        if (_window == null)
            return;

        _window.PartTitle.Text = Loc.GetString("dl-surgery-select-part");
        _window.PartIntegrity.Visible = false;
        _window.PartBleeding.Visible = false;
        _window.PartBone.Visible = false;
        if (_part is not { } selected || !_entities.TryGetComponent(selected, out MetaDataComponent? partMeta))
            return;

        _window.PartTitle.Text = partMeta.EntityName;
        if (_entities.System<WoundSystem>().TryGetPartIntegrity(selected, out var current, out var maximum))
        {
            _window.PartIntegrity.Visible = true;
            _window.PartIntegrity.Text = Loc.GetString("dl-surgery-part-integrity", ("current", current.ToString()), ("max", maximum.ToString()));
            _window.PartIntegrity.FontColorOverride = current >= maximum ? Color.FromHex("#68b5ed") : Color.FromHex("#e8ad54");
        }

        if (!_entities.TryGetComponent(selected, out WoundableComponent? woundable))
            return;
        _window.PartBleeding.Visible = true;
        _window.PartBleeding.Text = Loc.GetString(woundable.Bleeds > 0 ? "dl-surgery-part-bleeding-yes" : "dl-surgery-part-bleeding-no");
        _window.PartBleeding.FontColorOverride = woundable.Bleeds > 0 ? Color.FromHex("#eb7777") : Color.FromHex("#71bf8b");
        if (woundable.Bone == null)
            return;
        foreach (var bone in woundable.Bone.ContainedEntities)
        {
            if (!_entities.TryGetComponent(bone, out BoneComponent? boneComp))
                continue;
            var status = boneComp.BoneSeverity.ToString();
            _window.PartBone.Visible = true;
            _window.PartBone.Text = Loc.GetString("dl-surgery-part-bone", ("status", Loc.GetString($"dl-surgery-bone-{status}")));
            _window.PartBone.FontColorOverride = status == "Normal" ? Color.FromHex("#71bf8b") : Color.FromHex("#eb7777");
            break;
        }
    }

    private enum ViewType
    {
        Parts,
        Surgeries,
        Steps
    }

    private enum StepStatus
    {
        Next,
        Complete,
        Incomplete
    }
}
