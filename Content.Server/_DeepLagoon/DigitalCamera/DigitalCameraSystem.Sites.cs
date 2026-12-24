using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.ContentPack;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private IResourceManager _siteResources = default!;

    private sealed partial class UiSession
    {
        public int PendingSites;
        public bool Authenticating;
        public volatile int SiteEpoch;
        public bool ReadingTwinker;
        public readonly HashSet<long> SeenSiteLogins = new();
    }

    private sealed record SiteLogin(long Id, SiteIdentity Account, bool Remember, string Device)
    {
        public volatile bool Revoked;
    }
    private readonly Dictionary<(EntityUid Device, int Site), SiteLogin> _siteSessions = new();
    private readonly Dictionary<string, TimeSpan> _sitePostLimits = new();
    private long _nextSiteLogin;
    private TimeSpan _nextSiteMaintenance;
    private bool _siteShutdown;
    private LagoonSitesStore? _siteStore;
    private LagoonSitesStore Sites => _siteStore ??= CreateSiteStore();

    private LagoonSitesStore CreateSiteStore()
    {
        var root = _siteResources.UserData.RootDir;
        var small = _siteConfig.GetCVar(LagoonPlanCVars.Test);
        var tube = root == null ? null : DeepTubeCVars.Options(_siteConfig, root);
        var photos = Math.Max(0L, _siteConfig.GetCVar(TwinkerCVars.PhotoQuotaMiB)) << 20;
        var drive = Math.Max(0L, _siteConfig.GetCVar(LagoonPlanCVars.Drive)) * 1_000_000_000L;
        var extra = Math.Max(0L, _siteConfig.GetCVar(LagoonPlanCVars.Extra)) * 1_000_000_000L;
        var disk = Math.Max(0L, _siteConfig.GetCVar(LagoonPlanCVars.Disk)) * 1_000_000_000L;
        var allocation = LagoonPlans.Storage(disk,photos,tube?.ArchiveBytes ?? 0L,drive,extra,small);
        if (small && tube != null)
            tube = tube with { ArchiveBytes=tube.ArchiveBytes/16, CacheBytes=tube.CacheBytes/16 };
        return new LagoonSitesStore(root == null ? ":memory:" : Path.Combine(root, "lagoon-sites.db"),
            small ? photos / 16 : photos, tube)
        {
            Plans = new LagoonPlans(_siteConfig.GetCVar(LagoonPlanCVars.Rules)),
            SmallStorage = small,
            DriveCapacity = allocation.Drive,
            ExtraCapacity = allocation.Extra,
            WallpaperCapacity = small ? 1L << 26 : 1L << 30,
            ChatLimits = DLChatCVars.Options(_siteConfig),
            Artwork = _artVisibility,
        };
    }

    // UTF-8 rather than \uXXXX for Cyrillic text. The client always quotes
    // this as a string and JSON.parse's it. Never interpolate JSON as script.
    private static readonly JsonSerializerOptions SiteJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private void InitializeSites()
    {
        Subs.BuiEvents<DigitalCameraGalleryComponent>(UiKey, subs => subs.Event<LagoonSiteMessage>(OnSiteMessage));
        InitializeCredentials();
        EntityManager.System<Content.Server._DeepLagoon.Currency.LagoonEconomySystem>().EconomyRefreshed += OnPlanRefresh;
        _tradeExchange.DeepTradeWalletRevoked += OnTradeRevoked;
    }

    private void ShutdownSites()
    {
        _siteShutdown = true;
        EntityManager.System<Content.Server._DeepLagoon.Currency.LagoonEconomySystem>().EconomyRefreshed -= OnPlanRefresh;
        _tradeExchange.DeepTradeWalletRevoked -= OnTradeRevoked;
        ShutdownCredentials();
        _siteStore?.Dispose();
    }

    private async void MaintainSites()
    {
        if (!_artVisibility.Ready)
            EnsureArtworkVisibility();
        var now = _timing.RealTime;
        TickWorkshop(now);
        if (_tubePreview is { } preview && (preview.Until < now || preview.Generation != _siteStore?.TubeGeneration))
            _tubePreview = null;
        if (now < _nextSiteMaintenance)
            return;
        _nextSiteMaintenance = now + TimeSpan.FromHours(1);
        foreach (var entry in _sitePostLimits.Where(x => x.Value <= now).ToArray())
            _sitePostLimits.Remove(entry.Key);
        if (_siteStore == null && _siteResources.UserData.RootDir == null)
            return;
        try
        {
            var store = Sites;
            await store.Run(() =>
            {
                store.PruneContent(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                return true;
            });
        }
        catch (Exception ex)
        {
            Log.Error($"LagoonNet retention failed ({ex.GetType().Name}).");
        }
    }

    private void ForgetDevice(EntityUid device, bool destroyed)
    {
        for (var site = 12; site <= 15; site++)
        {
            var key = (device, site);
            if (_siteSessions.TryGetValue(key, out var login) && (destroyed || !login.Remember))
            {
                login.Revoked = true;
                _siteSessions.Remove(key);
            }
        }
        CancelCredentials(device);
    }

    private bool HasSiteAccess(EntityUid device, UiSession session) =>
        !_siteShutdown && _sessions.TryGetValue(device, out var current) && current == session &&
        SessionPlayerMatches(session) && _ui.IsUiOpen(device, UiKey, session.Actor) &&
        !HasComp<DigitalCameraComponent>(device) && CanUseDevice(device, session.Actor) &&
        RefreshCoverage(device, session);

    private SiteActor CurrentActor(UiSession session) =>
        new(session.Player.UserId.UserId.ToString(), session.Player.Name, Name(session.Actor));

    private static SiteRequest ReadSiteRequest(string payload)
    {
        if (payload is not { Length: > 0 and <= LagoonSiteProtocol.MaxEncodedRequest })
            throw SiteRequest.Invalid();
        var padded = payload.Replace('-', '+').Replace('_', '/') + new string('=', (4 - payload.Length % 4) % 4);
        return SiteRequest.Parse(new UTF8Encoding(false, true).GetString(Convert.FromBase64String(padded)));
    }

    private object SiteFailure(Exception ex)
    {
        // Never put raw SQL, credential payloads or serializer messages in either log.
        if (ex is ArgumentException && ex.Message is "invalid_site" or "invalid_action" or "invalid_actor"
            or "invalid_login" or "invalid_password" or "invalid_credentials" or "login_taken" or "invalid_reset"
            or "account_not_found" or "rate_limited" or "busy" or "invalid_request" or "invalid_reason"
            or "not_found" or "already_done" or "forbidden" or "blocked" or "offline" or "secure_required"
            or "invalid_alias" or "alias_taken" or "guest_quota" or "media_unavailable" or "bookmark_limit"
            or "invalid_photo" or "photo_quota" or "invalid_profile" or "invalid_reaction"
            or "chat_full" or "transfer_required" or "archived" or "closed" or "conflict" or "invalid_article" or "invalid_category" or "news_quota"
            or "limit" or "promotion_quote" or "insufficient_funds" or "tube_quota" or "upload_limit" or "extra_quota" or "invalid_video" or "not_ready" or "ended" or "invalid_title" or "storage_unavailable")
            return new { ok = false, error = ex.Message };
        if (ex is JsonException or FormatException or DecoderFallbackException)
            return new { ok = false, error = "invalid_request" };

        Log.Error($"LagoonNet request failed ({ex.GetType().Name}).");
        return new { ok = false, error = "busy" };
    }

    private void ReplySite(EntityUid device, UiSession session, int request, object result)
    {
        if (HasSiteAccess(device, session))
            _ui.ServerSendUiMessage(device, UiKey,
                new LagoonSiteReply(request, JsonSerializer.Serialize(result, SiteJson)), session.Actor);
    }

    private void OnSiteMessage(Entity<DigitalCameraGalleryComponent> ent, ref LagoonSiteMessage msg)
    {
        if (!_sessions.TryGetValue(ent.Owner, out var session) || session.Actor != msg.Actor ||
            session.PendingSites >= 4 || !session.BrowserRate.TryConsume(_timing.RealTime) ||
            !HasSiteAccess(ent.Owner, session))
            return;
        HandleSite(ent.Owner, session, msg.Payload);
    }

    private async Task HandleArcadeTable(EntityUid device, UiSession session, SiteRequest cmd)
    {
        var store = Sites;
        var actor = CurrentActor(session);
        var epoch = session.SiteEpoch;
        var json = await store.Run(() =>
        {
            if (_siteShutdown || epoch != session.SiteEpoch)
                throw new ArgumentException("forbidden");
            var result = cmd.Action switch
            {
                "board" => store.ArcadeBoard(actor),
                "rename" => store.ArcadeRename(actor, cmd.Id, cmd.Text),
                "report" => store.ArcadeReport(actor, cmd.Id, cmd.Body()),
                _ => throw new ArgumentException("forbidden"),
            };
            return JsonSerializer.Serialize(result, SiteJson);
        });

        if (epoch == session.SiteEpoch && HasSiteAccess(device, session))
            _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(cmd.Request, json), session.Actor);
    }

    private async void HandleSite(EntityUid device, UiSession session, string payload)
    {
        var request = 0;
        session.PendingSites++;
        try
        {
            var cmd = ReadSiteRequest(payload);
            request = cmd.Request;
            ObserveAccess(session);
            if (await RouteRoomMedia(device, session, cmd))
                return;
            if (cmd.Site == 20)
            {
                if (cmd.Action.StartsWith("drive_", StringComparison.Ordinal))
                    await HandleDrive(device, session, cmd);
                else if (cmd.Action.StartsWith("property_", StringComparison.Ordinal))
                    await HandleProperty(device, session, cmd);
                else
                    await HandleWorkshop(device, session, cmd);
                return;
            }
            if (cmd.Site == 19)
            {
                await HandleGuestSite(cmd, device, session, null);
                return;
            }
            if (cmd.Site == 18)
            {
                if (cmd.Action is "start" or "state" or "submit")
                    await HandleArcade(device, session, cmd);
                else
                    await HandleArcadeTable(device, session, cmd);
                return;
            }
            if (cmd.Site == 17)
            {
                await HandleDeepTrade(device, session, cmd);
                return;
            }
            var actor = CurrentActor(session);
            var epoch = session.SiteEpoch;
            var key = (device, cmd.Site);
            var login = _siteSessions.GetValueOrDefault(key);
            var store = Sites;

            if (cmd.Site == 16)
            {
                await HandleNews(device, session, cmd, actor);
                return;
            }

            if (cmd.Site == 15 && cmd.Action is not ("page" or "register" or "login" or "reset" or "logout" or "revoke"))
            {
                await HandleDLChat(device, session, cmd, login, actor);
                return;
            }

            if (cmd.Site == 14 && cmd.Action is not ("register" or "login" or "reset" or "logout" or "revoke"))
            {
                await HandleBreddit(device, session, cmd, login, actor);
                return;
            }

            if (cmd.Site == 13 && cmd.Action is not ("register" or "login" or "reset" or "logout" or "revoke"))
            {
                await HandleDeepTube(device, session, cmd, login, actor);
                return;
            }

            if (cmd.Site == 12 && cmd.Action is not ("register" or "login" or "reset" or "logout" or "revoke"))
            {
                await HandleTwinker(device, session, cmd, login, actor);
                return;
            }

            switch (cmd.Action)
            {
                case "register" or "login" or "reset":
                    PromptCredentials(device, session, cmd);
                    return;
                case "page":
                    var restored = login?.Remember == true && session.SeenSiteLogins.Add(login.Id);
                    var page = await store.Run(() =>
                    {
                        var valid = login is { Revoked: false } && store.IsCurrent(login.Account);
                        if (restored && valid)
                            store.Event(actor.Uid, "remembered", login!.Account);
                        var creator = valid && store.IsCreator(login!.Account, actor.Uid);
                        return (valid, creator);
                    });

                    if (!HasSiteAccess(device, session) || session.SiteEpoch != epoch)
                        return;
                    if (_siteSessions.GetValueOrDefault(key) != login)
                        throw new ArgumentException("busy");
                    if (!page.valid && login != null)
                    {
                        login.Revoked = true;
                        _siteSessions.Remove(key);
                        ClearDLChatLogin(device);
                        login = null;
                    }

                    var sessions = login == null ? [] : _siteSessions.Values
                        .Where(x => x.Account == login.Account && (x == login || page.creator))
                        .OrderByDescending(x => x == login).ThenByDescending(x => x.Id).Take(100)
                        .Select(x => new { id = x.Id, device = x.Device, current = x == login, remember = x.Remember })
                        .ToArray();
                    ReplySite(device, session, request, new
                    {
                        ok = true, secure = SecureCredentials, login = login?.Account.Login ?? "",
                        account_id = login?.Account.Id ?? 0, can_revoke = page.creator, sessions, rows = Array.Empty<object>(),
                    });
                    return;
                case "logout" or "revoke" when login != null:
                    var other = cmd.Action == "revoke";
                    var victim = other
                        ? _siteSessions.FirstOrDefault(x => x.Value.Id == cmd.Id && x.Value.Account == login.Account)
                        : new KeyValuePair<(EntityUid Device, int Site), SiteLogin>(key, login);
                    if (victim.Value == null || other && victim.Value == login)
                        throw new ArgumentException("not_found");
                    await store.Run(() =>
                    {
                        if (session.SiteEpoch != epoch || login.Revoked || victim.Value.Revoked ||
                            !store.IsCurrent(login.Account) || other && !store.IsCreator(login.Account, actor.Uid))
                            throw new ArgumentException("forbidden");
                        store.Event(actor.Uid, cmd.Action, login.Account);
                        // The next queued write must already see the revocation,
                        // even if the main thread has not run the continuation.
                        victim.Value.Revoked = true;
                        return true;
                    });
                    if (_siteSessions.GetValueOrDefault(victim.Key) == victim.Value)
                    {
                        _siteSessions.Remove(victim.Key);
                        if (cmd.Site == 12)
                            ClearTwinkerBadge(victim.Key.Device);
                        if (cmd.Site == 13)
                            ClearTubeLogin(victim.Key.Device, victim.Value.Id);
                        if (cmd.Site == 15)
                            ClearDLChatLogin(victim.Key.Device);
                        if (other)
                            RefreshSiteWindow(victim.Key.Device, cmd.Site);
                    }
                    break;
                default:
                    throw new ArgumentException("forbidden");
            }
            ReplySite(device, session, request, new { ok = true });
        }
        catch (Exception ex)
        {
            if (request > 0)
                ReplySite(device, session, request, SiteFailure(ex));
        }
        finally
        {
            session.PendingSites--;
        }
    }

    private void RefreshSiteWindow(EntityUid device, int site, bool content = false)
    {
        if (!_siteShutdown && _sessions.TryGetValue(device, out var ui) && ui.NetworkConnected)
            _ui.ServerSendUiMessage(device, UiKey,
                new LagoonSiteReply(0, JsonSerializer.Serialize(new { site, content })), ui.Actor);
    }

    private void RefreshReaders(EntityUid? except = null)
    {
        foreach (var (device, session) in _sessions)
        {
            if (device != except && session.ReadingTwinker)
                RefreshSiteWindow(device, 12, true);
        }
    }
}
