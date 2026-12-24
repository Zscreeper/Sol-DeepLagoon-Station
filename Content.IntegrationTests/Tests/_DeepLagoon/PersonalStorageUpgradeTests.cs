using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._DeepLagoon.PersonalStorage;
using Content.Server.Database;
using Content.Server.Preferences.Managers;
using Content.Server.Storage.Components;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Interaction;
using Content.Shared.Storage;
using Robust.Shared.Asynchronous;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class PersonalStorageUpgradeTests : PersonalStorageServerTest
{
    [Test]
    public async Task WallUpgradesEnforceOwnershipPairingAndRange()
    {
        var (server, map) = await StartStorageServer();
        var e = server.EntMan;
        var owner = await server.AddDummySession("storage_upgrade_owner");
        var stranger = await server.AddDummySession("storage_upgrade_stranger");
        EntityUid magnetTerminal = default, magnetItem = default;
        var scope = "upgrade" + Guid.NewGuid().ToString("N");
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        await PoolManager.WaitUntil(server, () => prefs.TryGetCachedPreferences(owner.UserId, out _) && prefs.TryGetCachedPreferences(stranger.UserId, out _));
        await server.WaitAssertion(() => server.CfgMan.SetCVar(RecoveryCVars.Scope, scope));
        await PoolManager.WaitUntil(server, () => e.System<CrashRecoverySystem>().Ready, 3600);
        await server.WaitAssertion(() =>
        {
            var system = e.System<PersonalStorageSystem>();
            var transform = e.System<SharedTransformSystem>();
            var containers = e.System<SharedContainerSystem>();
            var maps = e.System<SharedMapSystem>();
            var floor = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = -4; x <= 9; x++)
                for (var y = -4; y <= 4; y++) maps.SetTile(map.Grid, new Robust.Shared.Maths.Vector2i(x, y), floor);
            var actor = e.SpawnEntity("MobHumanDummy", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(owner, actor);
            var otherActor = e.SpawnEntity("MobHumanDummy", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(stranger, otherActor);
            var db = server.ResolveDependency<IServerDbManager>();
            var tasks = server.ResolveDependency<ITaskManager>();
            foreach (var (session, mob) in new[] { (owner, actor), (stranger, otherActor) })
            {
                var read = db.ReadEconomyAccountAsync(session.UserId.UserId, prefs.GetPreferences(session.UserId).SelectedCharacterIndex);
                tasks.BlockWaitOnTask(read);
                var account = read.GetAwaiter().GetResult();
                e.System<CrashRecoverySystem>().RegisterBody(mob, session.UserId.UserId, account.Profile, account.Slot);
            }
            var closet = e.SpawnEntity("ClosetWall", map.GridCoords);
            Assert.That(e.GetComponent<EntityStorageComponent>(closet).Capacity, Is.EqualTo(200));
            var fridge = e.SpawnEntity("ShelfWallFreezerWhite", map.GridCoords);
            Assert.That(e.HasComponent<PersonalStorageUpgradeableComponent>(fridge), Is.True);
            Assert.That(e.GetComponent<StorageComponent>(fridge).Grid.Sum(box => (box.Width + 1) * (box.Height + 1)), Is.EqualTo(60));

            (EntityUid Kit, EntityUid Device) Bundle()
            {
                var bundle = e.SpawnEntity("DLPersonalStorageUpgradeBundle", map.GridCoords);
                var contents = e.GetComponent<EntityStorageComponent>(bundle).Contents.ContainedEntities.ToArray();
                var kit = contents.Single(uid => e.HasComponent<PersonalStorageUpgradeComponent>(uid));
                var device = contents.Single(uid => e.HasComponent<PersonalStorageTransporterComponent>(uid));
                Assert.That(e.GetComponent<PersonalStorageUpgradeComponent>(kit).Link, Is.Not.EqualTo(Guid.Empty));
                Assert.That(e.GetComponent<PersonalStorageTransporterComponent>(device).Link, Is.EqualTo(e.GetComponent<PersonalStorageUpgradeComponent>(kit).Link));
                containers.TryRemoveFromContainer(device, force: true);
                var savedLink = e.GetComponent<PersonalStorageUpgradeComponent>(kit).Link;
                typeof(PersonalStorageSystem).GetMethod("OnUpgradeBundle", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(system, [bundle, e.GetComponent<PersonalStorageUpgradeBundleComponent>(bundle), new MapInitEvent()]);
                Assert.That(e.GetComponent<PersonalStorageUpgradeComponent>(kit).Link, Is.EqualTo(savedLink),
                    "Restoring a partially unpacked bundle must retain its extracted transporter's link.");
                containers.TryRemoveFromContainer(kit, force: true);
                return (kit, device);
            }
            void Use(EntityUid target, EntityUid kit) => e.EventBus.RaiseLocalEvent(target, new InteractUsingEvent(actor, kit, target, map.GridCoords));
            var first = Bundle(); var second = Bundle();
            Assert.That(e.GetComponent<PersonalStorageUpgradeComponent>(first.Kit).Link, Is.Not.EqualTo(e.GetComponent<PersonalStorageUpgradeComponent>(second.Kit).Link));
            var shipOwner = e.EnsureComponent<ShipOwnershipComponent>(map.Grid);
            shipOwner.OwnerUserId = stranger.UserId;
            Use(closet, first.Kit);
            Assert.That(e.HasComponent<PersonalStorageTerminalComponent>(closet), Is.False);
            shipOwner.OwnerUserId = owner.UserId;
            Use(closet, first.Kit);
            var terminal = e.GetComponent<PersonalStorageTerminalComponent>(closet);
            Assert.That(terminal.StorageOwner, Is.EqualTo(owner.UserId.UserId));
            Assert.That(e.HasComponent<EntityStorageComponent>(closet), Is.False, "The public cupboard compartment must be replaced by the private terminal.");
            Assert.That(terminal.MagnetEnabled, Is.False);
            Assert.That(e.GetComponent<PersonalStorageTransporterComponent>(first.Device).StorageOwner, Is.EqualTo(owner.UserId.UserId));
            Assert.That(e.GetComponent<MetaDataComponent>(closet).EntityName, Does.Contain("Bluespace").Or.Contain("Блюспейс"));
            var access = typeof(PersonalStorageSystem).GetMethod("GetContext", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.That(access.Invoke(system, [closet, actor, true]), Is.Not.Null);
            Assert.That(access.Invoke(system, [closet, otherActor, true]), Is.Null);
            Assert.That(access.Invoke(system, [first.Device, otherActor, false]), Is.Null);

            var nearby = typeof(PersonalStorageSystem).GetMethod("HasNearbyTerminal", BindingFlags.NonPublic | BindingFlags.Instance)!;
            bool Near(EntityUid device) => (bool)nearby.Invoke(system, [device])!;
            Assert.That(Near(first.Device), Is.True);
            Assert.That(Near(second.Device), Is.False, "A different kit must not accept this terminal.");
            transform.SetCoordinates(first.Device, map.GridCoords.Offset(new Vector2(10, 0)));
            Assert.That(Near(first.Device), Is.True);
            transform.SetCoordinates(first.Device, map.GridCoords.Offset(new Vector2(10.01f, 0)));
            Assert.That(Near(first.Device), Is.False);

            // An unowned grid also accepts the owner's second kit and wall freezers.
            e.RemoveComponent<ShipOwnershipComponent>(map.Grid);
            Use(fridge, second.Kit);
            Assert.That(e.GetComponent<PersonalStorageTerminalComponent>(fridge).StorageOwner, Is.EqualTo(owner.UserId.UserId));
            Assert.That(e.HasComponent<StorageComponent>(fridge), Is.False, "Ordinary storage verbs must not bypass private access.");
            // Give the raycast a clear room, away from the test actors and unpacked crates.
            var fridgeCoords = map.GridCoords.Offset(new Vector2(5, 0));
            transform.SetCoordinates(fridge, fridgeCoords);
            var canReach = typeof(PersonalStorageSystem).GetMethod("MagnetCanReach", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var item = e.SpawnEntity("Crowbar", fridgeCoords.Offset(new Vector2(0, -3)));
            bool Reaches() => (bool)canReach.Invoke(system, [fridge, item])!;
            Assert.That(Reaches(), Is.True, "The three metre boundary is inclusive.");
            transform.SetCoordinates(item, fridgeCoords.Offset(new Vector2(0, -3.01f)));
            Assert.That(Reaches(), Is.False);
            transform.SetCoordinates(item, fridgeCoords.Offset(new Vector2(0, -2)));
            var wall = e.SpawnEntity("WallSolid", fridgeCoords.Offset(new Vector2(0, -1)));
            Assert.That(Reaches(), Is.False, "A wall between storage and source must block collection.");
            e.DeleteEntity(wall);
            var crate = e.SpawnEntity("CrateGenericSteel", map.GridCoords);
            Assert.That(containers.Insert(item, e.GetComponent<EntityStorageComponent>(crate).Contents), Is.True);
            Assert.That(Reaches(), Is.False, "The magnet must not pull contents out of another container.");
            e.DeleteEntity(closet);
            transform.SetCoordinates(first.Device, map.GridCoords);
            Assert.That(Near(first.Device), Is.False, "Destroying the paired terminal disables its device even beside another terminal.");
            magnetTerminal = fridge;
            magnetItem = e.SpawnEntity("Crowbar", fridgeCoords.Offset(new Vector2(0, -2)));
            e.GetComponent<PersonalStorageTerminalComponent>(fridge).MagnetEnabled = true;
        });
        await PoolManager.WaitUntil(server, () => !e.EntityExists(magnetItem), 1800);
        await server.WaitAssertion(() => e.GetComponent<PersonalStorageTerminalComponent>(magnetTerminal).MagnetEnabled = false);
        var stored = await server.ResolveDependency<IServerDbManager>().GetPersonalStorageAsync(scope,
            e.System<CrashRecoverySystem>().RunIdentity, owner.UserId.UserId);
        Assert.That(stored.Catalog.Select(item => item.Prototype), Is.EquivalentTo(new[] { "Crowbar" }),
            "The slow magnet must commit the item to its owner's account, even while the owner is away from the access point.");
    }
}
