using Content.Shared._CE.ZLevels.Flight.Components;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Administration.Logs;
using Content.Shared.Buckle.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Events;
using Content.Shared.CombatMode;
using Content.Shared.Cuffs;
using Content.Shared.Cuffs.Components;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Gravity;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Standing;
using Content.Shared.Traits.Assorted.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Serialization;

namespace Content.Shared.Climbing.Systems;

[ByRefEvent]
public record struct TableOverloadEvent(EntityUid Climber, bool Broken = false);

public sealed partial class ClimbSystem
{
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedCuffableSystem _cuffs = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    // BaseMobSpeciesOrganic, fix1. Keep thresholds relative to an unmodified human.
    private const float HumanMass = MathF.PI * .35f * .35f * 185f;

    private void InitializeTables()
    {
        SubscribeLocalEvent<ClimbableComponent, InteractHandEvent>(OnTableHand);
        SubscribeLocalEvent<ClimbableComponent, TableClimbDoAfterEvent>(OnTableClimbed);
        SubscribeLocalEvent<ClimbableComponent, DoAfterAttemptEvent<TableClimbDoAfterEvent>>(CheckTableClimb);
        SubscribeLocalEvent<GlassTableComponent, ExaminedEvent>(OnGlassExamined);
        SubscribeLocalEvent<GlassTableComponent, StartCollideEvent>(OnStepOntoGlass);
    }

    public bool CanClimbTable(EntityUid user, EntityUid table, ClimbableComponent surface)
    {
        if (!surface.IsTable || !Transform(table).Anchored || !HasComp<HandsComponent>(user) ||
            !TryComp<ClimbingComponent>(user, out var climbing) || climbing.IsClimbing ||
            !TryComp<MobStateComponent>(user, out var mob) || mob.CurrentState != MobState.Alive ||
            CompOrNull<BuckleComponent>(user)?.Buckled == true || Transform(user).Anchored ||
            _standing.IsDown(user) || !_actionBlockerSystem.CanMove(user) || _combat.IsInCombatMode(user) ||
            !CanVault(surface, user, table, out _, tableClimb: true))
            return false;

        var ev = new GettingInteractedWithAttemptEvent(user, user);
        RaiseLocalEvent(user, ref ev);
        return !ev.Cancelled;
    }

    public TimeSpan TableClimbDelay(EntityUid user)
    {
        if (_gravity.IsWeightless(user))
            return TimeSpan.FromSeconds(.4);

        var seconds = 2f * Comp<ClimbingComponent>(user).TableClimbMultiplier;
        if (TryComp<CuffableComponent>(user, out var cuffs) && _cuffs.IsCuffed((user, cuffs)) ||
            CompOrNull<LustWishWornEffectsComponent>(user)?.HandsBlocked == true)
            seconds *= 2f;
        if (TryComp<ClimbDelayModifierComponent>(user, out var trait))
            seconds *= trait.ClimbDelayMultiplier;
        if (TryComp<HumanoidAppearanceComponent>(user, out var body) && body.Height < .8f)
            seconds *= 2f - body.Height;
        if (TryComp<PhysicsComponent>(user, out var physics) && physics.Mass >= HumanMass * 1.5f)
            seconds *= 2f;
        return TimeSpan.FromSeconds(seconds);
    }

    public void TryClimbTable(EntityUid user, EntityUid table, ClimbableComponent surface)
    {
        if (_net.IsClient || !CanClimbTable(user, table, surface))
            return;

        if (_doAfterSystem.GetStatus(surface.TableAttempt) == DoAfterStatus.Running)
        {
            _popupSystem.PopupEntity(Loc.GetString("dl-table-climb-busy"), table, user);
            return;
        }

        var attempt = new AttemptClimbEvent(user, user, table);
        RaiseLocalEvent(table, ref attempt);
        if (attempt.Cancelled)
            return;

        var args = new DoAfterArgs(EntityManager, user, TableClimbDelay(user), new TableClimbDoAfterEvent(), table, table)
        {
            BreakOnMove = true,
            MovementThreshold = .05f,
            BreakOnDamage = true,
            MultiplyDelay = false,
            // Revalidate the scoped restraint exception instead of generic hand interaction.
            RequireCanInteract = false,
            AttemptFrequency = AttemptFrequency.EveryTick,
            DuplicateCondition = DuplicateConditions.SameEvent,
            CancelDuplicate = false,
        };
        if (!_doAfterSystem.TryStartDoAfter(args, out var id))
            return;

        surface.TableAttempt = _doAfterSystem.GetStatus(id) == DoAfterStatus.Running ? id : null;
        _interactionSystem.DoContactInteraction(user, table);
        _audio.PlayPvs(surface.StartClimbSound, table);
        _popupSystem.PopupEntity(Loc.GetString("dl-table-climb-start", ("user", Identity.Entity(user, EntityManager)),
            ("table", table)), user);
    }

