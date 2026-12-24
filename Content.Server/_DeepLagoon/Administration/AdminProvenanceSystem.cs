using System.Globalization;
using Content.Server.Administration.Managers;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Stacks;
using Robust.Server.Console;
using Robust.Server.GameObjects;
using Robust.Server.ViewVariables;
using Robust.Shared.Placement;
using Robust.Shared.Player;
using Robust.Shared.Network;

namespace Content.Server._DeepLagoon.Administration;

public sealed class AdminProvenanceSystem : EntitySystem
{
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private AdminCashProvenanceSystem _cashProvenance = default!;
    [Dependency] private IServerConsoleHost _console = default!;
    [Dependency] private ISharedPlayerManager _players = default!;

    private readonly Dictionary<EntityUid, GridEditorOrigin> _removedGridEditorOrigins = new();
    private readonly List<EntityUid> _restoreGridEditorOrigins = new();

    private readonly record struct GridEditorOrigin(NetUserId Editor, string Name, DateTime Time, Guid EditId);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlacementEntityEvent>(OnPlacement);
        SubscribeLocalEvent<ViewVariablesModifiedEvent>(OnModified);
        SubscribeLocalEvent<AdminProvenanceComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<GridEditorOriginComponent, ExaminedEvent>(OnGridEditorExamined);
        SubscribeLocalEvent<GridEditorOriginComponent, ComponentRemove>(OnGridEditorOriginRemoved);
        EntityManager.EntityInitialized += OnInitialized;
    }

    public override void Shutdown()
    {
        EntityManager.EntityInitialized -= OnInitialized;
        _removedGridEditorOrigins.Clear();
        base.Shutdown();
    }

    private void OnPlacement(PlacementEntityEvent ev)
    {
        if (ev.PlacementEventAction != PlacementEventAction.Create ||
            !_players.TryGetSessionById(ev.PlacerNetUserId, out var player) ||
            !_admins.IsAdmin(player))
            return;

        foreach (var (entity, _) in ev.Entities)
        {
            RecordSpawn(entity, player);

            // A console spawn raises the same event inside its execution context.
            if (_console.ExecutingSession == null &&
                !TerminatingOrDeleted(entity) &&
                TryComp<StackComponent>(entity, out var stack) &&
                stack.StackTypeId.Id == "Credit" && stack.Count > 0)
            {
                _cashProvenance.EnsureProvenance(entity).Portions.Add(new AdminCashPortion
                {
                    Spawner = player.UserId,
                    Name = player.Name,
                    Units = stack.Count,
                });
            }
        }
    }

    private void OnInitialized(Entity<MetaDataComponent> entity)
    {
        // The engine restores this context in finally, including nested commands and sudo.
        if (_console.ExecutingSession is { } player)
            RecordSpawn(entity.Owner, player);
    }

    private void RecordSpawn(EntityUid uid, ICommonSession player)
    {
        if (!_admins.IsAdmin(player) || TerminatingOrDeleted(uid))
            return;

        var provenance = EnsureComp<AdminProvenanceComponent>(uid);
        if (provenance.SpawnedAt != null)
            return;

        provenance.SpawnedBy = player.UserId;
        provenance.SpawnedByName = player.Name;
        provenance.SpawnedAt = DateTime.UtcNow;
        EntityManager.System<Content.Shared._DeepLagoon.Reconstruction.SharedReconstructionSystem>()
            .Record(Content.Shared._DeepLagoon.Reconstruction.TraceKind.Origin, player.AttachedEntity, uid,
                detail: "создано администратором", user: player.UserId.UserId);
    }

    private void OnModified(ViewVariablesModifiedEvent ev)
    {
        RestoreGridEditorOrigin(ev.Entity);
        if (TerminatingOrDeleted(ev.Entity) ||
            !_players.TryGetSessionById(ev.User, out var player) ||
            !_admins.IsAdmin(player))
            return;

        var provenance = EnsureComp<AdminProvenanceComponent>(ev.Entity);
        provenance.ModifiedBy = player.UserId;
        provenance.ModifiedByName = player.Name;
        provenance.ModifiedAt = DateTime.UtcNow;
    }

    private void OnExamined(EntityUid uid, AdminProvenanceComponent component, ExaminedEvent args)
    {
        if (!CanInspectOrigin(args.Examiner))
            return;

        // Plain text prevents account names from injecting examine markup.
        if (component.SpawnedAt is { } spawnedAt && component.SpawnedByName is { } spawnedBy)
            args.PushText(Loc.GetString("admin-provenance-spawned",
                ("admin", spawnedBy), ("time", FormatTime(spawnedAt))));

        if (component.ModifiedAt is { } modifiedAt && component.ModifiedByName is { } modifiedBy)
            args.PushText(Loc.GetString("admin-provenance-modified",
                ("admin", modifiedBy), ("time", FormatTime(modifiedAt))));
    }

    internal void RecordGridEditorPlacement(EntityUid uid, ICommonSession player, DateTime time, Guid editId)
    {
        if (!TerminatingOrDeleted(uid))
            SetGridEditorOrigin(uid, new(player.UserId, player.Name, time, editId));
    }

    private void OnGridEditorExamined(EntityUid uid, GridEditorOriginComponent component, ExaminedEvent args)
    {
        if (component.EditId == Guid.Empty || !CanInspectOrigin(args.Examiner))
            return;

        args.PushText(Loc.GetString("admin-provenance-grid-editor",
            ("admin", component.EditorName), ("time", FormatTime(component.InstalledAt)),
            ("edit", component.EditId.ToString("N"))));
    }

    private bool CanInspectOrigin(EntityUid examiner)
        => TryComp<GhostComponent>(examiner, out var ghost) && ghost.CanGhostInteract &&
            TryComp<ActorComponent>(examiner, out var actor) && _admins.IsAdmin(actor.PlayerSession);

    private void OnGridEditorOriginRemoved(EntityUid uid, GridEditorOriginComponent component, ComponentRemove args)
    {
        if (component.EditId != Guid.Empty && !TerminatingOrDeleted(uid))
            _removedGridEditorOrigins.TryAdd(uid,
                new(component.Editor, component.EditorName, component.InstalledAt, component.EditId));
    }

    private void RestoreGridEditorOrigin(EntityUid uid)
    {
        // The console and VV notify after detaching components. Restore within that command;
        // other ECS callers that remove components are covered by the update below.
        if (_removedGridEditorOrigins.Remove(uid, out var origin) && !TerminatingOrDeleted(uid))
            SetGridEditorOrigin(uid, origin);
    }

    private void SetGridEditorOrigin(EntityUid uid, GridEditorOrigin origin)
    {
        var component = EnsureComp<GridEditorOriginComponent>(uid);
        component.Editor = origin.Editor;
        component.EditorName = origin.Name;
        component.InstalledAt = origin.Time;
        component.EditId = origin.EditId;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_removedGridEditorOrigins.Count == 0)
            return;

        _restoreGridEditorOrigins.AddRange(_removedGridEditorOrigins.Keys);
        foreach (var uid in _restoreGridEditorOrigins)
            RestoreGridEditorOrigin(uid);
        _restoreGridEditorOrigins.Clear();
    }

    private static string FormatTime(DateTime time)
        => time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
}
