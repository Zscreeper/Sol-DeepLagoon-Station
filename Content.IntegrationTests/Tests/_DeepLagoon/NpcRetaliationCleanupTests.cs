using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.EntitySerialization;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

#pragma warning disable RA0002 // Seed legacy serialized attacker memories and verify their cleanup.
[TestFixture, NonParallelizable]
public sealed class NpcRetaliationCleanupTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task ExpiredAndDeletedAttackersAreForgottenWithoutChangingOtherHostility(bool paused)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        EntityUid npc = default, expired = default, current = default, permanent = default;
        NPCRetaliationComponent component = null!;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            npc = em.SpawnEntity(null, map.GridCoords);
            component = em.AddComponent<NPCRetaliationComponent>(npc);
            var factions = em.System<NpcFactionSystem>();
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            expired = em.SpawnEntity(null, map.GridCoords);
            var deleted = em.SpawnEntity(null, map.GridCoords);
            current = em.SpawnEntity(null, map.GridCoords);
            permanent = em.SpawnEntity(null, map.GridCoords);
            foreach (var target in new[] { expired, deleted, current, permanent }) factions.AggroEntity(npc, target);
            component.AttackMemories[expired] = now;
            component.AttackMemories[deleted] = now + TimeSpan.FromMinutes(1);
            component.AttackMemories[current] = now + TimeSpan.FromMinutes(1);
            em.DeleteEntity(deleted);
            if (paused) em.System<SharedMapSystem>().SetPaused(map.MapId, true);
        });
        await Task.Delay(1100); // Allow the paused-entity maintenance interval to elapse.
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            em.System<NPCRetaliationSystem>().Update(0);
            Assert.That(component.AttackMemories.Keys, Is.EquivalentTo(new[] { current }));
            Assert.That(em.System<NpcFactionSystem>().GetHostiles(npc), Is.EquivalentTo(new[] { current, permanent }));
            Assert.That(em.GetComponent<FactionExceptionTrackerComponent>(expired).Entities, Does.Not.Contain(npc));
            Assert.That(em.GetComponent<FactionExceptionTrackerComponent>(current).Entities, Does.Contain(npc));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PausedLegacyMemoryIsCleanedWithoutAFactionExceptionComponent()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        EntityUid npc = default;
        NPCRetaliationComponent memory = null!;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            npc = em.SpawnEntity(null, map.GridCoords);
            memory = em.AddComponent<NPCRetaliationComponent>(npc);
            memory.AttackMemories[EntityUid.Invalid] = TimeSpan.MaxValue;
            em.System<SharedMapSystem>().SetPaused(map.MapId, true);
        });
        await Task.Delay(1100);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            em.System<NPCRetaliationSystem>().Update(0);
            Assert.That(memory.AttackMemories, Is.Empty);
            Assert.That(em.HasComponent<FactionExceptionComponent>(npc), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PausedNpcWithExpiredExternalAttackerCanBeSerializedAsAClosedGraph()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        EntityUid planet = default, npc = default, inside = default;
        NPCRetaliationComponent memory = null!;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            planet = maps.CreateMap(out var planetId);
            var coords = new EntityCoordinates(planet, Vector2.Zero);
            npc = em.SpawnEntity(null, coords);
            inside = em.SpawnEntity(null, coords);
            var outside = em.SpawnEntity(null, map.GridCoords);
            memory = em.AddComponent<NPCRetaliationComponent>(npc);
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            var factions = em.System<NpcFactionSystem>();
            factions.AggroEntity(npc, outside);
            factions.AggroEntity(npc, inside);
            memory.AttackMemories[outside] = now;
            memory.AttackMemories[inside] = now + TimeSpan.FromMinutes(1);
            maps.SetPaused(planetId, true);
        });
        await Task.Delay(1100);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            em.System<NPCRetaliationSystem>().Update(0);
            Assert.That(em.GetComponent<TransformComponent>(npc).ParentUid, Is.EqualTo(planet));
            var graph = new HashSet<EntityUid> { planet, npc, inside };
            var serializer = new EntitySerializer(em.EntitySysManager.DependencyCollection, new SerializationOptions
            {
                Category = FileCategory.Map, MissingEntityBehaviour = MissingEntityBehaviour.Ignore,
                RejectExternalReferences = true, EntityExceptionBehaviour = EntityExceptionBehaviour.Rethrow,
            });
            serializer.OnIsSerializeable += (Entity<MetaDataComponent> entity, ref bool allowed) => allowed &= graph.Contains(entity.Owner);
            serializer.ReserveYamlIds(graph);
            foreach (var entity in graph) serializer.SerializeEntity(entity);
            Assert.That(serializer.ErroringEntities, Is.Empty);
            Assert.That(serializer.EntityData.Count, Is.EqualTo(3));
            Assert.That(memory.AttackMemories.ContainsKey(inside), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
