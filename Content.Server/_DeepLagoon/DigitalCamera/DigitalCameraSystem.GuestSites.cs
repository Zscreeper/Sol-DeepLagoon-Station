using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server._NF.Bank;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Database;
using Content.Shared.Ghost;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private readonly Dictionary<EntityUid, SortedSet<string>> _guestBookmarks = new();

    private sealed partial class UiSession
    {
        public TimeSpan GuestOpenAfter;
        public TimeSpan GuestSaveAfter;
        public TimeSpan GuestReportAfter;
    }

    // Only the server-bound character profile is durable. A borrowed body or a
    // temporary character can still run a page but never reads someone else's save.
    private int GuestProfile(UiSession session) =>
        !HasComp<GhostComponent>(session.Actor) &&
        TryComp<BankCharacterComponent>(session.Actor, out var identity) &&
        identity.User == session.Player.UserId.UserId && identity.Profile > 0
            ? identity.Profile : 0;

    private async Task HandleGuestSite(SiteRequest req, EntityUid device, UiSession? session,
        LagoonAdminBrowserEui? admin)
    {
        var store = Sites;
        var epoch = session?.SiteEpoch;
        var player = admin?.Player ?? session!.Player;
        var actor = session == null ? null : CurrentActor(session);
        var profile = session == null ? 0 : GuestProfile(session);
        var now = _timing.RealTime;
        // Worker threads only inspect revocation flags. ECS and permissions
        // are checked on the game thread again before we send any result.
        bool Current() => admin != null ? !admin.Revoked : session!.SiteEpoch == epoch;
        bool Allowed() => Current() && (admin != null ? MayModerate(admin) :
            HasSiteAccess(device, session!) && profile == GuestProfile(session!));

        if (!Allowed())
            return;
        object response;
        switch (req.Action)
        {
            case "open":
            {
                if (admin == null && req.Version != 0)
                    throw new ArgumentException("forbidden");
                if ((admin?.GuestOpenAfter ?? session!.GuestOpenAfter) > now)
                    throw new ArgumentException("rate_limited");
                if (!_media.CanOfferSitePhoto(player))
                    throw new ArgumentException("media_unavailable");
                var next = now + TimeSpan.FromMilliseconds(450);
                if (admin == null)
                    session!.GuestOpenAfter = next;
                else
                    admin.GuestOpenAfter = next;

                var generation = store.GuestGeneration;
                var viewer = admin == null ? "" : "admin:" + player.UserId.UserId;
                var doc = await store.Run(() => Current()
                    ? store.GuestOpen(req.Address, req.Version, actor, profile, admin != null, viewer)
                    : throw new ArgumentException("forbidden"));
                if (!Allowed())
                    return;
                // The media system calls this for every transfer block. A
                // publication change or loss of the device revokes delivery.
                bool Permitted() => generation == store.GuestGeneration && Current() &&
                    (admin != null ? MayModerate(admin) : session!.NetworkConnected &&
                     SessionPlayerMatches(session) && GuestProfile(session) == profile);
                var transfer = ++_nextOperationId;
                if (!_media.OfferGuestDocument(player, transfer, doc.Bytes, Permitted))
                    throw new ArgumentException("media_unavailable");
                var json = JsonSerializer.Serialize(new
                {
                    ok = true, transfer, id = doc.Id, version = doc.Version, title = doc.Title,
                    persistent = profile > 0, save = doc.Save, saveVersion = doc.SaveVersion,
                }, SiteJson);
                if (admin != null)
                {
                    _adminLog.Add(LogType.Action, LogImpact.Low,
                        $"Lagoon OS site {req.Address}.sites.dl revision {doc.Version} previewed by {player:admin}");
                    admin.SendMessage(new LagoonGuestAdminOffer(req.Request, transfer, doc.Bytes.Length, json));
                }
                else
                    _ui.ServerSendUiMessage(device, UiKey,
                        new LagoonGuestOffer(req.Request, transfer, doc.Bytes.Length, json), session!.Actor);
                return;
            }
            case "search":
                response = await store.Run(() => store.GuestSearch(req.Query, req.Offset));
                break;
            case "check":
                response = await store.Run(() => new { ok = true, version = store.GuestCurrent(req.Address) });
                break;
            case "bookmarks" or "bookmark" when session != null:
            {
                if (req.Action == "bookmark")
                {
                    if (req.Enabled && await store.Run(() => store.GuestCurrent(req.Address)) == 0)
                        throw new ArgumentException("not_found");
                    if (!Allowed())
                        return;
                    if (!_guestBookmarks.TryGetValue(device, out var set))
                        _guestBookmarks[device] = set = new SortedSet<string>(StringComparer.Ordinal);
                    if (req.Enabled && set.Count >= 64 && !set.Contains(req.Address))
                        throw new ArgumentException("bookmark_limit");
                    if (req.Enabled ? set.Add(req.Address) : set.Remove(req.Address))
                        _adminLog.Add(LogType.Action, LogImpact.Low,
                            $"Lagoon OS bookmark {req.Address}.sites.dl set {req.Enabled} by {ToPrettyString(session.Actor):user} on {ToPrettyString(device):device}");
                }
                response = new { ok = true, rows = _guestBookmarks.GetValueOrDefault(device)?.ToArray() ?? Array.Empty<string>() };
                break;
            }
            case "save" when session != null && profile > 0:
            {
                if (session.GuestSaveAfter > now)
                    throw new ArgumentException("rate_limited");
                session.GuestSaveAfter = now + TimeSpan.FromMilliseconds(300);
                response = await store.Run(() =>
                {
                    if (!Current())
                        throw new ArgumentException("forbidden");
                    var content = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(req.Text));
                    return store.GuestSave(req.Id, req.Version, actor!, profile, req.After, content);
                });
                break;
            }
            case "report" when session != null:
                if (session.GuestReportAfter > now)
                    throw new ArgumentException("rate_limited");
                session.GuestReportAfter = now + TimeSpan.FromSeconds(10);
                response = await store.Run(() => Current()
                    ? store.GuestReport(req.Id, req.Version, actor!, req.Text)
                    : throw new ArgumentException("forbidden"));
                break;
            case "list" or "versions" or "reports" or "journal" or "hide" or "resolve" when admin != null:
                response = await ManageGuestSite(req, "admin:" + player.UserId.UserId, admin);
                break;
            default:
                throw new ArgumentException("forbidden");
        }
        if (!Allowed())
            return;
        if (admin != null)
            admin.SendMessage(new LagoonSiteAdminReply(req.Request, JsonSerializer.Serialize(response, SiteJson)));
        else
            ReplySite(device, session!, req.Request, response);
    }

    private async Task<object> ManageGuestSite(SiteRequest req, string moderator, LagoonAdminBrowserEui? admin)
    {
        var store = Sites;
        var result = await store.Run(() =>
        {
            if (admin is { Revoked: true })
                throw new ArgumentException("forbidden");
            return store.GuestManage(req, moderator, admin == null);
        });
        if (req.Action is "publish" or "unpublish" or "hide" or "restore" or "rollback")
        {
            var json = JsonSerializer.Serialize(new { site = 19, id = req.Id }, SiteJson);
            foreach (var (uid, reader) in _sessions)
            {
                if (reader.NetworkConnected && !HasComp<DigitalCameraComponent>(uid))
                    _ui.ServerSendUiMessage(uid, UiKey, new LagoonSiteReply(0, json), reader.Actor);
            }
            foreach (var browser in _adminBrowsers.Values)
                if (MayModerate(browser))
                    browser.SendMessage(new LagoonSiteAdminReply(0, json));
        }
        return result;
    }
}
