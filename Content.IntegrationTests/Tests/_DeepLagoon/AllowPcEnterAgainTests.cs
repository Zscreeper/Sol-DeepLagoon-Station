using System;
using System.Linq;
using Content.Server._NF.CryoSleep;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.Preferences.Managers;
using Content.Server.Station.Systems;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared._NF.CCVar;
using Robust.Server.Console;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Moq;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class AllowPcEnterAgainTests
{
    [TestPrototypes]
    private const string StationPrototype = """
        - type: entity
          id: TestCharacterReentryStation
          components:
          - type: StationData
          - type: StationSpawning
          - type: StationJobs
            availableJobs: {}
        """;

    [TestCase("alive")]
    [TestCase("dead")]
    [TestCase("cryo")]
    public async Task CommandPreservesOldBodyAndAllowsOnlyOneSuccessfulSpawn(string state)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var player = pair.Server.PlayerMan.Sessions.Single();
            var ticker = em.System<GameTicker>();
            var cryo = em.System<CryoSleepSystem>();
            var console = pair.Server.ResolveDependency<IServerConsoleHost>();
            var slot = pair.Server.ResolveDependency<IServerPreferencesManager>()
                .GetPreferences(player.UserId).SelectedCharacterIndex;
            pair.Server.CfgMan.SetCVar(CCVars.GameRoleTimers, false);
            pair.Server.CfgMan.SetCVar(NFCCVars.CryoReturnEnabled, true);
            ticker.SetGamePreset("sandbox");
            ticker.StartRound(force: true);
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));

            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MindSystem>().TransferTo(em.System<MindSystem>().GetOrCreateMind(player.UserId).Owner, body);
            cryo.RegisterCharacterSlot(body, player.UserId, slot);
            var oldIdentity = cryo.GetRoundCharacterId(player.UserId, slot);
            var otherUser = new NetUserId(Guid.NewGuid());
            cryo.RegisterCharacterSlot(em.SpawnEntity("MobHuman", map.GridCoords), otherUser, slot);
            ticker.PlayerJoinGame(player, silent: true);
            if (state == "dead")
                em.System<MobStateSystem>().ChangeMobState(body, MobState.Dead);
            if (state == "cryo")
            {
                var pod = em.SpawnEntity("MachineCryoSleepPod", map.GridCoords);
                Assert.That(cryo.InsertBody(body, em.GetComponent<CryoSleepComponent>(pod), false), Is.True);
                cryo.AcceptCryoSleep(body, pod);
            }
            Assert.That(cryo.GetCharacterSpawnBlock(player.UserId, slot), Is.Not.Null);

            // The test console treats WriteError as a failed test. Capture expected
            // validation errors with a shell while retaining the registered command.
            var shell = new Mock<IConsoleShell>();
            var command = console.AvailableCommands["allow_pc_enter_again"];
            command.Execute(shell.Object, "", []);
            command.Execute(shell.Object, "", ["nonexistent_reentry_test_player"]);
            shell.Verify(s => s.WriteError(It.IsAny<string>()), Times.Exactly(2));
            Assert.That(cryo.GetCharacterSpawnBlock(player.UserId, slot), Is.Not.Null);
            console.ExecuteCommand($"allow_pc_enter_again {player.Name}");
            console.ExecuteCommand($"allow_pc_enter_again {player.Name}");
            Assert.That(player.AttachedEntity, Is.Null);
            Assert.That(ticker.PlayerGameStatuses[player.UserId], Is.EqualTo(PlayerGameStatus.NotReadyToPlay));
            Assert.That(em.Deleted(body), Is.False);
            Assert.That(cryo.GetCharacterSpawnBlock(player.UserId, slot), Is.Null);
            Assert.That(cryo.GetCharacterSpawnBlock(otherUser, slot), Is.Not.Null,
                "Permission must apply only to the named account");

            var station = em.SpawnEntity("TestCharacterReentryStation", MapCoordinates.Nullspace);
            em.System<StationSystem>().AddGridToStation(station, map.Grid);
            em.SpawnEntity("SpawnPointLatejoin", map.GridCoords);
            // No jobs: the attempted entry must leave the permission intact.
            ticker.MakeJoinGame(player, station, silent: true);
            Assert.That(player.AttachedEntity, Is.Null);
            Assert.That(cryo.GetCharacterSpawnBlock(player.UserId, slot), Is.Null);
            Assert.That(cryo.GetRoundCharacterId(player.UserId, slot), Is.EqualTo(oldIdentity));

            em.System<StationJobsSystem>().TryAdjustJobSlot(station, "Contractor", 1, createSlot: true);
            ticker.MakeJoinGame(player, station, "Contractor", silent: true);
            Assert.That(player.AttachedEntity, Is.Not.Null.And.Not.EqualTo(body));
            Assert.That(ticker.PlayerGameStatuses[player.UserId], Is.EqualTo(PlayerGameStatus.JoinedGame));
            Assert.That(cryo.GetRoundCharacterId(player.UserId, slot), Is.Not.EqualTo(oldIdentity));
            Assert.That(cryo.GetCharacterSpawnBlock(player.UserId, slot), Is.Not.Null,
                "Repeated grants must not stack; a successful spawn consumes the permission");
            Assert.That(em.Deleted(body), Is.False);
            if (state == "cryo")
                Assert.That(cryo.HasCryosleepingBody(player.UserId), Is.True);
            cryo.DeleteAdministratively(body);
            Assert.That(cryo.GetCharacterSpawnBlock(player.UserId, slot), Is.Not.Null,
                "Deleting the preserved old body must not unlock its replacement");
        });
        await pair.CleanReturnAsync();
    }
}
