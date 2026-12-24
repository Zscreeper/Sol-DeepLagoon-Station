using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.Cleanup;
using Content.Server._DeepLagoon.LostFound;
using Content.Server.CartridgeLoader;
using Content.Server.Mind;
using Content.Server.CartridgeLoader.Cartridges;
using Content.Server.Power.EntitySystems;
using Content.Shared.Access.Components;
using Content.Shared.Atmos.Rotting;
using Content.Shared.Botany.Components;
using Content.Shared.Botany.Items.Components;
using Content.Shared.Botany.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.PDA;
using Content.Shared.Power.Components;
using Content.Shared.Stacks;
using Content.Shared.StationRecords;
using Content.Shared.Storage;
using Content.Shared.Store.Components;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LostFoundStorageTests
{
    private static EntityUid Terminal(IEntityManager em, EntityUid grid)
    {
        var zone = em.EnsureComponent<LostFoundZoneComponent>(grid);
        zone.TerminalUid = em.SpawnAttachedTo("DLLostFoundTerminal", new EntityCoordinates(grid, .5f, .5f));
        Assert.That(em.System<LostFoundTerminalSystem>().IsOperational(zone.TerminalUid), Is.True);
        return zone.TerminalUid;
    }

    [Test]
    public async Task PrivateThenPublicAndBothDeadlinesPauseWhileMissing()
    {
        // This scenario removes the last kiosk in the entire round.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Fresh = true, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var office = em.System<LostFoundStorageSystem>();
            var terminal = Terminal(em, map.Grid);
            var me = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var other = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = em.System<MindSystem>();
            var owner = minds.CreateMind(null);
            minds.TransferTo(owner.Owner, me);
            var item = em.SpawnAttachedTo("SheetSteel1", map.GridCoords);
            var now = pair.Server.ResolveDependency<IGameTiming>().RealTime + TimeSpan.FromMinutes(1);
            office.Advance(now);
            Assert.That(office.TryStore(terminal, item, owner.Owner, "Док"), Is.True);
            Assert.That(em.EntityExists(item), Is.False);
            var row = office.Available(terminal, me).Single();
            Assert.That(row.Reserved, Is.EqualTo(TimeSpan.FromMinutes(10)));
            Assert.That(row.Remaining, Is.EqualTo(TimeSpan.FromHours(1)));
            Assert.That(office.Available(terminal, other), Is.Empty);
            Assert.That(office.TryClaim(terminal, other, row.Id, out _), Is.False);
            office.Advance(now += TimeSpan.FromMinutes(9));
            em.DeleteEntity(terminal);
            office.Advance(now += TimeSpan.FromHours(2));
            terminal = Terminal(em, map.Grid);
            office.Advance(now);
            row = office.Available(terminal, me).Single();
            Assert.That(row.Reserved, Is.EqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(row.Remaining, Is.EqualTo(TimeSpan.FromMinutes(51)));
            office.Advance(now += TimeSpan.FromMinutes(1));
            Assert.That(office.Available(terminal, other).Single().Id, Is.EqualTo(row.Id));
            office.Advance(now += TimeSpan.FromMinutes(50) - TimeSpan.FromTicks(1));
            Assert.That(office.Available(terminal, me).Single().Remaining, Is.EqualTo(TimeSpan.FromTicks(1)));
            office.Advance(now + TimeSpan.FromTicks(1));
            Assert.That(office.TryClaim(terminal, me, row.Id, out _), Is.False);
            Assert.That(office.Expired, Is.EqualTo(1));
            Assert.That(office.TryStore(terminal, em.SpawnAttachedTo("Pen", map.GridCoords), null, "Док"), Is.True);
            em.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(office.Available(terminal, me), Is.Empty);
            Assert.That(office.Collected + office.Expired + office.Returned, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FullHandsKeepTheRecordAndSuccessfulPickupConsumesItExactlyOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var office = em.System<LostFoundStorageSystem>();
            var terminal = Terminal(em, map.Grid);
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            var item = em.SpawnAttachedTo("SpaceCash100", map.GridCoords);
            em.System<SharedStackSystem>().SetCount(item, 37);
            var returned = office.Returned;
            var before = office.Available(terminal, user).Select(entry => entry.Id).ToHashSet();
            Assert.That(office.TryStore(terminal, item, null, "Фойе"), Is.True);
            var row = office.Available(terminal, user).Single(entry => !before.Contains(entry.Id));
            Assert.That(row.Count, Is.EqualTo(37));
            Assert.That(row.Reserved, Is.EqualTo(TimeSpan.Zero));
            var pen = em.SpawnAttachedTo("Pen", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(user, pen), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, em.SpawnAttachedTo("Pen", map.GridCoords)), Is.True);
            Assert.That(office.TryClaim(terminal, user, row.Id, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(office.Available(terminal, user).Single(entry => !before.Contains(entry.Id)).Id, Is.EqualTo(row.Id));
            em.DeleteEntity(pen);
            Assert.That(office.TryClaim(terminal, user, row.Id, out _), Is.True);
            Assert.That(office.TryClaim(terminal, user, row.Id, out _), Is.False);
            var cash = hands.EnumerateHeld(user).Single(uid => em.HasComponent<StackComponent>(uid));
            Assert.That(em.GetComponent<StackComponent>(cash).Count, Is.EqualTo(37));
            Assert.That(office.Returned, Is.EqualTo(returned + 1));
            Assert.That(office.Available(terminal, user).Select(entry => entry.Id), Is.EquivalentTo(before));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FilledAndProtectedContentsStayOnTheFloor()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var office = em.System<LostFoundStorageSystem>();
            var terminal = Terminal(em, map.Grid);
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var money = em.SpawnAttachedTo("SpaceCash100", map.GridCoords);
            var containers = em.System<SharedContainerSystem>();
            Assert.That(containers.Insert(money, em.GetComponent<StorageComponent>(bag).Container), Is.True);
            var gun = em.SpawnAttachedTo("WeaponPistolMk58", map.GridCoords);
            var magazine = em.System<ItemSlotsSystem>().GetItemOrNull(gun, "gun_magazine")!.Value;
            em.EnsureComponent<AdminCleanupProtectedComponent>(magazine);
            var odd = em.SpawnAttachedTo("Crowbar", map.GridCoords);
            var nested = em.SpawnAttachedTo("Pen", map.GridCoords);
            Assert.That(containers.Insert(nested, containers.EnsureContainer<Container>(odd, "unknown")), Is.True);
            var active = em.SpawnAttachedTo("PowerCellSmall", map.GridCoords);
            em.GetComponent<Content.Server.Power.Components.RiggableComponent>(active).IsRigged = true;
            var deed = em.SpawnAttachedTo("PassengerIDCard", map.GridCoords);
            em.EnsureComponent<ShuttleDeedComponent>(deed).ShuttleUid = map.Grid;
            foreach (var item in new[] { bag, money, gun, magazine, odd, nested, active, deed, terminal, em.SpawnAttachedTo("MobHuman", map.GridCoords) })
            {
                Assert.That(office.CanStore(item), Is.False, $"unexpected eligibility of {item}");
                Assert.That(office.TryStore(terminal, item, null, "Фойе"), Is.False);
                Assert.That(em.EntityExists(item), Is.True);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("ClothingBackpack")]
    [TestCase("WeaponPistolMk58")]
    [TestCase("FlashlightLantern")]
    [TestCase("PassengerPDA")]
    [TestCase("PassengerIDCard")]
    [TestCase("Paper")]
    public async Task PreservesContentsAndRuntimeValues(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var office = em.System<LostFoundStorageSystem>();
            var terminal = Terminal(em, map.Grid);
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var item = em.SpawnAttachedTo(prototype, map.GridCoords);
            var slots = em.System<ItemSlotsSystem>();
            EntityUid Slot(EntityUid root, string slot) => slots.GetItemOrNull(root, slot)!.Value;
            var rounds = new GetAmmoCountEvent();
            if (prototype == "WeaponPistolMk58")
            {
                var magazine = Slot(item, "gun_magazine");
                var take = new TakeAmmoEvent(1, [], map.GridCoords, null);
                em.EventBus.RaiseLocalEvent(magazine, take);
                Assert.That(take.Ammo, Has.Count.EqualTo(1));
                em.EventBus.RaiseLocalEvent(magazine, ref rounds);
                Assert.That(rounds.Count, Is.LessThan(rounds.Capacity));
            }
            NotekeeperCartridgeComponent Notes(EntityUid root) => em.GetComponent<NotekeeperCartridgeComponent>(
                em.System<CartridgeLoaderSystem>().GetInstalled(root).Single(uid => em.HasComponent<NotekeeperCartridgeComponent>(uid)));
            if (prototype == "FlashlightLantern") em.System<BatterySystem>().SetCharge(Slot(item, "cell_slot"), 37f);
            if (prototype == "Paper") em.GetComponent<PaperComponent>(item).Content = "Проверка 42";
            if (prototype == "PassengerIDCard")
            {
                em.GetComponent<IdCardComponent>(item).FullName = "Пилот";
                em.EnsureComponent<ShuttleDeedComponent>(item).ShuttleName = "Документ";
            }
            if (prototype == "PassengerPDA")
            {
                var store = em.GetComponent<StoreComponent>(item);
                store.AccountOwner = user;
                Assert.That(store.StartingMap, Is.EqualTo(map.MapUid));
                var pda = em.GetComponent<PdaComponent>(item);
                pda.OwnerName = "Пилот";
                pda.PdaOwner = user;
                pda.MessengerNumber = 74531;
                em.GetComponent<IdCardComponent>(Slot(item, PdaComponent.PdaIdSlotId)).FullName = "Пилот";
                em.System<StationRecordKeyStorageSystem>().AssignKey(Slot(item, PdaComponent.PdaIdSlotId),
                    new StationRecordKey(42, map.Grid));
                Notes(item).Notes.Add("Заметка 42");
            }
            Assert.That(office.CanStore(item), Is.True, prototype);
            var before = office.Available(terminal, user).Select(entry => entry.Id).ToHashSet();
            Assert.That(office.TryStore(terminal, item, null, "Док"), Is.True, prototype);
            Assert.That(em.EntityExists(item), Is.False);
            var id = office.Available(terminal, user).Single(entry => !before.Contains(entry.Id)).Id;
            Assert.That(office.TryClaim(terminal, user, id, out var message), Is.True, message);
            var given = em.System<SharedHandsSystem>().EnumerateHeld(user).Single();
            Assert.That(em.GetComponent<MetaDataComponent>(given).EntityPrototype?.ID, Is.EqualTo(prototype));
            if (prototype == "FlashlightLantern")
                Assert.That(em.GetComponent<BatteryComponent>(Slot(given, "cell_slot")).CurrentCharge, Is.EqualTo(37f));
            if (prototype == "Paper") Assert.That(em.GetComponent<PaperComponent>(given).Content, Is.EqualTo("Проверка 42"));
            if (prototype == "PassengerIDCard")
            {
                Assert.That(em.GetComponent<IdCardComponent>(given).FullName, Is.EqualTo("Пилот"));
                Assert.That(em.GetComponent<ShuttleDeedComponent>(given).ShuttleName, Is.EqualTo("Документ"));
            }
            if (prototype == "WeaponPistolMk58")
            {
                var restored = new GetAmmoCountEvent();
                em.EventBus.RaiseLocalEvent(Slot(given, "gun_magazine"), ref restored);
                Assert.That(restored.Count, Is.EqualTo(rounds.Count));
                Assert.That(em.EntityExists(Slot(given, "gun_chamber")), Is.True);
            }
            if (prototype == "PassengerPDA")
            {
                var store = em.GetComponent<StoreComponent>(given);
                Assert.That(store.StartingMap, Is.EqualTo(map.MapUid));
                Assert.That(store.AccountOwner, Is.EqualTo(user));
                Assert.That(store.FullListingsCatalog, Is.Not.Empty);
                var pda = em.GetComponent<PdaComponent>(given);
                Assert.That(pda.PdaOwner, Is.EqualTo(user));
                Assert.That(pda.MessengerNumber, Is.EqualTo(74531));
                Assert.That(pda.OwnerName, Is.EqualTo("Пилот"));
                Assert.That(pda.ContainedId, Is.EqualTo(Slot(given, PdaComponent.PdaIdSlotId)));
                Assert.That(em.GetComponent<IdCardComponent>(pda.ContainedId!.Value).FullName, Is.EqualTo("Пилот"));
                Assert.That(em.GetComponent<StationRecordKeyStorageComponent>(pda.ContainedId.Value).Key,
                    Is.EqualTo(new StationRecordKey(42, map.Grid)));
                Assert.That(Notes(given).Notes, Does.Contain("Заметка 42"));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GrownFruitKeepsGeneticsAndPerishOffset()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var clock = pair.Server.ResolveDependency<IGameTiming>();
        var office = em.System<LostFoundStorageSystem>();
        EntityUid terminal = default, user = default;
        var id = Guid.Empty;
        await pair.Server.WaitAssertion(() =>
        {
            terminal = Terminal(em, map.Grid);
            user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var plant = em.SpawnAttachedTo("ApplePlants", map.GridCoords);
            em.System<PlantSystem>().AdjustPotency(plant, 37f);
            em.System<BotanySystem>().SpawnGrownProduct(plant, "ApplePlants", "FoodApple", map.GridCoords, Vector2.Zero);
            var query = em.EntityQueryEnumerator<ProduceComponent, TransformComponent>();
            var fruit = EntityUid.Invalid;
            while (query.MoveNext(out var uid, out _, out var x))
                if (x.GridUid == map.Grid.Owner) fruit = uid;
            Assert.That(fruit.IsValid(), Is.True);
            var rot = em.EnsureComponent<PerishableComponent>(fruit);
            rot.RotAccumulator = TimeSpan.FromMinutes(4);
            rot.RotNextUpdate = clock.CurTime + TimeSpan.FromSeconds(12);
            Assert.That(office.CanStore(fruit), Is.True);
            var before = office.Available(terminal, user).Select(entry => entry.Id).ToHashSet();
            Assert.That(office.TryStore(terminal, fruit, null, "Сад"), Is.True);
            id = office.Available(terminal, user).Single(entry => !before.Contains(entry.Id)).Id;
            Assert.That(em.EntityExists(fruit), Is.False);
        });
        await pair.RunTicksSync(16);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(office.TryClaim(terminal, user, id, out var message), Is.True, message);
            var item = em.System<SharedHandsSystem>().EnumerateHeld(user).Single();
            var genetics = em.GetComponent<ProduceComponent>(item).PlantData!.Value;
            Assert.That(em.GetComponent<PlantComponent>(genetics).Potency, Is.EqualTo(47f));
            var rot = em.GetComponent<PerishableComponent>(item);
            Assert.That(rot.RotAccumulator, Is.EqualTo(TimeSpan.FromMinutes(4)));
            Assert.That((rot.RotNextUpdate - clock.CurTime).TotalSeconds, Is.EqualTo(12).Within(.001));
        });
        await pair.CleanReturnAsync();
    }
}
