namespace Content.Server._DeepLagoon.Medical;

[RegisterComponent]
public sealed partial class DeepLagoonInternalBleedingComponent : Component
{
    // Only affected parts are tracked. No global updates or persistent entity dictionaries.
    public readonly List<EntityUid> Parts = new();
    public float PendingBloodLoss;
    public bool ActiveChestBleed;
    public TimeSpan ChestBleedElapsed;
}
