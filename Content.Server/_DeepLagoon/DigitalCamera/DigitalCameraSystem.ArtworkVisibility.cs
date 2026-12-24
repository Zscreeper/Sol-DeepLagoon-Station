using System.Linq;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private readonly ArtworkVisibility _artVisibility = new();
    private volatile int _artGeneration;
    private TimeSpan _nextArtworkLoad;
    private bool _loadingArtworkKeys;

    private bool IsRemovedArtwork(byte[] jpeg) => _artVisibility.Hidden(jpeg);
    internal bool PrintVisibilityReady => _artVisibility.Ready;
    internal bool VisiblePrintWork(Guid work, string hash) => !_artVisibility.Hidden(work, hash);

    private async void EnsureArtworkVisibility()
    {
        if (_artVisibility.Ready || _loadingArtworkKeys || _siteShutdown || _timing.RealTime < _nextArtworkLoad)
            return;
        _loadingArtworkKeys = true;
        try
        {
            // Merge instead of replacing: a moderator can issue a removal during the read.
            foreach (var (work, hash) in await _sitesDatabase.GetHiddenArtworkKeysAsync())
                _artVisibility.Hide(work, hash);
            _artVisibility.Ready = true;
        }
        catch (Exception ex)
        {
            _nextArtworkLoad = _timing.RealTime + TimeSpan.FromSeconds(30);
            Log.Warning($"Cannot load archived art restrictions ({ex.GetType().Name}), retrying.");
        }
        finally
        {
            _loadingArtworkKeys = false;
        }
    }

    internal void HideArchivedArtwork(Guid work, string hash)
    {
        _artVisibility.Hide(work, hash);
        _artGeneration++;
        EntityManager.System<Content.Server._DeepLagoon.Apartments.LagoonRoomMediaSystem>().RevokeFrameArtwork(work, hash);
        RefreshArtworkGalleries();
        // Invalidate already delivered artwork as well as future reads. No
        // changes to the surrounding post, gallery quota or moderator evidence.
        var key = $"{work:D}:{hash}";
        foreach (var (device, session) in _sessions.ToArray())
        {
            if (!HasComp<DigitalCameraComponent>(device) && _ui.IsUiOpen(device, UiKey, session.Actor))
                _ui.ServerSendUiMessage(device, UiKey, new LagoonArtworkHidden(key), session.Actor);
        }
    }
}
