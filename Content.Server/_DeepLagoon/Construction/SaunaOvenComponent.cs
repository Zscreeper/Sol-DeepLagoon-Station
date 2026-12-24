using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._DeepLagoon.Construction;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class SaunaOvenComponent : Component
{
    // Both reserves are measured in two-second processing cycles.
    [DataField] public int Fuel;
    [DataField] public int Water;
    [DataField] public bool Lit;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextCycle;
}
