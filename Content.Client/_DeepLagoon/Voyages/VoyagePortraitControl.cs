using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.Voyages;

/// <summary>Only visible controls pin textures. Scrolling, hiding and removing a control release its lease.</summary>
public sealed class VoyagePortraitControl : TextureRect
{
    private readonly VoyagePortraitCacheSystem _cache = IoCManager.Resolve<IEntityManager>().System<VoyagePortraitCacheSystem>();
    private VoyagePortraitCacheSystem.Lease? _lease;
    private string _recipe = "", _emotion = "calm";
    public string Recipe { get => _recipe; set => SetPortrait(value, _emotion); }
    public string Emotion => _emotion;

    public void SetPortrait(string recipe, string emotion = "calm")
    {
        if (_recipe == recipe && _emotion == emotion) return;
        Release(); _recipe = recipe; _emotion = emotion;
    }
    private void Release() { Texture = null; _lease?.Dispose(); _lease = null; }
    protected override void EnteredTree() { base.EnteredTree(); _cache.Clearing += Release; }
    protected override void ExitedTree() { _cache.Clearing -= Release; Release(); base.ExitedTree(); }
    protected override void VisibilityChanged(bool newVisible) { if (!newVisible) Release(); base.VisibilityChanged(newVisible); }
    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!VisibleInTree || Width <= 0 || Height <= 0) { Release(); return; }
        for (var ancestor = Parent; ancestor != null; ancestor = ancestor.Parent)
            if (ancestor.RectClipContent && !GlobalRect.Intersects(ancestor.GlobalRect)) { Release(); return; }
        if (_lease != null) return;
        if (!_cache.TryAcquire(_recipe, _emotion, out _lease)) return;
        Texture = _lease!.Texture;
    }
    protected override void Dispose(bool disposing) { if (disposing) { _cache.Clearing -= Release; Release(); } base.Dispose(disposing); }
}
