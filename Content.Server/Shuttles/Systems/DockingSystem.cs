using Content.Shared._DeepLagoon.Reconstruction;
using Content.Server.Doors.Systems;
using Content.Server.NPC.Pathfinding;
using Content.Server.Salvage.Expeditions;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Popups;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;
using Content.Shared.Shuttles.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics.Joints;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Utility;

namespace Content.Server.Shuttles.Systems
{
    public sealed partial class DockingSystem : SharedDockingSystem
    {
        private SharedMapSystem _mapManager => Robust.Shared.IoC.IoCManager.Resolve<Robust.Shared.GameObjects.IEntityManager>().System<SharedMapSystem>();
        private SharedMapSystem _mapSystem => Robust.Shared.IoC.IoCManager.Resolve<Robust.Shared.GameObjects.IEntityManager>().System<SharedMapSystem>();
        [Dependency] private SharedReconstructionSystem _trace = default!;
        [Dependency] private DoorSystem _doorSystem = default!;
        [Dependency] private EntityLookupSystem _lookup = default!;
        [Dependency] private PathfindingSystem _pathfinding = default!;
        [Dependency] private ShuttleConsoleSystem _console = default!;
        [Dependency] private SharedJointSystem _jointSystem = default!;
        [Dependency] private SharedPopupSystem _popup = default!;
        [Dependency] private SharedTransformSystem _transform = default!;

        private const string DockingJoint = "docking";

        private EntityQuery<MapGridComponent> _gridQuery;
        private EntityQuery<PhysicsComponent> _physicsQuery;
        private EntityQuery<TransformComponent> _xformQuery;

        public override void Initialize()
        {
            base.Initialize();
            _gridQuery = GetEntityQuery<MapGridComponent>();
            _physicsQuery = GetEntityQuery<PhysicsComponent>();
            _xformQuery = GetEntityQuery<TransformComponent>();

            SubscribeLocalEvent<DockingComponent, ComponentStartup>(OnStartup);
            SubscribeLocalEvent<DockingComponent, ComponentAdd>(OnDockIndexAdded);
            SubscribeLocalEvent<DockingComponent, ComponentRemove>(OnDockIndexRemoved);
            SubscribeLocalEvent<DockingComponent, EntParentChangedMessage>(OnDockIndexParentChanged);
            SubscribeLocalEvent<DockingComponent, ComponentShutdown>(OnShutdown);
            SubscribeLocalEvent<DockingComponent, AnchorStateChangedEvent>(OnAnchorChange);
            SubscribeLocalEvent<DockingComponent, BeforeDoorAutoCloseEvent>(OnAutoClose);

            // Yes this isn't in shuttle console; it may be used by other systems technically.
            // in which case I would also add their subs here.
            SubscribeLocalEvent<ShuttleConsoleComponent, DockRequestMessage>(OnRequestDock);
            SubscribeLocalEvent<ShuttleConsoleComponent, UndockRequestMessage>(OnRequestUndock);
            SubscribeLocalEvent<ShuttleConsoleComponent, UndockAllRequestMessage>(OnRequestUndockAll);
        }

        public void UndockDocks(EntityUid gridUid)
        {
            // Undock events can query the docks again while this loop is running.
            foreach (var dock in GetDocks(gridUid))
            {
                Undock(dock);
            }
        }

        // Mono
        public void RedockDocks(EntityUid gridUid)
        {
            foreach (var dock in GetDocks(gridUid))
            {
                if (dock.Comp.DockedWith is not { } with || !TryComp<DockingComponent>(with, out var otherDock))
                    continue;

                Dock(dock, (with, otherDock), true);
            }
        }

        public void SetDockBolts(EntityUid gridUid, bool enabled)
        {
            foreach (var dock in GetDocks(gridUid))
            {
                if (!TryComp<DoorBoltComponent>(dock.Owner, out var bolts))
                    continue;
                _doorSystem.TryClose(dock.Owner);
                _doorSystem.SetBoltsDown((dock.Owner, bolts), enabled);
            }
        }

