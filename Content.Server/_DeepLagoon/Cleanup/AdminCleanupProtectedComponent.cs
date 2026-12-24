namespace Content.Server._DeepLagoon.Cleanup;

/// <summary>Map-author opt-out from every administrative cleanup, inherited by children.</summary>
[RegisterComponent]
public sealed partial class AdminCleanupProtectedComponent : Component;

/// <summary>Inheritable protection for domestic animals and named station pets, including their bodies.</summary>
[RegisterComponent]
public sealed partial class AdminCleanupPetComponent : Component;
