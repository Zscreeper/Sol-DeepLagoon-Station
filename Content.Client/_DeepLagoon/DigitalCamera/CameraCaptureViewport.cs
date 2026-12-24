using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using Robust.Shared.Asynchronous;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Log;
using Robust.Shared.Maths;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._DeepLagoon.DigitalCamera;

internal sealed class CameraCaptureViewport : IDisposable
{
    public const int Width = 640;
    public const int Height = 360;
    public const int FramesPerSecond = 15;

    private const float BaseScale = 1.125f;
    private const int MaxPendingReads = 2;
    private const int BmpHeaderBytes = 14 + 40;
    private const int BmpRowBytes = (Width * 3 + 3) & ~3;

    private readonly IClydeViewport _viewport;
    private readonly ITaskManager _tasks;
    private readonly Robust.Shared.Graphics.Eye _eye = new() { DrawFov = true };
    private int _pending;
    private int _submitted = -1;
    private int _delivered = -1;
    private bool _disposed;

    public CameraCaptureViewport(IClyde clyde, ITaskManager tasks)
    {
        _tasks = tasks;
        _viewport = clyde.CreateViewport(new Vector2i(Width, Height), "Digital camera");
        _viewport.AutomaticRender = false;
        _viewport.Eye = _eye;
    }

    internal Texture Texture => _viewport.RenderTarget.Texture;

    public Vector2 Project(Vector2 point) => _viewport.WorldToLocal(point);

    internal void Render(MapCoordinates pose, Vector2 offset, float zoom, Angle rotation)
    {
        if (_disposed)
            return;

        _eye.Position = pose;
        _eye.Offset = offset;
        _eye.Scale = new Vector2(BaseScale * zoom);
        _eye.Rotation = rotation;
        _viewport.Render();
    }

    // Keep GPU transfers and pending encodes under the same bound. Tripods
    // should not render a second world when the previous pair is still busy.
    internal bool CanRead(int slot) => !_disposed && _pending < MaxPendingReads && slot > _submitted;

    internal bool TryRead(int slot, Action<int, byte[]> accept, Func<int, byte[]> rent, Action failed)
    {
        if (!CanRead(slot))
            return false;

        _submitted = slot;
        _pending++;
        _viewport.RenderTarget.CopyPixelsToMemory<Rgba32>(image =>
        {
            if (_disposed || slot <= _delivered)
            {
                image.Dispose();
                ReleaseRead();
                return;
            }

            // Clyde hands ownership of an independent Image to this callback.
            // Keep the viewport, ordering and WebView calls on the game thread.
            var tasks = _tasks;
            _ = Task.Run(() =>
            {
                byte[] frame;
                try
                {
                    using (image)
                        frame = EncodeFrame(image, rent);
                }
                catch (Exception ex)
                {
                    tasks.RunOnMainThread(() =>
                    {
                        ReleaseRead();
                        if (_disposed || slot <= _delivered)
                            return;
                        Logger.GetSawmill("camera").Error($"Failed to prepare camera frame: {ex.Message}");
                        failed();
                    });
                    return;
                }

                tasks.RunOnMainThread(() =>
                {
                    ReleaseRead();
                    if (_disposed || slot <= _delivered)
                        return;
                    _delivered = slot;
                    accept(slot, frame);
                });
            });
        });
        return true;
    }

    private void ReleaseRead()
    {
        _pending--;
        if (_disposed && _pending == 0)
            _viewport.Dispose();
    }

    internal static byte[] EncodeFrame(Image<Rgba32> image, Func<int, byte[]> rent)
    {
        // Clyde supplies a fresh image at the viewport size. ImageSharp encodes it as
        // an uncompressed 24-bit BMP with a 40-byte info header and four-byte row alignment.
        var frame = rent(BmpHeaderBytes + BmpRowBytes * Height);
        using var buffer = new MemoryStream(frame, writable: true);
        image.SaveAsBmp(buffer);
        return frame;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_pending == 0)
            _viewport.Dispose();
    }
}