        private void OnAutoClose(EntityUid uid, DockingComponent component, BeforeDoorAutoCloseEvent args)
        {
            // We'll just pin the door open when docked.
            if (component.Docked)
                args.Cancel();
        }

        private void OnShutdown(EntityUid uid, DockingComponent component, ComponentShutdown args)
        {
            if (component.DockedWith == null ||
                Comp<MetaDataComponent>(uid).EntityLifeStage > EntityLifeStage.MapInitialized)
            {
                return;
            }

            var gridUid = Transform(uid).GridUid;

            if (gridUid != null && !Terminating(gridUid.Value))
            {
                _console.RefreshShuttleConsoles();
            }

            Cleanup(uid, component);
        }

        private void Cleanup(EntityUid dockAUid, DockingComponent dockA)
        {
            _pathfinding.RemovePortal(dockA.PathfindHandle);
            dockA.PathfindHandle = -1;

            if (dockA.DockJoint != null)
                _jointSystem.RemoveJoint(dockA.DockJoint);

            var dockBUid = dockA.DockedWith;

            if (dockBUid == null ||
                !TryComp(dockBUid, out DockingComponent? dockB))
            {
                DebugTools.Assert(false);
                Log.Error($"Tried to cleanup {dockAUid} but not docked?");

                dockA.DockedWith = null;
                return;
            }

            dockB.DockedWith = null;
            dockB.DockJoint = null;
            dockB.DockJointId = null;
            dockB.PathfindHandle = -1;

            dockA.DockJoint = null;
            dockA.DockedWith = null;
            dockA.DockJointId = null;

            // If these grids are ever null then need to look at fixing ordering for unanchored events elsewhere.
            var gridAUid = Comp<TransformComponent>(dockAUid).GridUid;
            var gridBUid = Comp<TransformComponent>(dockBUid.Value).GridUid;

            var msg = new UndockEvent
            {
                DockA = dockA,
                DockB = dockB,
                GridAUid = gridAUid!.Value,
                GridBUid = gridBUid!.Value,
            };

            RaiseLocalEvent(dockAUid, msg);
            RaiseLocalEvent(dockBUid.Value, msg);
            RaiseLocalEvent(msg);
        }

        private void OnStartup(Entity<DockingComponent> entity, ref ComponentStartup args)
        {
            _dockIndexDirty = true;
            var uid = entity.Owner;
            var component = entity.Comp;

            // Use startup so transform already initialized
            if (!Comp<TransformComponent>(uid).Anchored)
                return;

            // Closed space graphs are started on a private map. Rebuild ports
            // once, after all connected hulls have been published together.
            if (EntityManager.System<Content.Server._DeepLagoon.SpaceChunks.SpaceChunkSystem>().IsStagingMap(Transform(uid).MapUid))
                return;

            // This little gem is for docking deserialization
            if (component.DockedWith != null)
            {
                var otherUid = component.DockedWith.Value;
                if (!TryComp<MetaDataComponent>(otherUid, out var otherMeta) ||
                    otherMeta.EntityLifeStage >= EntityLifeStage.Terminating)
                {
                    ClearSavedDockingLink(component);
                    return;
                }
                // They're still initialising so we'll just wait for both to be ready.
                if (otherMeta.EntityLifeStage < EntityLifeStage.Initialized)
                    return;

                if (!TryComp<DockingComponent>(otherUid, out var otherDock) || otherDock.DockedWith != uid)
                {
                    ClearSavedDockingLink(component);
                    return;
                }

                Dock((uid, component), (otherUid, otherDock));
                DebugTools.Assert(component.Docked && otherDock.Docked);
            }
        }

        private static void ClearSavedDockingLink(DockingComponent component)
        {
            component.DockedWith = null;
            component.DockJoint = null;
            component.DockJointId = null;
        }

