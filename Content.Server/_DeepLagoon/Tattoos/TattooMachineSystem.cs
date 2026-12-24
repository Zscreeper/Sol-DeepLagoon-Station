using System.Linq;
using Content.Shared._DeepLagoon.Tattoos;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Enums;
using Content.Shared.Mind;
using Content.Shared.Paper;
using Content.Shared.Verbs;

namespace Content.Server._DeepLagoon.Tattoos;

/// <summary>Round-local tattooing. Profile tattoos are saved separately by the character editor.</summary>
public sealed partial class TattooMachineSystem : EntitySystem
{
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private INetConfigurationManager _cfg = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    private float _preferenceTimer;
    private readonly Dictionary<EntityUid, int> _revisions = new();
    private readonly Dictionary<Robust.Shared.Network.NetUserId, bool> _banStates = new();
    [Dependency] private Content.Server.Administration.Managers.IBanManager _bans = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<TattooMachineComponent, AfterInteractEvent>(OnInteract);
        SubscribeLocalEvent<HumanoidAppearanceComponent, GetVerbsEvent<InteractionVerb>>(OnDrawVerb);
        SubscribeLocalEvent<TattooMachineComponent, TattooMachineApplyMessage>(OnApply);
        SubscribeLocalEvent<TattooMachineComponent, ComponentShutdown>((uid, _, _) => _revisions.Remove(uid));
        SubscribeLocalEvent<HumanoidAppearanceComponent, PlayerAttachedEvent>((uid, comp, ev) => SyncPreference(uid, comp));
    }

    public bool TattoosAllowed(EntityUid uid)
    {
        ICommonSession? session = null;
        if (_players.TryGetSessionByEntity(uid, out var attached)) session = attached;
        else if (_mind.TryGetMind(uid, out _, out var mind) && mind.UserId is { } user
            && _players.TryGetSessionById(user, out var owner)) session = owner;
        if (session != null && session.Status != SessionStatus.Disconnected)
            return !EntityManager.System<TattooArtworkSystem>().IsBanned(session.UserId) && _cfg.GetClientCVar(session.Channel, TattooCVars.Enabled);
        // Preserve the last choice while disconnected; NPCs default to enabled.
        return !TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) || humanoid.TattoosEnabled;
    }

    private void SyncPreference(EntityUid uid, HumanoidAppearanceComponent humanoid)
    {
        var enabled = TattoosAllowed(uid);
        if (humanoid.TattoosEnabled == enabled) return;
        humanoid.TattoosEnabled = enabled;
        Dirty(uid, humanoid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _preferenceTimer += frameTime;
        if (_preferenceTimer < .25f) return;
        _preferenceTimer = 0;
        foreach (var user in _banStates.Keys.Where(user => !_players.TryGetSessionById(user, out _)).ToArray()) _banStates.Remove(user);
        foreach (var session in _players.Sessions)
        {
            var banned = EntityManager.System<TattooArtworkSystem>().IsBanned(session.UserId);
            if (_banStates.TryGetValue(session.UserId, out var previous) && previous != banned) _bans.SendRoleBans(session);
            _banStates[session.UserId] = banned;
        }
        var bodies = EntityQueryEnumerator<HumanoidAppearanceComponent>();
        while (bodies.MoveNext(out var uid, out var humanoid)) SyncPreference(uid, humanoid);
        var machines = EntityQueryEnumerator<TattooMachineComponent>();
        while (machines.MoveNext(out var uid, out var machine))
            if (machine.Artist is { } artist && machine.Target is { } target
                && (!TattoosAllowed(artist) || !TattoosAllowed(target))) _ui.CloseUis(uid);
    }

    private bool CanUse(EntityUid machine, EntityUid artist, EntityUid target) => Exists(target)
        && _hands.IsHolding(artist, machine, out _) && _interaction.InRangeUnobstructed(artist, target)
        && HasComp<HumanoidAppearanceComponent>(target) && TattoosAllowed(artist) && TattoosAllowed(target);

    public bool CanEditStoredInk(ICommonSession session, Tattoo basis)
    {
        if (session.AttachedEntity is not { } artist) return false;
        var machines = EntityQueryEnumerator<TattooMachineComponent>();
        while (machines.MoveNext(out var uid, out var machine))
            if (machine.Artist == artist && machine.Target is { } target && CanUse(uid, artist, target)
                && CurrentInk(machine, Comp<HumanoidAppearanceComponent>(target)).Any(t => t.Id == basis.Id
                    && t.NormalBitmap == basis.NormalBitmap && t.GlowBitmap == basis.GlowBitmap
                    && t.Strokes.Count == basis.Strokes.Count && t.Strokes.Zip(basis.Strokes).All(p => p.First.ContentEquals(p.Second)))) return true;
        return false;
    }

    private void OnInteract(EntityUid uid, TattooMachineComponent component, AfterInteractEvent args)
    {
        if (component.Washable || args.Handled || !args.CanReach || args.Target is not { } target || !CanUse(uid, args.User, target))
            return;
        OpenEditor(uid, component, args.User, target);
        args.Handled = true;
    }

    private void OnDrawVerb(EntityUid target, HumanoidAppearanceComponent humanoid, GetVerbsEvent<InteractionVerb> args)
    {
        EntityManager.System<PenDrawingWashSystem>().AddPourVerb(target, args);
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } pen
            || !TryComp<TattooMachineComponent>(pen, out var machine) || !machine.Washable || !CanUse(pen, args.User, target)) return;
        var artist = args.User;
        args.Verbs.Add(new InteractionVerb { Text = Loc.GetString("dl-pen-draw-verb"),
            Act = () => { if (CanUse(pen, artist, target)) OpenEditor(pen, machine, artist, target); } });
    }

    private static List<Tattoo> CurrentInk(TattooMachineComponent machine, HumanoidAppearanceComponent humanoid)
        => machine.Washable ? humanoid.PenDrawings : humanoid.Tattoos;

    private string PenColor(EntityUid pen) => TryComp<StampComponent>(pen, out var stamp) ? stamp.StampedColor.ToHex() : "#333333FF";

    private void OpenEditor(EntityUid uid, TattooMachineComponent component, EntityUid artist, EntityUid target)
    {
        _ui.CloseUis(uid);
        component.Target = target;
        component.Artist = artist;
        _revisions[uid] = _revisions.GetValueOrDefault(uid) + 1;
        Publish(uid, component);
        _ui.TryOpenUi(uid, TattooMachineUiKey.Key, artist);
    }

    private void OnApply(EntityUid uid, TattooMachineComponent component, TattooMachineApplyMessage args)
    {
        if (component.Target is not { } target || component.Artist != args.Actor || !CanUse(uid, args.Actor, target))
        {
            _ui.CloseUis(uid);
            return;
        }
        var humanoid = Comp<HumanoidAppearanceComponent>(target);
        var current = CurrentInk(component, humanoid);
        if (args.UiKey is not TattooMachineUiKey.Key || args.Revision != _revisions.GetValueOrDefault(uid)
            || args.Tattoos == null || args.Tattoos.Count > Tattoo.MaxTattoos
            || args.Tattoos.Any(t => t == null || !t.IsValid()) || args.Tattoos.Select(t => t.Id).Distinct().Count() != args.Tattoos.Count)
        {
            Publish(uid, component, "Рисунок изменился или превышен лимит. Повторите действие.");
            return;
        }
        if (!_players.TryGetSessionByEntity(args.Actor, out var artistSession)
            || args.Tattoos.Any(t => !EntityManager.System<TattooArtworkSystem>().Accept(artistSession.UserId, t, current)))
        {
            Publish(uid, component, "Сервер не подтвердил происхождение рисунка. Завершите рисование или импорт повторно.");
            return;
        }
        // Check every changed AND removed tattoo. Covered/missing skin cannot be tattooed or erased.
        var changed = current.Where(old => !args.Tattoos.Any(next => old.ContentEquals(next)))
            .Concat(args.Tattoos.Where(next => !current.Any(old => old.ContentEquals(next))));
        if (changed.Any(t => humanoid.HiddenLayers.ContainsKey(t.BodyPart) || humanoid.PermanentlyHidden.Contains(t.BodyPart)
            || !TattooBody.Allows(humanoid, t.BodyPart, _prototypes)))
        {
            Publish(uid, component, "Эта часть тела закрыта одеждой, отсутствует или не допускает татуировки.");
            return;
        }
        var nextInk = Tattoo.Sanitize(args.Tattoos);
        var otherInk = component.Washable ? humanoid.Tattoos : humanoid.PenDrawings;
        if (nextInk.Any(t => otherInk.Any(other => other.Id == t.Id)))
        {
            Publish(uid, component, "Этот рисунок принадлежит другому редактору. Создайте новый рисунок.");
            return;
        }
        if (component.Washable)
        {
            var authority = EntityManager.System<TattooArtworkSystem>();
            nextInk = nextInk.Select(t => current.Any(old => old.ContentEquals(t)) ? t
                : authority.ColorPenDrawing(artistSession.UserId, t, PenColor(uid))).ToList();
            humanoid.PenDrawings = nextInk;
        }
        else humanoid.Tattoos = nextInk;
        Dirty(target, humanoid);
        RefreshEditors(target, component.Washable);
    }

    // Washing and other artists invalidate pending bakes as well as ordinary edits.
    public void RefreshEditors(EntityUid target, bool washable)
    {
        var machines = EntityQueryEnumerator<TattooMachineComponent>();
        while (machines.MoveNext(out var uid, out var machine))
        {
            if (machine.Target != target || machine.Washable != washable) continue;
            _revisions[uid] = _revisions.GetValueOrDefault(uid) + 1;
            Publish(uid, machine);
        }
    }

    private void Publish(EntityUid uid, TattooMachineComponent component, string status = "")
    {
        if (component.Target is not { } target || !TryComp<HumanoidAppearanceComponent>(target, out var humanoid)) return;
        _ui.SetUiState(uid, TattooMachineUiKey.Key,
            new TattooMachineState(GetNetEntity(target), Tattoo.Sanitize(CurrentInk(component, humanoid)), status)
            { Revision = _revisions.GetValueOrDefault(uid), Washable = component.Washable, InkColor = PenColor(uid) });
    }
}
