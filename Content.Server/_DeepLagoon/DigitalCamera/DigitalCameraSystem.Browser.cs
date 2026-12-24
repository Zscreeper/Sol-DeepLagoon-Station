using System.Linq;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Database;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    [Dependency] private IAdminManager _browserAdmins = default!;
    [Dependency] private EuiManager _browserEuis = default!;
    [Dependency] private LagoonNetworkSystem _network = default!;

    private static readonly TimeSpan CoverageInterval = TimeSpan.FromMilliseconds(400);

    private readonly Dictionary<EntityUid, SortedSet<LagoonBrowserPage>> _browserBookmarks = new();
    private readonly Dictionary<EntityUid, HashSet<Guid>> _networkDisabled = new();
    private readonly Dictionary<ICommonSession, LagoonAdminBrowserEui> _adminBrowsers = new();

    private sealed partial class UiSession
    {
        public readonly BrowserRateLimit BrowserRate = new();
        public readonly BrowserRateLimit NetworkControlRate = new();
        public bool NetworkConnected;
        public TimeSpan NextCoverageCheck;
    }

    // The timer only refreshes the desktop indicator. Recheck at the point of
    // use so a stale indicator cannot authorize a request after leaving coverage.
    private bool RefreshCoverage(EntityUid device, UiSession session, bool includeInState = false)
    {
        session.NextCoverageCheck = _timing.CurTime + CoverageInterval;
        var enabled = NetworkEnabled(device, session);
        var connected = enabled && _network.HasCoverage(device);
        if (connected != session.NetworkConnected)
        {
            session.NetworkConnected = connected;
            session.BadgeDirty = connected && _siteSessions.ContainsKey((device, 12));
            session.ChatBadgeDirty = connected && _siteSessions.ContainsKey((device, 15));
            session.TubeBadgeDirty = connected && _siteSessions.ContainsKey((device, 13));
            TradeCoverageChanged(device, session, connected);
            ArcadeCoverageChanged(device, session, connected);
            if (!connected)
            {
                session.SiteEpoch++;
                ResetDrive(session);
                if (session.Editor is { FromProject: true })
                    session.Editor = null;
                session.ReadingBreddit = false;
                session.BredditThread = 0;
                DropTubePermissions(session);
                DropDLChatAccess(session);
                CancelCredentials(device);
            }
            if (!includeInState)
                _ui.ServerSendUiMessage(device, UiKey, new LagoonNetworkStatusMessage(connected, enabled), session.Actor);
        }

        return connected;
    }

    private bool NetworkEnabled(EntityUid device, UiSession session) =>
        !_networkDisabled.TryGetValue(device, out var users) || !users.Contains(session.Player.UserId.UserId);

    private void ApplyNetworkControl(EntityUid device, UiSession session, LagoonBrowserAction action)
    {
        if (!session.NetworkControlRate.TryConsume(_timing.RealTime))
            return;

        var user = session.Player.UserId.UserId;
        if (action == LagoonBrowserAction.NetworkDisable)
        {
            if (!_networkDisabled.TryGetValue(device, out var users))
                _networkDisabled.Add(device, users = []);
            users.Add(user);
        }
        else if (action == LagoonBrowserAction.NetworkEnable && _networkDisabled.TryGetValue(device, out var users))
        {
            users.Remove(user);
            if (users.Count == 0)
                _networkDisabled.Remove(device);
        }

        var connected = RefreshCoverage(device, session, includeInState: true);
        _ui.ServerSendUiMessage(device, UiKey,
            new LagoonNetworkStatusMessage(connected, NetworkEnabled(device, session), confirmed: true), session.Actor);
    }

    private void InitializeBrowser()
    {
        Subs.BuiEvents<DigitalCameraGalleryComponent>(UiKey,
            subs =>
            {
                subs.Event<LagoonBrowserCommandMessage>(OnBrowserCommand);
                subs.Event<LagoonArcadeInput>(OnArcadeInput);
            });
        _browserAdmins.OnPermsChanged += OnBrowserAdminPermissionsChanged;
    }

    private void ShutdownBrowser()
    {
        _browserAdmins.OnPermsChanged -= OnBrowserAdminPermissionsChanged;
        foreach (var browser in new List<LagoonAdminBrowserEui>(_adminBrowsers.Values))
            browser.Close();
    }

    private bool SessionPlayerMatches(UiSession session)
        => session.Player.AttachedEntity == session.Actor &&
           TryComp<ActorComponent>(session.Actor, out var actor) && actor.PlayerSession == session.Player;

    internal LagoonBrowserPage[] GetBrowserBookmarks(EntityUid device)
    {
        if (!_browserBookmarks.TryGetValue(device, out var bookmarks))
            return [];

        var pages = new LagoonBrowserPage[bookmarks.Count];
        bookmarks.CopyTo(pages);
        return pages;
    }

    private void OnArcadeInput(Entity<DigitalCameraGalleryComponent> ent, ref LagoonArcadeInput args)
    {
        if (!args.IsValid || !_sessions.TryGetValue(ent.Owner, out var session) || session.Arcade == null ||
            session.Actor != args.Actor || !SessionPlayerMatches(session))
            return;

        // Always allow releases. Rate-limit new movement before doing the more
        // expensive range and coverage checks on the main simulation thread.
        if (args.Action is not ("pause" or "close" or "leftup" or "rightup" or "downup") &&
            (!session.ArcadeRate.TryConsume(_timing.RealTime) || !HasSiteAccess(ent.Owner, session)))
            return;

        ArcadeInput(ent.Owner, session, args.Round, args.Action);
    }

    private void OnBrowserCommand(Entity<DigitalCameraGalleryComponent> ent, ref LagoonBrowserCommandMessage args)
    {
        var device = ent.Owner;
        var command = args.Command;
        if (!command.IsValid || HasComp<DigitalCameraComponent>(device) ||
            !_sessions.TryGetValue(device, out var session) || session.Actor != args.Actor ||
            !SessionPlayerMatches(session) || !_ui.IsUiOpen(device, UiKey, args.Actor) ||
            !CanUseDevice(device, args.Actor))
            return;

        // A close must work even outside coverage, and cannot be dropped by the page rate limit.
        if (command.Action == LagoonBrowserAction.Close)
        {
            DropArcade(session);
            DropTrade(device, session, false);
            return;
        }
        if (command.IsNetworkControl)
        {
            ApplyNetworkControl(device, session, command.Action);
            return;
        }
        if (!session.BrowserRate.TryConsume(_timing.RealTime) || !RefreshCoverage(device, session))
            return;

        switch (command.Action)
        {
            case LagoonBrowserAction.TradeActivity:
                if (session.Trade is { } access && _tradeExchange.IsDeepTradeSessionCurrent(
                        session.Player, device, access, () => true))
                    access.Until = _timing.RealTime + TimeSpan.FromMinutes(15);
                return;
            case LagoonBrowserAction.Sync:
                // Reconcile bookmarks after reconnecting without logging a new browser session.
                break;
            case LagoonBrowserAction.Open:
                _adminLog.Add(LogType.Action, LogImpact.Low,
                    $"Lagoon OS browser opened by {ToPrettyString(session.Actor):user} on {ToPrettyString(device):device}");
                break;
            case LagoonBrowserAction.Page:
                if (command.Page != LagoonBrowserPage.Breddit)
                {
                    session.ReadingBreddit = false;
                    session.BredditThread = 0;
                }
                LogBrowserPage(device, session.Actor, command.Action, command.Page);
                return;
            case LagoonBrowserAction.Add:
                if (!_browserBookmarks.TryGetValue(device, out var bookmarks))
                {
                    bookmarks = new SortedSet<LagoonBrowserPage>();
                    _browserBookmarks.Add(device, bookmarks);
                }

                if (bookmarks.Add(command.Page))
                    LogBrowserPage(device, session.Actor, command.Action, command.Page);
                break;
            case LagoonBrowserAction.Remove:
                if (_browserBookmarks.TryGetValue(device, out var previous) && previous.Remove(command.Page))
                {
                    if (previous.Count == 0)
                        _browserBookmarks.Remove(device);
                    LogBrowserPage(device, session.Actor, command.Action, command.Page);
                }
                break;
        }

        _ui.ServerSendUiMessage(device, UiKey, new LagoonBrowserBookmarksMessage(GetBrowserBookmarks(device),
            _guestBookmarks.GetValueOrDefault(device)?.ToArray()), session.Actor);
    }

    private void LogBrowserPage(EntityUid device, EntityUid actor, LagoonBrowserAction action, LagoonBrowserPage page)
        => _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Lagoon OS browser {action} {BrowserAddress(page):page} by {ToPrettyString(actor):user} on {ToPrettyString(device):device}");

    private static string BrowserAddress(LagoonBrowserPage page) => page switch
    {
        LagoonBrowserPage.Search => "search.dl",
        LagoonBrowserPage.Help => "help.dl",
        LagoonBrowserPage.Computer => "help.dl/pc",
        LagoonBrowserPage.Laptop => "help.dl/laptop",
        LagoonBrowserPage.Camera => "help.dl/camera",
        LagoonBrowserPage.Tripod => "help.dl/tripod",
        LagoonBrowserPage.Gallery => "help.dl/gallery",
        LagoonBrowserPage.Broadcast => "help.dl/broadcast",
        LagoonBrowserPage.Notes => "help.dl/notes",
        LagoonBrowserPage.Calculator => "help.dl/calculator",
        LagoonBrowserPage.System => "help.dl/system",
        LagoonBrowserPage.Browser => "help.dl/browser",
        LagoonBrowserPage.Twinker => "twinker.dl",
        LagoonBrowserPage.DeepTube => "deeptube.dl",
        LagoonBrowserPage.Breddit => "breddit.dl",
        LagoonBrowserPage.DLChat => "dlchat.dl",
        LagoonBrowserPage.News => "news.dl",
        LagoonBrowserPage.DeepTrade => "deeptrade.dl",
        LagoonBrowserPage.Arcade => "tetris.dl",
        LagoonBrowserPage.GuestSites => "sites.dl",
        LagoonBrowserPage.Network => "help.dl/network",
        LagoonBrowserPage.Equipment => "help.dl/equipment",
        LagoonBrowserPage.Workshop => "help.dl/workshop",
        _ => throw new ArgumentOutOfRangeException(nameof(page)),
    };

    internal bool OpenAdminBrowser(ICommonSession player)
    {
        if (!_browserAdmins.IsAdmin(player))
            return false;

        if (_adminBrowsers.ContainsKey(player))
            return true;

        var browser = new LagoonAdminBrowserEui(this);
        _browserEuis.OpenEui(browser, player);
        _adminBrowsers.Add(player, browser);
        return true;
    }

    internal LagoonAdminBrowserEui? GetAdminBrowser(ICommonSession player)
        => _adminBrowsers.GetValueOrDefault(player);

    internal void AdminBrowserClosed(LagoonAdminBrowserEui browser)
    {
        if (_adminBrowsers.TryGetValue(browser.Player, out var current) && current == browser)
            _adminBrowsers.Remove(browser.Player);
    }

    private void OnBrowserAdminPermissionsChanged(AdminPermsChangedEventArgs args)
    {
        if (!_browserAdmins.IsAdmin(args.Player) && _adminBrowsers.TryGetValue(args.Player, out var browser))
            browser.Close();
    }

    internal void OnAdminBrowserCommand(LagoonAdminBrowserEui browser, LagoonBrowserCommand command)
    {
        var player = browser.Player;
        if (!_adminBrowsers.TryGetValue(player, out var current) || current != browser)
            return;

        if (!_browserAdmins.IsAdmin(player))
        {
            browser.Close();
            return;
        }

        if (!command.IsValid || command.Action is not (LagoonBrowserAction.Open or LagoonBrowserAction.Page) ||
            !browser.Rate.TryConsume(_timing.RealTime))
            return;

        if (command.Action == LagoonBrowserAction.Open)
        {
            _adminLog.Add(LogType.Action, LogImpact.Low,
                $"Lagoon OS admin browser opened by {player:admin}");
            return;
        }

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Lagoon OS admin browser visited {BrowserAddress(command.Page):page} by {player:admin}");
    }
}
