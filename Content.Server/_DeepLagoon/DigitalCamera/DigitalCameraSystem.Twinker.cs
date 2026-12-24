using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private sealed partial class UiSession
    {
        public bool BadgeDirty;
        public bool BadgePending;
        public TimeSpan NextTwinkerRead;
        public TimeSpan NextTwinkerWrite;
        public TimeSpan NextTwinkerReach;
        public int TwinkerCardsEpoch;
        public long TwinkerCardsLogin;
        public readonly HashSet<long> TwinkerCards = new();
        public readonly Queue<long> TwinkerCardOrder = new();
    }

    private void ReplySiteGallery(EntityUid device, UiSession session, int request, bool external = false)
    {
        var files = new List<object>();
        void Add(EntityUid source, bool camera)
        {
            foreach (var file in GetFiles(source))
            {
                if (!file.Video)
                    files.Add(new { id = file.Id, camera, size = file.Size });
            }
        }
        Add(device, false);
        if (session.PairedCamera is { } source && CanUseCamera(source, session.Actor))
            Add(source, true);
        ReplySite(device, session, request, new { ok = true, rows = files, external });
    }

    private int _twinkerVisibility;
    private static bool IsTwinkerRead(string action) => action is "page" or "profile" or "search" or "followers"
        or "following" or "requests" or "thread" or "reactors" or "notifications" or "work" or "work_item" or "analytics"
        or "editors" or "editor_profiles";

    private async Task HandleTwinker(EntityUid device, UiSession session, SiteRequest cmd, SiteLogin? login, SiteActor actor)
    {
        var epoch = session.SiteEpoch;
        var store = Sites;
        if (cmd.Action == "reach")
        {
            await RecordTwinkerCardReach(device, session, cmd, login, actor);
            return;
        }
        if (cmd.Action == "image")
        {
            await ServeTwinkerPhoto(device, session, cmd, login);
            return;
        }

        if (cmd.Action == "gallery")
        {
            if (login == null || login.Revoked || !await store.Run(() => store.IsCurrent(login.Account)) ||
                !HasSiteAccess(device, session) || session.SiteEpoch != epoch ||
                _siteSessions.GetValueOrDefault((device, 12)) != login)
                throw new ArgumentException("forbidden");
            ReplySiteGallery(device, session, cmd.Request);
            return;
        }

        if (IsTwinkerRead(cmd.Action))
        {
            session.ReadingTwinker = true;
            await ReadSocialPage(device, session, cmd, login, actor);
            return;
        }

        if (login == null || login.Revoked)
            throw new ArgumentException("forbidden");
        var now = _timing.RealTime;
        if (cmd.Action is "post" or "editor_post" or "comment" or "report" or "report_profile" or "report_comment" or "profile_save" or "repost")
        {
            if (_sitePostLimits.GetValueOrDefault(actor.Uid) > now)
                throw new ArgumentException("rate_limited");
            _sitePostLimits[actor.Uid] = now + TimeSpan.FromSeconds(1);
        }
        else
        {
            if (now < session.NextTwinkerWrite)
                throw new ArgumentException("rate_limited");
            session.NextTwinkerWrite = now + TimeSpan.FromMilliseconds(150);
        }

        if (cmd.Action == "promote")
        {
            await HandleSocialPromotion(device, session, cmd, login, actor);
            return;
        }

        var images = await PrepareTwinkerImages(device, session, cmd);
        if (!HasSiteAccess(device, session) || session.SiteEpoch != epoch ||
            _siteSessions.GetValueOrDefault((device, 12)) != login)
            throw new ArgumentException("forbidden");
        var affected = new HashSet<long>();
        var changesVisibility = cmd.Action is "privacy" or "delete" or "delete_comment" or "remove_follower"
            or "unfollow" or "profile_save" or "style_save";
        await store.Run(() =>
        {
            if (session.SiteEpoch != epoch || login.Revoked)
                throw new ArgumentException("forbidden");
            if (cmd.Action is "report_comment" or "report_profile")
                return store.ReportCase(cmd, login.Account, actor);
            var result = store.Social(cmd, login.Account, actor, images, affected);
            if (changesVisibility)
                Interlocked.Increment(ref _twinkerVisibility);
            return result;
        });

        if (_siteShutdown)
            return;
        if (cmd.Action is "privacy" or "delete" or "delete_comment" or "profile_save" or "style_save")
            RefreshReaders(device);
        if (cmd.Action is "unfollow" or "follow" or "privacy" or "mark_read")
            affected.Add(login.Account.Id);
        if (cmd.Action is "remove_follower" or "approve" or "decline")
            affected.Add(cmd.Id);
        if (affected.Count != 0)
        {
            var refresh = cmd.Action is "approve" or "remove_follower" or "unfollow" or "decline";
            foreach (var (key, active) in _siteSessions)
            {
                if (key.Site != 12 || !affected.Contains(active.Account.Id) ||
                    !_sessions.TryGetValue(key.Device, out var viewer))
                    continue;
                viewer.BadgeDirty = true;
                if (refresh && key.Device != device && viewer.ReadingTwinker)
                    RefreshSiteWindow(key.Device, 12, true);
            }
        }
        if (session.SiteEpoch == epoch && !login.Revoked)
            ReplySite(device, session, cmd.Request, new { ok = true });
    }

    private async Task RecordTwinkerCardReach(EntityUid device, UiSession session, SiteRequest cmd, SiteLogin? login, SiteActor actor)
    {
        var epoch = session.SiteEpoch;
        var now = _timing.RealTime;
        if (session.NextTwinkerReach > now)
            throw new ArgumentException("rate_limited");
        session.NextTwinkerReach = now + TimeSpan.FromSeconds(5);
        var cards = session.TwinkerCardsEpoch == epoch && session.TwinkerCardsLogin == (login?.Id ?? 0)
            ? cmd.Posts!.Where(session.TwinkerCards.Contains).ToArray()
            : [];
        if (cards.Length != 0)
        {
            var store = Sites;
            await store.Run(() =>
            {
                if (session.SiteEpoch != epoch || login is { Revoked: true } ||
                    login != null && !store.IsCurrent(login.Account))
                    throw new ArgumentException("forbidden");
                store.RecordTwinkerCardReach(cards, login?.Account.Id ?? 0, actor.Uid);
                return true;
            });
        }
        if (session.SiteEpoch == epoch && _siteSessions.GetValueOrDefault((device, 12)) == login)
            ReplySite(device, session, cmd.Request, new { ok = true });
    }

    private static long[] TwinkerCardIds(JsonObject page)
    {
        var cards = new HashSet<long>();
        void Add(JsonNode? item)
        {
            if (item?["id"] is JsonValue value && value.TryGetValue<long>(out var id) && id > 0)
                cards.Add(id);
        }
        if (page["rows"] is JsonArray rows)
            foreach (var row in rows)
                Add(row);
        if (page["pins"] is JsonArray pins)
            foreach (var pin in pins)
                Add(pin);
        Add(page["banner"]);
        return cards.ToArray();
    }

    private static void RememberTwinkerCards(UiSession session, int epoch, long loginId, long[] cards)
    {
        const int retainedCards = 512;
        if (session.TwinkerCardsEpoch != epoch || session.TwinkerCardsLogin != loginId)
        {
            session.TwinkerCards.Clear();
            session.TwinkerCardOrder.Clear();
            session.TwinkerCardsEpoch = epoch;
            session.TwinkerCardsLogin = loginId;
        }
        foreach (var card in cards)
        {
            if (!session.TwinkerCards.Add(card))
                continue;
            session.TwinkerCardOrder.Enqueue(card);
            if (session.TwinkerCardOrder.Count > retainedCards)
                session.TwinkerCards.Remove(session.TwinkerCardOrder.Dequeue());
        }
    }

    private async Task HandleSocialPromotion(EntityUid device, UiSession session, SiteRequest cmd, SiteLogin login, SiteActor actor)
    {
        var store = Sites;
        var epoch = session.SiteEpoch;
        LagoonSitesStore.PromotionPlan promotion;
        try
        {
            promotion = await store.Run(() => store.PrepareSocialPromotion(cmd, login.Account, actor));
        }
        catch (ArgumentException e) when (e.Message == "promotion_quote")
        {
            if (session.SiteEpoch == epoch && !login.Revoked && HasSiteAccess(device, session))
            {
                var banner = cmd.Kind == "banner";
                ReplySite(device, session, cmd.Request, new { ok = true, price = store.Plans.Price(banner ? "banner" : "promote"), hours = banner ? 24 : 12 });
            }
            return;
        }
        if (promotion.Paid && !promotion.Active)
        {
            if (session.SiteEpoch != epoch || login.Revoked || !HasSiteAccess(device, session))
                throw new ArgumentException("forbidden");
            var paid = await SpendPremium(device, session, promotion.Sku, promotion.Nonce, cmd.Id.ToString());
            await store.Run(() =>
            {
                store.FinishSocialPromotion(promotion.Nonce, actor.Uid, paid);
                return true;
            });
            if (!paid)
                throw new ArgumentException("insufficient_funds");
        }
        if (session.SiteEpoch == epoch && !login.Revoked && HasSiteAccess(device, session))
            ReplySite(device, session, cmd.Request, new { ok = true });
    }

    private async Task ReadSocialPage(EntityUid device, UiSession session, SiteRequest cmd, SiteLogin? login, SiteActor actor)
    {
        var now = _timing.RealTime;
        if (cmd.Action == "search")
        {
            if (session.NextTwinkerRead > now)
                throw new ArgumentException("rate_limited");
            session.NextTwinkerRead = now + TimeSpan.FromMilliseconds(200);
        }
        var breddit = cmd.Site == 14;
        int Visibility() => breddit ? Volatile.Read(ref _bredditVisibility) : Volatile.Read(ref _twinkerVisibility);
        var restored = login?.Remember == true && session.SeenSiteLogins.Add(login.Id);
        var epoch = session.SiteEpoch;
        var secure = SecureCredentials;
        var store = Sites;
        // Only immutable descriptors cross into the persistence worker. Do not
        // access ECS, live dictionaries or the UI while serializing the page.
        var includeSessions = !breddit || cmd.Action == "page";
        var sessions = login == null || !includeSessions ? [] : _siteSessions.Values
            .Where(x => !x.Revoked && x.Account == login.Account)
            .OrderByDescending(x => x == login).ThenByDescending(x => x.Id).Take(100)
            .Select(x => new { id = x.Id, device = x.Device, current = x == login, remember = x.Remember })
            .ToArray();
        var result = await store.Run(() =>
        {
            if (session.SiteEpoch != epoch || login is { Revoked: true })
                throw new ArgumentException("forbidden");
            var generation = Visibility();
            var account = login?.Account;
            if (account != null && !store.IsCurrent(account))
                account = null;
            if (restored && account != null)
                store.Event(actor.Uid, "remembered", account);
            var creator = includeSessions && account != null && store.IsCreator(account, actor.Uid);
            var data = breddit
                ? store.Breddit(cmd, account, actor, [])
                : store.Social(cmd, account, actor, TwinkerImages.Empty, new HashSet<long>());
            // Push-triggered reads only carry new replies and backlinks. The
            // displayed account and open session list do not change on a reply.
            if (breddit && cmd.Action == "thread" && cmd.After > 0)
                return (json: JsonSerializer.Serialize(data, SiteJson), generation, account, cards: Array.Empty<long>());
            var page = JsonSerializer.SerializeToNode(data, SiteJson)!.AsObject();
            page["ok"] = true;
            page["login"] = account?.Login ?? "";
            page["account_id"] = account?.Id ?? 0;
            page["can_revoke"] = creator;
            page["secure"] = secure;
            if (!breddit)
            {
                page["unread"] = account == null ? 0 : store.Unread(account.Id);
                page["capabilities"] = JsonSerializer.SerializeToNode(store.SocialCapabilities(account?.Id ?? 0), SiteJson);
            }
            else
                page["capabilities"] = JsonSerializer.SerializeToNode(store.BredditCapabilities(account?.Id ?? 0), SiteJson);
            page["sessions"] = JsonSerializer.SerializeToNode(sessions.Where(x => account != null && (creator || x.current)), SiteJson);
            var cards = !breddit && cmd.Action is ("page" or "profile") && cmd.Target != "edit"
                ? TwinkerCardIds(page)
                : [];
            return (json: page.ToJsonString(SiteJson), generation, account, cards);
        });
        if (!HasSiteAccess(device, session) || session.SiteEpoch != epoch ||
            _siteSessions.GetValueOrDefault((device, cmd.Site)) != login || login is { Revoked: true })
            return;
        if (result.generation != Visibility())
            throw new ArgumentException("busy");
        if (result.account == null && login != null)
        {
            _siteSessions.Remove((device, cmd.Site));
            login.Revoked = true;
            if (!breddit)
                ClearTwinkerBadge(device);
        }
        if (result.cards.Length != 0)
            RememberTwinkerCards(session, epoch, result.account == null ? 0 : login!.Id, result.cards);
        _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(cmd.Request, result.json), session.Actor);
    }

    private void ClearTwinkerBadge(EntityUid device)
    {
        if (_sessions.TryGetValue(device, out var session))
        {
            session.BadgeDirty = false;
            _ui.ServerSendUiMessage(device, UiKey, new TwinkerBadgeMessage(0), session.Actor);
        }
    }

    // Only enqueue once per affected open computer. There is no recurring
    // unread-count query for idle workstations, and no notification text on the wire.
    private async void UpdateTwinkerBadge(EntityUid device, UiSession session)
    {
        session.BadgeDirty = false;
        if (!_siteSessions.TryGetValue((device, 12), out var login) || login.Revoked)
            return;
        var epoch = session.SiteEpoch;
        session.BadgePending = true;
        try
        {
            var store = Sites;
            var count = await store.Run(() => !login.Revoked && store.IsCurrent(login.Account)
                ? store.Unread(login.Account.Id) : 0);
            if (session.SiteEpoch == epoch && !login.Revoked && HasSiteAccess(device, session) &&
                _siteSessions.GetValueOrDefault((device, 12)) == login)
                _ui.ServerSendUiMessage(device, UiKey, new TwinkerBadgeMessage(count), session.Actor);
        }
        catch (Exception ex)
        {
            Log.Warning($"Twinker badge update failed ({ex.GetType().Name}).");
        }
        finally
        {
            session.BadgePending = false;
        }
    }
}
