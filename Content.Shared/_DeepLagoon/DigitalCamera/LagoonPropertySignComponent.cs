using Robust.Shared.GameStates;

namespace Content.Shared._DeepLagoon.DigitalCamera;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LagoonPropertySignComponent : Component
{
    [DataField, AutoNetworkedField] public string Text = "";
    [DataField, AutoNetworkedField] public Color Color = Robust.Shared.Maths.Color.White;
    [DataField, AutoNetworkedField] public bool Crest;
}
