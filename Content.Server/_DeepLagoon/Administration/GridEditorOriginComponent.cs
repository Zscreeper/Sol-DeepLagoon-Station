using Robust.Shared.Network;
using Robust.Shared.ViewVariables;

namespace Content.Server._DeepLagoon.Administration;

/// <summary>Server-owned origin of a new entity installed through Grid Editor.</summary>
[RegisterComponent]
public sealed partial class GridEditorOriginComponent : Component
{
    internal const string SerializationName = "GridEditorOrigin";

    [DataField, ViewVariables]
    public NetUserId Editor { get; internal set; }

    [DataField, ViewVariables]
    public string EditorName { get; internal set; } = "";

    [DataField, ViewVariables]
    public DateTime InstalledAt { get; internal set; }

    [DataField, ViewVariables]
    public Guid EditId { get; internal set; }
}
