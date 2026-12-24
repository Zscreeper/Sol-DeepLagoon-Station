namespace Content.Shared._DeepLagoon.Medical;

// Server-only state: the existing movement and pain components replicate their results.
[RegisterComponent]
public sealed partial class DeepLagoonAnalgesiaComponent : Component
{
    public float PainRelief;
    public float FractureRelief;
    public float BleedingRelief;
}
