using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared._NF.CCVar;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Content.Shared.Mind.Components;
using Content.Shared.Roles;
using Content.Server.Ghost;

namespace Content.Server._NF.CryoSleep;

public sealed partial class CryoSleepSystem
{
    // Slot indices can be reused. A profile generation is stable only until deletion
    // and is intentionally scoped to this round, including reconnects.
    private readonly Dictionary<(NetUserId User, int Slot), Guid> _roundCharacterIds = new();
    private readonly Dictionary<EntityUid, (NetUserId User, Guid Id)> _bodyCharacters = new();
    private readonly HashSet<Guid> _usedCharacters = new();
    private readonly HashSet<NetUserId> _characterReentryPermissions = new();
    // Death history is not permission to spawn again. Keep an owner-local index
    // of the actual original bodies and minds until deep sleep or round cleanup.
    private readonly HashSet<Guid> _deadCharacters = new();
    private readonly Dictionary<NetUserId, Dictionary<Guid, (EntityUid Body, EntityUid? Mind)>> _registeredBodies = new();

    private void InitCharacterLifecycle()
    {
        SubscribeLocalEvent<CryoTrackedCharacterComponent, MobStateChangedEvent>(OnTrackedCharacterStateChanged);
        SubscribeNetworkEvent<CryoCharacterDeepSleepRequest>(OnCharacterDeepSleepRequest);
    }

    public Guid GetRoundCharacterId(NetUserId user, int slot)
    {
        var key = (user, slot);
        if (!_roundCharacterIds.TryGetValue(key, out var id))
            _roundCharacterIds[key] = id = Guid.NewGuid();
        return id;
    }

    public void ForgetCharacterSlot(NetUserId user, int slot)
    {
        // Old bodies keep their original identity and remain separately wakeable.
        // Editing a profile never calls this method.
        _roundCharacterIds.Remove((user, slot));
    }

    public void RegisterCharacterSlot(EntityUid body, NetUserId user, int slot)
    {
        // Consume only after a replacement body has actually spawned. Keep old
        // bodies under their old identity so their cleanup cannot unlock this one.
        if (_characterReentryPermissions.Remove(user))
            ForgetCharacterSlot(user, slot);

        var id = GetRoundCharacterId(user, slot);
        _bodyCharacters[body] = (user, id);
        RememberBodyMind(body);
        EnsureComp<CryoTrackedCharacterComponent>(body);
        _usedCharacters.Add(id);
        if (!_registeredBodies.TryGetValue(user, out var registered))
            _registeredBodies[user] = registered = new();
        EntityUid? originalMind = _mind.TryGetMind(body, out var mindId, out _) ? mindId : null;
        registered[id] = (body, originalMind);
        if (_mobSystem.IsDead(body))
            _deadCharacters.Add(id);
    }

    private Guid? GetBodyCharacterId(EntityUid body, NetUserId user)
    {
        return _bodyCharacters.TryGetValue(body, out var info) && info.User == user
            ? info.Id : null;
    }

    public bool TryGetBodyCharacterSlot(EntityUid body, NetUserId user, out int slot)
    {
        slot = -1;
        if (!_bodyCharacters.TryGetValue(body, out var identity) || identity.User != user) return false;
        foreach (var (key, id) in _roundCharacterIds)
        {
            if (key.User != user || id != identity.Id) continue;
            slot = key.Slot;
            return true;
        }
        return false;
    }

    public string? GetCharacterSpawnBlock(NetUserId user, int slot)
    {
        if (_characterReentryPermissions.Contains(user))
            return null;

        var id = GetRoundCharacterId(user, slot);
        if (!_usedCharacters.Contains(id))
            return null;

        if (_storedBodies.TryGetValue(user, out var bodies))
        {
            foreach (var body in bodies)
            {
                if (body.CharacterId == id && !TerminatingOrDeleted(body.Body) && _mobSystem.IsAlive(body.Body))
                    return "cryo-character-already-stored";
            }
        }

        if (_deadCharacters.Contains(id) &&
            (!_registeredBodies.TryGetValue(user, out var registered) ||
             !registered.TryGetValue(id, out var record) ||
             TerminatingOrDeleted(record.Body) || _mobSystem.IsDead(record.Body)))
            return "cryo-character-dead";

        // Also blocks abandoning a living body, deleting it, or using a ghost role
        // to create another copy. Revival of the original body is unaffected.
        return "cryo-character-already-played";
    }

