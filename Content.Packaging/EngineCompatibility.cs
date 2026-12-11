using System.Diagnostics;
using Robust.Packaging.Utility;

namespace Content.Packaging;

/// <summary>Recheck source before packaging, including --skip-build.</summary>
internal static class EngineCompatibility
{
    public const string MetadataPath = "release/engine-compatibility.json";

    /// <summary>
    /// Resolves the metadata file against the content root instead of the process working directory.
    /// The server can be started with bin/Content.Server as its working directory, where the
    /// relative path does not exist and asset packaging would otherwise fail.
    /// </summary>
    public static string ResolveMetadataPath(string contentDir)
    {
        return string.IsNullOrEmpty(contentDir) ? MetadataPath : Path.Combine(contentDir, MetadataPath);
    }

    public static Task Validate(bool writeMetadata = false)
    {
        var start = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "python" : "python3",
            ArgumentList = { "Tools/check_engine_compatibility.py" }
        };
        if (writeMetadata)
        {
            start.ArgumentList.Add("--metadata-output");
            start.ArgumentList.Add(MetadataPath);
        }
        return ProcessHelpers.RunCheck(start);
    }
}
