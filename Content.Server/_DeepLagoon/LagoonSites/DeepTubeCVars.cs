using System.IO;
using Robust.Shared.Configuration;

namespace Content.Server._DeepLagoon.LagoonSites;

[CVarDefs]
public sealed class DeepTubeCVars
{
    // Private per-server directories. Production can point the two roots at separate disks.
    public static readonly CVarDef<string> Archive = CVarDef.Create("deeptube.archive", "", CVar.SERVERONLY);
    public static readonly CVarDef<string> Cache = CVarDef.Create("deeptube.cache", "", CVar.SERVERONLY);
    public static readonly CVarDef<int> ArchiveGB = CVarDef.Create("deeptube.archive_gb", 160, CVar.SERVERONLY);
    public static readonly CVarDef<int> CacheGB = CVarDef.Create("deeptube.cache_gb", 35, CVar.SERVERONLY);
    public static readonly CVarDef<int> ReserveGB = CVarDef.Create("deeptube.reserve_gb", 5, CVar.SERVERONLY);
    public static readonly CVarDef<int> MediaMbps = CVarDef.Create("deeptube.egress_mbps", 80, CVar.SERVERONLY);

    internal static TubeOptions Options(IConfigurationManager cfg, string root)
    {
        string Location(CVarDef<string> variable, string name) =>
            Path.GetFullPath(cfg.GetCVar(variable).Trim() is { Length: > 0 } path
                ? path : Path.Combine("deeptube", name), Path.GetFullPath(root));
        long Capacity(CVarDef<int> variable) => Math.Max(0, cfg.GetCVar(variable)) * 1_000_000_000L;
        var archive = Location(Archive, "archive");
        var cache = Location(Cache, "cache");
        if (string.Equals(Path.TrimEndingDirectorySeparator(archive), Path.TrimEndingDirectorySeparator(cache),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("DeepTube cache must be separate from the archive.");
        return new TubeOptions(archive, cache, Capacity(ArchiveGB), Capacity(CacheGB),
            Capacity(ReserveGB), Capacity(ReserveGB));
    }
}