    private void CheckTableClimb(EntityUid uid, ClimbableComponent surface,
        DoAfterAttemptEvent<TableClimbDoAfterEvent> args)
    {
        if (!CanClimbTable(args.Event.User, uid, surface))
            args.Cancel();
    }

    private void OnTableHand(EntityUid uid, ClimbableComponent surface, InteractHandEvent args)
    {
        if (_net.IsClient || args.Handled || !surface.IsTable || surface.TableAttempt is not { } id ||
            id.Uid == args.User || _doAfterSystem.GetStatus(id) != DoAfterStatus.Running ||
            !HasComp<HandsComponent>(args.User) || _hands.GetActiveItem(args.User) != null ||
            !_actionBlockerSystem.CanInteract(args.User, uid) || !_interactionSystem.InRangeAndAccessible(args.User, uid))
            return;

        args.Handled = true;
        _doAfterSystem.Cancel(id);
        _stunSystem.TryKnockdown(id.Uid, TimeSpan.FromSeconds(4), true);
        _adminLog.Add(LogType.DisarmedKnockdown, LogImpact.Medium,
            $"{ToPrettyString(args.User):user} knocked {ToPrettyString(id.Uid):target} off {ToPrettyString(uid)}");
        _popupSystem.PopupEntity(Loc.GetString("dl-table-climb-pushed",
            ("user", Identity.Entity(args.User, EntityManager)), ("climber", Identity.Entity(id.Uid, EntityManager))), id.Uid);
    }

    private void OnTableClimbed(EntityUid uid, ClimbableComponent surface, TableClimbDoAfterEvent args)
    {
        if (_net.IsClient || args.Handled || surface.TableAttempt is { } current && current != args.DoAfter.Id)
            return;

        surface.TableAttempt = null;
        var user = args.User;
        if (args.Cancelled || !CanClimbTable(user, uid, surface))
            return;

        args.Handled = true;
        Climb(user, user, uid, comp: surface);
        if (!Comp<ClimbingComponent>(user).IsClimbing)
            return;

        // Climb broadcasts to bystanders. This route runs only on the server, so the climber
        // does not receive the usual predicted popup.
        _popupSystem.PopupEntity(Loc.GetString("comp-climbable-user-climbs", ("climbable", uid)), user, user);
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):user} climbed onto {ToPrettyString(uid)}");
        if (_gravity.IsWeightless(user) || EntityManager.IsQueuedForDeletion(uid))
            return;

        if (TryComp<GlassTableComponent>(uid, out var glass))
        {
            if (WouldShatter(user, glass))
                return;
        }
        else if (TryComp<PhysicsComponent>(user, out var physics) && physics.Mass >= HumanMass * 2f)
        {
            var overload = new TableOverloadEvent(user);
            RaiseLocalEvent(uid, ref overload);
            if (overload.Broken)
                return;
        }

        _stunSystem.TryStun(user, TimeSpan.FromSeconds(2), true);
    }

    private bool WouldShatter(EntityUid user, GlassTableComponent glass) =>
        !_gravity.IsWeightless(user) && CompOrNull<FlightComponent>(user)?.On != true &&
        CompOrNull<CEZFlyerComponent>(user)?.Active != true &&
        TryComp<PhysicsComponent>(user, out var body) && body.Mass > glass.MassLimit;

    private void OnGlassExamined(EntityUid uid, GlassTableComponent glass, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !HasComp<MobStateComponent>(args.Examiner))
            return;

        args.PushMarkup(Loc.GetString(WouldShatter(args.Examiner, glass)
            ? "dl-table-glass-unsafe" : "dl-table-glass-safe"));
    }

    // Walking from one surface to the next does not start a second climb.
    private void OnStepOntoGlass(Entity<GlassTableComponent> ent, ref StartCollideEvent args)
    {
        if (_net.IsClient || args.OtherFixtureId != ClimbingFixtureName ||
            CompOrNull<ClimbingComponent>(args.OtherEntity) is not { IsClimbing: true, NextTransition: null })
            return;

        var stepped = new ClimbedOnEvent(args.OtherEntity, args.OtherEntity);
        OnGlassClimbed(ent.Owner, ent.Comp, ref stepped);
    }

    [Serializable, NetSerializable]
    private sealed partial class TableClimbDoAfterEvent : SimpleDoAfterEvent;
}
