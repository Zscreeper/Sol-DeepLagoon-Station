using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Shitmed.Medical.Surgery.Conditions;

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonTraumaRepairConditionComponent : Component
{
    [DataField(required: true)] public ProtoId<TraumaTypePrototype> TraumaType;
    [DataField] public bool Mechanical;
    [DataField] public bool WholeBody;
}
