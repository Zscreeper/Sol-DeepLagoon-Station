using Content.Client.UserInterface.Systems.Chat;
using Robust.Client.UserInterface;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class CameraCaptureSystem
{
    private ChatUIController? _cameraChat;
    private bool _finderLayerUpdateQueued;

    private bool ChatHasPriority => _cameraChat?.PriorityComposition != null;

    private bool TryClosePriorityChat() =>
        _cameraChat?.PriorityComposition?.ClosePriorityComposition() == true;

    private void RestorePriorityChatFocus() =>
        _cameraChat?.PriorityComposition?.FocusPriorityComposition();

    private void AttachFinder(CameraViewfinder finder)
    {
        _cameraChat = _ui.GetUIController<ChatUIController>();
        _cameraChat.CompositionPriorityChanged += QueueFinderLayerUpdate;
        _ui.PopupRoot.AddChild(finder);

        if (_cameraChat.PriorityComposition is not { } chat)
            _ui.ReleaseKeyboardFocus();
        else
        {
            chat.FocusPriorityComposition();
            QueueFinderLayerUpdate();
        }
    }

    private void DetachFinder()
    {
        if (_cameraChat == null)
            return;

        _cameraChat.CompositionPriorityChanged -= QueueFinderLayerUpdate;
        _cameraChat = null;
    }

    private void QueueFinderLayerUpdate()
    {
        if (_finderLayerUpdateQueued)
            return;

        _finderLayerUpdateQueued = true;
        // Aiming can start during the gallery's UI frame traversal.
        _ui.DeferAction(UpdateFinderLayer);
    }

    private void UpdateFinderLayer()
    {
        _finderLayerUpdateQueued = false;
        if (_cameraChat == null || _finder is not { } finder)
            return;

        var chat = _cameraChat.PriorityComposition;
        if (chat != null && _ui.ControlFocused == finder)
            _ui.ControlFocused = null;

        var composer = chat?.ComposerControl;
        composer?.SetPositionLast();
        // The composer is a floating window. The native input belongs to the game screen.
        // Keep both in their original trees, including the live WebView and its draft.
        var aboveFinder = composer ?? (chat != null ? _ui.StateRoot : null);
        PlaceFinder(finder, aboveFinder?.Parent ?? _ui.PopupRoot, aboveFinder);
    }

    internal static void PlaceFinder(Control finder, Control parent, Control? aboveFinder)
    {
        if (finder.Parent != parent)
        {
            finder.Orphan();
            parent.AddChild(finder);
        }

        if (aboveFinder == null)
            return;

        var aboveIndex = aboveFinder.GetPositionInParent();
        var finderIndex = finder.GetPositionInParent();
        finder.SetPositionInParent(finderIndex < aboveIndex ? aboveIndex - 1 : aboveIndex);
    }
}
