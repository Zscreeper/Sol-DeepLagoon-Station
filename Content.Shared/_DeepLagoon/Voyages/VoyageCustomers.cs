using Robust.Shared.Enums;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.Voyages;

[Serializable, NetSerializable]
public sealed record VoyageCustomerView(string Name, string Portrait, string Id = "");

public sealed record VoyageCustomerAppearance(string Species, Gender Gender, string Portrait);

/// <summary>Stable portrait selection shared by the live board and the presentation preview.</summary>
public static class VoyageCustomers
{
    public const string PartsRoot = "/_DeepLagoon/Voyages/PortraitParts/";

    public static VoyageCustomerAppearance Appearance(string orderId, VoyagePortraitCatalog catalog) => catalog.Appearance(orderId);

    public static uint StableHash(string value)
    {
        var hash = 2166136261u;
        foreach (var character in value) hash = unchecked((hash ^ character) * 16777619u);
        return hash;
    }

    public static string WithEmotion(string portrait, string emotion)
    {
        var index = portrait.IndexOf("|emotion=", StringComparison.Ordinal);
        return (index < 0 ? portrait : portrait[..index]) + "|emotion=" + emotion;
    }
}
