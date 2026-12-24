namespace Content.Client._DeepLagoon.DigitalCamera;

/// <summary>
/// A 640x360 bitmap is a large allocation. Recycle a published buffer only
/// after the trusted recorder has read its entire XHR into an ArrayBuffer.
/// An evicted buffer still being read by CEF must never be overwritten.
/// </summary>
public sealed class CameraFrameBuffers
{
    private const int Capacity = 8;
    private readonly Dictionary<int, (byte[] Bytes, bool Sent)> _frames = new();
    private readonly Queue<int> _order = new();
    private readonly Stack<byte[]> _free = new();

    public byte[] Rent(int length)
    {
        lock (_frames)
        {
            if (_free.Count > 0 && _free.Peek().Length == length)
                return _free.Pop();
        }
        return new byte[length];
    }

    public void Publish(int id, byte[] bytes)
    {
        lock (_frames)
        {
            if (_order.Count == Capacity &&
                _frames.Remove(_order.Dequeue(), out var old) && !old.Sent && _free.Count < Capacity)
                _free.Push(old.Bytes);

            _frames.Add(id, (bytes, false));
            _order.Enqueue(id);
        }
    }

    public byte[]? Read(int id, int completed)
    {
        lock (_frames)
        {
            if (!_frames.TryGetValue(id, out var frame) || frame.Sent)
                return null;

            if (completed > 0 && _frames.TryGetValue(completed, out var previous) && previous.Sent)
            {
                _frames.Remove(completed);
                if (_free.Count < Capacity)
                    _free.Push(previous.Bytes);
            }
            _frames[id] = (frame.Bytes, true);
            return frame.Bytes;
        }
    }

    public void Clear()
    {
        lock (_frames)
        {
            _frames.Clear();
            _order.Clear();
            _free.Clear();
        }
    }
}
