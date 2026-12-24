using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Database;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private const int NoteRequestsPerSecond = 8;
    private static readonly TimeSpan NoteRateInterval = TimeSpan.FromSeconds(1);

    private sealed partial class UiSession
    {
        public TimeSpan NextNoteWindow;
        public int NoteRequests;
        public LagoonNoteReplyMessage? LastNoteReply;
    }

    private sealed record StoredNote(string Title, string Body);

    private readonly Dictionary<EntityUid, Dictionary<int, StoredNote>> _deviceNotes = new();
    private int _noteCount;
    private int _nextNoteId;

    private void InitializeNotes()
        => Subs.BuiEvents<DigitalCameraGalleryComponent>(UiKey, subs => subs.Event<LagoonNoteCommandMessage>(OnNoteCommand));

    private void ClearNotes(EntityUid device)
    {
        if (_deviceNotes.Remove(device, out var notes))
            _noteCount -= notes.Count;
    }

    private void ClearAllNotes()
    {
        _deviceNotes.Clear();
        _noteCount = 0;
        _nextNoteId = 0;
    }

    internal LagoonNoteInfo[] GetNotes(EntityUid device)
    {
        if (!_deviceNotes.TryGetValue(device, out var notes))
            return [];

        var catalog = new LagoonNoteInfo[notes.Count];
        var index = 0;
        foreach (var (id, note) in notes)
            catalog[index++] = new LagoonNoteInfo(id, note.Title);

        Array.Sort(catalog, static (a, b) => b.Id.CompareTo(a.Id));
        return catalog;
    }

    internal bool TryGetNote(EntityUid device, int id, out string title, out string body)
    {
        if (_deviceNotes.TryGetValue(device, out var notes) && notes.TryGetValue(id, out var note))
        {
            title = note.Title;
            body = note.Body;
            return true;
        }

        title = body = string.Empty;
        return false;
    }

    private void OnNoteCommand(Entity<DigitalCameraGalleryComponent> ent, ref LagoonNoteCommandMessage args)
    {
        var device = ent.Owner;
        if (args.RequestId <= 0 || HasComp<DigitalCameraComponent>(device) ||
            !_sessions.TryGetValue(device, out var session) || session.Actor != args.Actor ||
            !_ui.IsUiOpen(device, UiKey, args.Actor) || !CanUseDevice(device, args.Actor))
            return;

        var now = _timing.RealTime;
        if (now >= session.NextNoteWindow)
        {
            session.NextNoteWindow = now + NoteRateInterval;
            session.NoteRequests = 0;
        }

        if (session.NoteRequests >= NoteRequestsPerSecond)
            return;
        session.NoteRequests++;

        // A timed-out browser request can be sent again without duplicating a write.
        // The browser waits for one reply before issuing its next request.
        if (session.LastNoteReply is { } previous && args.RequestId <= previous.RequestId)
        {
            if (args.RequestId == previous.RequestId)
                _ui.ServerSendUiMessage(device, UiKey, previous, session.Actor);
            return;
        }

        var reply = ApplyNoteCommand(device, session, args);
        session.LastNoteReply = reply;
        _ui.ServerSendUiMessage(device, UiKey, reply, session.Actor);
    }

    private LagoonNoteReplyMessage ApplyNoteCommand(EntityUid device, UiSession session, LagoonNoteCommandMessage request)
    {
        var requestId = request.RequestId;
        var id = request.Id;
        var writesText = request.Action is LagoonNoteAction.Create or LagoonNoteAction.Save;
        if (writesText && (!LagoonNoteLimits.IsValidTitle(request.Title) || !LagoonNoteLimits.IsValidBody(request.Body)) ||
            !writesText && (!string.IsNullOrEmpty(request.Title) || !string.IsNullOrEmpty(request.Body)))
            return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Invalid);

        switch (request.Action)
        {
            case LagoonNoteAction.List when id == 0:
                return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Success, catalog: GetNotes(device));
            case LagoonNoteAction.Read when id > 0:
                return TryGetNote(device, id, out var title, out var body)
                    ? new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Success, id, title, body)
                    : new LagoonNoteReplyMessage(requestId, LagoonNoteResult.NotFound, id);
            case LagoonNoteAction.Create when id == 0:
            {
                _deviceNotes.TryGetValue(device, out var notes);
                if (_noteCount >= LagoonNoteLimits.MaxTotalNotes || notes?.Count >= LagoonNoteLimits.MaxNotesPerDevice)
                    return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Full);

                if (notes == null)
                {
                    notes = new Dictionary<int, StoredNote>();
                    _deviceNotes.Add(device, notes);
                }

                id = ++_nextNoteId;
                var note = new StoredNote(request.Title.Trim(), request.Body);
                notes.Add(id, note);
                _noteCount++;
                LogNoteMutation(device, session.Actor, id, request.Action);
                return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Success, id, note.Title);
            }
            case LagoonNoteAction.Save when id > 0:
            {
                if (!_deviceNotes.TryGetValue(device, out var notes) || !notes.TryGetValue(id, out var oldNote))
                    return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.NotFound, id);

                var note = new StoredNote(request.Title.Trim(), request.Body);
                if (note != oldNote)
                {
                    notes[id] = note;
                    LogNoteMutation(device, session.Actor, id, request.Action);
                }

                return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Success, id, note.Title);
            }
            case LagoonNoteAction.Delete when id > 0:
            {
                if (!_deviceNotes.TryGetValue(device, out var notes) || !notes.Remove(id))
                    return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.NotFound, id);
                if (notes.Count == 0)
                    _deviceNotes.Remove(device);

                _noteCount--;
                LogNoteMutation(device, session.Actor, id, request.Action);
                return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Success, id);
            }
            default:
                return new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Invalid);
        }
    }

    private void LogNoteMutation(EntityUid device, EntityUid actor, int id, LagoonNoteAction action)
        => _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Lagoon OS note {id}: {action} by {ToPrettyString(actor):user} on {ToPrettyString(device):device}");
}
