using System.Linq;
using System.Net;
using Content.Server._DeepLagoon.BodyInsurance;
using Content.Server._DeepLagoon.Exchange;
using Content.Server.Administration.Logs;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Implants;
using Content.Server.Mind;
using Content.Server.Polymorph.Systems;
using Content.Shared._DeepLagoon.BodyInsurance;
using Content.Shared._DeepLagoon.Economy;
using Content.Shared._NF.Bank.Components;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests.Administration.Logs;

[TestFixture, NonParallelizable]
public sealed class StationActionLogTests
{
    private static PoolSettings Settings => new()
        { AdminLogsEnabled = true, DummyTicker = false, Connected = true, Destructive = true };

    [Test]
    public async Task TransferIsSearchableByAllThreeAccountsWithoutAttachedBodies()
    {
        await using var pair = await PoolManager.GetServerClient(Settings);
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var actor = server.PlayerMan.Sessions.Single();
        var database = server.ResolveDependency<IServerDbManager>();
        var owner = new NetUserId(Guid.NewGuid());
        var target = new NetUserId(Guid.NewGuid());
        await database.UpdatePlayerRecordAsync(owner, "wallet_sender", IPAddress.Loopback, null);
        await database.UpdatePlayerRecordAsync(target, "wallet_recipient", IPAddress.Loopback, null);
        var transfer = new CommittedExchangeTransfer(Guid.NewGuid(), actor.UserId.UserId, "Инициатор",
            owner.UserId, "Отправитель", "DL-SOURCE-123456", target.UserId, "Получатель",
            "DL-TARGET-654321", "ideas", 1234);
        await server.WaitAssertion(() =>
        {
            var device = server.EntMan.SpawnAttachedTo(null, map.GridCoords);
            var exchange = server.EntMan.System<ExchangeSystem>();
            exchange.LogTransfer(transfer, device, "DeepTrade");
            exchange.LogTransfer(null, device, "DeepTrade");
        });
        var logs = server.ResolveDependency<IAdminLogManager>();
        var roundId = server.EntMan.System<GameTicker>().RoundId;
        var filterPlayers = await logs.LogPlayers(roundId);
        Assert.That(filterPlayers[transfer.Sender], Is.EqualTo("wallet_sender"));
        Assert.That(filterPlayers[transfer.Recipient], Is.EqualTo("wallet_recipient"));
        Assert.That((await logs.Round(roundId)).Players.Any(p => p.UserId == transfer.Recipient), Is.False);
        await PoolManager.WaitUntil(server, async () =>
            (await database.GetAdminLogPlayers(roundId, null)).ContainsKey(transfer.Recipient), 600);
        var rows = await logs.CurrentRoundLogs(new LogFilter
        {
            Types = [LogType.ExchangeTransfer],
            AllPlayers = [transfer.Initiator, transfer.Sender, transfer.Recipient],
        });
        var message = rows.Single().Message;
        Assert.That(message, Does.Contain(transfer.Operation.ToString("N")).And.Contain("DeepTrade")
            .And.Contain(transfer.SenderAddress).And.Contain(transfer.RecipientAddress)
            .And.Contain(TradeCurrency.Format(transfer.Units, transfer.Asset)));
        await pair.CleanReturnAsync();
    }

