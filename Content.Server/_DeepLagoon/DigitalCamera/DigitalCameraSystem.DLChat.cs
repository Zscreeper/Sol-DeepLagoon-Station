using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private int _dlChatVisibility;

    private sealed partial class UiSession
    {
        public bool ChatBadgeDirty;
        public bool ChatBadgePending;
        public TimeSpan NextChatBadge;
        public bool ChatPush;
        public long PushChat;
        public long PushMessage;
        public long PreviewChat;
        public long PreviewMessage;
    }

    private static bool ChangesDLChatVisibility(SiteRequest req) => req.Site == 15 && req.Action is
        "dc_hide" or "dc_restore" or "dc_close" or "dc_reopen" or "dc_hide_style" or "dc_restore_style"
        or "dc_hide_case" or "dc_restore_case" or "dc_close_case" or "dc_reopen_case" or "dc_ban" or "dc_unban";

    private async Task HandleDLChat(EntityUid device, UiSession session, SiteRequest req, SiteLogin? login, SiteActor actor)
    {
        if (login == null || login.Revoked)
            throw new ArgumentException("forbidden");
        var epoch = session.SiteEpoch;
        var store = Sites;
        bool Current() => session.SiteEpoch == epoch && !login.Revoked;
        bool Allowed() => Current() && HasSiteAccess(device, session) &&
            _siteSessions.GetValueOrDefault((device, 15)) == login;
        switch (req.Action)
        {
            case "image":
                await ServeTwinkerPhoto(device, session, req, login);
                return;
            case "gallery" or "external":
                if (!await store.Run(() => Current() && store.IsCurrent(login.Account)) || !Allowed())
                    throw new ArgumentException("forbidden");
                if (req.Action == "gallery")
                    ReplySiteGallery(device, session, req.Request, MayUploadDLChat(session));
                else
                {
                    if (!MayUploadDLChat(session))
                        throw new ArgumentException("forbidden");
                    if (session.NextChatUpload > _timing.RealTime)
                        throw new ArgumentException("rate_limited");
                    session.NextChatUpload = _timing.RealTime + TimeSpan.FromMilliseconds(500);
                    PromptCredentials(device, session, req);
                }
                return;
        }

        TwinkerPhoto[] photos = [];
        if (req.Photos is { Length: > 0 } ids)
        {
            if (req.Action is not ("send" or "schedule_save") &&
                (ids.Length > 1 || req.Action is not ("group" or "channel" or "settings" or "profile_save" or "chat_style" or "sticker_add"
                    or "chat_background" or "org_chat_style" or "org_sticker_add")))
                throw SiteRequest.Invalid();
            photos = await PrepareDLChatImages(device, session, ids);
            if (!Allowed())
                return;
        }

        var changes = new DLChatChanges();
        var result = await store.Run(() =>
        {
            if (!Current())
                throw new ArgumentException("forbidden");
            var data = store.DLChat(req, login.Account, actor, photos, changes);
            if (changes.Invalidate)
                Interlocked.Increment(ref _dlChatVisibility);
            return (Json: JsonSerializer.Serialize(data, SiteJson), Generation: Volatile.Read(ref _dlChatVisibility));
        });
        if (changes.Accounts.Count != 0)
            RefreshDLChatReaders(changes, device);
        if (!Allowed())
            return;
        if (result.Generation != Volatile.Read(ref _dlChatVisibility) &&
            req.Action is "inbox" or "profile" or "chat" or "comments" or "members" or "search" or "invites" or "links" or "org_stickers")
            throw new ArgumentException("busy");
        _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(req.Request, result.Json), session.Actor);
    }

    // Work scales with active desktops, not with the number of registered
    // accounts. Pushes carry no message text and never grant read access.
    private void RefreshDLChatReaders(DLChatChanges? changes = null, EntityUid? sender = null)
    {
        if (_siteShutdown)
            return;
        var hard = changes == null || changes.Invalidate;
        LagoonSiteReply? update = null;
        foreach (var (device, session) in _sessions)
        {
            if (!session.NetworkConnected || !_siteSessions.TryGetValue((device, 15), out var login) ||
                login.Revoked || changes != null && !changes.Accounts.Contains(login.Account.Id))
                continue;
            session.ChatBadgeDirty = true;
            if (hard)
            {
                session.ChatPush = false;
                session.PreviewChat = session.PreviewMessage = 0;
                _ui.ServerSendUiMessage(device, UiKey, new DLChatBadgeMessage(0, 0, ""), session.Actor);
            }
            else if (sender != device && changes is { Message: > 0 })
            {
                session.PreviewChat = changes.Chat;
                session.PreviewMessage = changes.Message;
            }
            if (sender == device)
                continue;
            if (!hard && changes != null)
            {
                // A busy group can change many times between UI frames. Keep
                // only one refresh per desktop per badge interval. If two
                // streams change, refresh the active view and inbox together.
                var same = !session.ChatPush || session.PushChat == changes.Chat;
                session.PushChat = same ? changes.Chat : 0;
                session.PushMessage = same && (!session.ChatPush || session.PushMessage > 0)
                    ? changes.Message : 0;
                session.ChatPush = true;
                continue;
            }
            update ??= new LagoonSiteReply(0, JsonSerializer.Serialize(new
            {
                site = 15, content = true, hard, chat = changes?.Chat ?? 0, message = changes?.Message ?? 0,
            }));
            _ui.ServerSendUiMessage(device, UiKey, update, session.Actor);
        }
    }

    private async void UpdateDLChatBadge(EntityUid device, UiSession session)
    {
        session.ChatBadgeDirty = false;
        if (!_siteSessions.TryGetValue((device, 15), out var login) || login.Revoked)
            return;
        var epoch = session.SiteEpoch;
        if (session.ChatPush && HasSiteAccess(device, session))
        {
            session.ChatPush = false;
            _ui.ServerSendUiMessage(device, UiKey, new LagoonSiteReply(0, JsonSerializer.Serialize(new
            {
                site = 15, content = true, hard = false, chat = session.PushChat, message = session.PushMessage,
            })), session.Actor);
        }
        var chat = session.PreviewChat;
        var message = session.PreviewMessage;
        session.PreviewChat = session.PreviewMessage = 0;
        session.ChatBadgePending = true;
        session.NextChatBadge = _timing.RealTime + TimeSpan.FromMilliseconds(400);
        try
        {
            var store = Sites;
            var result = await store.Run(() =>
            {
                if (session.SiteEpoch != epoch || login.Revoked || !store.IsCurrent(login.Account))
                    return default;
                var count = store.DLChatUnread(login.Account.Id);
                var preview = message == 0 ? null : store.DLChatPreview(login.Account.Id, chat, message);
                return (Count: count, Preview: preview == null ? "" : JsonSerializer.Serialize(preview, SiteJson),
                    Generation: Volatile.Read(ref _dlChatVisibility));
            });
            if (session.SiteEpoch != epoch || login.Revoked || !HasSiteAccess(device, session) ||
                _siteSessions.GetValueOrDefault((device, 15)) != login || result.Preview == null)
                return;
            if (result.Generation != Volatile.Read(ref _dlChatVisibility))
            {
                session.ChatBadgeDirty = true;
                return;
            }
            _ui.ServerSendUiMessage(device, UiKey,
                new DLChatBadgeMessage(result.Count, result.Preview.Length == 0 ? 0 : chat, result.Preview), session.Actor);
        }
        catch (Exception ex)
        {
            Log.Warning($"DLChat unread count unavailable ({ex.GetType().Name}).");
        }
        finally
        {
            session.ChatBadgePending = false;
        }
    }

    private static void DropDLChatAccess(UiSession session)
    {
        session.ChatBadgeDirty = session.ChatPush = false;
        session.PreviewChat = session.PreviewMessage = 0;
        session.ChatStaging.Clear();
    }

    private void ClearDLChatLogin(EntityUid device)
    {
        if (!_sessions.TryGetValue(device, out var session))
            return;
        if (_prompts.TryGetValue(session.Player.Channel, out var grant) && grant.Device == device && grant.Request.Site == 15)
            _prompts.Remove(session.Player.Channel);
        DropDLChatAccess(session);
        if (session.NetworkConnected)
            _ui.ServerSendUiMessage(device, UiKey, new DLChatBadgeMessage(0, 0, ""), session.Actor);
    }
}
