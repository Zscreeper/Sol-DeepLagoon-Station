using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.ShipShields;
using Content.Server._DeepLagoon.ShipShields.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._Crescent.ShipShields;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class ShipShieldGridPowerTests
{
    [Test]
    public async Task ShieldUsesItsOwnProviderNetworkAndLosesBonusWhenDisconnected()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = false });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid source = default, shield = default, foreignSource = default;
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            var floor = new Tile(pair.Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            maps.SetTiles(map.Grid.Owner, map.Grid.Comp, Enumerable.Range(0, 10)
                .Select(x => (new Vector2i(x, 0), floor)).ToList());

            foreach (var x in new[] { 0, 1, 8, 9 })
                Spawn("CableApcExtension", x);
            source = Spawn("APCBasic", 0);
            foreignSource = Spawn("APCBasic", 8);
            shield = Spawn("ShieldGenerator", 1);
            em.GetComponent<ShipShieldEmitterComponent>(shield).BaseDraw = 60_000f;
            em.GetComponent<ApcPowerReceiverComponent>(shield).Load = 60_000f;
            em.GetComponent<ShipShieldGridPowerComponent>(shield).Smoothing = 1f;
            ConfigureBattery(source, 150_000f);
            ConfigureBattery(foreignSource, 500_000f);
            // The local battery starts disconnected; a stronger foreign network must not help.
            em.GetComponent<PowerNetworkBatteryComponent>(source).CanDischarge = false;
        });

        await pair.Server.WaitRunTicks(90);
        await pair.Server.WaitAssertion(() =>
        {
            var receiver = em.GetComponent<ApcPowerReceiverComponent>(shield);
            var localNet = em.GetComponent<ApcPowerProviderComponent>(source).Net;
            var foreignNet = em.GetComponent<ApcPowerProviderComponent>(foreignSource).Net;
            Assert.That(localNet, Is.Not.Null);
            Assert.That(foreignNet, Is.Not.Null.And.Not.SameAs(localNet));
            Assert.That(receiver.Provider?.Net, Is.SameAs(localNet));
            Assert.That(em.GetComponent<ShipShieldGridPowerComponent>(shield).Surplus, Is.Zero);
            Assert.That(em.GetComponent<ShipShieldEmitterComponent>(shield).MaxDrawMultiplier, Is.EqualTo(1f));
            em.GetComponent<PowerNetworkBatteryComponent>(source).CanDischarge = true;
        });

        await pair.Server.WaitRunTicks(90);
        await pair.Server.WaitAssertion(() =>
        {
            var power = em.GetComponent<ShipShieldGridPowerComponent>(shield);
            Assert.That(power.Surplus, Is.EqualTo(90_000f).Within(1f));
            Assert.That(power.Bonus, Is.EqualTo(0.45f).Within(0.001f));
            var emitter = em.GetComponent<ShipShieldEmitterComponent>(shield);
            Assert.That(emitter.MaxDrawMultiplier, Is.EqualTo(1.45f).Within(0.001f));
            Assert.That(emitter.DamageLimitMultiplier, Is.EqualTo(1.45f).Within(0.001f));

            // Removing the actual provider must discard the previously solved network's reserve.
            em.DeleteEntity(source);
            em.System<ShipShieldGridPowerSystem>().Update(0.5f);
            Assert.That(power.Surplus, Is.Zero);
            Assert.That(power.Bonus, Is.Zero);
            Assert.That(emitter.MaxDrawMultiplier, Is.EqualTo(1f));
            Assert.That(emitter.DamageLimitMultiplier, Is.EqualTo(1f));
        });
        await pair.CleanReturnAsync();

        EntityUid Spawn(string prototype, int x)
        {
            var uid = em.SpawnEntity(prototype, new EntityCoordinates(map.Grid.Owner, new Vector2(x + 0.5f, 0.5f)));
            em.System<SharedTransformSystem>().AnchorEntity(uid);
            return uid;
        }

        void ConfigureBattery(EntityUid uid, float watts)
        {
            var batteries = em.System<BatterySystem>();
            batteries.SetMaxCharge(uid, 10_000_000f);
            batteries.TrySetCharge(uid, 10_000_000f);
            var battery = em.GetComponent<PowerNetworkBatteryComponent>(uid);
            battery.MaxSupply = watts;
            battery.NetworkBattery.SupplyRampTolerance = watts;
        }
    }
}