        private void OnAnchorChange(Entity<DockingComponent> entity, ref AnchorStateChangedEvent args)
        {
            if (!args.Anchored)
            {
                Undock(entity);
            }
        }



        /// <summary>
        /// Docks 2 ports together and assumes it is valid.
        /// </summary>
        public void Dock(Entity<DockingComponent> dockA, Entity<DockingComponent> dockB,
            bool noEvent = false, bool restoreSavedState = false) // Mono
        {
            if (IsStartingExpedition(Transform(dockA).GridUid) ||
                IsStartingExpedition(Transform(dockB).GridUid))
                return;

            var dockAUid = dockA.Owner;
            var dockBUid = dockB.Owner;

            if (dockBUid.GetHashCode() < dockAUid.GetHashCode())
            {
                (dockA, dockB) = (dockB, dockA);
                (dockAUid, dockBUid) = (dockBUid, dockAUid);
            }

            Log.Debug($"Docking between {dockAUid} and {dockBUid}");

            // https://gamedev.stackexchange.com/questions/98772/b2distancejoint-with-frequency-equal-to-0-vs-b2weldjoint

            // We could also potentially use a prismatic joint? Depending if we want clamps that can extend or whatever
            var dockAXform = Comp<TransformComponent>(dockAUid);
            var dockBXform = Comp<TransformComponent>(dockBUid);

            DebugTools.Assert(dockAXform.GridUid != null);
            DebugTools.Assert(dockBXform.GridUid != null);
            var gridA = dockAXform.GridUid!.Value;
            var gridB = dockBXform.GridUid!.Value;

            // May not be possible if map or the likes.
            if (TryComp<PhysicsComponent>(gridA, out var bodyA) &&
                TryComp<PhysicsComponent>(gridB, out var bodyB))
            {
                SharedJointSystem.LinearStiffness(
                    0.5f, // Mono: 2 -> 0.5
                    2f, // Mono: 0.7 -> 2
                    bodyA.FixturesMass,
                    bodyB.FixturesMass,
                    out var stiffness,
                    out var damping);

                // These need playing around with
                // Could also potentially have collideconnected false and stiffness 0 but it was a bit more suss???
                WeldJoint joint;

                // Pre-existing joint so use that.
                if (restoreSavedState)
                {
                    if (dockA.Comp.DockJointId is not { } savedId || dockB.Comp.DockJointId != savedId ||
                        !TryComp<JointComponent>(gridA, out var savedJoints) ||
                        !savedJoints.GetJoints.TryGetValue(savedId, out var savedJoint) || savedJoint is not WeldJoint weld)
                        throw new InvalidOperationException("Saved docking constraint was not restored with its space graph.");
                    joint = weld;
                }
                else if (dockA.Comp.DockJointId != null)
                {
                    DebugTools.Assert(dockB.Comp.DockJointId == dockA.Comp.DockJointId);
                    joint = _jointSystem.GetOrCreateWeldJoint(gridA, gridB, dockA.Comp.DockJointId);
                }
                else
                {
                    joint = _jointSystem.GetOrCreateWeldJoint(gridA, gridB, DockingJoint + dockAUid);
                }

                var gridAXform = Comp<TransformComponent>(gridA);
                var gridBXform = Comp<TransformComponent>(gridB);

                var anchorA = dockAXform.LocalPosition + dockAXform.LocalRotation.ToWorldVec() / 2f;
                var anchorB = dockBXform.LocalPosition + dockBXform.LocalRotation.ToWorldVec() / 2f;

                if (!restoreSavedState)
                {
                    joint.LocalAnchorA = anchorA;
                    joint.LocalAnchorB = anchorB;
                    joint.ReferenceAngle = (float)(_transform.GetWorldRotation(gridBXform) - _transform.GetWorldRotation(gridAXform));
                    joint.CollideConnected = true;
                    joint.Stiffness = stiffness;
                    joint.Damping = damping;
                }

                dockA.Comp.DockJoint = joint;
                dockA.Comp.DockJointId = joint.ID;

                dockB.Comp.DockJoint = joint;
                dockB.Comp.DockJointId = joint.ID;
            }

            dockA.Comp.DockedWith = dockBUid;
            dockB.Comp.DockedWith = dockAUid;

            if (!restoreSavedState && TryComp(dockAUid, out DoorComponent? doorA))
            {
                if (_doorSystem.TryOpen(dockAUid, doorA))
                {
                    if (TryComp<DoorBoltComponent>(dockAUid, out var airlockA))
                    {
                        _doorSystem.SetBoltsDown((dockAUid, airlockA), true);
                    }
                }
                doorA.ChangeAirtight = false;
            }

            if (!restoreSavedState && TryComp(dockBUid, out DoorComponent? doorB))
            {
                if (_doorSystem.TryOpen(dockBUid, doorB))
                {
                    if (TryComp<DoorBoltComponent>(dockBUid, out var airlockB))
                    {
                        _doorSystem.SetBoltsDown((dockBUid, airlockB), true);
                    }
                }
                doorB.ChangeAirtight = false;
            }

            // Mono
            if (noEvent)
                return;

            if (_pathfinding.TryCreatePortal(dockAXform.Coordinates, dockBXform.Coordinates, out var handle))
            {
                dockA.Comp.PathfindHandle = handle;
                dockB.Comp.PathfindHandle = handle;
            }

            var msg = new DockEvent
            {
                DockA = dockA,
                DockB = dockB,
                GridAUid = gridA,
                GridBUid = gridB,
            };

            _console.RefreshShuttleConsoles();
            RaiseLocalEvent(dockAUid, msg);
            RaiseLocalEvent(dockBUid, msg);
            RaiseLocalEvent(msg);
        }

