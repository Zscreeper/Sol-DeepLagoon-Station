using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared.Body.Part;
using Robust.Shared.Prototypes;

namespace Content.Shared._Shitmed.Medical.Surgery;

public abstract partial class SharedSurgerySystem
{
    // Use the same conditions, prerequisite traversal, instruments and effects as the manual UI.
    // Never expose this entry point to a client message.
    public bool TryGetAutodocStep(EntityUid machine, EntityUid body, EntityUid part,
        EntProtoId root, out EntProtoId surgeryId, out EntProtoId stepId, out float duration,
        out bool blocked, bool useTools = false)
    {
        surgeryId = default;
        stepId = default;
        duration = 0;
        blocked = false;
        if (!_net.IsServer || !HasComp<DeepLagoonAutodocComponent>(machine)
            || !TryComp<SurgeryTargetComponent>(body, out var target) || !target.CanOperate
            || !TryComp<BodyPartComponent>(part, out var bp) || bp.Body != body
            || GetSingleton(root) is not { } rootEntity || !TryComp<SurgeryComponent>(rootEntity, out var rootSurgery))
            return false;

        var rootCheck = new SurgeryValidEvent(body, part);
        RaiseLocalEvent(rootEntity, ref rootCheck);
        if (rootCheck.Cancelled || GetNextStep(body, part, rootEntity) is not { } next)
            return false;

        if (MetaData(next.Surgery.Owner).EntityPrototype?.ID is not { } actual)
        {
            blocked = true;
            return false;
        }

        surgeryId = actual;
        stepId = next.Surgery.Comp.Steps[next.Step];
        if (!IsSurgeryValid(body, part, surgeryId, stepId, machine,
                out var surgery, out _, out var step)
            || !PreviousStepsComplete(body, part, surgery, stepId)
            || !CanPerformStep(machine, body, part, step, false, out _, out _, out var tools))
        {
            blocked = true;
            return false;
        }

        var speed = 1f;
        if (tools != null)
        {
            var used = new SurgeryToolUsedEvent(machine, body);
            foreach (var (tool, toolSpeed) in tools)
            {
                if (useTools)
                {
                    RaiseLocalEvent(tool, ref used);
                    if (used.Cancelled)
                    {
                        blocked = true;
                        return false;
                    }
                }
                speed *= toolSpeed;
            }
        }
        duration = Math.Clamp(GetSurgeryDuration(step, machine, body, speed), 0.25f, 60f)
            * SurgeryDurationMultiplier(rootSurgery);
        return true;
    }

    public bool CompleteAutodocStep(EntityUid machine, EntityUid body, EntityUid part,
        EntProtoId root, EntProtoId surgeryId, EntProtoId stepId, out bool complete, EntityUid? operatorUid = null)
    {
        complete = false;
        // Re-evaluate the root as well as the actual prerequisite/step. A lost R&D connection,
        // new clothing, or a different body part must never allow an outdated action to execute.
        if (!TryGetAutodocStep(machine, body, part, root, out var actualSurgery, out var actualStep,
                out _, out _) || actualSurgery != surgeryId || actualStep != stepId
            || !IsSurgeryValid(body, part, surgeryId, stepId, machine, out var surgery, out _, out var step))
            return false;

        var ev = new SurgeryStepEvent(machine, body, part, GetTools(machine), surgery);
        ApplySurgeryStep(step, ref ev, operatorUid);
        RefreshUI(body);

        // A tissue operation closes its incision as its final step. Re-running GetNextStep
        // afterwards would reopen the incision, so remember completion of the final step.
        complete = root == surgeryId && surgery.Comp.Steps.Count > 0
            && surgery.Comp.Steps[^1] == stepId && IsStepComplete(body, part, stepId, surgery);
        return true;
    }

    public bool CanAutodocAccessIncision(EntityUid machine, EntityUid body, EntityUid part)
    {
        return _net.IsServer && HasComp<DeepLagoonAutodocComponent>(machine)
            && TryComp<BodyPartComponent>(part, out var bp) && bp.Body == body
            && GetSingleton("SurgeryStepOpenIncisionScalpel") is { } step
            && CanPerformStep(machine, body, part, step, false);
    }

    public bool IsAutodocIncisionPrepared(EntityUid body, EntityUid part, EntProtoId preparation)
    {
        return GetSingleton(preparation) is { } surgery
            && GetNextStep(body, part, surgery) == null;
    }
}
