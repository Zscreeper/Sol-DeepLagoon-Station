using System.Linq;
using System.Text;
using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraBoundUserInterface
{
    private bool ReceiveNotes(BoundUserInterfaceMessage message)
    {
        if (message is not LagoonNoteReplyMessage reply)
            return false;

        if (_state is { Computer: true })
            PublishNoteReply(reply);
        return true;
    }

    private void PublishNoteReply(LagoonNoteReplyMessage reply)
    {
        var data = new TguiData()
            .Number("requestId", reply.RequestId)
            .String("result", reply.Result.ToString())
            .Number("id", reply.Id)
            .String("title", reply.Title)
            .String("body", reply.Body);
        if (reply.Catalog is { } catalog)
        {
            data.Array("catalog", catalog.Select(note => new TguiData().Number("id", note.Id).String("title", note.Title)))
                .Number("maxNotes", LagoonNoteLimits.MaxNotesPerDevice)
                .Number("maxTitle", LagoonNoteLimits.MaxTitleChars)
                .Number("maxBody", LagoonNoteLimits.MaxBodyChars);
        }

        Execute("window.lagoonNotes?.reply(" + data + ")");
    }

    private bool OnNotesCommand(string command)
    {
        if (!command.StartsWith(CameraBridge.NoteCommandPrefix, StringComparison.Ordinal))
            return false;
        if (!_ready || _state is not { Computer: true })
            return true;

        var request = ReadNoteCommand(command[CameraBridge.NoteCommandPrefix.Length..], out var requestId);
        if (request != null)
            SendMessage(request);
        else if (requestId > 0)
            PublishNoteReply(new LagoonNoteReplyMessage(requestId, LagoonNoteResult.Invalid));
        return true;
    }

    internal static LagoonNoteCommandMessage? ReadNoteCommand(string payload, out int requestId)
    {
        requestId = 0;
        if (payload.Length > CameraBridge.NotePayloadLimit)
            return null;

        // Request identifier, navigation attempt, operation, note identifier, title and body.
        var parts = payload.Split('.', 6);
        if (parts.Length != 6 || !int.TryParse(parts[0], out requestId) || requestId <= 0 ||
            !int.TryParse(parts[1], out var attempt) || attempt <= 0 || !int.TryParse(parts[3], out var id))
            return null;

        switch (parts[2])
        {
            case "list" when id == 0 && parts[4].Length == 0 && parts[5].Length == 0:
                return new LagoonNoteCommandMessage(LagoonNoteAction.List, requestId);
            case "read" when id > 0 && parts[4].Length == 0 && parts[5].Length == 0:
                return new LagoonNoteCommandMessage(LagoonNoteAction.Read, requestId, id);
            case "delete" when id > 0 && parts[4].Length == 0 && parts[5].Length == 0:
                return new LagoonNoteCommandMessage(LagoonNoteAction.Delete, requestId, id);
            case "create" when id == 0:
            case "save" when id > 0:
                var title = ReadNoteText(parts[4], LagoonNoteLimits.MaxTitleBase64);
                var body = ReadNoteText(parts[5], LagoonNoteLimits.MaxBodyBase64);
                if (title == null || body == null || !LagoonNoteLimits.IsValidTitle(title) ||
                    !LagoonNoteLimits.IsValidBody(body))
                    return null;

                var action = parts[2] == "create" ? LagoonNoteAction.Create : LagoonNoteAction.Save;
                return new LagoonNoteCommandMessage(action, requestId, id, title, body);
            default:
                return null;
        }
    }

    private static string? ReadNoteText(string encoded, int limit)
    {
        if (encoded.Length > limit)
            return null;

        var padded = encoded.Replace('-', '+').Replace('_', '/') + new string('=', (4 - encoded.Length % 4) % 4);
        try
        {
            var value = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            var canonical = Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=')
                .Replace('+', '-').Replace('/', '_');
            // A round trip rejects invalid UTF-8 and noncanonical URL encodings.
            return encoded == canonical ? value : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