        /// <summary>
        /// Attempts to dock 2 ports together and will return early if it's not possible.
        /// </summary>
        private void TryDock(Entity<DockingComponent> dockA, Entity<DockingComponent> dockB)
        {
            if (!CanDock(dockA, dockB))
                return;

            Dock(dockA, dockB);
        }

        public void Undock(Entity<DockingComponent> dock)
        {
            if (dock.Comp.DockedWith == null)
                return;

            // Check if either shuttle is in FTL before undocking
            var otherDockUid = dock.Comp.DockedWith.Value;
            var shuttleUid = Transform(dock).GridUid;
            var otherShuttleUid = Transform(otherDockUid).GridUid;

            bool dockedInFTL = false;
            EntityUid? ftlSourceShuttle = null;
            FTLComponent? ftlComp = null;

            // Check if either shuttle is in FTL travel
            if (shuttleUid != null && TryComp<FTLComponent>(shuttleUid, out var shuttleFTL) &&
                shuttleFTL.State == FTLState.Travelling)
            {
                dockedInFTL = true;
                ftlSourceShuttle = shuttleUid;
                ftlComp = shuttleFTL;
            }
            else if (otherShuttleUid != null && TryComp<FTLComponent>(otherShuttleUid, out var otherShuttleFTL) &&
                     otherShuttleFTL.State == FTLState.Travelling)
            {
                dockedInFTL = true;
                ftlSourceShuttle = otherShuttleUid;
                ftlComp = otherShuttleFTL;
            }

            OnUndock(dock.Owner);
            OnUndock(dock.Comp.DockedWith.Value);
            Cleanup(dock.Owner, dock);
            _console.RefreshShuttleConsoles();

            // If undocking occurred during FTL travel, we need to update the FTL components
            if (dockedInFTL && ftlSourceShuttle != null && ftlComp != null)
            {
                // The linked shuttle should be the main shuttle controlling FTL
                var mainFTLShuttle = ftlComp.LinkedShuttle ?? ftlSourceShuttle.Value;

                // For both shuttles, make sure they can complete their FTL journey independently
                if (shuttleUid != null && shuttleUid != mainFTLShuttle &&
                    TryComp<FTLComponent>(shuttleUid, out var shuttleFtlComp) && shuttleFtlComp.State == FTLState.Travelling)
                {
                    // Make sure the undocked shuttle maintains the same FTL state
                    // This allows the undocked shuttle to complete its FTL journey
                    // Set no LinkedShuttle so it will be processed independently
                    shuttleFtlComp.LinkedShuttle = null;
                    Dirty(shuttleUid.Value, shuttleFtlComp);
                }

                if (otherShuttleUid != null && otherShuttleUid != mainFTLShuttle &&
                    TryComp<FTLComponent>(otherShuttleUid, out var otherFtlComp) && otherFtlComp.State == FTLState.Travelling)
                {
                    // Make sure the undocked shuttle maintains the same FTL state
                    // This allows the undocked shuttle to complete its FTL journey
                    // Set no LinkedShuttle so it will be processed independently
                    otherFtlComp.LinkedShuttle = null;
                    Dirty(otherShuttleUid.Value, otherFtlComp);
                }
            }
        }

