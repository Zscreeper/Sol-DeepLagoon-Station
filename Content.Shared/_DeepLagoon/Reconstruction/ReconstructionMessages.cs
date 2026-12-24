using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.Reconstruction;

public enum TraceAction : byte { Seek, Follow, Search, History, Take, Pass, Preview, Share, Revoke, Return, Play, Pause, More, Chain, Area }

[Serializable, NetSerializable]
public sealed class TraceRequest(TraceAction action) : EuiMessageBase
{
    public TraceAction Action = action;
    public int Round, Map, Selected, Radius = 22, Hours = 24, Seconds = 30;
    public long At, Link;
    public float X, Y;
    public string Query = "";
}

[Serializable, NetSerializable]
public sealed record TraceMarker(int Id, TraceShape Shape, float X, float Y, float Angle, string Name, int Count, int Parent);

[Serializable, NetSerializable]
public sealed record TraceRow(long Time, uint Tick, TraceKind Kind, int Actor, int Subject, int Target, int Source,
    int Map, float X, float Y, float EndX, float EndY, string Text, long Link, long Related);

[Serializable, NetSerializable]
public sealed class TraceFrame : EuiStateBase
{
    public int Round, Map, Selected, Radius;
    public long Start, End, At;
    public float X, Y;
    public bool CanDrive, Playing, Preview, Truncated;
    public string Leader = "", Status = "", Notice = "", ShareUrl = "", Viewers = "", Selection = "";
    // The review worker packs the heavy part once, independently of the spectator count.
    // A metadata-only update reuses the previous payload on the same EUI.
    public byte[] Payload = [];
    [NonSerialized] public TraceMarker[] Markers = [];
    [NonSerialized] public TraceRow[] Events = [];
    [NonSerialized] public string[] Inventory = [];
    [NonSerialized] public int[] InventoryIds = [];
    public TraceFrame Copy() => (TraceFrame)MemberwiseClone();
}
