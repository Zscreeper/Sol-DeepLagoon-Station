using System.Linq;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Actions;
using Content.Shared.Hands.Components;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using static Content.Shared._DeepLagoon.LustWish.StudioKind;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    private readonly record struct Command(string Key, string Label, bool On = false);
    private static readonly string[] Patterns = ["steady", "pulse", "wave"];
    private static readonly string[] Feedback = ["bell", "flash", "off"];
    private static readonly int[] Timers = [0, 15, 60, 180];
    private static readonly float[] Scales = [1f, 1.15f, .85f];

    public static string CleanLabel(string source) => new string(source.Where(ch =>
        char.IsLetterOrDigit(ch) || " .,-+!?@#_()«»♥".Contains(ch)).Take(80).ToArray()).Trim();

    private string StudioStatus(EntityUid uid, LustWishStudioComponent c)
    {
        var lines = new List<string>();
        if (c.Label.Length > 0) lines.Add(c.Label);
        if (c.Labels.Length > c.Variant) lines.Add(L(c.Labels[c.Variant]));
        if (c.Kind is Lipstick or Wax or StudioKind.Filter) lines.Add($"{L("left")} {c.Remaining}");
        if (c.Kind == Test && c.Open) lines.Add(L(c.State));
        if (c.Furniture || c.Kind is Signal or VibroRing or Massager)
            lines.Add(L(c.Enabled || CompOrNull<LustWishAccessoryComponent>(uid)?.Active == true ? "on" : "off"));
        if (c.Kind == Collector)
        {
            if (c.Part.Length > 0) lines.Add(L(c.Part));
            if (CollectorIssue(uid, c) is { } issue) lines.Add(L("collector-" + issue));
        }
        if (c.Kind == Privacy)
            lines.Add($"{L("signs")} {c.Signs.Count(sign => !TerminatingOrDeleted(sign))} / 3");
        if (TryComp<LustWishPortalDeviceComponent>(uid, out var device))
        {
            lines.Add($"{L("portal-target")} · {Targets[device.Target]}");
            lines.Add(device.Links.Count == 0 ? L("no-peer") : $"{L("linked")} ({device.Links.Count})");
        }
        if (c.Kind == TagCollar) lines.Add(L(Feedback[c.Pattern]));
        if (c.Kind == FilterMask && c.Open) lines.Add(L("mute"));
        if (c.Kind == StageDisk && _containers.TryGetContainer(uid, Wardrobe, out var rack))
            foreach (var piece in rack.ContainedEntities) lines.Add(Name(piece));
        foreach (var slot in Sockets(c.Kind))
            if (Socket(uid, slot) is { } attachment)
            {
                lines.Add(Name(attachment));
                if (TryComp<LustWishStudioComponent>(attachment, out var part) && part.Kind == StudioKind.Filter)
                    lines.Add($"{L("left")} {part.Remaining}");
                if (_solutions.TryGetRefillableSolution(attachment, out _, out var solution))
                    lines.Add($"{solution.Volume} / {solution.MaxVolume}");
            }
        return string.Join("\n", lines);
    }

    private void InitializeItemActions()
    {
        SubscribeLocalEvent<LustWishStudioComponent, GetItemActionsEvent>(GrantHandActions);
        SubscribeLocalEvent<LustWishStudioComponent, LustWishCommandEvent>(OnHandCommand);
        SubscribeNetworkEvent<LustWishSetLabelEvent>(OnSetLabel);
        SubscribeLocalEvent<InteractionPanelPreferencesComponent, GetVerbsEvent<AlternativeVerb>>(OnWearerVerbs);
    }

    private EntityUid? Wearer(EntityUid uid) => CompOrNull<LustWishAccessoryComponent>(uid)?.Wearer;

    private bool CanOperate(EntityUid user, EntityUid item) =>
        Alive(user) && !TerminatingOrDeleted(item) && !EntityManager.IsQueuedForDeletion(item) &&
        _hands.IsHolding(user, item, out _) && _blocker.CanInteract(user, item) &&
        _blocker.CanConsciouslyPerformAction(user);

    private void GrantHandActions(Entity<LustWishStudioComponent> ent, ref GetItemActionsEvent ev)
    {
        if (!ev.InHands || ent.Comp.Furniture) return;
        UpdateHandActions(ev.User, ent.Owner, ent.Comp, ev);
    }

    private void RefreshHandActions(EntityUid uid, LustWishStudioComponent c)
    {
        if (c.Furniture || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid)) return;
        if (Wearer(uid) is { } wearer)
        {
            UpdateHandActions(wearer, uid, c);
            return;
        }
        var user = Transform(uid).ParentUid;
        if (HasComp<HandsComponent>(user) && _hands.IsHolding(user, uid, out _))
            UpdateHandActions(user, uid, c);
    }

    // Keep an action entity for each command on this specific item. A change of value must not
    // remove and re-add the action, which would move it out of the player's chosen hotbar slot.
    private void UpdateHandActions(EntityUid user, EntityUid item, LustWishStudioComponent c, GetItemActionsEvent? grant = null)
    {
        var commands = Commands(item, c).ToArray();
        if (grant == null)
        {
            foreach (var (key, old) in c.ItemActions)
                if (!commands.Any(command => command.Key == key) &&
                    TryComp<InstantActionComponent>(old, out var existing) && existing.AttachedEntity == user)
                    _actions.RemoveProvidedAction(user, item, old);
        }
        foreach (var command in commands)
        {
            EntityUid? id = c.ItemActions.TryGetValue(command.Key, out var saved) && Exists(saved) ? saved : null;
            var prototype = "ActionLustWish" + command.Key;
            if (grant != null)
                grant.AddAction(ref id, prototype);
            else if (!TryComp<InstantActionComponent>(id, out var action) || action.AttachedEntity != user)
                _actions.AddAction(user, ref id, prototype, item);

            if (id is not { } current) continue;
            c.ItemActions[command.Key] = current;
            if (Name(current) != command.Label)
                EntityManager.System<MetaDataSystem>().SetEntityName(current, command.Label);
            _actions.SetToggled(current, command.On);
        }
    }

    private void OnHandCommand(Entity<LustWishStudioComponent> ent, ref LustWishCommandEvent ev)
    {
        if (ev.Handled) return;
        var action = ev.Action.Owner;
        foreach (var (key, id) in ent.Comp.ItemActions)
        {
            if (id != action) continue;
            ev.Handled = ExecuteHandCommand(ev.Performer, ent.Owner, key);
            return;
        }
    }

    private bool UsableFilter(EntityUid mask) => Socket(mask, "filter") is { } filter &&
        TryComp<LustWishStudioComponent>(filter, out var part) && part.Remaining > 0;

    private void ApplyWearSettings(EntityUid uid, EntityUid wearer)
    {
        if (!TryComp<LustWishStudioComponent>(uid, out var c)) return;
        switch (c.Kind)
        {
            case FilterMask: c.Enabled = c.Armed && UsableFilter(uid); break;
            case SynTech: ScaleWearer(uid, wearer, Scales[c.ScaleStep]); break;
            case Sleepbag: c.Enabled = c.Armed; DropHeldItems(wearer); break;
            case Signal or VibroRing when c.Armed: StartDevice(wearer, uid, c, null); break;
        }
        SyncStudio(uid, c);
    }

    private bool CanUseItem(EntityUid user, EntityUid item) =>
        CanOperate(user, item) || Wearer(item) == user && Alive(user) && _blocker.CanConsciouslyPerformAction(user);

    private IEnumerable<Command> Commands(EntityUid item, LustWishStudioComponent c)
    {
        if (c.Kind is PortalBriefs or PortalHandset && TryComp<LustWishPortalDeviceComponent>(item, out var portal))
        {
            yield return new("Portal", L("portal"));
            if (PortalTargets(item, portal).Skip(1).Any())
                yield return new("PortalTarget", $"{L("portal-target")} · {Targets[portal.Target]}");
        }
        if (c.Kind == Pillow)
        {
            yield return new("PillowColor", L(c.Variant < 2 ? "pillow-pink" : "pillow-teal"));
            yield return new("PillowShape", L(c.Variant % 2 == 0 ? "pillow-round" : "pillow-square"));
            yield break;
        }
        if (c.Kind == Massager)
        {
            yield return new("Power", L(c.Enabled ? "halt" : "start"), c.Enabled);
            yield return new("Level", $"{L("level")} {c.Level} → {c.Level % 3 + 1}");
            yield break;
        }
        if (Wearer(item) == null)
        {
            foreach (var cmd in HandCommands(item, c)) yield return cmd;
            yield break;
        }

        if (c.IsCollar) yield return new("Label", L("engrave"));
        if (c.Kind == TagCollar)
        {
            yield return new("Feedback", $"{L("feedback")} · {L(Feedback[c.Pattern])}");
            if (c.Peer != null) yield return new("Unlink", L("unlink"));
        }
        if (c.Kind == FilterMask)
        {
            yield return new("Mute", L(c.Open ? "unmute" : "mute"), c.Open);
            yield return new("Scent", L(c.Enabled ? "no-scent" : "scent"), c.Enabled);
        }
        if (c.Kind == Sleepbag) yield return new("Inflate", L(c.Enabled ? "deflate" : "inflate"), c.Enabled);
        if (c.Kind == SynTech) yield return new("Scale", $"{L("scale")} · {(int)Math.Round(Scales[c.ScaleStep] * 100)}%");
        if (c.Kind == Strap) yield return new("Take", L(c.Peer == null ? "take" : "return"));
        if (c.Kind == Bindings) yield return new("Glow", L("glow"), c.Glow);
        if (c.Kind is Signal or VibroRing)
            foreach (var cmd in DeviceCommands(item, c, true)) yield return cmd;
        if (c.Kind is DualHarness or StudioKind.Double && c.Participant != null)
            yield return new("Detach", L("detach"));
        if (c.Labels.Length > 1 && c.Kind != Bindings)
            yield return new("Variant", $"{L("variant")} · {L(c.Labels[c.Variant])}");
    }

    private IEnumerable<Command> HandCommands(EntityUid item, LustWishStudioComponent c)
    {
        if (c.Kind == Remote && TryComp<LustWishRemoteComponent>(item, out var remote))
        {
            remote.Channels.RemoveAll(id => TerminatingOrDeleted(id) || EntityManager.IsQueuedForDeletion(id));
            if (remote.Device is not { } selected || !remote.Channels.Contains(selected))
                remote.Device = remote.Channels.Count > 0 ? remote.Channels[0] : null;
            if (remote.Device is not { } device) yield break;
            yield return new("Channel", $"{L("channel")} {remote.Channels.IndexOf(device) + 1}/{remote.Channels.Count} · {Name(device)}");
            if (TryComp<LustWishStudioComponent>(device, out var target) &&
                (target.Furniture || target.Kind is Signal or VibroRing))
            {
                foreach (var cmd in DeviceCommands(device, target, true)) yield return cmd;
            }
            else if (TryComp<LustWishAccessoryComponent>(device, out var gear) && gear.Electronic)
            {
                yield return new("Power", L(gear.Active ? "halt" : "start"), gear.Active);
                yield return new("Level", $"{L("level")} {gear.Intensity}");
                if (gear.Shock) yield return new("Pulse", Loc.GetString("dl-lustwish-op-pulse"));
            }
            yield return new("Forget", L("forget"));
            yield break;
        }

        if (c.Labels.Length > 1)
            yield return new("Variant", $"{L("variant")} · {L(c.Labels[c.Variant])}");
        if (c.IsCollar || c.Kind == Daki || c.Kind == Invitation && c.Label.Length == 0)
            yield return new("Label", L(c.Kind == Invitation ? "sign" : "engrave"));
        if (c.Kind is Signal or VibroRing or Poly or Paddle)
            foreach (var cmd in DeviceCommands(item, c, false)) yield return cmd;
        foreach (var slot in Sockets(c.Kind))
            if (Socket(item, slot) is { } part)
                yield return new("Eject" + slot, $"{L("remove")} · {Name(part)}");

        switch (c.Kind)
        {
            case Privacy: yield return new("Clear", L("clear")); break;
            case Test when !c.Open: yield return new("Test", L("test")); break;
            case Wax when c.Remaining > 0: yield return new("Light", L(c.Enabled ? "extinguish" : "light"), c.Enabled); break;
            case Lipstick when c.Remaining > 0: yield return new("Paint", $"{L("paint")} · {c.Remaining}"); break;
            case Sleepbag:
                yield return new("Fold", L(c.Open ? "fold" : "unfold"), c.Open);
                if (c.Open) yield return new("Inflate", L(c.Armed ? "deflate" : "inflate"), c.Armed);
                break;
            case FilterMask:
                yield return new("Mute", L(c.Open ? "unmute" : "mute"), c.Open);
                yield return new("Scent", L(c.Armed ? "no-scent" : "scent"), c.Armed);
                break;
            case TagCollar:
                yield return new("Feedback", $"{L("feedback")} · {L(Feedback[c.Pattern])}");
                if (c.Peer != null) yield return new("Unlink", L("unlink"));
                break;
            case Clicker:
                yield return new("Click", L("click"));
                yield return new("Range", $"{L("range")} · {(c.Open ? 3 : 12)}");
                if (c.Peer != null) yield return new("Unlink", L("unlink"));
                break;
            case SynTech: yield return new("Scale", $"{L("scale")} · {(int)Math.Round(Scales[c.ScaleStep] * 100)}%"); break;
            case Handle: yield return new("Return", L("return")); break;
            case Bindings: yield return new("Glow", L("glow"), c.Glow); break;
            case Daki: yield return new("Hug", L("hug")); break;
            case StageDisk:
                yield return new("Save", L("save"));
                yield return new("Change", L("change"));
                yield return new("Empty", L("empty"));
                break;
        }
    }

    private IEnumerable<Command> DeviceCommands(EntityUid uid, LustWishStudioComponent c, bool remote)
    {
        var level = CompOrNull<LustWishAccessoryComponent>(uid)?.Intensity ?? c.Level;
        if (c.Kind != Collector)
            yield return new("Level", $"{L("level")} {level} → {level % 3 + 1}");
        if (c.Kind is Poly or Paddle) yield break;
        if (c.Kind != Collector && c.Kind != Poly)
            yield return new("Pattern", $"{L("pattern")} · {L(Patterns[c.Pattern])}");
        yield return new("Timer", $"{L("timer")} · {(c.Timer == 0 ? "∞" : c.Timer + " s")}");
        if (c.Kind == Collector && c.Participant is { } occupant)
        {
            if (remote)
                yield return new("Source", $"{L("source")} · {(c.Part == "" ? "—" : L(c.Part))}");
            else
                foreach (var part in _arousal.ProducingParts(occupant))
                    if (part != "synthetic") yield return new("part-" + part, (c.Part == part ? "• " : "") + L(part));
        }
        var active = c.Kind is Signal or VibroRing
            ? remote ? CompOrNull<LustWishAccessoryComponent>(uid)?.Active == true : c.Armed
            : c.Enabled;
        yield return new("Power", L(active ? "halt" : "start"), active);
    }

    private bool ExecuteHandCommand(EntityUid user, EntityUid item, string key)
    {
        if (!CanUseItem(user, item) || !TryComp<LustWishStudioComponent>(item, out var c) ||
            !Commands(item, c).Any(cmd => cmd.Key == key)) return false;

        if (c.Kind == Remote && TryComp<LustWishRemoteComponent>(item, out var r))
        {
            if (key == "Channel" && r.Channels.Count > 0)
                r.Device = r.Channels[(r.Channels.IndexOf(r.Device ?? default) + 1) % r.Channels.Count];
            else if (key == "Forget")
            {
                r.Channels.Clear();
                r.Device = null;
            }
            else if (r.Device is { } device && r.Channels.Contains(device))
            {
                if (!RemoteInRange(user, device, r.Range))
                {
                    _popup.PopupEntity(L("out-of-range"), user, user);
                    return false;
                }
                if (TryComp<LustWishStudioComponent>(device, out var target) &&
                    (target.Furniture || target.Kind is Signal or VibroRing))
                    RunCommand(user, device, target, key, item);
                else if (TryComp<LustWishAccessoryComponent>(device, out var gear) && gear.Wearer is { } wearer)
                {
                    var op = key switch { "Level" => "mode", "Pulse" => "pulse", _ => "toggle" };
                    var value = key == "Level" ? (gear.Intensity % 3 + 1).ToString() : gear.Active ? "0" : "1";
                    Apply(user, wearer, device, item, op, gear.Slot, value, true);
                }
            }
        }
        else RunCommand(user, item, c, key);
        if (TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item)) return true;

        RefreshHandActions(item, c);
        if (key is "PillowColor" or "PillowShape" or "Channel" or "Level" or "Timer" or "Variant" or "Scale" or "PortalTarget" or "Range" or "Feedback" or "Source" or "Pattern" &&
            c.ItemActions.TryGetValue(key, out var action) && Exists(action))
            _popup.PopupEntity(Name(action), user, user);
        return true;
    }

    private bool CanControlFurniture(EntityUid user, EntityUid item, LustWishStudioComponent c) =>
        c.Furniture && !TerminatingOrDeleted(item) && !EntityManager.IsQueuedForDeletion(item) && Alive(user) &&
        _blocker.CanConsciouslyPerformAction(user) && (c.Participant == user ||
            _interaction.InRangeAndAccessible(user, item) && _blocker.CanInteract(user, item));

    private IEnumerable<Command> FurnitureCommands(EntityUid user, EntityUid uid, LustWishStudioComponent c)
    {
        foreach (var command in DeviceCommands(uid, c, false)) yield return command;
        if (c.Participant == null && Transform(uid).Anchored) yield return new("Pack", L("pack"));
        if (c.Participant != null && c.Participant != user) yield break;
        foreach (var slot in Sockets(c.Kind))
            if (Socket(uid, slot) is { } part)
                yield return new("Eject" + slot, $"{L("remove")} · {Name(part)}");
    }

    private void StudioVerbs(EntityUid uid, LustWishStudioComponent c, GetVerbsEvent<AlternativeVerb> e)
    {
        if (!e.CanAccess || !CanControlFurniture(e.User, uid, c)) return;
        foreach (var command in FurnitureCommands(e.User, uid, c))
        {
            e.Verbs.Add(new AlternativeVerb
            {
                Text = command.Label,
                Act = () =>
                {
                    if (!CanControlFurniture(e.User, uid, c) ||
                        !FurnitureCommands(e.User, uid, c).Contains(command)) return;
                    RunCommand(e.User, uid, c, command.Key);
                    if (c.Kind == Collector && command.Key == "Power" && c.Enabled && CollectorIssue(uid, c) is { } reason)
                        _popup.PopupEntity(L("collector-" + reason), e.User, e.User);
                },
            });
        }
    }

    private void OnWearerVerbs(EntityUid target, InteractionPanelPreferencesComponent appearance, GetVerbsEvent<AlternativeVerb> ev)
    {
        var user = ev.User;
        if (!ev.CanAccess || !Alive(user) || !Alive(target) || !Accessible(user, target)) return;
        if (user == target)
        {
            foreach (var (uid, _) in Attached(user))
            {
                if (!TryComp<LustWishStudioComponent>(uid, out var c)) continue;
                if (c.Kind == Strap)
                {
                    ev.Verbs.Add(new AlternativeVerb { Text = L(c.Peer == null ? "take" : "return"), Act = () =>
                    {
                        if (Wearer(uid) != user || !_blocker.CanInteract(user, uid)) return;
                        if (c.Peer == null) TakeHandle(uid, c, user);
                        else ReturnHandle(uid, c);
                    }});
                }
                if (c.Kind is DualHarness or StudioKind.Double && c.Participant != null)
                    ev.Verbs.Add(new AlternativeVerb { Text = $"{L("detach")} · {Name(uid)}", Act = () =>
                    {
                        if (Wearer(uid) == user) StopStudio(uid, c);
                    }});
            }
            return;
        }
        if (!ev.CanInteract) return;
        foreach (var carrier in new[] { user, target })
        {
            if (At(carrier, "outerClothing") is not { } uid || !TryComp<LustWishStudioComponent>(uid, out var c) ||
                c.Kind != DualHarness || c.Participant != null) continue;
            var other = carrier == user ? target : user;
            ev.Verbs.Add(new AlternativeVerb { Text = $"{L(carrier == user ? "offer" : "ride")} · {Name(target)}",
                Act = () => RunWithParticipants(carrier, other, uid, () => JoinPair(uid, c, carrier, other)) });
        }
    }

    private void OnSetLabel(LustWishSetLabelEvent ev, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } user || !TryGetEntity(ev.Item, out var item) ||
            item is not { } uid || !CanUseItem(user, uid) || !TryComp<LustWishStudioComponent>(uid, out var c) ||
            !Commands(uid, c).Any(o => o.Key == "Label") || ev.Text is not { Length: > 0 and <= 80 } ||
            c.Kind != Invitation && ev.Text.Length > 28) return;
        var text = CleanLabel(ev.Text);
        if (text.Length == 0) return;
        c.Label = c.Kind == Invitation ? $"{text}\n— {Name(user)}" : text;
        if (Wearer(uid) is { } wearer) Refresh(wearer);
        RefreshHandActions(uid, c);
    }

    private void RunCommand(EntityUid user, EntityUid uid, LustWishStudioComponent c, string key, EntityUid? remote = null)
    {
        var gear = CompOrNull<LustWishAccessoryComponent>(uid);
        if (key.StartsWith("Eject", StringComparison.Ordinal))
        {
            if (remote != null) return;
            StopStudio(uid, c);
            EjectAttachment(user, uid, key[5..]);
        }
        else if (key.StartsWith("part-", StringComparison.Ordinal) || key == "Source")
        {
            if (c.Participant is not { } occupant) return;
            var parts = _arousal.ProducingParts(occupant).Where(p => p != "synthetic").ToArray();
            if (parts.Length == 0) { _popup.PopupEntity(L("collector-unavailable"), user, user); return; }
            var part = key == "Source" ? parts[(Array.IndexOf(parts, c.Part) + 1) % parts.Length] : key[5..];
            if (!parts.Contains(part)) return;
            StopStudio(uid, c);
            c.Part = part;
        }
        else switch (key)
        {
            case "PillowColor": c.Variant ^= 2; break;
            case "PillowShape": c.Variant ^= 1; break;
            case "Power" when c.Kind == Massager:
                c.Enabled = !c.Enabled;
                c.Ticks = 0;
                _studioAudio.PlayPvs(new Robust.Shared.Audio.SoundPathSpecifier("/Audio/_DeepLagoon/LustWish/magicwand1.ogg"), uid);
                break;
            case "Level" when c.Kind == Massager: c.Level = c.Level % 3 + 1; break;
            case "Variant":
                if (gear?.Wearer != null) c.Variant = (c.Variant + 1) % c.Labels.Length;
                else ConfigureStudio(uid, (c.Variant + 1) % c.Labels.Length, "");
                break;
            case "Label":
                if (TryComp<ActorComponent>(user, out var actor))
                    RaiseNetworkEvent(new LustWishEditLabelEvent(GetNetEntity(uid), Name(uid), c.Label, c.Kind == Invitation), actor.PlayerSession);
                return;
            case "Clear":
                foreach (var sign in c.Signs) if (Exists(sign)) QueueDel(sign);
                c.Signs.Clear();
                break;
            case "Level":
                if (gear != null) gear.Intensity = gear.Intensity % 3 + 1;
                else c.Level = c.Level % 3 + 1;
                break;
            case "Pattern": c.Pattern = (c.Pattern + 1) % Patterns.Length; break;
            case "Timer": c.Timer = Timers[(Array.IndexOf(Timers, c.Timer) + 1) % Timers.Length]; break;
            case "Power":
                if (remote == null && gear?.Wearer == null && c.Kind is Signal or VibroRing) c.Armed = !c.Armed;
                else if (c.Enabled || gear?.Active == true) StopStudio(uid, c);
                else StartDevice(user, uid, c, remote);
                break;
            case "Pack": PackMachine(user, uid, c); return;
            case "Test":
                c.Open = true;
                c.State = TryComp<BlueMoonPhysiologyComponent>(user, out var state) && state.Pregnant ? "positive" : "negative";
                _popup.PopupEntity(L(c.State), user, user);
                break;
            case "Light":
                c.Enabled = !c.Enabled && c.Remaining > 0;
                _lights.SetEnabled(uid, c.Enabled);
                break;
            case "Paint":
                if (c.Remaining <= 0 || !_arousal.CanExposePart(user, "mouth")) return;
                c.Remaining--;
                c.Open = true;
                EnsureComp<LustWishParticipantComponent>(user).Lipstick = 1;
                _popup.PopupEntity(L("painted"), user, user);
                break;
            case "Fold": c.Open = !c.Open; if (!c.Open) c.Armed = false; break;
            case "Inflate":
                c.Armed = !c.Armed;
                if (gear?.Wearer != null) c.Enabled = c.Armed;
                break;
            case "Scent":
                if (gear?.Wearer == null) c.Armed = !c.Armed;
                else
                {
                    if (!c.Enabled && !UsableFilter(uid)) { _popup.PopupEntity(L("missing"), user, user); return; }
                    c.Enabled = c.Armed = !c.Enabled;
                }
                break;
            case "Detach": StopStudio(uid, c); break;
            case "Take":
                if (c.Peer == null) TakeHandle(uid, c, user);
                else ReturnHandle(uid, c);
                break;
            case "Mute": case "Range": c.Open = !c.Open; break;
            case "Feedback": c.Pattern = (c.Pattern + 1) % Feedback.Length; break;
            case "Unlink": UnlinkClicker(uid, c); break;
            case "Click": RingClicker(user, uid, c); return;
            case "Scale":
                c.ScaleStep = (c.ScaleStep + 1) % Scales.Length;
                if (gear?.Wearer is { } wearerId) ScaleWearer(uid, wearerId, Scales[c.ScaleStep]);
                break;
            case "Return": ReturnHandle(uid, c); return;
            case "Glow": c.Glow = !c.Glow; break;
            case "Hug":
                if (c.NextUse > _timing.CurTime) return;
                c.NextUse = _timing.CurTime + TimeSpan.FromSeconds(5);
                _arousal.AdjustArousal(user, user, -3);
                _popup.PopupEntity(L("hugged"), user, user);
                return;
            case "Save": case "Change": case "Empty": WardrobeAction(user, uid, c, key.ToLowerInvariant()); break;
            case "Portal": OpenPortal(user, uid); return;
            case "PortalTarget":
                var device = Comp<LustWishPortalDeviceComponent>(uid);
                var targets = PortalTargets(uid, device).ToArray();
                var next = targets[(Array.IndexOf(targets, device.Target) + 1) % targets.Length];
                SetPortalTarget(uid, device, next);
                break;
        }
        SyncStudio(uid, c);
        if (gear?.Wearer is { } wearer) SendWatchers(wearer);
    }
}
