using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server._Mono.ShipRepair;
using Content.Server.Database;
using Content.Server.Preferences.Managers;
using Content.Server.Storage.Components;
using Content.Shared._DeepLagoon.PersonalStorage;
using Content.Shared._Mono.ShipRepair.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Robust.Shared.Asynchronous;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ShipRepairStorageTests
{
    [Test]
    public async Task CrashRecoveryReaderRejectsInvalidatedCopiesWithTheirContents()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var server = pair.Server;
        var e = server.EntMan;
        var map = await pair.CreateTestMap();
        var recovery = e.System<CrashRecoverySystem>();
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(RecoveryCVars.Scope, "repair_recovery_" + Guid.NewGuid().ToString("N"));
            server.CfgMan.SetCVar(RecoveryCVars.Enabled, true);
        });
        await PoolManager.WaitUntil(server, () => recovery.Ready, 3600);
        await server.WaitAssertion(() =>
        {
            var original = e.SpawnEntity("WallShuttle", map.GridCoords);
            var contents = e.SpawnEntity("Crowbar", new Robust.Shared.Map.EntityCoordinates(original, System.Numerics.Vector2.Zero));
            var survivor = e.SpawnEntity("Screwdriver", map.GridCoords);
            e.System<ShipRepairSystem>().GenerateRepairData(map.Grid);
            var blueprint = e.GetComponent<ShipRepairDataComponent>(map.Grid);
            var spec = blueprint.Chunks.Values.SelectMany(c => c.Entities.Values).Single();
            var saved = recovery.CaptureExternalDelivery(Guid.NewGuid(), 123, new[] { original, contents, survivor })!;
            e.DeleteEntity(original);
            e.DeleteEntity(survivor);
            Assert.That(e.System<ShipRepairLineageSystem>().TryReconstruct(map.Grid, spec, "WallShuttle", out var replacement, out var error), Is.True, error);
            Assert.That(recovery.TryLoadRecoveryEntities(saved.Assets, out var result), Is.True);
            var live = result!.Entities.Where(uid => !e.Deleted(uid)).ToArray();
            Assert.That(live.Select(uid => e.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID), Is.EquivalentTo(new[] { "Screwdriver" }));
            Assert.That(e.Deleted(replacement), Is.False);
            foreach (var uid in live) e.DeleteEntity(uid);
        });
        await recovery.CloseNormally();
        await recovery.StopWorker();
        await pair.CleanReturnAsync();
    }

    [TestCase(false, "WeaponTurretRAC30", false)]
    [TestCase(true, "WeaponTurretRAC30", false)]
    [TestCase(false, "MachineOutpostCore", false)]
    [TestCase(true, "MachineOutpostCore", false)]
    [TestCase(false, "MachineOutpostCore", true)]
    [TestCase(true, "MachineOutpostCore", true)]
    public async Task WithdrawingInvalidatedEquipmentConsumesItsSnapshotAndPreservesUnrelatedContents(
        bool nested, string prototype, bool untrackedOriginal)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var server = pair.Server;
        using var audit = new ShipRepairAuditCapture(server.ResolveDependency<ILogManager>());
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var session = await server.AddDummySession("repair_storage");
        var preferences = server.ResolveDependency<IServerPreferencesManager>();
        await PoolManager.WaitUntil(server, () => preferences.TryGetCachedPreferences(session.UserId, out _));
        var db = server.ResolveDependency<IServerDbManager>();
        var recovery = entities.System<CrashRecoverySystem>();
        var storage = entities.System<PersonalStorageSystem>();
        var lineages = entities.System<ShipRepairLineageSystem>();
        var scope = "repair_storage_" + Guid.NewGuid().ToString("N");
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(RecoveryCVars.Scope, scope);
            server.CfgMan.SetCVar(RecoveryCVars.Enabled, true);
        });
        await PoolManager.WaitUntil(server, () => recovery.Ready, 3600);
        EntityUid actor = default, box = default, gun = default, root = default, replacement = default;
        ShipRepairEntitySpecifier spec = null!;
        var tasks = server.ResolveDependency<ITaskManager>();
        var work = (IDictionary)typeof(PersonalStorageSystem).GetField("_work", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(storage)!;
        await server.WaitAssertion(() =>
        {
            var read = db.ReadEconomyAccountAsync(session.UserId.UserId, preferences.GetPreferences(session.UserId).SelectedCharacterIndex);
            tasks.BlockWaitOnTask(read);
            var account = read.GetAwaiter().GetResult();
            actor = entities.SpawnEntity("MobHumanDummy", map.GridCoords);
            entities.EnsureComponent<MobStateComponent>(actor);
            server.PlayerMan.SetAttachedEntity(session, actor);
            recovery.RegisterBody(actor, session.UserId.UserId, account.Profile, account.Slot);
            box = entities.SpawnEntity("DLPersonalStorageBox", map.GridCoords);
            entities.System<Robust.Shared.Physics.Systems.SharedPhysicsSystem>().SetCanCollide(box, false);
            entities.System<SharedUserInterfaceSystem>().OpenUi(box, PersonalStorageUiKey.Key, actor);
            entities.SpawnEntity("HardpointDebugMedium", map.GridCoords);
            gun = entities.SpawnEntity(prototype, map.GridCoords);
            entities.System<ShipRepairSystem>().GenerateRepairData(map.Grid);
            var blueprint = entities.GetComponent<ShipRepairDataComponent>(map.Grid);
            spec = blueprint.Chunks.Values.SelectMany(c => c.Entities.Values)
                .Single(s => blueprint.EntityPalette[s.ProtoIndex].Id == prototype);
            Assert.That(spec.RepairLineage, Is.Not.EqualTo(Guid.Empty));
            // Legacy/admin-created originals can still be referenced by a blueprint without
            // carrying its identity themselves. Storage must repair that link before saving.
            if (untrackedOriginal) entities.RemoveComponent<ShipRepairOriginComponent>(gun);
            entities.System<SharedTransformSystem>().Unanchor(gun);
            root = gun;
            if (nested)
            {
                root = entities.SpawnEntity("CrateGenericSteel", map.GridCoords);
                var contents = entities.GetComponent<EntityStorageComponent>(root).Contents;
                Assert.That(entities.System<SharedContainerSystem>().Insert(gun, contents), Is.True);
                var keep = entities.SpawnEntity("Crowbar", map.GridCoords);
                Assert.That(entities.System<SharedContainerSystem>().Insert(keep, contents), Is.True);
            }
            entities.System<MetaDataSystem>().SetEntityName(root, "repair-storage-root");
            entities.EventBus.RaiseLocalEvent(box, new InteractUsingEvent(actor, root, box, map.GridCoords));
        });
        await PoolManager.WaitUntil(server, () => work.Count == 0, 3600);
        var stored = (await db.GetPersonalStorageAsync(scope, recovery.RunIdentity, session.UserId.UserId)).Catalog.Single();
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.Deleted(root), Is.True);
            Assert.That(lineages.TryReconstruct(map.Grid, spec, prototype, out replacement, out var error), Is.True, error);
            entities.EventBus.RaiseLocalEvent(box, new PersonalStorageAction("withdraw", Guid.NewGuid(), stored.Id)
                { Actor = actor, UiKey = PersonalStorageUiKey.Key });
        });
        await PoolManager.WaitUntil(server, () => work.Count == 0, 3600);
        Assert.That((await db.GetPersonalStorageAsync(scope, recovery.RunIdentity, session.UserId.UserId)).Catalog, Is.Empty);
        await server.WaitAssertion(() =>
        {
            var copies = entities.EntityQuery<ShipRepairOriginComponent>(true).Where(c => c.Identity == spec.RepairLineage).ToArray();
            Assert.That(copies, Has.Length.EqualTo(1));
            Assert.That(copies.Single().Owner, Is.EqualTo(replacement));
            Assert.That(entities.EntityQuery<MetaDataComponent, TransformComponent>(true)
                .Count(e => e.Item1.EntityPrototype?.ID == prototype && e.Item2.MapUid == map.MapUid), Is.EqualTo(1),
                "An untracked saved original must not escape the lineage check");
            if (nested)
            {
                var crate = entities.EntityQuery<MetaDataComponent, TransformComponent>(true)
                    .Single(e => e.Item1.EntityName == "repair-storage-root" && e.Item2.MapUid == map.MapUid && !e.Item1.EntityPaused).Item1.Owner;
                Assert.That(entities.GetComponent<EntityStorageComponent>(crate).Contents.ContainedEntities
                    .Select(uid => entities.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID), Is.EquivalentTo(new[] { "Crowbar" }));
            }
        });
        // Repeat with the restored generation: the exploit must not work on its next cycle either.
        await server.WaitAssertion(() =>
        {
            entities.System<SharedTransformSystem>().Unanchor(replacement);
            entities.EventBus.RaiseLocalEvent(box, new InteractUsingEvent(actor, replacement, box, map.GridCoords));
        });
        await PoolManager.WaitUntil(server, () => work.Count == 0, 3600);
        var storedReplacement = (await db.GetPersonalStorageAsync(scope, recovery.RunIdentity, session.UserId.UserId)).Catalog.Single();
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.Deleted(replacement), Is.True);
            Assert.That(lineages.TryReconstruct(map.Grid, spec, prototype, out replacement, out var error), Is.True, error);
            entities.EventBus.RaiseLocalEvent(box, new PersonalStorageAction("withdraw", Guid.NewGuid(), storedReplacement.Id)
                { Actor = actor, UiKey = PersonalStorageUiKey.Key });
        });
        await PoolManager.WaitUntil(server, () => work.Count == 0, 3600);
        Assert.That((await db.GetPersonalStorageAsync(scope, recovery.RunIdentity, session.UserId.UserId)).Catalog, Is.Empty);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<ShipRepairOriginComponent>(replacement).Generation, Is.EqualTo(2));
            Assert.That(entities.EntityQuery<MetaDataComponent, TransformComponent>(true)
                .Count(e => e.Item1.EntityPrototype?.ID == prototype && e.Item2.MapUid == map.MapUid), Is.EqualTo(1));
            var cleanups = audit.Messages.Where(m => m.Contains("event=storage-cleaned ")).ToArray();
            Assert.That(cleanups, Has.Length.EqualTo(2));
            Assert.That(cleanups.All(m => m.Contains("source=personal-storage") && m.Contains("user=" + session.UserId.UserId)), Is.True);
            Assert.That(audit.Messages.Any(m => m.Contains("event=obsolete-deleted ") && m.Contains("stored_item=" + stored.Id)
                && m.Contains("lineage=" + spec.RepairLineage)), Is.True);
            Assert.That(entities.System<ShipRepairAuditSystem>().Current, Is.Null,
                "Incremental storage loading must not leak its audit context across ticks");
        });
        await recovery.CloseNormally();
        await recovery.StopWorker();
        audit.Dispose();
        await pair.CleanReturnAsync();
    }
}
