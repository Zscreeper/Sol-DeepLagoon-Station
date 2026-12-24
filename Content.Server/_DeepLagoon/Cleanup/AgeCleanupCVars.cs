using Robust.Shared.Configuration;

namespace Content.Server._DeepLagoon.Cleanup;

[CVarDefs]
public sealed class AgeCleanupCVars
{
    public static readonly CVarDef<bool> DroneSalvageEnabled = CVarDef.Create("cleanup.drone_salvage_enabled", true, CVar.SERVERONLY);
    public static readonly CVarDef<float> DroneEjectedSeconds = CVarDef.Create("cleanup.drone_ejected_seconds", 600f, CVar.SERVERONLY);
    public static readonly CVarDef<float> DroneActivitySeconds = CVarDef.Create("cleanup.drone_activity_seconds", 300f, CVar.SERVERONLY);
    public static readonly CVarDef<float> DroneLifetimeSeconds = CVarDef.Create("cleanup.drone_lifetime_seconds", 900f, CVar.SERVERONLY);
    public static readonly CVarDef<float> OpenedMailSeconds = CVarDef.Create("cleanup.opened_mail_seconds", 300f, CVar.SERVERONLY);
}
