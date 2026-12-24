using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private async Task<JsonElement> ModerateDeepTube(LagoonSitesStore store, SiteRequest req, string moderator)
    {
        var running = req.Action == "ban" ? _tubeBroadcasts.ToArray() : [];
        var result = await store.Run(() =>
        {
            var json = JsonSerializer.SerializeToElement(store.ModerateTube(req, moderator), SiteJson);
            var blocked = running.Where(pair => store.TubeBlocked(pair.Value.Account, pair.Value.Actor))
                .Select(pair => pair.Key).ToArray();
            return (json, blocked);
        });
        if (_siteShutdown)
            return result.json;
        foreach (var id in result.blocked)
            StopTube(id);
        if (req.Action == "stop" || req.Action == "hide" && req.Kind == "video")
            StopTube(req.Id);
        if (req.Action is "hide" or "restore" or "stop" or "ban" or "unban")
        {
            RefreshTubeReaders();
            DirtyTubeBadges();
        }
        return result.json;
    }

    private const int ControlVideoChunk = 384 * 1024;
    private sealed record ControlPreview(long Id, string Operator, long Generation, TimeSpan Until, byte[] Data);
    private ControlPreview? _tubePreview;

    // This method is available exclusively to the authenticated loopback Control API.
    // The operator supplies a typed object and integer offset, never a path or a URL.
    private async Task<object> ControlTubePreview(LagoonSitesStore store, SiteRequest request)
    {
        if (request.Id <= 0 || request.After > int.MaxValue)
            throw SiteRequest.Invalid();
        var id = request.Id;
        var sequence = 0;
        var start = (int) request.After;
        var status = "ok";
        var moderator = "control:" + request.ActorName.Trim();
        byte[] bytes;
        if (request.Target == "segment")
        {
            if (!_tubeBroadcasts.ContainsKey(id))
                status = "ended";
            else if (!TubeSignal(id))
                status = "signal";
            var segment = LatestTubeSegment(id, start);
            bytes = segment.Data ?? [];
            sequence = segment.Sequence;
            if (bytes.Length == 0 && status == "ok")
                status = "wait";
            if (start == 0 && bytes.Length != 0)
                await store.Run(() => store.AuditTubePreview(moderator, id, true));
            start = 0;
        }
        else
        {
            if (request.Target != "video" && start != 0 || start % ControlVideoChunk != 0)
                throw SiteRequest.Invalid();
            if (request.Target == "video" && start > 0 && _tubePreview is { } preview &&
                preview.Id == id && preview.Operator == request.ActorName && preview.Until >= _timing.RealTime &&
                preview.Generation == store.TubeGeneration)
                bytes = preview.Data;
            else
            {
                var chunk = await store.Run(() =>
                {
                    var media = store.TubeMedia(request.Target, id, true);
                    if (request.Target == "video" && start == 0)
                        store.AuditTubePreview(moderator, id, false);
                    return (Data: media, Generation: store.TubeGeneration);
                });
                if (chunk.Generation != store.TubeGeneration)
                    throw new ArgumentException("not_found");
                bytes = chunk.Data;
                if (request.Target == "video" && bytes.Length > ControlVideoChunk)
                    _tubePreview = new ControlPreview(id, request.ActorName, chunk.Generation,
                        _timing.RealTime + TimeSpan.FromSeconds(30), bytes);
            }
            if (start >= bytes.Length)
                throw SiteRequest.Invalid();
        }
        var length = request.Target == "video" ? Math.Min(ControlVideoChunk, bytes.Length - start) : bytes.Length;
        if (request.Target == "video" && start + length == bytes.Length)
            _tubePreview = null;
        var data = await Task.Run(() => Convert.ToBase64String(bytes, start, length));
        return new { ok = true, data, size = bytes.Length, sequence, status };
    }
}
