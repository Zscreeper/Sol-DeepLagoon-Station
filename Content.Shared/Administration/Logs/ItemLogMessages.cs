using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration.Logs;

public enum ItemLogView : byte { Items, Holders, History, Inventory }

// No map frame, account IDs, raw trace payloads or communications cross this boundary.
[Serializable, NetSerializable]
public sealed class ItemLogRequest : EuiMessageBase
{
    public ItemLogView View;
    public int Round, Entity, Revision, Offset;
    public long From, At;
    public string Search = "", Player = "", Ship = "", Container = "";
}

[Serializable, NetSerializable]
public sealed record ItemLogRow(int Entity, long At, string Text, int Related = 0);

[Serializable, NetSerializable]
public sealed class ItemLogResult : EuiMessageBase
{
    public int Revision;
    public long At;
    public bool More, Partial;
    public string Status = "";
    public ItemLogRow[] Rows = [];
}