    [TestCase("AdminBreadSmite", "FoodBreadPlain")]
    [TestCase("AdminMonkeySmite", "MobMonkey")]
    public async Task PolymorphAndReturnKeepThePlayerAndDistinguishNpcEvents(string prototype, string form)
    {
        await using var pair = await PoolManager.GetServerClient(Settings);
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var player = server.PlayerMan.Sessions.Single();
        await server.WaitAssertion(() =>
        {
            var body = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = entities.System<MindSystem>();
            minds.TransferTo(minds.GetOrCreateMind(player.UserId).Owner, body);
            var system = entities.System<PolymorphSystem>();
            var child = system.PolymorphEntity(body, prototype, "способность", body);
            Assert.That(child, Is.Not.Null);
            Assert.That(system.Revert(child!.Value, "добровольный возврат", child), Is.EqualTo(body));
            Assert.That(player.AttachedEntity, Is.EqualTo(body));
            var npc = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var other = system.PolymorphEntity(npc, prototype, "артефакт", body);
            Assert.That(system.Revert(other!.Value, "истекло время действия"), Is.EqualTo(npc));
        });
        var logs = server.ResolveDependency<IAdminLogManager>();
        var rows = await logs.CurrentRoundLogs(new LogFilter { Types = [LogType.Polymorph], DateOrder = DateOrder.Ascending });
        Assert.That(rows, Has.Count.EqualTo(4));
        Assert.That(rows.Select(r => r.Impact), Is.EqualTo(new[] { LogImpact.Medium, LogImpact.Medium, LogImpact.Low, LogImpact.Low }));
        Assert.That(rows[0].Message, Does.Contain("MobHuman").And.Contain(form).And.Contain(prototype));
        Assert.That(rows[1].Message, Does.Contain("добровольный возврат").And.Contain(prototype));
        Assert.That(rows[3].Message, Does.Contain("истекло время").And.Contain("артефакт"));
        var involvingPlayer = await logs.CurrentRoundLogs(new LogFilter
            { Types = [LogType.Polymorph], AllPlayers = [player.UserId.UserId] });
        Assert.That(involvingPlayer, Has.Count.EqualTo(3));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BothRescuesConsumeOnePolicyAndOnlySuccessfulRewardsAreLogged()
    {
        await using var pair = await PoolManager.GetServerClient(Settings);
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var rescuer = server.PlayerMan.Sessions.Single();
        var owner = await server.AddDummySession("insurance_owner");
        await PoolManager.WaitUntil(server, () => owner.Status == SessionStatus.InGame, 600);
        await server.WaitAssertion(() =>
        {
            var system = entities.System<BodyInsuranceSystem>();
            var mobs = entities.System<MobStateSystem>();
            EntityUid InsuredBody()
            {
                var body = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                entities.System<SubdermalImplantSystem>().AddImplant(body, "BodyInsuranceImplant");
                var policy = entities.GetComponent<BodyInsuranceComponent>(body);
                policy.InsuranceAccount = owner.UserId;
                policy.PaidInsurancePrice = 20000;
                policy.ReturnDelay = policy.ReturnDuration = 0;
                mobs.ChangeMobState(body, MobState.Dead);
                return body;
            }

            entities.SpawnAttachedTo("BodyInsuranceMachine", map.GridCoords);
            var ordinary = InsuredBody();
            entities.EventBus.RaiseLocalEvent(ordinary, new BodyInsuranceReturnEvent { Performer = ordinary });
            Assert.That(entities.GetComponent<BodyInsuranceComponent>(ordinary).Insured, Is.False);
            var expedition = InsuredBody();
            Assert.That(system.TryExpeditionRescue(expedition, map.Grid, map.GridCoords), Is.True);
            Assert.That(system.TryExpeditionRescue(expedition, map.Grid, map.GridCoords), Is.False);
            var medic = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = entities.System<MindSystem>();
            minds.TransferTo(minds.GetOrCreateMind(rescuer.UserId).Owner, medic);
            entities.EnsureComponent<BankAccountComponent>(medic);
            system.RewardBodyDiscovery(expedition, medic);
            system.RewardBodyDiscovery(expedition, medic);
            system.RewardBodyRevival(expedition, medic);
            mobs.ChangeMobState(expedition, MobState.Alive);
            system.RewardBodyRevival(expedition, medic);
            system.RewardBodyRevival(expedition, medic);
        });
        var logs = server.ResolveDependency<IAdminLogManager>();
        var rows = await logs.CurrentRoundLogs(new LogFilter
            { Types = [LogType.BodyInsurance], AllPlayers = [owner.UserId.UserId], DateOrder = DateOrder.Ascending });
        Assert.That(rows, Has.Count.EqualTo(4), string.Join(Environment.NewLine, rows.Select(row => row.Message)));
        Assert.That(rows[0].Message, Does.Contain("Страховой возврат").And.Contain("BodyInsuranceRescueBag").And.Contain("полис израсходован"));
        Assert.That(rows[1].Message, Does.Contain("экспедиционный шаттл").And.Contain("полис израсходован"));
        Assert.That(rows[2].Message, Does.Contain("обнаружение").And.Contain("10000"));
        Assert.That(rows[3].Message, Does.Contain("реанимацию").And.Contain("3000"));
        Assert.That(rows.Count(r => r.Players.Contains(rescuer.UserId.UserId)), Is.EqualTo(2));
        await pair.CleanReturnAsync();
    }
}
