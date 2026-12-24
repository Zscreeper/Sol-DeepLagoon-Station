using Robust.Shared.GameStates;

namespace Content.Server._DeepLagoon.ShipShields.Components;

[RegisterComponent]
public sealed partial class ShipShieldGridPowerComponent : Component
{
    [DataField]
    public float MaxBonus = 0.5f;

    [DataField]
    public float ReferenceSurplus = 100_000f;

    [DataField]
    public float Smoothing = 0.35f;

    [ViewVariables]
    public float Surplus;

    [ViewVariables]
    public float Bonus;

    [ViewVariables]
    public float Accumulator;
}
