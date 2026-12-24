using System.IO;
using System.IO.Compression;
using Content.Shared._DeepLagoon.Reconstruction;

namespace Content.Server._DeepLagoon.Reconstruction;

public static class TracePacket
{
    // Off the simulation thread. See ReconstructionEui.Unpack for the client half.
    public static byte[] Pack(TraceFrame frame)
    {
        using var buffer = new MemoryStream();
        using (var stream = new DeflateStream(buffer, CompressionLevel.Fastest, true))
        using (var writer = new BinaryWriter(new BufferedStream(stream, 32768)))
        {
            writer.Write(frame.Markers.Length);
            foreach (var m in frame.Markers)
            {
                writer.Write(m.Id);
                writer.Write((byte)m.Shape);
                writer.Write(m.X);
                writer.Write(m.Y);
                writer.Write(m.Angle);
                writer.Write(m.Name);
                writer.Write(m.Count);
                writer.Write(m.Parent);
            }

            writer.Write(frame.Events.Length);
            foreach (var r in frame.Events)
            {
                writer.Write(r.Time);
                writer.Write(r.Tick);
                writer.Write((byte)r.Kind);
                writer.Write(r.Actor);
                writer.Write(r.Subject);
                writer.Write(r.Target);
                writer.Write(r.Source);
                writer.Write(r.Map);
                writer.Write(r.X);
                writer.Write(r.Y);
                writer.Write(r.EndX);
                writer.Write(r.EndY);
                writer.Write(r.Text);
                writer.Write(r.Link);
                writer.Write(r.Related);
            }

            writer.Write(frame.Inventory.Length);
            for (var i = 0; i < frame.Inventory.Length; i++)
            {
                writer.Write(frame.Inventory[i]);
                writer.Write(i < frame.InventoryIds.Length ? frame.InventoryIds[i] : 0);
            }
        }

        return buffer.ToArray();
    }
}
