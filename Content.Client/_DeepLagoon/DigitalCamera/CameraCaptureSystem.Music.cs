using System.Threading.Tasks;
using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Audio.Jukebox;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class CameraCaptureSystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    // Separate from the bounded cache of speech and short effects. Only one
    // compressed track is handed off to CEF, never a full track of PCM.
    private const int MusicFileLimit = 8 * 1024 * 1024;
    private (int Id, byte[] Bytes)? _musicBuffer;
    private bool _readingMusic;
    private int _musicGeneration;
    private string? _loadedAsset;
    private int _loadedMusicId;
    private CameraMusicEvent? _pendingSong;

    private void OnMusic(CameraMusicEvent ev)
    {
        if (!_video || _finishing || _notify == null || ev.Camera != _mediaSource ||
            !float.IsFinite(ev.Gain) || !float.IsFinite(ev.PositionSeconds) || ev.PositionSeconds < 0)
            return;

        _pendingSong = null;
        if (ev.Asset == null || ev.Gain <= 0)
        {
            PublishMusic(ev, 0);
            return;
        }

        if (ev.Asset == _loadedAsset)
        {
            PublishMusic(ev, _loadedMusicId);
            return;
        }

        // Silence the previous source immediately, even if the new one cannot load.
        PublishMusic(ev, 0);
        _pendingSong = ev;
    }

    private void PumpMusic()
    {
        if (_readingMusic || _pendingSong?.Asset is not { } path)
            return;

        // Resolve only files named by the local jukebox catalogue. Do not expose
        // a generic resource read command to the document or read on the game thread.
        foreach (var track in _prototypes.EnumeratePrototypes<JukeboxPrototype>())
        {
            if (track.Path.Path.ToString() != path)
                continue;

            LoadMusic(path, _musicGeneration);
            return;
        }

        _pendingSong = null;
    }

    private async void LoadMusic(string path, int generation)
    {
        _readingMusic = true;
        var resources = _resources;
        var bytes = await Task.Run(() => ReadTrack(resources, path));
        if (generation != _musicGeneration)
            return;

        _readingMusic = false;
        if (_finishing || _pendingSong is not { } song || song.Asset != path)
            return;

        _pendingSong = null;
        if (bytes == null)
            return;

        _loadedAsset = path;
        _loadedMusicId = ++_nextSound;
        lock (_media)
            _musicBuffer = (_loadedMusicId, bytes);
        PublishMusic(song, _loadedMusicId);
    }

    private void PublishMusic(CameraMusicEvent ev, int id)
    {
        // The first event can precede the client's capture tick by a few ticks.
        var delta = unchecked((int) (ev.Tick.Value - _origin));
        if (delta < -_rate || !_tubeCapturing && delta >= _rate * 60)
            return;

        var offset = ev.PositionSeconds + Math.Max(0, -delta) / (float) _rate;
        _notify?.Invoke(new TguiData().String("type", "music").Number("id", id)
            .Number("ms", (long) Math.Max(delta, 0) * 1000 / _rate).Number("position", offset)
            .Number("gain", Math.Clamp(ev.Gain, 0f, 1f)).ToString());
    }

    private static byte[]? ReadTrack(IResourceManager resources, string path)
    {
        try
        {
            using var stream = resources.ContentFileRead(new ResPath(path));
            if (stream.Length is <= 0 or > MusicFileLimit)
                return null;

            var data = new byte[(int) stream.Length];
            for (var offset = 0; offset < data.Length;)
            {
                var read = stream.Read(data, offset, data.Length - offset);
                if (read == 0)
                    return null;
                offset += read;
            }

            return data;
        }
        catch (Exception)
        {
            // A missing local asset must not abort the video or its other sounds.
            return null;
        }
    }

    private void StopMusic()
    {
        _pendingSong = null;
        _loadedAsset = null;
        _readingMusic = false;
        _musicGeneration++;
        lock (_media)
            _musicBuffer = null;
    }
}
