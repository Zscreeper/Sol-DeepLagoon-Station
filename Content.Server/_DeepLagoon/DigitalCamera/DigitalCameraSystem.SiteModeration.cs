using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private bool MayModerate(LagoonAdminBrowserEui browser) =>
        !_siteShutdown && _adminBrowsers.GetValueOrDefault(browser.Player) == browser &&
        _browserAdmins.IsAdmin(browser.Player);

    private static bool ChangesTwinkerVisibility(string action) =>
        action is "hide" or "restore" or "hide_profile" or "restore_profile" or "hide_comment" or "restore_comment"
            or "news_hide" or "news_restore";

    private object ModerateTwinker(LagoonSitesStore store, SiteRequest cmd, string moderator, bool control)
    {
        var result = store.Moderate(cmd, moderator, control);
        if (ChangesDLChatVisibility(cmd) || cmd.Action == "reset")
            Interlocked.Increment(ref _dlChatVisibility);
        if (ChangesBredditVisibility(cmd))
            Interlocked.Increment(ref _bredditVisibility);
        if (cmd.Action is "news_hide" or "news_restore" or "remove_editor")
            Interlocked.Increment(ref _newsVisibility);
        if (ChangesTwinkerVisibility(cmd.Action) || cmd.Action == "reset")
            Interlocked.Increment(ref _twinkerVisibility);
        return result;
    }

    private void RefreshAfterModeration()
    {
        RefreshReaders();
        foreach (var (device, session) in _sessions)
        {
            if (session.NetworkConnected && _siteSessions.ContainsKey((device, 12)))
                session.BadgeDirty = true;
        }
    }

    internal async void AdminSiteCommand(LagoonAdminBrowserEui browser, string payload)
    {
        if (!MayModerate(browser) || browser.PendingSites >= 3 || !browser.Rate.TryConsume(_timing.RealTime))
            return;

        browser.PendingSites++;
        var request = 0;
        string json;
        try
        {
            var cmd = ReadSiteRequest(payload);
            request = cmd.Request;
            if (cmd.Site == 19)
            {
                await HandleGuestSite(cmd, default, null, browser);
                return;
            }
            if (cmd.Site == 17)
            {
                // No player identity or wallet object crosses the admin browser boundary.
                if (cmd.Action != "market")
                    throw new ArgumentException("forbidden");
                var market = await DeepTradeMarket(cmd, null, false);
                if (MayModerate(browser))
                    browser.SendMessage(new LagoonSiteAdminReply(request, JsonSerializer.Serialize(market, SiteJson)));
                return;
            }
            if (cmd.Site == 13 && cmd.Action == "media")
            {
                await ServeTubeMedia(cmd, default, null, null, browser);
                return;
            }
            if (cmd.Action == "image")
            {
                await ServeModeratorPhoto(browser, cmd);
                return;
            }
            var moderator = "admin:" + browser.Player.UserId.UserId;
            var store = Sites;
            // Do the database reads and larger moderation response serialization
            // outside the simulation thread. Recheck permissions before delivery.
            if (cmd.Site == 18)
            {
                // Arcade decisions share action names with Twinker but have
                // no effect on social feeds, media access or unread counts.
                json = await store.Run(() => JsonSerializer.Serialize(
                    cmd.Action == "board" ? store.ArcadeBoard(null) : store.ModerateArcade(cmd, moderator), SiteJson));
            }
            else if (cmd.Site == 13)
            {
                var result = await ModerateDeepTube(store, cmd, moderator);
                json = JsonSerializer.Serialize(result, SiteJson);
            }
            else
            {
                json = await store.Run(() => JsonSerializer.Serialize(ModerateTwinker(store, cmd, moderator, false), SiteJson));
                if (cmd.Action is "news_hide" or "news_restore" or "news_unpin")
                    RefreshNewsReaders();
                if (ChangesDLChatVisibility(cmd))
                    RefreshDLChatReaders();
                if (ChangesBredditVisibility(cmd))
                    RefreshBredditReaders();
                if (ChangesTwinkerVisibility(cmd.Action))
                    RefreshAfterModeration();
            }
        }
        catch (Exception ex)
        {
            json = JsonSerializer.Serialize(SiteFailure(ex));
        }
        finally
        {
            browser.PendingSites--;
        }
        if (request > 0 && MayModerate(browser))
            browser.SendMessage(new LagoonSiteAdminReply(request, json));
    }

    // Only ControlApiSystem calls this entry point after its private loopback
    // token check. An in-game admin never passes the control flag.
    internal async Task<object> ControlSites(JsonElement body)
    {
        try
        {
            var store = Sites;
            // A Control draft can contain 2 MiB of HTML. Decode and validate it off the simulation thread.
            var req = body.TryGetProperty("site", out var site) && site.ValueKind == JsonValueKind.Number &&
                      site.TryGetInt32(out var idSite) && idSite == 19
                ? await Task.Run(() => SiteRequest.Parse(body.GetRawText(), true))
                : SiteRequest.Parse(body.GetRawText(), true);
            if (req.Site == 19)
                return await ManageGuestSite(req, "control:" + req.ActorName.Trim(), null);
            if (req.Site == 18)
                return await store.Run(() => store.ModerateArcade(req, "control:" + req.ActorName.Trim()));
            if (req.Site == 13 && req.Action is not ("accounts" or "journal" or "reset"))
            {
                if (req.Action == "media_preview")
                    return await ControlTubePreview(store, req);
                return await ModerateDeepTube(store, req, "control:" + req.ActorName.Trim());
            }
            var result = await store.Run(() => ModerateTwinker(store, req, "control:" + req.ActorName.Trim(), true));
            if (req.Action == "reset")
            {
                foreach (var (id, stream) in _tubeBroadcasts.ToArray())
                    if (stream.Account.Id == req.Id)
                        StopTube(id);
                foreach (var (key, login) in _siteSessions.ToArray())
                {
                    if (login.Account.Id != req.Id)
                        continue;
                    login.Revoked = true;
                    _siteSessions.Remove(key);
                    if (key.Site == 12)
                        ClearTwinkerBadge(key.Device);
                    if (key.Site == 13)
                        ClearTubeLogin(key.Device, login.Id);
                    if (key.Site == 15)
                        ClearDLChatLogin(key.Device);
                    RefreshSiteWindow(key.Device, key.Site);
                }
            }
            if (req.Action is "remove_editor" or "grant_editor")
                RefreshNewsReaders(uid: req.Uid);
            if (req.Action is "news_hide" or "news_restore" or "news_unpin")
                RefreshNewsReaders();
            if (ChangesDLChatVisibility(req))
                RefreshDLChatReaders();
            if (ChangesBredditVisibility(req))
                RefreshBredditReaders();
            if (ChangesTwinkerVisibility(req.Action))
                RefreshAfterModeration();
            return result;
        }
        catch (Exception ex)
        {
            return SiteFailure(ex);
        }
    }
}
