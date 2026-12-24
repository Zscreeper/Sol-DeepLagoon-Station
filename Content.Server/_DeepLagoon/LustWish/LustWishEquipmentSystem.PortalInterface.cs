using System.Linq;
using System.Text.Json;
using Content.Server.Chat.Managers;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Chat;
using Content.Shared.Inventory;
using Content.Shared.Clothing.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Player;
using Robust.Shared.Utility;
using Device = Content.Server._DeepLagoon.LustWish.LustWishPortalDeviceComponent;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    [Dependency] private IChatManager _portalChat = default!;
    private sealed record PortalView(EntityUid Item, bool Worn, Guid Token)
    {
        public string Last = "";
        public string Notice = "";
    }

    private readonly Dictionary<EntityUid, PortalView> _portalViews = new();
    private static readonly Dictionary<string, string> Targets = new()
    {
        ["anus"] = "Анус", ["vagina"] = "Вагина", ["penis"] = "Пенис",
        ["mouth"] = "Рот", ["urethra"] = "Уретра",
    };
    private static readonly Dictionary<string, string> Waves = new()
    {
        ["constant"] = "Постоянно", ["pulse"] = "Пульс", ["wave"] = "Волна",
        ["random"] = "Случайно", ["escalate"] = "Нарастание", ["heartbeat"] = "Сердцебиение", ["tease"] = "Дразнить",
    };

    // Only copy an appearance. Effects, protection, access and inventory slots stay on the original device.
    private readonly Dictionary<SlotFlags, Dictionary<string, string>> _portalStyles = new();
    private Dictionary<string, string> PortalStyles(Device device)
    {
        var slot = device.Target == "mouth" ? SlotFlags.MASK : SlotFlags.UNDERWEARBOTTOM;
        if (_portalStyles.TryGetValue(slot, out var cached)) return cached;
        return _portalStyles[slot] = _studioPrototypes.EnumeratePrototypes<EntityPrototype>()
            .Where(p => !p.Abstract && !p.HideSpawnMenu && p.ID != "DLLustWishPortalBriefs" &&
                p.TryComp<ClothingComponent>(out var clothing, Factory) && clothing.Slots == slot &&
                clothing.RsiPath != null)
            .OrderBy(p => p.Name)
            .ToDictionary(p => p.ID, p => p.Name);
    }

    private void OpenPortal(EntityUid user, EntityUid item)
    {
        if (!CanUseItem(user, item) || !HasComp<Device>(item)) return;
        var view = new PortalView(item, Wearer(item) == user, Guid.NewGuid());
        _portalViews[user] = view;
        SendPortal(user, view, true);
    }

    private bool CanView(EntityUid user, PortalView view) =>
        !TerminatingOrDeleted(user) && !TerminatingOrDeleted(view.Item) && HasComp<Device>(view.Item) &&
        view.Worn == (Wearer(view.Item) == user) && CanUseItem(user, view.Item);

    private (string Text, string Color) Mood(EntityUid uid, Device d)
    {
        if (Blocked(d)) return ("Не беспокоить", "grey");
        if (Operator(uid) is not { } wearer) return ("Ожидание", "grey");
        if (TryComp<InteractionPanelArousalComponent>(wearer, out var a))
        {
            if (a.RecoveryUntil > _timing.CurTime) return ("Восстановление", "purple");
            if (a.Current > a.Maximum * .7f) return ("Возбуждение", "red");
        }
        return d.Vibrating || d.Links.Count != 0 ? ("Активно", "pink") : ("На связи", "blue");
    }

    private void SendPortal(EntityUid user, PortalView view, bool open = false)
    {
        if (!CanView(user, view) || !TryComp<ActorComponent>(user, out var actor))
        {
            _portalViews.Remove(user);
            return;
        }
        var uid = view.Item;
        var d = Comp<Device>(uid);
        var briefs = IsBriefs(uid);
        var peerId = Comp<LustWishStudioComponent>(uid).Peer;
        var partner = CompOrNull<Device>(peerId);
        var current = Mood(uid, d);
        var mood = partner == null ? default : Mood(peerId!.Value, partner);
        var effective = briefs ? EffectiveVibration(uid, d) : null;
        var links = d.Links.Where(HasComp<Device>).Select(id => (id, p: Comp<Device>(id))).ToArray();
        var group = d.Group;
        var json = JsonSerializer.Serialize(new
        {
            device_type = briefs ? "panties" : "fleshlight", device_name = Name(uid), is_owner = true,
            is_passive_mode = Passive(uid, d), worn = view.Worn, mounted = d.Mount,
            disguise = d.Disguise, styles = briefs && !d.Mount && !view.Worn ? PortalStyles(d) : null,
            seamless_locked = CompOrNull<LustWishAccessoryComponent>(uid)?.Locked ?? false, connection_mode = d.Mode, telecomms_available = !Blocked(d),
            notice = d.BlockUntil > _timing.CurTime ? $"Стоп-слово · {Math.Ceiling((d.BlockUntil - _timing.CurTime).TotalSeconds)} с" : view.Notice,
            target = d.Target,
            targets = PortalTargets(uid, d).Select(id => new { id, label = Targets[id] }),
            connected_count = links.Length, connected = partner != null, connected_name = partner?.Alias,
            connected_devices = links.Select(x => new { @ref = x.p.Id, name = x.p.Alias,
                mood_color = Mood(x.id, x.p).Color, mood_text = Mood(x.id, x.p).Text }),
            has_private_pair = d.Mode == "private" && links.Length > 0,
            partner_mood_color = mood.Color, partner_mood_text = mood.Text,
            partner_vibration_enabled = partner?.Vibrating, partner_vibration_intensity = partner?.Intensity,
            partner_vibration_pattern = partner?.Pattern, partner_control_mode = partner?.RemoteControl == true ? "partner" : "self",
            partner_intensity_locked = partner?.Locked, vibration_enabled = d.Vibrating, vibration_pattern = d.Pattern,
            vibration_intensity = d.Intensity, relay_intensity = d.Relay, mood = current.Text,
            mood_color = current.Color, mood_text = current.Text, do_not_disturb = d.Dnd, public_emotes_enabled = d.PublicEmotes,
            edging_enabled = d.Edging, owner_nickname = d.Alias, safeword = d.Safeword, safeword_enabled = d.Listen,
            blocked_nicknames = d.Blocked, allowed_nicknames = d.Allowed,
            connection_history = d.History.Select(x => new { time_text = x.Time.ToString(@"hh\:mm\:ss"), partner = x.Nick, action = x.Action }),
            available_patterns = Waves.Select(p => new { id = p.Key, name = p.Value, icon = "wave-square" }),
            available_panties = _devices.Where(p => !briefs && CanPair(uid, p.Value, false))
                .Select(p => new { @ref = p.Key, name = Comp<Device>(p.Value).Alias }),
            control_mode = d.RemoteControl ? "partner" : "self", intensity_locked = d.Locked,
            max_allowed_intensity = d.Maximum, min_forced_intensity = d.Minimum, quick_messages = d.Quick,
            in_network = group != null, network_name = group?.Name ?? "", is_network_owner = group?.Owner == uid,
            network_members = (group?.Members ?? []).Where(id => SameMap(uid, id) && HasComp<Device>(id)).Select(id =>
            {
                var member = Comp<Device>(id);
                var state = Mood(id, member);
                return new { nickname = member.Alias, mood_color = state.Color, mood_text = state.Text, is_owner = group!.Owner == id };
            }),
            available_networks = _groups.Values.Where(g => SameMap(uid, g.Owner) && g.Members.Count < 10)
                .Select(g => new { name = g.Name, has_password = g.Password.Length > 0, @ref = g.Id }),
            relay_vibrations = d.RelayVibration, relay_edging = d.RelayEdging, relay_climax = d.RelayClimax,
            active_vibrations = links.Where(x => x.p.Vibrating).Select(x => new { @ref = x.p.Id, nickname = x.p.Alias,
                intensity = x.p.Intensity, pattern = x.p.Pattern }),
            has_remote_vibration = effective != null && effective != d, effective_intensity = effective?.Intensity ?? 0,
            effective_pattern = effective?.Pattern, public_privacy_mode = d.ShowNames ? "show_names" : "count_only",
            target_connected_count = partner?.Links.Count ?? 0, target_connected_names = partner?.ShowNames == true
                ? partner.Links.Where(id => id != uid && HasComp<Device>(id)).Select(id => Comp<Device>(id).Alias).ToArray() : null,
            our_remote_vibration_active = d.Vibrating,
        });
        if (!open && view.Last == json) return;
        view.Last = json;
        RaiseNetworkEvent(new PortalDeviceStateEvent(GetNetEntity(uid), view.Token, json, open), actor.PlayerSession);
    }

    private void OnPortalInput(PortalDeviceActionEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user || !_portalViews.TryGetValue(user, out var view) ||
            view.Token != ev.Session || ev.Payload is not { Length: <= 2048 } || ev.Action is not { Length: <= 48 }) return;
        if (ev.Action == "close" || !CanView(user, view)) { _portalViews.Remove(user); return; }
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrEmpty(ev.Payload) ? "{}" : ev.Payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            view.Notice = PortalCommand(user, view.Item, ev.Action, doc.RootElement) ? "" : "Проверьте доступ, режим и выбранное устройство.";
            SendPortal(user, view);
        }
        catch (JsonException) { }
    }

    private bool PortalCommand(EntityUid user, EntityUid uid, string op, JsonElement args)
    {
        string Read(string key) => args.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        int Number(string key) => args.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number &&
            v.TryGetInt32(out var value) ? value : -1;
        var d = Comp<Device>(uid);
        var briefs = IsBriefs(uid);
        var mode = Read("mode");
        var text = Read("text");
        var nick = CleanLabel(text);
        var pattern = Read("pattern");
        var index = Number("index") - 1;
        var level = Number("intensity");
        Guid.TryParse(Read("ref"), out var id);
        var selected = _devices.GetValueOrDefault(id);
        var peerId = Comp<LustWishStudioComponent>(uid).Peer;
        var peer = CompOrNull<Device>(peerId);
        var remote = peer is { RemoteControl: true } && PortalReady(uid, peerId!.Value);
        if (d.BlockUntil > _timing.CurTime && op != "trigger_safeword") return false;
        if (Passive(uid, d) && op is not ("trigger_safeword" or "set_safeword" or "toggle_safeword_enabled" or
            "toggle_dnd" or "disconnect_all" or "disconnect_one" or "send_quick_message" or "send_whisper" or
            "send_emote" or "add_blocked" or "remove_blocked" or "add_allowed" or "remove_allowed" or "clear_allowed"))
            return false;
        switch (op)
        {
            case "trigger_safeword": StopPortal(uid, d); return true;
            case "toggle_safeword_enabled": d.Listen = !d.Listen; break;
            case "set_safeword" when nick.Length is > 0 and <= 32: d.Safeword = nick; d.Listen = true; break;
            case "toggle_mount" when briefs && Wearer(uid) == null && d.Target != "mouth":
                d.Mount = !d.Mount;
                SetPortalTarget(uid, d, d.Target);
                break;
            case "set_disguise" when briefs && Wearer(uid) == null && !d.Mount && args.TryGetProperty("style", out _):
                var style = Read("style");
                if (style.Length != 0 && !PortalStyles(d).ContainsKey(style)) return false;
                d.Disguise = style;
                SyncStudio(uid, Comp<LustWishStudioComponent>(uid));
                break;
            case "set_target" when PortalTargets(uid, d).Contains(Read("target")):
                if (Wearer(uid) is { } wearer && !AvailableTarget(wearer, Read("target"))) return false;
                SetPortalTarget(uid, d, Read("target"));
                break;
            case "set_connection_mode" when briefs && mode is "private" or "public" or "group" or "disabled":
                if (mode == "group" && d.Group == null) return false;
                if (mode == "private" && d.Mode != mode) DisconnectAll(uid, d);
                d.Mode = mode;
                break;
            case "set_privacy_mode" when briefs: d.ShowNames = mode == "show_names"; break;
            case "toggle_dnd": d.Dnd = !d.Dnd; break;
            case "toggle_public_emotes": d.PublicEmotes = !d.PublicEmotes; break;
            case "toggle_edging": d.Edging = !d.Edging; break;
            case "set_device_nickname" when nick.Length is > 0 and <= 32:
                if (_devices.Values.Any(i => i != uid && Comp<Device>(i).Alias.Equals(nick, StringComparison.OrdinalIgnoreCase))) return false;
                d.Nick = nick; break;
            case "add_blocked" when nick.Length is > 0 and <= 32 && d.Blocked.Count < 40: d.Blocked.Add(nick); break;
            case "remove_blocked": d.Blocked.Remove(Read("nickname")); break;
            case "add_allowed" when nick.Length is > 0 and <= 32 && d.Allowed.Count < 40: d.Allowed.Add(nick); break;
            case "remove_allowed": d.Allowed.Remove(Read("nickname")); break;
            case "clear_allowed": d.Allowed.Clear(); break;
            case "connect" when !briefs && selected.IsValid(): return PairPortal(uid, selected, false);
            case "disconnect_one" when d.Links.Contains(selected): Disconnect(uid, d, selected); break;
            case "disconnect": case "disconnect_all": DisconnectAll(uid, d); break;
            case "set_control_mode" when briefs && mode is "self" or "partner":
                d.RemoteControl = mode == "partner";
                RefreshHandActions(uid, Comp<LustWishStudioComponent>(uid));
                d.Vibrating = false;
                foreach (var link in d.Links) Comp<Device>(link).Vibrating = false;
                break;
            case "toggle_intensity_lock" when briefs:
                d.Locked = !d.Locked;
                if (d.Locked)
                    foreach (var link in d.Links) Comp<Device>(link).Intensity = Math.Clamp(d.Intensity, d.Minimum, d.Maximum);
                break;
            case "set_intensity_limits" when briefs && Number("min") is >= 0 and <= 10 &&
                Number("max") is >= 1 and <= 10 && Number("min") <= Number("max"):
                d.Minimum = Number("min");
                d.Maximum = Number("max");
                foreach (var link in d.Links)
                {
                    var attached = Comp<Device>(link);
                    attached.Intensity = Math.Clamp(attached.Intensity, d.Minimum, d.Maximum);
                }
                break;
            case "toggle_vibration" when briefs && !d.RemoteControl && !Blocked(d):
            case "remote_vibrate" when remote:
                if (remote) d.Intensity = Math.Clamp(peer!.Locked ? peer.Intensity : d.Intensity, peer.Minimum, peer.Maximum);
                d.Vibrating = !d.Vibrating; d.Seconds = 0; break;
            case "set_intensity" when briefs && !d.RemoteControl && level is >= 1 and <= 10:
            case "set_remote_intensity" when remote && !peer!.Locked && level is >= 1 and <= 10:
                d.Intensity = remote ? Math.Clamp(level, peer!.Minimum, peer.Maximum) : level; break;
            case "set_pattern" when briefs && !d.RemoteControl && Waves.ContainsKey(pattern):
            case "set_remote_pattern" when remote && Waves.ContainsKey(pattern):
                d.Pattern = pattern; d.Seconds = 0; break;
            case "set_relay_intensity" when Number("relay") is >= 25 and <= 100: d.Relay = Number("relay"); break;
            case "toggle_relay_vibrations": d.RelayVibration = !d.RelayVibration; break;
            case "toggle_relay_edging": d.RelayEdging = !d.RelayEdging; break;
            case "toggle_relay_climax": d.RelayClimax = !d.RelayClimax; break;
            case "create_network" when d.Group == null && nick.Length is > 0 and <= 32 && Read("password").Length <= 40:
                if (_groups.Values.Any(g => g.Name.Equals(nick, StringComparison.OrdinalIgnoreCase))) return false;
                d.Group = new PortalGroup(nick, Read("password"), uid);
                _groups.Add(d.Group.Id, d.Group);
                break;
            case "join_network" when d.Group == null && _groups.TryGetValue(id, out var g) &&
                SameMap(uid, g.Owner) && g.Members.Count < 10 && g.Password == text:
                d.Group = g; g.Members.Add(uid); break;
            case "leave_network": LeaveGroup(uid, d); break;
            case "edit_quick_message" when index >= 0 && index < d.Quick.Length && text.Length is > 0 and <= 160:
                d.Quick[index] = text; break;
            case "send_quick_message" when index >= 0 && index < d.Quick.Length:
                return SendWhisper(uid, d, d.Quick[index], false, false);
            case "send_whisper": case "send_emote": case "network_broadcast":
                return SendWhisper(uid, d, text, op == "network_broadcast", op == "send_emote");
            default: return false;
        }
        if (Blocked(d)) d.Vibrating = false;
        ValidateLinks(uid, d);
        return true;
    }

    private bool SendWhisper(EntityUid uid, Device d, string text, bool group, bool emote)
    {
        if (d.Listen && text.Contains(d.Safeword, StringComparison.OrdinalIgnoreCase)) { StopPortal(uid, d); return true; }
        if (Blocked(d) || text.Length is 0 or > 160 || text.Any(char.IsControl) || d.NextMessage > _timing.CurTime) return false;
        var recipients = group ? d.Group?.Members : d.Links;
        if (recipients == null) return false;
        var sent = false;
        foreach (var id in recipients)
        {
            if (id == uid || !SameMap(uid, id) || !TryComp<Device>(id, out var peer) || Blocked(peer) ||
                !Accepts(d, peer) || !Accepts(peer, d) || Operator(id) is not { } target ||
                !TryComp<ActorComponent>(target, out var actor)) continue;
            var body = text.Replace("{me}", d.Alias).Replace("{partner}", peer.Alias)
                .Replace("{intensity}", d.Intensity.ToString()).Replace("{mood}", Mood(uid, d).Text);
            var message = $"[Portal · {d.Alias}] " + (emote ? $"*{body}*" : body);
            _portalChat.ChatMessageToOne(ChatChannel.Emotes, message, FormattedMessage.EscapeText(message),
                EntityUid.Invalid, false, actor.PlayerSession.Channel, Color.Plum);
            sent = true;
        }
        d.NextMessage = _timing.CurTime + TimeSpan.FromSeconds(1);
        return sent;
    }
}
