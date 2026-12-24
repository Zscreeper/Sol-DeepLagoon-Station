using System.Collections.Generic;
using System.Linq;
using Content.Server.Administration.Logs;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Administration.Logs;

[TestFixture]
[TestOf(typeof(AdminLogSystem))]
public sealed class FilterTests
{
    [Test]
    public async Task LiteralRussianSubstringInCacheAndDatabase()
    {
        await using var pair = await PoolManager.GetServerClient(AddTests.LogTestSettings);
        var server = pair.Server;
        var logs = server.ResolveDependency<IAdminLogManager>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var previous = config.GetCVar(CCVars.AdminLogsQueueMax);
        var tag = Guid.NewGuid().ToString("N");
        var query = new LogFilter { Search = $"зерНЫй МеЧ %_ {tag}", Types = [LogType.Pickup] };
        try
        {
            await server.WaitPost(() =>
            {
                config.SetCVar(CCVars.AdminLogsQueueMax, 1);
                logs.Add(LogType.Pickup, $"Лазерный меч %_ {tag} первый");
                logs.Add(LogType.Pickup, $"Лазерный меч XX {tag} лишний");
                logs.Add(LogType.Pickup, $"Лазерный меч %_ {tag} второй");
            });
            var cached = await logs.CurrentRoundLogs(query);
            Assert.That(cached, Has.Count.EqualTo(2));
            var stored = new List<string>();
            await PoolManager.WaitUntil(server, async () =>
            {
                stored.Clear();
                await foreach (var message in logs.CurrentRoundMessages(query)) stored.Add(message);
                return stored.Count > 0;
            }, tickStep: 10);
            Assert.That(stored, Is.EqualTo(cached.Select(x => x.Message)));

            query.LastLogId = cached[0].Id;
            query.LogsSent = 1;
            await server.WaitPost(() => logs.Add(LogType.Pickup, $"Лазерный меч %_ {tag} позднее"));
            Assert.That((await logs.CurrentRoundLogs(query)).Single().Id, Is.EqualTo(cached[1].Id));
            stored.Clear();
            await foreach (var message in logs.CurrentRoundMessages(query)) stored.Add(message);
            Assert.That(stored.Single(), Is.EqualTo(cached[1].Message));
        }
        finally
        {
            await server.WaitPost(() => config.SetCVar(CCVars.AdminLogsQueueMax, previous));
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    [TestCase(DateOrder.Ascending)]
    [TestCase(DateOrder.Descending)]
    public async Task Date(DateOrder order)
    {
        await using var pair = await PoolManager.GetServerClient(AddTests.LogTestSettings);
        var server = pair.Server;

        var sEntities = server.ResolveDependency<IEntityManager>();

        var sAdminLogSystem = server.ResolveDependency<IAdminLogManager>();

        var commonGuid = Guid.NewGuid();
        var firstGuid = Guid.NewGuid();
        var secondGuid = Guid.NewGuid();
        var testMap = await pair.CreateTestMap();
        var coordinates = testMap.GridCoords;

        await server.WaitPost(() =>
        {
            var entity = sEntities.SpawnEntity(null, coordinates);

            sAdminLogSystem.Add(LogType.Unknown, $"{entity:Entity} test log: {commonGuid} {firstGuid}");
        });

        await Task.Delay(2000);

        await server.WaitPost(() =>
        {
            var entity = sEntities.SpawnEntity(null, coordinates);

            sAdminLogSystem.Add(LogType.Unknown, $"{entity:Entity} test log: {commonGuid} {secondGuid}");
        });

        await PoolManager.WaitUntil(server, async () =>
        {
            var commonGuidStr = commonGuid.ToString();

            string firstGuidStr;
            string secondGuidStr;

            switch (order)
            {
                case DateOrder.Ascending:
                    // Oldest first
                    firstGuidStr = firstGuid.ToString();
                    secondGuidStr = secondGuid.ToString();
                    break;
                case DateOrder.Descending:
                    // Newest first
                    firstGuidStr = secondGuid.ToString();
                    secondGuidStr = firstGuid.ToString();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(order), order, null);
            }

            var firstFound = false;
            var secondFound = false;

            var both = await sAdminLogSystem.CurrentRoundLogs(new LogFilter
            {
                Search = commonGuidStr,
                DateOrder = order
            });

            foreach (var log in both)
            {
                if (!log.Message.Contains(commonGuidStr))
                {
                    continue;
                }

                if (!firstFound)
                {
                    Assert.That(log.Message, Does.Contain(firstGuidStr));
                    firstFound = true;
                    continue;
                }

                Assert.That(log.Message, Does.Contain(secondGuidStr));
                secondFound = true;
                break;
            }

            return firstFound && secondFound;
        });
        await pair.CleanReturnAsync();
    }
}
