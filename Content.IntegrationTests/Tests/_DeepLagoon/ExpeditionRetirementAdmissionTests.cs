using System;
using System.Numerics;
using Content.Server._DeepLagoon.Performance;
using Content.Server.Mind;
using Content.Server.Salvage.Expeditions;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared.Salvage;
using Content.Shared.Salvage.Expeditions;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

#pragma warning disable RA0002 // Seed a legacy flight admitted before dispatch retirement.
[TestFixture, NonParallelizable]
public sealed class ExpeditionRetirementAdmissionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task CachedDestinationCannotStartFlightToRetiringMap(bool dock)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var home = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var target = maps.CreateMap(out _);
            em.EnsureComponent<MapGridComponent>(target); // Native expedition surfaces are both maps and grids.
            var destination = em.AddComponent<FTLDestinationComponent>(target);
            destination.Enabled = true;
            var beacon = em.SpawnEntity(null, new EntityCoordinates(target, Vector2.Zero));
            var shuttle = em.EnsureComponent<ShuttleComponent>(home.Grid);
            em.System<StagedMapDeletionSystem>().Queue(target);
            Assert.That(destination.Enabled, Is.False);
            // Reproduce a cached/programmatic request even if another publisher re-enabled it.
            destination.Enabled = true;
            if (dock) em.System<ShuttleSystem>().FTLToDock(home.Grid, shuttle, beacon);
            else em.System<ShuttleSystem>().FTLToCoordinates(home.Grid, shuttle, new EntityCoordinates(target, Vector2.Zero), Angle.Zero);
            Assert.That(em.HasComponent<FTLComponent>(home.Grid), Is.False);
            Assert.That(em.GetComponent<TransformComponent>(home.Grid).MapUid, Is.EqualTo(home.MapUid));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExpiredDispatchRetirementIsCancelledForArrivedOrInboundCrew(bool inbound)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var home = await pair.CreateTestMap();
        EntityUid target = default, body = default;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            target = em.System<SharedMapSystem>().CreateMap(out _);
            em.EnsureComponent<MapGridComponent>(target);
            var mission = em.AddComponent<SalvageExpeditionComponent>(target);
            mission.MissionParams = new SalvageMissionParams { Index = 1, MissionType = SalvageMissionType.Elimination };
            mission.DispatchExpiresAt = pair.Server.ResolveDependency<IGameTiming>().CurTime - TimeSpan.FromSeconds(1);
            mission.Stage = ExpeditionStage.Added;
            var destination = em.AddComponent<FTLDestinationComponent>(target);
            destination.Enabled = true;
            var deletion = em.System<StagedMapDeletionSystem>();
            deletion.Queue(target);
            if (inbound)
            {
                em.EnsureComponent<ShuttleComponent>(home.Grid);
                var flight = em.AddComponent<FTLComponent>(home.Grid);
                flight.State = FTLState.Travelling;
                flight.TargetCoordinates = new EntityCoordinates(target, Vector2.Zero);
            }
            else
            {
                // Simulate the legacy race: arrival clears the expiry after deletion was queued.
                body = em.SpawnEntity("MobHuman", new EntityCoordinates(target, Vector2.Zero));
                var minds = em.System<MindSystem>();
                minds.TransferTo(minds.CreateMind(null, "Arrived explorer"), body);
                mission.DispatchExpiresAt = null;
                mission.Stage = ExpeditionStage.Running;
            }
            deletion.Update(0);
            Assert.That(deletion.IsPending(target), Is.False);
            Assert.That(deletion.PendingCount, Is.Zero);
            Assert.That(em.EntityExists(target), Is.True);
            if (inbound)
            {
                Assert.That(mission.DispatchExpiresAt, Is.GreaterThan(pair.Server.ResolveDependency<IGameTiming>().CurTime));
                em.RemoveComponent<FTLComponent>(home.Grid);
            }
            else
            {
                Assert.That(em.EntityExists(body), Is.True);
                Assert.That(em.GetComponent<MetaDataComponent>(target).EntityPaused, Is.False);
                Assert.That(destination.Enabled, Is.True);
            }
        });
        await pair.CleanReturnAsync();
    }
}
