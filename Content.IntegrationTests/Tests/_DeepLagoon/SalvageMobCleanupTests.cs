using System.Threading.Tasks;
using Content.Server._NF.Salvage;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class SalvageMobCleanupTests
{
    [Test]
    public async Task RemovingGridRestrictionsSkipsDeletedMobsAndCleansEveryLiveTarget()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var grid = em.SpawnEntity(null, map.GridCoords);
            var restrictions = em.AddComponent<SalvageMobRestrictionsGridComponent>(grid);
            var stale = em.SpawnEntity(null, map.GridCoords);
            em.DeleteEntity(stale);
            restrictions.MobsToKill.Add(stale);
            restrictions.MobsToKill.Add(grid);
            var targets = new[] { em.SpawnEntity(null, map.GridCoords), em.SpawnEntity(null, map.GridCoords) };
            foreach (var target in targets)
            {
                var mob = em.AddComponent<NFSalvageMobRestrictionsComponent>(target);
                mob.LinkedGridEntity = grid;
                mob.DespawnIfOffLinkedGrid = true;
                restrictions.MobsToKill.Add(target);
            }
            var exempt = em.SpawnEntity(null, map.GridCoords);
            var exemptMob = em.AddComponent<NFSalvageMobRestrictionsComponent>(exempt);
            exemptMob.LinkedGridEntity = grid;
            restrictions.MobsToKill.Add(exempt);

            em.RemoveComponent<SalvageMobRestrictionsGridComponent>(grid);

            foreach (var target in targets) Assert.That(em.EntityExists(target), Is.False);
            Assert.That(em.EntityExists(grid), Is.True);
            Assert.That(em.EntityExists(exempt), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
