using Robust.Shared.Configuration;

namespace Content.Server.Database;

[CVarDefs]
public sealed class SafetyDepositCVars
{
    // Per server database. Only the device payloads count, never the physical items.
    public static readonly CVarDef<int> DeviceStorageGiB =
        CVarDef.Create("safety_deposit.device_storage_gib", 25, CVar.SERVERONLY);
}
