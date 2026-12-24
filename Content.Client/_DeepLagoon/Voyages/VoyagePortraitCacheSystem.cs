using System.Diagnostics;
using System.Linq;
using Content.Shared.GameTicking;
using Content.Shared._DeepLagoon.Voyages;
using Robust.Client;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Graphics;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._DeepLagoon.Voyages;

[CVarDefs]
public sealed class VoyagePortraitCVars
{
    public static readonly CVarDef<int> Count = CVarDef.Create("voyages.portrait_cache_count", 256, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<int> TextureMiB = CVarDef.Create("voyages.portrait_cache_mib", 16, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<int> PartsMiB = CVarDef.Create("voyages.portrait_parts_mib", 16, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<float> BudgetMs = CVarDef.Create("voyages.portrait_build_budget_ms", 2f, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<int> LayersPerFrame = CVarDef.Create("voyages.portrait_layers_per_frame", 2, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<int> QueueLimit = CVarDef.Create("voyages.portrait_queue_limit", 256, CVar.CLIENTONLY | CVar.ARCHIVE);
}

/// <summary>Client-only round cache. PNGs bypass ResourceCache so evicted source pixels really become disposable.</summary>
public sealed class VoyagePortraitCacheSystem : EntitySystem
{
    public const int Size = 128;
    public const int PixelBytes = Size * Size * 4;
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IBaseClient _client = default!;
    private VoyagePortraitCatalog? _catalog;
    public VoyagePortraitCatalog Catalog => _catalog ??= VoyagePortraitCatalog.Load(_resources);
    private readonly Dictionary<string, Entry> _ready = new();
    private readonly Dictionary<string, Part> _parts = new();
    private readonly Dictionary<string, Job> _pending = new();
    private readonly Queue<Job> _queue = new();
    private readonly HashSet<string> _failedParts = new();
    private Job? _working;
    private long _clock, _frame;
    public int Generation { get; private set; }
    public int ReadyCount => _ready.Count;
    public int PartCount => _parts.Count;
    public int PendingCount => _pending.Count;
    public int TextureBytes => _ready.Count * PixelBytes;
    public int PartBytes => _parts.Count * PixelBytes;
    public int BuildCount { get; private set; }
    public event Action? Clearing;
    private int ReadyLimit => Math.Min(Math.Clamp(_config.GetCVar(VoyagePortraitCVars.Count), 1, 4096),
        Math.Clamp(_config.GetCVar(VoyagePortraitCVars.TextureMiB), 1, 256) * 1024 * 1024 / PixelBytes);
    private int PartLimit => Math.Clamp(_config.GetCVar(VoyagePortraitCVars.PartsMiB), 1, 256) * 1024 * 1024 / PixelBytes;

    internal sealed class Entry(string key, OwnedTexture texture, int generation)
    {
        public readonly string Key = key;
        public readonly OwnedTexture Texture = texture;
        public readonly int Generation = generation;
        public int Pins;
        public long LastUse;
    }
    private sealed class Part(Image<Rgba32> image) { public readonly Image<Rgba32> Image = image; public long LastUse; }
    private sealed class Job(string key, string[] paths, long frame)
    {
        public readonly string Key = key;
        public readonly string[] Paths = paths;
        public long Requested = frame;
        public int Layer;
        public Image<Rgba32>? Image;
    }
    public sealed class Lease : IDisposable
    {
        private readonly Entry _entry;
        private readonly VoyagePortraitCacheSystem _owner;
        private bool _disposed;
        public Texture Texture => _entry.Texture;
        public int Generation => _entry.Generation;
        internal Lease(Entry entry, VoyagePortraitCacheSystem owner) { _entry = entry; _owner = owner; entry.Pins++; }
        public void Dispose() { if (_disposed) return; _disposed = true; _entry.Pins--; _entry.LastUse = ++_owner._clock; }
    }

    public override void Initialize()
    {
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(_ => Clear(true));
        _client.RunLevelChanged += OnRunLevel;
        _config.OnValueChanged(VoyagePortraitCVars.Count, OnLimits);
        _config.OnValueChanged(VoyagePortraitCVars.TextureMiB, OnLimits);
        _config.OnValueChanged(VoyagePortraitCVars.PartsMiB, OnLimits);
    }
    private void OnLimits(int _) => Clear();
    private void OnRunLevel(object? sender, RunLevelChangedEventArgs args) { if (args.NewLevel == ClientRunLevel.Initialize) Clear(true); }

    public bool TryAcquire(string recipe, string emotion, out Lease? lease)
    {
        lease = null;
        if (recipe.Length > 2048 || Catalog.Groups.Length == 0) return false;
        var key = VoyageCustomers.WithEmotion(Catalog.Normalize(recipe), emotion);
        if (_ready.TryGetValue(key, out var entry))
        {
            entry.LastUse = ++_clock;
            lease = new Lease(entry, this);
            return true;
        }
        if (_pending.TryGetValue(key, out var pending)) { pending.Requested = _frame; return false; }
        if (_pending.Count >= Math.Clamp(_config.GetCVar(VoyagePortraitCVars.QueueLimit), 1, 1024)) return false;
        var paths = Catalog.Resolve(key);
        if (paths.Length == 0 || paths.Any(path => _failedParts.Contains(path))) return false;
        var job = new Job(key, paths, _frame);
        _pending.Add(key, job); _queue.Enqueue(job);
        return false;
    }

    public override void FrameUpdate(float frameTime) => ProcessQueue();

    /// <summary>Bounded work on the rendering thread; never run from Draw or a synchronous window constructor.</summary>
    public void ProcessQueue()
    {
        _frame++;
        var timer = Stopwatch.StartNew();
        var layerLimit = Math.Clamp(_config.GetCVar(VoyagePortraitCVars.LayersPerFrame), 1, 8);
        var budget = Math.Clamp(_config.GetCVar(VoyagePortraitCVars.BudgetMs), .25f, 5f);
        var layers = 0;
        while (timer.Elapsed.TotalMilliseconds < budget)
        {
            if (_working == null)
            {
                if (!_queue.TryDequeue(out _working)) break;
            }
            var job = _working;
            if (_frame - job.Requested > 2) { Discard(job); continue; }
            job.Image ??= new Image<Rgba32>(Size, Size);
            if (job.Layer < job.Paths.Length)
            {
                if (layers >= layerLimit) break;
                var part = GetPart(job.Paths[job.Layer++]);
                if (part == null) { Discard(job); continue; }
                Blend(job.Image, part);
                layers++;
                continue;
            }
            if (_ready.Count >= ReadyLimit && !EvictTexture()) break;
            var texture = (OwnedTexture)Texture.LoadFromImage(job.Image, "voyage-portrait", new TextureLoadParameters
                { Srgb = true, SampleParameters = new TextureSampleParameters { Filter = true } });
            _ready.Add(job.Key, new Entry(job.Key, texture, Generation) { LastUse = ++_clock });
            BuildCount++;
            Discard(job);
        }
    }

    private void Discard(Job job)
    {
        job.Image?.Dispose();
        _pending.Remove(job.Key);
        _working = null;
    }
    private bool EvictTexture()
    {
        var candidate = _ready.Values.Where(entry => entry.Pins == 0).OrderBy(entry => entry.LastUse).FirstOrDefault();
        if (candidate == null) return false;
        _ready.Remove(candidate.Key); candidate.Texture.Dispose(); return true;
    }
    private Image<Rgba32>? GetPart(string path)
    {
        if (_parts.TryGetValue(path, out var cached)) { cached.LastUse = ++_clock; return cached.Image; }
        try
        {
            using var header = _resources.ContentFileRead(path);
            ValidatePngHeader(header);
            using var stream = _resources.ContentFileRead(path);
            var image = Image.Load<Rgba32>(stream);
            if (image.Width != Size || image.Height != Size) { image.Dispose(); throw new InvalidOperationException("Portrait layer dimensions changed during loading."); }
            while (_parts.Count >= PartLimit)
            {
                var old = _parts.OrderBy(pair => pair.Value.LastUse).First();
                _parts.Remove(old.Key); old.Value.Image.Dispose();
            }
            _parts.Add(path, new Part(image) { LastUse = ++_clock });
            return image;
        }
        catch (Exception e)
        {
            if (_failedParts.Add(path)) Log.Warning($"Portrait layer rejected: {path}: {e.Message}");
            return null;
        }
    }
    private static void ValidatePngHeader(System.IO.Stream stream)
    {
        // Inspect IHDR before allocating pixels. ImageSharp.ImageInfo is not part of the signed client's sandbox API.
        var header = new byte[24];
        for (var i = 0; i < header.Length; i++)
        {
            var value = stream.ReadByte();
            if (value < 0) throw new InvalidOperationException("Truncated portrait PNG.");
            header[i] = (byte)value;
        }
        byte[] signature = [137, 80, 78, 71, 13, 10, 26, 10];
        for (var i = 0; i < signature.Length; i++) if (header[i] != signature[i]) throw new InvalidOperationException("Portrait layer is not a PNG.");
        if (header[12] != 73 || header[13] != 72 || header[14] != 68 || header[15] != 82 ||
            header[16] != 0 || header[17] != 0 || header[18] != 0 || header[19] != Size ||
            header[20] != 0 || header[21] != 0 || header[22] != 0 || header[23] != Size)
            throw new InvalidOperationException("Portrait PNG layers must use the 128x128 template.");
    }
    private static void Blend(Image<Rgba32> destination, Image<Rgba32> source)
    {
        var dst = destination.GetPixelSpan(); var src = source.GetPixelSpan();
        for (var i = 0; i < dst.Length; i++)
        {
            var s = src[i]; if (s.A == 0) continue;
            var d = dst[i];
            var sa = s.A / 255f; var da = d.A / 255f * (1 - sa); var alpha = sa + da;
            dst[i] = new Rgba32((byte)Math.Clamp(MathF.Round((s.R * sa + d.R * da) / alpha), 0, 255),
                (byte)Math.Clamp(MathF.Round((s.G * sa + d.G * da) / alpha), 0, 255),
                (byte)Math.Clamp(MathF.Round((s.B * sa + d.B * da) / alpha), 0, 255), (byte)MathF.Round(alpha * 255));
        }
    }
    public void Clear(bool reloadCatalog = false)
    {
        Generation++;
        Clearing?.Invoke();
        foreach (var entry in _ready.Values) entry.Texture.Dispose();
        foreach (var part in _parts.Values) part.Image.Dispose();
        _working?.Image?.Dispose();
        _ready.Clear(); _parts.Clear(); _pending.Clear(); _queue.Clear(); _failedParts.Clear();
        _working = null; BuildCount = 0;
        if (reloadCatalog) _catalog = null;
    }
    public override void Shutdown()
    {
        _client.RunLevelChanged -= OnRunLevel;
        _config.UnsubValueChanged(VoyagePortraitCVars.Count, OnLimits);
        _config.UnsubValueChanged(VoyagePortraitCVars.TextureMiB, OnLimits);
        _config.UnsubValueChanged(VoyagePortraitCVars.PartsMiB, OnLimits);
        Clear(true); base.Shutdown();
    }
}
