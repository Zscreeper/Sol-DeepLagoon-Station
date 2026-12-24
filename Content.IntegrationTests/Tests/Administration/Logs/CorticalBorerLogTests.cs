using System.Linq;
using Content.Server._Mono.CorticalBorer;
using Content.Server.Administration.Logs;
using Content.Server.Mind;
using Content.Shared._Mono.CorticalBorer;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Tag;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Administration.Logs;

[TestFixture, NonParallelizable]
public sealed class CorticalBorerLogTests
{
    [Test]
    public async Task BothPlayersRemainSearchableAcrossControlAndEggLaying()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { AdminLogsEnabled = true, DummyTicker = false, Connected = true, Destructive = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var wormPlayer = server.PlayerMan.Sessions.Single();
        var hostPlayer = await server.AddDummySession("borer_host");
        await PoolManager.WaitUntil(server, () => hostPlayer.Status == SessionStatus.InGame, 600);

        await server.WaitAssertion(() =>
        {
            var worm = entities.SpawnAttachedTo("MobCorticalBorer", map.GridCoords);
            var host = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = entities.System<MindSystem>();
            minds.TransferTo(minds.GetOrCreateMind(wormPlayer.UserId).Owner, worm);
            minds.TransferTo(minds.GetOrCreateMind(hostPlayer.UserId).Owner, host);
            var system = entities.System<CorticalBorerSystem>();
            var component = entities.GetComponent<CorticalBorerComponent>(worm);
            ProtoId<CorticalBorerChemicalPrototype> reagentId = "borerBicaridine";
            var reagent = server.ResolveDependency<IPrototypeManager>().Index(reagentId);
            Assert.That(system.TryInjectHost((worm, component), reagent, 2), Is.False);

            var start = new CorticalInfestEvent { Performer = worm, Target = host };
            entities.EventBus.RaiseLocalEvent(worm, start);
            var pending = entities.GetComponent<DoAfterComponent>(worm).DoAfters.Keys.Single();
            entities.System<SharedDoAfterSystem>().Cancel(worm, pending);
            Assert.That(component.Host, Is.Null);

            entities.System<TagSystem>().TryAddTag(worm, "InstantDoAfters");
            var retry = new CorticalInfestEvent { Performer = worm, Target = host };
            entities.EventBus.RaiseLocalEvent(worm, retry);
            Assert.That(component.Host, Is.EqualTo(host));
            Assert.That(system.TryToggleCheckBlood((worm, component)), Is.True);
            Assert.That(system.TryInjectHost((worm, component), reagent, 3), Is.True);

            var infested = entities.GetComponent<CorticalBorerInfestedComponent>(host);
            system.TakeControlHost((worm, component), infested);
            Assert.That(wormPlayer.AttachedEntity, Is.EqualTo(host));
            system.UpdateChems((worm, component), component.EggCost);
            var lay = new CorticalLayEggEvent { Performer = host };
            entities.EventBus.RaiseLocalEvent(host, lay);
            Assert.That(lay.Handled, Is.True);
            system.EndControl((worm, component));
            Assert.That(hostPlayer.AttachedEntity, Is.EqualTo(host));
            Assert.That(wormPlayer.AttachedEntity, Is.EqualTo(worm));
            Assert.That(system.TryEjectBorer((worm, component)), Is.True);
            Assert.That(system.TryEjectBorer((worm, component)), Is.False);
        });

        var logs = server.ResolveDependency<IAdminLogManager>();
        var rows = await logs.CurrentRoundLogs(new LogFilter
        {
            Types = [LogType.CorticalBorer],
            AllPlayers = [wormPlayer.UserId.UserId, hostPlayer.UserId.UserId],
            DateOrder = DateOrder.Ascending,
        });
        var messages = rows.Select(row => row.Message).ToArray();
        string[] expected = ["начал заражение", "не завершил заражение", "заразил носителя", "анализ крови", "Bicaridine, доза 3",
            "захватил управление", "отложил яйцо", "прекратил управление", "покинул носителя"];
        Assert.That(messages, Has.Length.EqualTo(expected.Length), string.Join(Environment.NewLine, messages));
        for (var i = 0; i < expected.Length; i++)
            Assert.That(messages[i], Does.Contain(expected[i]));
        Assert.That(messages[5], Does.Contain(wormPlayer.Name).And.Contain(hostPlayer.Name));
        await pair.CleanReturnAsync();
    }
}
