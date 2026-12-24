using System.Linq;
using Robust.Shared.ContentPack;
using Robust.Shared.Enums;

namespace Content.Shared._DeepLagoon.Voyages;

/// <summary>A round snapshot of file names only. No generated portraits, decoded pixels or texture resources.</summary>
public sealed class VoyagePortraitCatalog
{
    public static readonly string[] LayerOrder = ["back-hair", "base", "clothing", "nose", "hair", "brows", "eyes", "mouth", "accessories"];
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    public string[] Groups { get; }
    public int FileCount => _files.Count;
    private static int Pick(string seed, string salt, int count)
    {
        // Avalanche the low bits: species/gender/palette must not correlate for power-of-two catalog sizes.
        unchecked
        {
            var hash = VoyageCustomers.StableHash(seed + "/" + salt);
            hash ^= hash >> 16; hash *= 0x7feb352d; hash ^= hash >> 15; hash *= 0x846ca68b; hash ^= hash >> 16;
            return (int)(hash % (uint)count);
        }
    }

    public static VoyagePortraitCatalog Load(IResourceManager resources) => new(resources.ContentFindFiles(VoyageCustomers.PartsRoot).Select(path => path.ToString()));

    public VoyagePortraitCatalog(IEnumerable<string> paths)
    {
        foreach (var path in paths.OrderBy(path => path, StringComparer.Ordinal).Take(8192))
        {
            if (!path.StartsWith(VoyageCustomers.PartsRoot, StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
            var relative = path[VoyageCustomers.PartsRoot.Length..^4];
            var parts = relative.Split('/');
            if (parts.Length is < 5 or > 6 || parts.Any(part => part.Length == 0 || part.Contains('=') || part.Contains('|') || part.Contains('.') || part.Contains('\\'))) continue;
            if (parts[1] is not ("male" or "female" or "epicene") || !LayerOrder.Contains(parts[3])) continue;
            if ((parts[3] is "eyes" or "brows" or "mouth") != (parts.Length == 6)) continue;
            _files.TryAdd(relative, path);
        }
        Groups = _files.Keys.Where(key => key.Split('/')[2] != "common" && key.Split('/')[3] == "base")
            .Select(key => string.Join('/', key.Split('/').Take(3))).Distinct().OrderBy(key => key, StringComparer.Ordinal).ToArray();
    }

    public string[] Variants(string group, string layer)
    {
        var parts = group.Split('/');
        if (parts.Length != 3) return [];
        var common = parts[0] + "/" + parts[1] + "/common/" + layer + "/";
        var prefix = group + "/" + layer + "/";
        return _files.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal) || key.StartsWith(common, StringComparison.Ordinal))
            .Select(key => key[(key.LastIndexOf('/') + 1)..]).Distinct().OrderBy(key => key, StringComparer.Ordinal).ToArray();
    }

    public VoyageCustomerAppearance Appearance(string seed)
    {
        if (Groups.Length == 0) throw new InvalidOperationException("No modular customer portrait bases were found.");
        var species = Groups.Select(group => group.Split('/')[0]).Distinct().OrderBy(value => value, StringComparer.Ordinal).ToArray();
        var race = species[Pick(seed, "species", species.Length)];
        var genders = Groups.Where(group => group.StartsWith(race + "/", StringComparison.Ordinal)).Select(group => group.Split('/')[1]).Distinct().OrderBy(value => value, StringComparer.Ordinal).ToArray();
        var gender = genders[Pick(seed, "gender", genders.Length)];
        var choices = Groups.Where(group => group.StartsWith(race + "/" + gender + "/", StringComparison.Ordinal)).ToArray();
        var group = choices[Pick(seed, "palette", choices.Length)];
        var portrait = group;
        foreach (var layer in LayerOrder)
        {
            var variants = Variants(group, layer);
            if (variants.Length > 0) portrait += "|" + layer + "=" + variants[Pick(seed, layer, variants.Length)];
        }
        return new(race, Enum.Parse<Gender>(gender, true), VoyageCustomers.WithEmotion(portrait, "calm"));
    }

    public string Normalize(string recipe) => Groups.Contains(recipe.Split('|')[0]) ? recipe : Appearance(recipe).Portrait;

    public string[] Resolve(string recipe)
    {
        if (recipe.Length > 2048) return [];
        var parts = recipe.Split('|');
        if (!Groups.Contains(parts[0])) return [];
        var groupParts = parts[0].Split('/');
        var common = groupParts[0] + "/" + groupParts[1] + "/common";
        var selections = new Dictionary<string, string>();
        foreach (var part in parts.Skip(1))
        {
            var pair = part.Split('=');
            if (pair.Length == 2) selections.TryAdd(pair[0], pair[1]);
        }
        var emotion = selections.GetValueOrDefault("emotion", "calm");
        var result = new List<string>();
        foreach (var layer in LayerOrder)
        {
            if (!selections.TryGetValue(layer, out var variant)) continue;
            var face = layer is "eyes" or "brows" or "mouth";
            var suffix = "/" + layer + "/" + (face ? emotion + "/" : "") + variant;
            if (_files.TryGetValue(parts[0] + suffix, out var path) || _files.TryGetValue(common + suffix, out path)) result.Add(path);
            else if (face)
            {
                suffix = "/" + layer + "/calm/" + variant;
                if (_files.TryGetValue(parts[0] + suffix, out path) || _files.TryGetValue(common + suffix, out path)) result.Add(path);
            }
        }
        return result.ToArray();
    }
}
