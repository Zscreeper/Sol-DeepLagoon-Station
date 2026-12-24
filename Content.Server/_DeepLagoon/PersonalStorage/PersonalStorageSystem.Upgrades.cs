using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server.Storage.Components;
using Content.Server.Storage.EntitySystems;
using Content.Shared._DeepLagoon.PersonalStorage;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Interaction;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Storage.Components;
using Content.Shared.Verbs;
using Robust.Server.Player;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using StorageClock = System.Diagnostics.Stopwatch;

namespace Content.Server._DeepLagoon.PersonalStorage;

public sealed partial class PersonalStorageSystem
{
    [Dependency] private IPlayerManager _storagePlayers = default!;
    private readonly Queue<EntityUid> _magnetSchedule = new();
    private TimeSpan _nextMagnetScan;

    private void InitializeUpgrades()
    {
        SubscribeLocalEvent<PersonalStorageUpgradeBundleComponent, MapInitEvent>(OnUpgradeBundle,
            after: new[] { typeof(StorageSystem) });
        SubscribeLocalEvent<PersonalStorageUpgradeableComponent, InteractUsingEvent>(OnUpgrade,
            before: new[] { typeof(SharedStorageSystem) });
        SubscribeLocalEvent<PersonalStorageTerminalComponent, ComponentStartup>((uid, _, _) => _magnetSchedule.Enqueue(uid));
        SubscribeLocalEvent<PersonalStorageTerminalComponent, ActivateInWorldEvent>(OnTerminalActivate,
            before: new[] { typeof(EntityStorageSystem), typeof(SharedStorageSystem) });
        SubscribeLocalEvent<PersonalStorageTerminalComponent, GetVerbsEvent<ActivationVerb>>((uid, comp, ev) =>
        {
            if (!ev.CanAccess || !ev.CanInteract || GetContext(uid, ev.User) == null) return;
            ev.Verbs.Add(new ActivationVerb { Text = Loc.GetString("dl-storage-title"), Act = () => _ui.OpenUi(uid, PersonalStorageUiKey.Key, ev.User) });
        });
    }

    private void OnUpgradeBundle(EntityUid uid, PersonalStorageUpgradeBundleComponent component, MapInitEvent args)
    {
        if (!TryComp<EntityStorageComponent>(uid, out var storage)) return;
        // A parked/recovered bundle may contain only one half of the pair. Preserve
        // its existing link; map initialization must not disconnect the extracted half.
        var link = Guid.Empty;
        foreach (var item in storage.Contents.ContainedEntities)
        {
            if (TryComp<PersonalStorageUpgradeComponent>(item, out var savedKit) && savedKit.Link != Guid.Empty) link = savedKit.Link;
            if (TryComp<PersonalStorageTransporterComponent>(item, out var savedDevice) && savedDevice.Link != Guid.Empty) link = savedDevice.Link;
        }
        if (link == Guid.Empty) link = Guid.NewGuid();
        foreach (var item in storage.Contents.ContainedEntities)
        {
            if (TryComp<PersonalStorageUpgradeComponent>(item, out var kit) && kit.Link == Guid.Empty) kit.Link = link;
            if (TryComp<PersonalStorageTransporterComponent>(item, out var transporter) && transporter.Link == Guid.Empty) transporter.Link = link;
        }
    }

    private void OnUpgrade(EntityUid uid, PersonalStorageUpgradeableComponent component, InteractUsingEvent args)
    {
        if (args.Handled || EntityManager.IsQueuedForDeletion(args.Used) || !TryComp<PersonalStorageUpgradeComponent>(args.Used, out var kit)) return;
        args.Handled = true;
        string? failure = null;
        if (kit.Link == Guid.Empty || HasComp<PersonalStorageTerminalComponent>(uid)) failure = "dl-storage-upgrade-invalid";
        else if (!TryComp<ActorComponent>(args.User, out var actor) || Transform(uid).GridUid is not { } grid ||
                 TryComp<ShipOwnershipComponent>(grid, out var ownership) && ownership.OwnerUserId != actor.PlayerSession.UserId)
            failure = "dl-storage-upgrade-not-owner";
        else if (!_interaction.InRangeUnobstructed(args.User, uid)) return;
        else if (TryComp<EntityStorageComponent>(uid, out var physical) && physical.Contents.ContainedEntities.Count != 0 ||
                 TryComp<StorageComponent>(uid, out var storage) && storage.Container.ContainedEntities.Count != 0)
            failure = "dl-storage-upgrade-not-empty";
        if (failure != null)
        {
            _popup.PopupEntity(Loc.GetString(failure), uid, args.User);
            return;
        }

        var user = Comp<ActorComponent>(args.User).PlayerSession.UserId.UserId;
        var terminal = EnsureComp<PersonalStorageTerminalComponent>(uid);
        terminal.StorageOwner = user;
        terminal.Link = kit.Link;
        var devices = EntityQueryEnumerator<PersonalStorageTransporterComponent>();
        while (devices.MoveNext(out _, out var device))
            if (device.Link == kit.Link) device.StorageOwner = user;
        // The empty ordinary compartment becomes a private access point. Keeping its
        // storage handlers would expose a second, public inventory through ordinary verbs.
        _ui.CloseUis(uid);
        RemComp<StorageComponent>(uid);
        RemComp<EntityStorageComponent>(uid);
        _ui.SetUi(uid, PersonalStorageUiKey.Key, new InterfaceData("PersonalStorageTerminalBoundUserInterface"));
        EntityManager.System<Robust.Shared.GameObjects.MetaDataSystem>().SetEntityName(uid,
            Loc.GetString("dl-storage-bluespace-name", ("name", Name(uid))));
        QueueDel(args.Used);
        _popup.PopupEntity(Loc.GetString("dl-storage-upgraded"), uid, args.User);
    }

