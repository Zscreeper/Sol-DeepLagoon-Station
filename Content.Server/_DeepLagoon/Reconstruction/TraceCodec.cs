using System.IO;
using System.IO.Compression;
using System.Text;
using Content.Shared._DeepLagoon.Reconstruction;

namespace Content.Server._DeepLagoon.Reconstruction;

// Immutable values only. IDs are local to the round. No ECS handles cross the thread boundary.
public readonly record struct TraceFact(long Time, uint Tick, TraceKind Kind, int Actor = 0, int Subject = 0,
    int Target = 0, int Source = 0, int Map = 0, float X = 0, float Y = 0, float EndX = 0, float EndY = 0,
    int Count = 0, float Value = 0, long Link = 0, long Related = 0, string? Detail = null, Guid User = default)
{
    // Consumed by the writer's name index only. Snapshots and public frames do not need prototypes.
    public string? Prototype { get; init; }

    // Spawn/position payloads store grid ids and door states in these columns.
    public int TargetEntity => Kind is TraceKind.Spawn or TraceKind.Relocate or TraceKind.Grid or TraceKind.Move ? 0 : Target;
    public int SourceEntity => Kind is TraceKind.Spawn or TraceKind.Grid ? 0 : Source;
    public bool WorldEvent => Map > 0 && !Geometry && Kind is not
        (TraceKind.Move or TraceKind.Relocate or TraceKind.Spawn or TraceKind.Grid);
    internal static int Region(float coordinate) => (int)MathF.Floor(coordinate / 32);
    public bool Path => Kind is TraceKind.Move;
    public bool Geometry => Kind is TraceKind.Floor or TraceKind.GridCell;
    public bool State => Kind is TraceKind.Spawn or TraceKind.End or TraceKind.Grid or TraceKind.Door or
        TraceKind.Move or TraceKind.Relocate or TraceKind.Attach or TraceKind.Detach or TraceKind.Insert or TraceKind.Remove
        or TraceKind.Stack or TraceKind.Ammo or TraceKind.Alias or TraceKind.Gap or TraceKind.Resume or TraceKind.Checkpoint || Geometry;
}

public static class TraceCodec
{
    // One independent frame per block. Optional fields use a presence mask. Time offsets are per block.
    public static byte[] Encode(IEnumerable<TraceFact> rows, long start)
    {
        using var buffer = new MemoryStream();
        using (var zip = new BrotliStream(buffer, CompressionLevel.Fastest, true))
        using (var w = new BinaryWriter(new BufferedStream(zip, 32768), Encoding.UTF8))
        {
            w.Write((byte)1);
            w.Write(start);
            Span<byte> id = stackalloc byte[16];
            foreach (var r in rows)
            {
                w.Write((byte)r.Kind);
                w.Write7BitEncodedInt64(r.Time - start);
                w.Write7BitEncodedInt((int)r.Tick);
                w.Write7BitEncodedInt(r.Subject);
                var bits = (r.Actor != 0 ? 1 : 0) | (r.Target != 0 ? 2 : 0) | (r.Source != 0 ? 4 : 0)
                    | (r.Map != 0 ? 8 : 0) | (r.X != 0 || r.Y != 0 ? 16 : 0) | (r.EndX != 0 || r.EndY != 0 ? 32 : 0)
                    | (r.Count != 0 ? 64 : 0) | (r.Value != 0 ? 128 : 0) | (r.Link != 0 ? 256 : 0)
                    | (r.Related != 0 ? 512 : 0) | (r.Detail != null ? 1024 : 0) | (r.User != default ? 2048 : 0);
                w.Write7BitEncodedInt(bits);
                if ((bits & 1) != 0) w.Write7BitEncodedInt(r.Actor);
                if ((bits & 2) != 0) w.Write7BitEncodedInt(r.Target);
                if ((bits & 4) != 0) w.Write7BitEncodedInt(r.Source);
                if ((bits & 8) != 0) w.Write7BitEncodedInt(r.Map);
                if ((bits & 16) != 0) { w.Write(r.X); w.Write(r.Y); }
                if ((bits & 32) != 0) { w.Write(r.EndX); w.Write(r.EndY); }
                if ((bits & 64) != 0) w.Write7BitEncodedInt(r.Count);
                if ((bits & 128) != 0) w.Write(r.Value);
                if ((bits & 256) != 0) w.Write7BitEncodedInt64(r.Link);
                if ((bits & 512) != 0) w.Write7BitEncodedInt64(r.Related);
                if (r.Detail != null) w.Write(r.Detail);
                if ((bits & 2048) != 0) { r.User.TryWriteBytes(id); w.Write(id); }
            }
            w.Write(byte.MaxValue);
        }
        return buffer.ToArray();
    }

    public static IEnumerable<TraceFact> Decode(byte[] data)
    {
        using var zip = new BrotliStream(new MemoryStream(data, false), CompressionMode.Decompress);
        using var r = new BinaryReader(new BufferedStream(zip, 32768), Encoding.UTF8);
        if (r.ReadByte() != 1) throw new InvalidDataException("Unsupported journal format");
        var start = r.ReadInt64();
        while (r.ReadByte() is var kind && kind != byte.MaxValue)
        {
            var time = start + r.Read7BitEncodedInt64();
            var tick = (uint)r.Read7BitEncodedInt();
            var subject = r.Read7BitEncodedInt();
            var b = r.Read7BitEncodedInt();
            var actor = (b & 1) != 0 ? r.Read7BitEncodedInt() : 0;
            var target = (b & 2) != 0 ? r.Read7BitEncodedInt() : 0;
            var source = (b & 4) != 0 ? r.Read7BitEncodedInt() : 0;
            var map = (b & 8) != 0 ? r.Read7BitEncodedInt() : 0;
            yield return new TraceFact(time, tick, (TraceKind)kind, actor, subject, target, source, map,
                (b & 16) != 0 ? r.ReadSingle() : 0, (b & 16) != 0 ? r.ReadSingle() : 0,
                (b & 32) != 0 ? r.ReadSingle() : 0, (b & 32) != 0 ? r.ReadSingle() : 0,
                (b & 64) != 0 ? r.Read7BitEncodedInt() : 0, (b & 128) != 0 ? r.ReadSingle() : 0,
                (b & 256) != 0 ? r.Read7BitEncodedInt64() : 0, (b & 512) != 0 ? r.Read7BitEncodedInt64() : 0,
                (b & 1024) != 0 ? r.ReadString() : null, (b & 2048) != 0 ? new Guid(r.ReadBytes(16)) : default);
        }
    }
}
