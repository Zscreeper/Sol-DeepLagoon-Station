using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.Medical;

[RegisterComponent, NetworkedComponent]
public sealed partial class DeepLagoonAutodocComponent : Component
{
    public const string SurgicalAccessSlot = "surgical_access";
}

[Serializable, NetSerializable]
public sealed partial class DeepLagoonAutodocStepEvent : SimpleDoAfterEvent;