        private void OnUndock(EntityUid dockUid)
        {
            if (TerminatingOrDeleted(dockUid))
                return;

            if (TryComp<DoorBoltComponent>(dockUid, out var airlock))
                _doorSystem.SetBoltsDown((dockUid, airlock), false);

            if (TryComp(dockUid, out DoorComponent? door) && _doorSystem.TryClose(dockUid, door))
                door.ChangeAirtight = true;
        }

        private void OnRequestUndock(EntityUid uid, ShuttleConsoleComponent component, UndockRequestMessage args)
        {
            if (!TryGetEntity(args.DockEntity, out var dockEnt) ||
                !TryComp(dockEnt, out DockingComponent? dockComp))
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Расстыковка · порт не найден");
                _popup.PopupCursor(Loc.GetString("shuttle-console-undock-fail"));
                return;
            }

            var dock = (dockEnt.Value, dockComp);

            if (!CanUndock(dock))
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, dockEnt, detail: "Расстыковка · порт не готов");
                _popup.PopupCursor(Loc.GetString("shuttle-console-undock-fail"));
                return;
            }

            var other = dockComp.DockedWith;
            Undock(dock);
            _trace.Record(TraceKind.Action, args.Actor, uid, dockEnt, other, "Порты расстыкованы");
        }

        private void OnRequestDock(EntityUid uid, ShuttleConsoleComponent component, DockRequestMessage args)
        {
            var console = _console.GetDroneConsole(uid);

            if (console == null)
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Стыковка · консоль недоступна");
                _popup.PopupCursor(Loc.GetString("shuttle-console-dock-fail"));
                return;
            }

            if (!TryGetEntity(args.DockEntity, out var ourDock) ||
                !TryGetEntity(args.TargetDockEntity, out var targetDock) ||
                !TryComp(ourDock, out DockingComponent? ourDockComp) ||
                !TryComp(targetDock, out DockingComponent? targetDockComp))
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Стыковка · порт не найден");
                _popup.PopupCursor(Loc.GetString("shuttle-console-dock-fail"));
                return;
            }

            var shuttleUid = Transform(console.Value).GridUid;
            var otherShuttleUid = Transform(targetDock.Value).GridUid; // Mono

            // Mono - check both grids
            if (!CanShuttleDock(shuttleUid, ourDockComp) || !CanShuttleDock(otherShuttleUid, targetDockComp))
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, ourDock, targetDock, "Стыковка · корабль не готов");
                _popup.PopupCursor(Loc.GetString("shuttle-console-dock-fail"));
                return;
            }

            // Frontier: ensure dock initiator isn't receive only.
            if (ourDockComp.ReceiveOnly)
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, ourDock, targetDock, "Стыковка · порт только для приёма");
                _popup.PopupCursor(Loc.GetString("shuttle-console-dock-fail"));
                return;
            }
            // End Frontier

            // Cheating?
            if (!TryComp(ourDock, out TransformComponent? xformA) ||
                xformA.GridUid != shuttleUid)
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, ourDock, targetDock, "Стыковка · порт другого корабля");
                _popup.PopupCursor(Loc.GetString("shuttle-console-dock-fail"));
                return;
            }

            // TODO: Move the CanDock stuff to the port state and also validate that stuff
            // Also need to check preventpilot + enabled / dockedwith
            if (!CanDock((ourDock.Value, ourDockComp), (targetDock.Value, targetDockComp)))
            {
                _trace.Record(TraceKind.Refusal, args.Actor, uid, ourDock, targetDock, "Стыковка · порты не готовы");
                _popup.PopupCursor(Loc.GetString("shuttle-console-dock-fail"));
                return;
            }

            Dock((ourDock.Value, ourDockComp), (targetDock.Value, targetDockComp));
            var docked = ourDockComp.DockedWith == targetDock;
            _trace.Record(docked ? TraceKind.Action : TraceKind.Refusal, args.Actor, uid, ourDock, targetDock,
                docked ? "Порты состыкованы" : "Стыковка · соединение не установлено");
        }

        public bool CanUndock(Entity<DockingComponent?> dock)
        {
            if (!Resolve(dock, ref dock.Comp) ||
                !dock.Comp.Docked)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Returns true if both docks can connect. Does not consider whether the shuttle allows it.
        /// </summary>
        public bool CanDock(Entity<DockingComponent> dockA, Entity<DockingComponent> dockB)
        {
            if (dockA.Comp.DockedWith != null ||
                dockB.Comp.DockedWith != null)
            {
                return false;
            }

            // Frontier: mask docking types
            if ((dockA.Comp.DockType & dockB.Comp.DockType) == DockType.None)
                return false;
            // End Frontier

            var xformA = Transform(dockA);
            var xformB = Transform(dockB);

            if (IsStartingExpedition(xformA.GridUid) || IsStartingExpedition(xformB.GridUid))
                return false;

            if (!xformA.Anchored || !xformB.Anchored)
                return false;

            var (worldPosA, worldRotA) = XformSystem.GetWorldPositionRotation(xformA);
            var (worldPosB, worldRotB) = XformSystem.GetWorldPositionRotation(xformB);

            return CanDock(new MapCoordinates(worldPosA, xformA.MapID), worldRotA,
                new MapCoordinates(worldPosB, xformB.MapID), worldRotB);
        }

        private bool IsStartingExpedition(EntityUid? grid)
        {
            if (!TryComp<FTLComponent>(grid, out var ftl) || ftl.State != FTLState.Starting)
                return false;

            var target = ftl.TargetCoordinates.EntityId;
            return HasComp<SalvageExpeditionComponent>(target) ||
                TryComp<TransformComponent>(target, out var xform) && HasComp<SalvageExpeditionComponent>(xform.MapUid);
        }

        private void OnRequestUndockAll(EntityUid uid, ShuttleConsoleComponent component, UndockAllRequestMessage args)
        {
            if (args.DockEntities.Count == 0)
                return;

            var undocked = 0;

            foreach (var dockEntity in args.DockEntities)
            {
                if (!TryGetEntity(dockEntity, out var dockEnt) ||
                    !TryComp(dockEnt, out DockingComponent? dockComp))
                {
                    continue;
                }

                var dock = (dockEnt.Value, dockComp);

                if (!CanUndock(dock))
                {
                    continue;
                }

                var other = dockComp.DockedWith;
                Undock(dock);
                _trace.Record(TraceKind.Action, args.Actor, uid, dockEnt, other, "Порты расстыкованы");
                undocked++;
            }

            if (undocked < args.DockEntities.Count)
                _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Расстыковка · порты не найдены или не готовы",
                    count: args.DockEntities.Count - undocked);

            if (undocked == 0)
            {
                _popup.PopupCursor(Loc.GetString("shuttle-console-undock-fail"));
            }
        }
    }
}
