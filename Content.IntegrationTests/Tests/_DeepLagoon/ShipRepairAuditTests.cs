using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Administration.Logs;
using Content.Server._Mono.ShipRepair;
using Content.Shared._Mono.ShipRepair.Components;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Serilog.Events;

namespace Content.IntegrationTests.Tests._DeepLagoon;

internal sealed class ShipRepairAuditCapture : ILogHandler, IDisposable
{
    private readonly ISawmill _logger;
    private readonly ConcurrentQueue<string> _messages = new();
    private bool _disposed;
    public string[] Messages => _messages.ToArray();

    public ShipRepairAuditCapture(ILogManager logs)
    {
        _logger = logs.RootSawmill;
        _logger.AddHandler(this);
    }

    public void Log(string sawmillName, LogEvent message)
    {
        var text = message.RenderMessage();
        if (text.StartsWith("SRD event=", StringComparison.Ordinal)) _messages.Enqueue(text);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _logger.RemoveHandler(this);
    }
}

[TestFixture, NonParallelizable]
public sealed class ShipRepairToolAuditTests : InteractionTest
{
    [Test]
    public async Task HandheldTileRepairNamesTheTileAndReportsActualChargeConsumption()
    {
        using var audit = new ShipRepairAuditCapture(Server.ResolveDependency<ILogManager>());
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            maps.SetTile(MapData.Grid, new Vector2i(1, 0), new Tile(TileMan[Plating].TileId));
            SEntMan.System<ShipRepairSystem>().GenerateRepairData(MapData.Grid);
            maps.SetTile(MapData.Grid, new Vector2i(1, 0), Tile.Empty);
        });
        var tool = await PlaceInHands("ShipRepairDevice");
        var cost = 0;
        await Server.WaitPost(() =>
        {
            var component = SEntMan.GetComponent<ShipRepairToolComponent>(ToServer(tool));
            component.RepairTimeMultiplier = 0;
            cost = component.TileRepairCost;
        });
        await RunTicks(20);
        await Interact((EntityUid?) null, new EntityCoordinates(MapData.Grid, new Vector2(1.5f, .5f)));
        await RunTicks(3);
        await Server.WaitAssertion(() =>
        {
            var message = audit.Messages.Single(m => m.Contains("event=tile-restored "));
            Assert.That(message, Does.Contain("source=tool").And.Contain("tile_before=Space(0)")
                .And.Contain("tile=" + Plating).And.Contain("charges_spent=" + cost).And.Contain("reason=completed"));
            Assert.That(audit.Messages.Any(m => m.Contains("event=entity-restored ")), Is.False);
        });
    }
}

[TestFixture, NonParallelizable]
public sealed class ShipRepairAuditTests
{
    [Test]
    public async Task CommittedRepairAndDeletionReachBothServerAndSearchableAdminLogs()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { AdminLogsEnabled = true, DummyTicker = false, Connected = true, Destructive = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        using var capture = new ShipRepairAuditCapture(server.ResolveDependency<ILogManager>());
        var context = new ShipRepairAuditContext("audit-test", User: Guid.NewGuid());
        string lineage = null;
        await server.WaitAssertion(() =>
        {
            var original = entities.SpawnEntity("MachineOutpostCore", map.GridCoords);
            entities.System<ShipRepairSystem>().GenerateRepairData(map.Grid);
            var spec = entities.GetComponent<ShipRepairDataComponent>(map.Grid).Chunks.Values.SelectMany(c => c.Entities.Values).Single();
            lineage = spec.RepairLineage.ToString();
            var audit = entities.System<ShipRepairAuditSystem>();
            using (audit.BeginScope(context))
            {
                Assert.That(entities.System<ShipRepairLineageSystem>().TryReconstruct(map.Grid, spec, "MachineOutpostCore",
                    out var replacement, out var error), Is.True, error);
                Assert.That(entities.Deleted(original), Is.True);
                Assert.That(entities.Deleted(replacement), Is.False);
            }
            Assert.That(audit.Current, Is.Null, "A repair must not leak its actor/source into another operation");
            var restored = capture.Messages.Single(m => m.Contains("event=entity-restored "));
            Assert.That(restored, Does.Contain("prototype=MachineOutpostCore").And.Contain("lineage=" + lineage)
                .And.Contain("generation_before=0").And.Contain("generation_after=1")
                .And.Contain("previous_reference=").And.Contain("source=audit-test").And.Contain("operation=" + context.Operation));
            Assert.That(capture.Messages.Single(m => m.Contains("event=obsolete-deleted ")),
                Does.Contain("reason=replaced-by-repair").And.Contain("operation=" + context.Operation));
        });
        var admin = server.ResolveDependency<IAdminLogManager>();
        await PoolManager.WaitUntil(server, async () =>
        {
            var logs = await admin.CurrentRoundLogs(new LogFilter
                { Search = context.Operation.ToString(), Types = [LogType.Construction] });
            return logs.Any(l => l.Message.Contains("event=entity-restored ")) && logs.Any(l => l.Message.Contains("event=obsolete-deleted "));
        });
        var saved = await admin.CurrentRoundLogs(new LogFilter { Search = context.Operation.ToString() });
        Assert.That(saved.Single(l => l.Message.Contains("event=entity-restored ")).Message,
            Does.Contain("prototype=MachineOutpostCore").And.Contain("lineage=" + lineage));
        capture.Dispose();
        await pair.CleanReturnAsync();
    }
}
