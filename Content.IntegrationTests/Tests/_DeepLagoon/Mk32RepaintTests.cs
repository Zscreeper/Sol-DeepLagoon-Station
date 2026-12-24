using System.Linq;
using Content.Client.UserInterface.Controls;
using Content.Client.Weapons.Ranged.Components;
using Content.Server._DeepLagoon.Currency;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared._DeepLagoon.ItemRepaint;
using Content.Shared._DeepLagoon.Radial;
using Content.Shared.Administration;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class Mk32RepaintTests
{
    private const ItemRepaintUiKey Key = ItemRepaintUiKey.Key;

    [Test]
    public async Task RepaintUsesTheHeldPistolAndKeepsItsAmmunitionAndVisuals()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var hands = em.System<SharedHandsSystem>();
        var ui = em.System<SharedUserInterfaceSystem>();
        var slots = em.System<ItemSlotsSystem>();
        var session = server.PlayerMan.Sessions.Single();
        EntityUid user = default, gun = default;
        NetEntity netUser = default, netGun = default;
        EntityUid? magazine = null, cartridge = null;
        string handState = null;

        void SetTier(int tier) => em.System<LagoonEconomySystem>().Remember(session,
            new LagoonEconomySnapshot(0, new LagoonEconomyState
            {
                Revision = long.MaxValue, PassTier = tier, PassTicks = TimeSpan.FromHours(1).Ticks,
            }));

        Verb Repaint() => em.System<SharedVerbSystem>().GetLocalVerbs(gun, user, typeof(Verb))
            .SingleOrDefault(v => v.Text == Loc.GetString("dl-item-repaint-verb"));

        void Open(int selected)
        {
            var verb = Repaint();
            Assert.That(verb, Is.Not.Null);
            verb.Act();
            Assert.That(ui.IsUiOpen(gun, Key, user), Is.True);
            Assert.That(ui.TryGetUiState<AnchoredRadialState>(gun, Key, out var menu), Is.True);
            Assert.That(menu.Anchor, Is.EqualTo(netUser));
            Assert.That(menu.Viewer, Is.EqualTo(netUser));
            Assert.That(menu.Choices.Select(c => c.Id), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(menu.Choices.Single(c => c.Selected).Id, Is.EqualTo(selected));
            Assert.That(menu.Choices.All(c => c.Icon is SpriteSpecifier.Rsi { RsiState: "icon" }), Is.True);
        }

        void Select(int id) => em.EventBus.RaiseLocalEvent(gun, new RadialSelection(id) { Actor = user, UiKey = Key });

        async Task CheckSprite(string variant, string equipped, string state)
        {
            await pair.RunTicksSync(12);
            await pair.Client.WaitAssertion(() =>
            {
                var client = pair.Client.EntMan;
                var pistol = client.GetEntity(netGun);
                var sprite = client.GetComponent<SpriteComponent>(pistol);
                Assert.That(sprite.BaseRSI.Path.ToString(), Does.EndWith($"/Mk32/{variant}.rsi"));
                var sprites = client.System<SpriteSystem>();
                Assert.That(sprites.LayerMapTryGet((pistol, sprite), GunVisualLayers.Base, out var layer, true), Is.True);
                Assert.That(sprite.LayerData[layer].State.ToString(), Is.EqualTo(state));
                Assert.That(sprite.LayerData[layer].ActualRsi, Is.SameAs(sprite.BaseRSI));
                Assert.That(sprites.LayerMapTryGet((pistol, sprite), GunVisualLayers.Mag, out var mag, true), Is.True);
                Assert.That(sprite.LayerData[mag].Visible, Is.True);
                Assert.That(sprite.LayerData[mag].ActualRsi, Is.SameAs(sprite.BaseRSI));
                if (variant == "gold")
                {
                    int[] Delays(string name) => sprite.BaseRSI[name].Delays.Select(t => (int) Math.Round(t * 1000)).ToArray();
                    int[] idle = [.. Enumerable.Repeat(120, 5), .. Enumerable.Repeat(85, 5), .. Enumerable.Repeat(50, 14), 1500];
                    int[] open = [.. Enumerable.Repeat(80, 5), .. Enumerable.Repeat(70, 5), .. Enumerable.Repeat(35, 10),
                        .. Enumerable.Repeat(15, 5), .. Enumerable.Repeat(40, 4), 1500];
                    Assert.That(Delays("base"), Is.EqualTo(idle));
                    Assert.That(Delays("icon"), Is.EqualTo(idle));
                    Assert.That(Delays("bolt-open"), Is.EqualTo(open));
                }
                var wearer = client.GetComponent<SpriteComponent>(client.GetEntity(netUser));
                Assert.That(wearer.LayerData.Any(l => l.Visible && l.State.ToString() == equipped &&
                    l.ActualRsi == sprite.BaseRSI), Is.True, equipped);
            });
        }

        await server.WaitAssertion(() =>
        {
            user = em.SpawnAtPosition("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(session, user);
            if (server.ResolveDependency<IAdminManager>().GetAdminData(session, true) is { } admin)
                admin.Flags &= ~AdminFlags.Host;

            gun = em.SpawnAtPosition("WeaponPistolMk32", map.GridCoords);
            netGun = em.GetNetEntity(gun);
            netUser = em.GetNetEntity(user);
            var other = em.SpawnAtPosition("WeaponPistolUniversalExpedition", map.GridCoords);
            Assert.That(em.GetComponent<ItemRepaintComponent>(other).Selected, Is.Zero);
            Assert.That(em.HasComponent<ItemRepaintComponent>(em.SpawnAtPosition("WeaponPistolMk58", map.GridCoords)), Is.False);
            SetTier(3);
            Assert.That(Repaint(), Is.Null, "On the ground");
            var holder = em.GetComponent<HandsComponent>(user);
            var offHand = holder.Hands.Values.First(h => h != holder.ActiveHand);
            handState = $"inhand-{offHand.Location.ToString().ToLowerInvariant()}";
            Assert.That(hands.TryPickup(user, gun, offHand), Is.True);
            em.System<SharedGunSystem>().SetBoltClosed(gun, em.GetComponent<ChamberMagazineAmmoProviderComponent>(gun), true);
            Assert.That(slots.TryGetSlot(gun, "gun_magazine", out var mag), Is.True);
            Assert.That(slots.TryGetSlot(gun, "gun_chamber", out var chamber), Is.True);
            magazine = mag.Item;
            cartridge = chamber.Item;
            Assert.That(magazine, Is.Not.Null);
            Assert.That(cartridge, Is.Not.Null);
            foreach (var tier in new[] { 0, 1, 2 })
            {
                SetTier(tier);
                Assert.That(Repaint(), Is.Null, $"Product tier {tier}");
            }

            SetTier(3);
            Open(0);
        });

        await CheckSprite("classic", handState, "base");
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var clientUi = client.System<SharedUserInterfaceSystem>();
            var pistol = client.GetEntity(netGun);
            Assert.That(clientUi.TryGetOpenUi<AnchoredRadialBoundUserInterface>(pistol, Key, out _), Is.True);
            clientUi.ClientSendUiMessage(pistol, Key, new RadialSelection(2));
        });
        await CheckSprite("gold", handState, "base");
        await server.WaitAssertion(() =>
        {
            Assert.That(ui.IsUiOpen(gun, Key, user), Is.False);
            Assert.That(hands.IsHolding(user, gun), Is.True);
            Assert.That(slots.TryGetSlot(gun, "gun_magazine", out var mag) && mag.Item == magazine, Is.True);
            Assert.That(slots.TryGetSlot(gun, "gun_chamber", out var chamber) && chamber.Item == cartridge, Is.True);
            var provider = em.GetComponent<ChamberMagazineAmmoProviderComponent>(gun);
            Assert.That(provider.BoltClosed, Is.True);
            em.System<SharedGunSystem>().SetBoltClosed(gun, provider, false);
        });
        await CheckSprite("gold", handState, "bolt-open");
        await server.WaitAssertion(() =>
        {
            SetTier(4);
            Open(2);
            Select(1);
            Assert.That(em.GetComponent<ChamberMagazineAmmoProviderComponent>(gun).BoltClosed, Is.False);
            Assert.That(slots.TryGetSlot(gun, "gun_chamber", out var chamber) && !chamber.HasItem, Is.True);
        });
        await CheckSprite("silver", handState, "bolt-open");
        await server.WaitAssertion(() =>
        {
            Open(1);
            SetTier(2);
            Select(2);
            Assert.That(em.GetComponent<ItemRepaintComponent>(gun).Selected, Is.EqualTo(1));
            SetTier(3);
            Open(1);
            Select(99);
            Assert.That(em.GetComponent<ItemRepaintComponent>(gun).Selected, Is.EqualTo(1));
            Open(1);
            Assert.That(hands.TryDrop(user, gun), Is.True);
            Assert.That(ui.IsUiOpen(gun, Key, user), Is.False);
            Select(0);
            Assert.That(em.System<InventorySystem>().TryEquip(user, gun, "belt", force: true), Is.True);
            Assert.That(Repaint(), Is.Null, "On the belt");
        });
        await CheckSprite("silver", "equipped-BELT", "bolt-open");
        await server.WaitAssertion(() =>
        {
            Assert.That(em.System<InventorySystem>().TryUnequip(user, "belt", force: true), Is.True);
            Assert.That(em.System<InventorySystem>().TryEquip(user, gun, "suitstorage", force: true), Is.True);
        });
        await CheckSprite("silver", "equipped-SUITSTORAGE", "bolt-open");
        await server.WaitAssertion(() =>
        {
            Assert.That(em.System<InventorySystem>().TryUnequip(user, "suitstorage", force: true), Is.True);
            user = em.SpawnAtPosition("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(session, user);
            netUser = em.GetNetEntity(user);
            SetTier(0);
            Assert.That(hands.TryPickup(user, gun), Is.True);
            Assert.That(Repaint(), Is.Null);
            Assert.That(em.GetComponent<ItemRepaintComponent>(gun).Selected, Is.EqualTo(1));
            SetTier(3);
            Open(1);
            Select(0);
            Assert.That(em.GetComponent<ItemRepaintComponent>(gun).Selected, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }
}
