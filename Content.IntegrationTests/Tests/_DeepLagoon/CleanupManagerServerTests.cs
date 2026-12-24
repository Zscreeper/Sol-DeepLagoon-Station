using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.Diagnostics;
using Content.Server._DeepLagoon.Mapping;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.Database;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Content.Shared._DeepLagoon.Performance;
using Content.Shared.Administration;
using Moq;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Phase = Content.Server._DeepLagoon.Cleanup.AdminCleanupSystem.Phase;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class CleanupManagerServerTests
{
    private static CleanupManagerEui Viewer(AdminCleanupSystem system, string name)
    {
        var user = new Mock<ICommonSession>();
        user.SetupGet(p => p.Name).Returns(name);
        user.SetupGet(p => p.UserId).Returns(new NetUserId(Guid.NewGuid()));
        user.SetupGet(p => p.Status).Returns(SessionStatus.InGame);
        var viewer = new CleanupManagerEui(system);
        typeof(BaseEui).GetProperty(nameof(BaseEui.Player))!.SetValue(viewer, user.Object);
        return viewer;
    }

    private static void Drive(AdminCleanupSystem system, AdminCleanupSystem.Operation job)
    {
        for (var i = 0; i < 1000 && job.Phase is Phase.Scanning or Phase.Applying; i++)
        {
            job.NextSlice = TimeSpan.Zero;
            system.Update(0);
        }
        Assert.That(job.Phase, Is.AnyOf(Phase.Ready, Phase.Done), job.Detail);
    }

    [Test]
    public async Task OwnerPreviewSearchDoesNotLimitApplicationAndSecondAdminCanStop()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var system = e.System<AdminCleanupSystem>();
            var monitor = e.System<PerformanceMonitorSystem>();
            var admin = Viewer(system, "alpha");
            var other = Viewer(system, "beta");
            var debug = Viewer(system, "viewer");
            var flags = new Mock<IAdminManager>();
            flags.Setup(a => a.HasAdminFlag(It.IsAny<ICommonSession>(), AdminFlags.Server, false))
                .Returns((ICommonSession session, AdminFlags _, bool _) => session != debug.Player);
            flags.Setup(a => a.HasAdminFlag(debug.Player, AdminFlags.Debug, false)).Returns(true);
            const BindingFlags binding = BindingFlags.Instance | BindingFlags.NonPublic;
            var field = typeof(AdminCleanupSystem).GetField("_admins", binding)!;
            var monitorField = typeof(PerformanceMonitorSystem).GetField("_admins", binding)!;
            var actual = field.GetValue(system);
            var realMonitor = monitorField.GetValue(monitor);
            try
            {
                field.SetValue(system, flags.Object);
                monitorField.SetValue(monitor, flags.Object);
                var state = system.ManagerState(admin);
                Assert.That(state.Active, Is.Null);
                Assert.That(state.History, Is.Empty);
                Assert.That(state.Categories.Select(c => c.Key).Distinct().Count(), Is.EqualTo(17));
                Assert.That(system.CanViewManager(debug.Player), Is.True);
                Assert.That(system.ManagerState(debug).CanManage, Is.False);
                Assert.That(monitor.State(-1, "", debug.Player).CanDelete, Is.False);
                Assert.Throws<InvalidOperationException>(() => system.HandleManager(debug, new(CleanupAction.Preview) { Id = "space-cargo" }));
                Assert.Throws<ArgumentException>(() => system.HandleManager(admin, new(CleanupAction.Preview) { Id = "space-cargo", Orphans = true }));
                system.HandleManager(admin, new(CleanupAction.Preview) { Id = "space-cargo" });
                var id = system.ManagerState(other).Active!.Id;
                Assert.Throws<InvalidOperationException>(() => system.HandleManager(other, new(CleanupAction.Preview) { Id = "aged" }));
                Assert.Throws<InvalidOperationException>(() => system.HandleManager(debug, new(CleanupAction.Stop) { Id = id }));
                system.HandleManager(other, new(CleanupAction.Stop) { Id = id });
                Assert.That(system.ManagerState(admin).Selected!.Phase, Is.EqualTo("Остановлено"));

                var space = new EntityCoordinates(map.MapUid, new Vector2(700));
                var items = e.System<LooseItemCleanupSystem>();
                var paper = e.SpawnAttachedTo("Paper", space);
                var tool = e.SpawnAttachedTo("Crowbar", space);
                Assert.That(items.TrackEjected(paper) && items.TrackEjected(tool), Is.True);
                var job = system.PreviewManager(admin.Player, AdminCleanupSystem.Mode.SpaceCargo);
                Drive(system, job);
                admin.Select(job.Id);
                other.Select(job.Id);
                var apply = new CleanupRequest(CleanupAction.Apply) { Id = job.Id };
                Assert.Throws<InvalidOperationException>(() => system.HandleManager(other, apply));
                Assert.Throws<InvalidOperationException>(() => system.Execute(admin.Player, ["apply", job.Id]));
                system.HandleManager(admin, new(CleanupAction.Page) { Id = job.Id, Text = "Crowbar" });
                state = system.ManagerState(admin);
                Assert.That(state.Rows, Has.Length.EqualTo(1));
                Assert.That(state.Count, Is.GreaterThanOrEqualTo(2));
                Assert.That(state.CanApply, Is.True);
                var late = e.SpawnAttachedTo("Crowbar", space);
                Assert.That(items.TrackEjected(late), Is.True);
                system.HandleManager(admin, apply);
                Assert.Throws<InvalidOperationException>(() => system.HandleManager(admin, apply));
                Drive(system, job);
                Assert.That(e.EntityExists(paper) || e.EntityExists(tool), Is.False);
                Assert.That(e.EntityExists(late), Is.True);
                Assert.That(job.Finished, Is.GreaterThanOrEqualTo(job.Started));
                Assert.That(job.Started, Is.Positive);
                Assert.That(system.ManagerState(admin).Selected!.Comparison, Does.Contain("идёт замер"));
                for (var i = 0; i < 17; i++)
                {
                    var next = system.Preview(null, AdminCleanupSystem.Mode.Cleanbots);
                    Drive(system, next);
                }
                state = system.ManagerState(admin);
                Assert.That(state.History, Has.Length.EqualTo(19));
                Assert.That(state.History.Count(row => row.HasDetails), Is.EqualTo(16));
                Assert.That(state.Selected!.HasDetails, Is.False);
                Assert.That(state.Selected.Result, Does.Contain("Удалено"));
            }
            finally
            {
                field.SetValue(system, actual);
                monitorField.SetValue(monitor, realMonitor);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ConfirmationAndNewPassengerAreRecheckedOnTheServer()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var system = e.System<AdminCleanupSystem>();
            var grid = map.Grid.Owner;
            var source = e.EnsureComponent<GridMapSourceComponent>(grid);
            source.Source = "/Maps/manager-test.yml";
            source.FromContent = true;
            var admin = Viewer(system, "owner");
            var field = typeof(AdminCleanupSystem).GetField("_admins", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var real = field.GetValue(system);
            var flags = new Mock<IAdminManager>();
            flags.Setup(a => a.HasAdminFlag(admin.Player, AdminFlags.Server, false)).Returns(true);
            try
            {
                field.SetValue(system, flags.Object);
                var job = system.PreviewManager(admin.Player, AdminCleanupSystem.Mode.Grids);
                Drive(system, job);
                admin.Select(job.Id);
                Assert.That(job.Targets.Single(t => t.Uid == grid).Excluded, Is.False);
                var apply = new CleanupRequest(CleanupAction.Apply) { Id = job.Id };
                Assert.Throws<InvalidOperationException>(() => system.HandleManager(admin, apply));
                apply.Confirm = true;
                apply.Evacuate = true;
                Assert.Throws<InvalidOperationException>(() => system.HandleManager(admin, apply));
                apply.Evacuate = false;
                var passenger = e.SpawnAttachedTo("MobHuman", map.GridCoords);
                system.HandleManager(admin, apply);
                Drive(system, job);
                Assert.That(e.EntityExists(grid) && e.EntityExists(passenger), Is.True);
                Assert.That(job.Moved, Is.Zero);
                Assert.That(job.Skipped, Is.Positive);
                Assert.That(job.Targets.Single(t => t.Uid == grid).State, Does.Contain("пассажиры"));
            }
            finally
            {
                field.SetValue(system, real);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DebugOpensReadOnlyOverNetworkAndDeadminClosesWindow()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var server = pair.Server;
        var player = pair.Player!;
        var admins = server.ResolveDependency<IAdminManager>();
        var manager = server.EntMan.System<AdminCleanupSystem>();
        await server.WaitPost(() =>
        {
            server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.ConsoleLoginLocal, false);
            admins.ReloadAdmin(player);
        });
        await PoolManager.WaitUntil(server, () => !manager.CanViewManager(player));
        await server.WaitAssertion(() => Assert.That(manager.OpenManager(player), Is.False));
        await server.ResolveDependency<IServerDbManager>().AddAdminAsync(new Admin
        {
            UserId = player.UserId.UserId, Flags = new() { new AdminFlag { Flag = "DEBUG" } }
        });
        await server.WaitPost(() => admins.ReloadAdmin(player));
        await PoolManager.WaitUntil(server, () => manager.CanViewManager(player));
        CleanupManagerEui view = null!;
        await server.WaitAssertion(() =>
        {
            Assert.That(((AdminManager) admins).CanCommand(player, "dlcleanupmanager"), Is.True);
            Assert.That(manager.OpenManager(player), Is.True);
            var windows = (System.Collections.Generic.HashSet<CleanupManagerEui>) typeof(AdminCleanupSystem)
                .GetField("_managers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;
            view = windows.Single();
            var state = (CleanupManagerState) view.GetNewState();
            Assert.That(state.CanManage, Is.False);
            Assert.That(state.Active, Is.Null);
            view.HandleMessage(new CleanupRequest(CleanupAction.Preview) { Id = "grids" });
            Assert.That(((CleanupManagerState) view.GetNewState()).Message, Does.Contain("Server"));
        });
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            admins.DeAdmin(player);
            Assert.That(view.IsShutDown, Is.True);
        });
        await pair.RunTicksSync(3);
        await pair.CleanReturnAsync();
    }

    [Test]
    public void ComparisonRejectsStaleAndOverlappingReports()
    {
        var samples = Enumerable.Range(1, 12).Select(i => new PerformanceMonitorSample(i * 5, 5, 28,
            0, 0, 0, 1, 38, 30, 12, 4, 60, i * 5 - 1)).ToArray();
        Assert.That(AdminCleanupSystem.Minute(samples, 0, 60), Does.Contain("физика —"));
        samples[^1] = samples[^1] with { SummaryAgeSeconds = 0 };
        Assert.That(AdminCleanupSystem.Minute(samples, 0, 60), Does.Contain("физика 12"));
        Assert.That(AdminCleanupSystem.Minute(samples, 60, 120), Does.Contain("нет свежих данных"));
    }
}