    private bool IsOwnedTerminal(EntityUid uid, Guid user) =>
        TryComp<PersonalStorageTerminalComponent>(uid, out var terminal) &&
        terminal.Link != Guid.Empty && terminal.StorageOwner == user;

    private void OnTerminalActivate(EntityUid uid, PersonalStorageTerminalComponent component, ActivateInWorldEvent args)
    {
        if (args.Handled || component.StorageOwner == Guid.Empty) return;
        args.Handled = true;
        if (GetContext(uid, args.User) == null)
        {
            _popup.PopupEntity(Loc.GetString("dl-storage-owner-only"), uid, args.User);
            return;
        }
        _ui.OpenUi(uid, PersonalStorageUiKey.Key, args.User);
    }

    /// <summary>
    /// No radius-wide materialization or sorting: walk at most 16 grid children per global slice.
    /// A busy or crowded ship is scanned over many frames. At most one transfer per five seconds
    /// per terminal goes through the existing time-budgeted, durable deposit transaction.
    /// </summary>
    private void UpdateMagnets()
    {
        if (!Available || _timing.RealTime < _nextMagnetScan || !_magnetSchedule.TryDequeue(out var uid)) return;
        _nextMagnetScan = _timing.RealTime + TimeSpan.FromSeconds(.25);
        if (TerminatingOrDeleted(uid) || !TryComp<PersonalStorageTerminalComponent>(uid, out var terminal)) return;
        _magnetSchedule.Enqueue(uid);
        if (!terminal.MagnetEnabled || terminal.StorageOwner == Guid.Empty || _busy.Contains(terminal.StorageOwner) ||
            _timing.RealTime < terminal.NextMagnet || MetaData(uid).EntityPaused ||
            Transform(uid).GridUid is not { } grid || !_storagePlayers.TryGetSessionById(new(terminal.StorageOwner), out var session) ||
            session.AttachedEntity is not { } actor || !TryComp<RecoveryBodyComponent>(actor, out var body) || body.User != terminal.StorageOwner)
            return;
        if (terminal.Scan == null || terminal.ScanGrid != grid)
        {
            terminal.Scan = Transform(grid).ChildEnumerator;
            terminal.ScanGrid = grid;
        }
        var scan = terminal.Scan.Value;
        var started = StorageClock.GetTimestamp();
        try
        {
            for (var i = 0; i < 16 && StorageClock.GetElapsedTime(started).TotalMilliseconds < .25; i++)
            {
                if (!scan.MoveNext(out var candidate)) { terminal.Scan = null; return; }
                terminal.Scan = scan;
                if (terminal.MagnetRejected.GetValueOrDefault(candidate) > _timing.RealTime ||
                    !MagnetCanReach(uid, candidate) || PersonalStorageCapture.Forbidden(EntityManager, candidate) || _reserved.Contains(candidate)) continue;
                var context = new Context(uid, actor, session, body.Profile, body.Slot,
                    _cfg.GetCVar(RecoveryCVars.Scope), _recovery.RunIdentity) { Magnet = true };
                terminal.NextMagnet = _timing.RealTime + TimeSpan.FromSeconds(5);
                // Removing a child invalidates the HashSet enumerator. Restart on the next scan.
                terminal.Scan = null;
                Start(context, Guid.NewGuid(), work => Deposit(work, candidate));
                return;
            }
        }
        catch (InvalidOperationException)
        {
            // Grid contents changed between slices. Never restart and rescan in the same frame.
            terminal.Scan = null;
        }
    }

    private bool MagnetCanReach(EntityUid terminal, EntityUid target)
    {
        if (target == terminal || TerminatingOrDeleted(target) ||
            Transform(target).Anchored || Transform(target).GridUid != Transform(terminal).GridUid ||
            _containers.IsEntityOrParentInContainer(target)) return false;
        var origin = _transform.GetMapCoordinates(terminal);
        var destination = _transform.GetMapCoordinates(target);
        return origin.MapId == destination.MapId && (origin.Position - destination.Position).LengthSquared() <= 9 &&
            // Raycast toward the wall mount so only its mounting wall, and only from
            // its accessible side, receives the normal wall-mount exemption.
            _interaction.InRangeUnobstructed(destination, terminal, range: 3, predicate: entity => entity == target);
    }

    private bool DepositCanReach(Context context, EntityUid target) => context.Magnet
        ? MagnetCanReach(context.Console, target)
        : _interaction.InRangeUnobstructed(context.Actor, target);

    private string StorageCategory(string id)
    {
        if (!IoCManager.Resolve<IPrototypeManager>().TryIndex<EntityPrototype>(id, out var prototype)) return "equipment";
        if (prototype.TryGetComponent<StorageComponent>(out _) || prototype.TryGetComponent<EntityStorageComponent>(out _)) return "container";
        if (prototype.TryGetComponent<Content.Shared.Clothing.Components.ClothingComponent>(out _)) return "gear";
        if (prototype.TryGetComponent<Content.Shared.Stacks.StackComponent>(out _)) return "material";
        return "equipment";
    }
}