    /// <summary>Allows one successful character spawn this round; repeated grants do not stack.</summary>
    public void AllowCharacterReentry(NetUserId user)
    {
        _characterReentryPermissions.Add(user);
    }

    private void OnTrackedCharacterStateChanged(
        EntityUid uid,
        CryoTrackedCharacterComponent comp,
        MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead &&
            _bodyCharacters.TryGetValue(uid, out var info))
        {
            _deadCharacters.Add(info.Id);
        }
    }

    private void OnCharacterDeepSleepRequest(CryoCharacterDeepSleepRequest message, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!_gameTicker.CanWakeFromCryoLobby(session))
            return;

        if (!_configurationManager.GetCVar(NFCCVars.CryoReturnEnabled) ||
            !_storedBodies.TryGetValue(session.UserId, out var bodies))
        {
            RaiseNetworkEvent(new WakeupRequestMessage.Response(ReturnToBodyStatus.DeepSleepDenied), session);
            return;
        }

        var index = bodies.FindIndex(body => body.Id == message.Id);
        if (index < 0)
        {
            RaiseNetworkEvent(new WakeupRequestMessage.Response(ReturnToBodyStatus.DeepSleepDenied), session);
            return;
        }

        var stored = bodies[index];
        if (TerminatingOrDeleted(stored.Body) || Transform(stored.Body).MapUid != _storageMap ||
            !_mobSystem.IsAlive(stored.Body) ||
            (TryComp<MindComponent>(stored.Mind, out var mind) &&
                ((mind.UserId is { } owner && owner != session.UserId) ||
                 (mind.CurrentEntity is { } current && !HasComp<GhostComponent>(current)))))
        {
            RaiseNetworkEvent(new WakeupRequestMessage.Response(ReturnToBodyStatus.DeepSleepDenied), session);
            return;
        }

        // Remove the wake-up record first: duplicate or stale requests cannot wake
        // the body, delete it twice, or release a newer profile's spawn lock.
        bodies.RemoveAt(index);
        if (bodies.Count == 0)
            _storedBodies.Remove(session.UserId);

        _bodyCharacters.Remove(stored.Body);
        _bodyMinds.Remove(stored.Body);

        // Delete synchronously before releasing the spawn lock. Do not create a new
        // body or reset bank balances/roles here. Cryo already releases job slots.
        Del(stored.Body);
        if (stored.CharacterId is { } id)
        {
            _usedCharacters.Remove(id);
            _deadCharacters.Remove(id);
            if (_registeredBodies.TryGetValue(session.UserId, out var registered))
            {
                registered.Remove(id);
                if (registered.Count == 0)
                    _registeredBodies.Remove(session.UserId);
            }
        }

        _adminLogger.Add(LogType.LateJoin, LogImpact.Medium,
            $"{session.UserId} put {stored.Name} into deep cryosleep; original body deleted");

        OnCharacterListRequest(new CryoCharacterListRequest(), args);
    }

    private bool CanReturnToRevivedBody(NetUserId user, Guid id, EntityUid body, EntityUid? savedMind)
    {
        // Both revived bodies and living SSD bodies are returnable.
        if (TerminatingOrDeleted(body) || HasComp<GhostComponent>(body) ||
            !_bodyCharacters.TryGetValue(body, out var owner) || owner.User != user || owner.Id != id ||
            (!_mobSystem.IsAlive(body) && !_mobSystem.IsCritical(body)) ||
            Transform(body).MapUid is not { } map || map == _storageMap ||
            HasComp<ActorComponent>(body) || HasComp<VisitingMindComponent>(body))
            return false;

        // Never steal a body occupied by another mind, including a ghost-role mind.
        if (_mind.TryGetMind(body, out var mindId, out var mind))
        {
            if (mindId != savedMind || mind.OwnedEntity != body ||
                (mind.UserId is { } currentOwner && currentOwner != user) ||
                (mind.VisitingEntity is { } visiting && !HasComp<GhostComponent>(visiting)))
                return false;
        }

        return true;
    }

    private void AppendRevivedCharacters(NetUserId user, CryoCharacterListResponse response)
    {
        if (!_registeredBodies.TryGetValue(user, out var registered))
            return;

        foreach (var (id, record) in registered)
        {
            if (!CanReturnToRevivedBody(user, id, record.Body, record.Mind))
                continue;

            response.Characters.Add(new CryoCharacterEntry
            {
                Id = id,
                Name = MetaData(record.Body).EntityName,
                // Existing protocol flag: return to an original body outside cryo.
                Revived = true
            });
        }
    }

    private ReturnToBodyStatus TryReturnToRevivedBody(NetUserId user, Guid id)
    {
        if (!_registeredBodies.TryGetValue(user, out var registered) ||
            !registered.TryGetValue(id, out var record) ||
            !CanReturnToRevivedBody(user, id, record.Body, record.Mind))
            return ReturnToBodyStatus.BodyMissing;

        // The lobby must not silently abandon a different physical character.
        if (_mind.TryGetMind(user, out _, out var activeMind) &&
            activeMind.CurrentEntity is { } current && !HasComp<GhostComponent>(current))
            return ReturnToBodyStatus.NotAGhost;

        var body = record.Body;
        var name = MetaData(body).EntityName;
        // Retain the original mind, objectives and roles when it is still available.
        // Respawn can detach it; never repurpose it if it now owns a different body.
        if (record.Mind is { } saved && TryComp<MindComponent>(saved, out var original) &&
            !TerminatingOrDeleted(saved) && original.OriginalOwnerUserId == user &&
            (original.UserId == null || original.UserId == user) &&
            (original.OwnedEntity == null || original.OwnedEntity == body ||
             HasComp<GhostComponent>(original.OwnedEntity.Value)) &&
            (original.VisitingEntity == null || HasComp<GhostComponent>(original.VisitingEntity.Value)))
        {
            if (original.OwnedEntity == body)
            {
                if (original.VisitingEntity != null)
                    _mind.UnVisit(saved, original);
            }
            else
                _mind.TransferTo(saved, body, ghostCheckOverride: true, mind: original);

            _mind.SetUserId(saved, user, original);
        }
        else
        {
            // Recreate a mind only if the original one is gone. Never repurpose
            // a mind that is still assigned to a different physical body or user.
            if ((record.Mind is { } existing && !TerminatingOrDeleted(existing) &&
                 HasComp<MindComponent>(existing)) ||
                _mind.TryGetMind(body, out _, out _))
                return ReturnToBodyStatus.BodyMissing;

            var newMind = _mind.CreateMind(user, name);
            _mind.SetUserId(newMind, user);
            _mind.TransferTo(newMind, body, ghostCheckOverride: true);
        }

        if (_mind.TryGetMind(body, out var returnedMind, out var returnedComp))
        {
            returnedComp.CharacterName = name;
            Dirty(returnedMind, returnedComp);
            var roles = EntityManager.System<SharedRoleSystem>();
            if (TryComp<PlayerJobComponent>(body, out var storedJob) &&
                _prototypeManager.TryIndex(storedJob.JobPrototype, out var job) &&
                !_jobs.MindHasJobWithId(returnedMind, job.ID))

                roles.MindAddJobRole(returnedMind, silent: true, jobPrototype: job.ID);
            roles.MindRemoveRole<ObserverRoleComponent>(returnedMind);
            // If a replacement mind was necessary, remember it for the next death.
            registered[id] = (body, returnedMind);
            RememberBodyMind(body);
        }

        if (!_player.TryGetSessionById(user, out var session) || session.AttachedEntity != body)
            return ReturnToBodyStatus.BodyMissing;

        _adminLogger.Add(LogType.LateJoin, LogImpact.Medium,
            $"{user} returned to original body {name} (SSD or revived)");
        return ReturnToBodyStatus.Success;
    }

    private void ClearCharacterLifecycle()
    {
        _bodyMinds.Clear();
        _roundCharacterIds.Clear();
        _bodyCharacters.Clear();
        _usedCharacters.Clear();
        _characterReentryPermissions.Clear();
        _deadCharacters.Clear();
        _registeredBodies.Clear();
        _administrativeDeletions.Clear();
        _administrativeDeletionRoots.Clear();
    }
}
