using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.PersonalStorage;

[Serializable, NetSerializable]
public enum PersonalStorageUiKey : byte { Key }

[Serializable, NetSerializable]
public sealed class PersonalStorageAction(string action, Guid request = default, Guid item = default, int page = 0,
    string search = "", Guid[]? items = null, string filter = "all") : BoundUserInterfaceMessage
{
    public readonly string Action = action;
    public readonly Guid Request = request;
    public readonly Guid Item = item;
    public readonly int Page = page;
    public readonly string Search = search;
    public readonly string Filter = filter;
    public readonly Guid[] Items = items ?? [];
}

/// <summary>Private paged metadata only. Entity YAML is never placed in a UI/network component state.</summary>
[Serializable, NetSerializable]
public sealed class PersonalStorageUpdate : BoundUserInterfaceMessage
{
    public int Capacity = 100, Count, Page, Matches, Pages = 1;
    public bool MagnetAvailable, MagnetEnabled;
    public bool Busy, Available;
    public Guid ExpandToken;
    public string Message = "";
    public List<PersonalStorageItemView> Items = [];
}

[Serializable, NetSerializable]
public sealed record PersonalStorageItemView(Guid Id, string Prototype, string Name, int Quantity, bool Busy,
    PersonalStorageContentView[]? Contents = null);

[Serializable, NetSerializable]
public sealed record PersonalStorageContentView(string Prototype, string Name, int Quantity);
