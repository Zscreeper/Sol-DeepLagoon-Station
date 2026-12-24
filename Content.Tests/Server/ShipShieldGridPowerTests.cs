using Content.Server.Power.EntitySystems;
using Content.Server.Power.Pow3r;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class ShipShieldGridPowerTests
{
    [Test]
    public void SeparateNetworksDoNotShareSupplyOrLoad()
    {
        var state = new PowerState();
        var shieldNet = Network(state);
        Supply(state, shieldNet, 160_000f);
        Load(state, shieldNet, 60_000f);
        var foreignNet = Network(state);
        Supply(state, foreignNet, 500_000f);
        Load(state, foreignNet, 200_000f);

        Assert.That(Spare(state, shieldNet), Is.EqualTo(100_000f));
        Assert.That(Spare(state, foreignNet), Is.EqualTo(300_000f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StoppedOrPausedGeneratorDoesNotSupplyReserve(bool paused)
    {
        var state = new PowerState();
        var net = Network(state);
        var generator = Supply(state, net, 160_000f);
        Load(state, net, 60_000f);
        Assert.That(Spare(state, net), Is.EqualTo(100_000f));

        generator.Enabled = paused;
        generator.Paused = paused;
        Assert.That(generator.MaxSupply, Is.EqualTo(160_000f), "Stopping a generator retains its rating.");
        Assert.That(Spare(state, net), Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SwitchedOffOrPausedEquipmentDoesNotConsumeReserve(bool paused)
    {
        var state = new PowerState();
        var net = Network(state);
        Supply(state, net, 160_000f);
        Load(state, net, 60_000f);
        var reserveEmitter = Load(state, net, 80_000f);
        Assert.That(Spare(state, net), Is.EqualTo(20_000f));

        reserveEmitter.Enabled = paused;
        reserveEmitter.Paused = paused;
        Assert.That(Spare(state, net), Is.EqualTo(100_000f));
    }

    [TestCase(1_000_000f, 150_000f, true, true, false, 90_000f)]
    [TestCase(40_000f, 150_000f, true, true, false, 20_000f)]
    [TestCase(20_000f, 150_000f, true, true, false, 0f)]
    [TestCase(0f, 150_000f, true, true, false, 0f)]
    [TestCase(1_000_000f, 50_000f, true, true, false, 0f)]
    [TestCase(1_000_000f, 150_000f, false, true, false, 0f)]
    [TestCase(1_000_000f, 150_000f, true, false, false, 0f)]
    [TestCase(1_000_000f, 150_000f, true, true, true, 0f)]
    public void BatteryOnlyPowerRespectsChargeOutputAndDischargeState(
        float charge, float output, bool enabled, bool canDischarge, bool paused, float expected)
    {
        var state = new PowerState();
        var net = Network(state);
        Load(state, net, 60_000f);
        Battery(state, net, new PowerState.Battery
        {
            CurrentStorage = charge,
            MaxSupply = output,
            Enabled = enabled,
            CanDischarge = canDischarge,
            Paused = paused,
        });

        Assert.That(Spare(state, net), Is.EqualTo(expected));
    }

    [Test]
    public void ChargedStandbyBatteryAddsReserveEvenWhenGeneratorCoversLoad()
    {
        var state = new PowerState();
        var net = Network(state);
        Supply(state, net, 160_000f);
        Load(state, net, 60_000f);
        Battery(state, net, new PowerState.Battery { CurrentStorage = 1_000_000f, MaxSupply = 150_000f });

        Assert.That(Spare(state, net), Is.EqualTo(250_000f));
    }

    [Test]
    public void BatteryChargingConsumesInputNetworkReserve()
    {
        var state = new PowerState();
        var net = Network(state);
        Supply(state, net, 160_000f);
        Load(state, net, 60_000f);
        var battery = new PowerState.Battery { CurrentReceiving = 10_000f };
        state.Batteries.Allocate(out battery.Id) = battery;
        net.BatteryLoads.Add(battery.Id);

        Assert.That(Spare(state, net), Is.EqualTo(90_000f));
    }

    [Test]
    public void ApcPassthroughCountsDeliveredPowerRatherThanUpstreamGeneratorRating()
    {
        var state = new PowerState();
        var upstream = Network(state);
        Supply(state, upstream, 500_000f);
        var net = Network(state);
        Load(state, net, 60_000f);
        var apc = new PowerState.Battery
        {
            CurrentStorage = 50_000f,
            MaxSupply = 15_000f,
            CurrentReceiving = 60_000f,
            LinkedNetworkCharging = upstream.Id,
        };
        Battery(state, net, apc);
        upstream.BatteryLoads.Add(apc.Id);

        Assert.That(Spare(state, net), Is.EqualTo(15_000f));
        Assert.That(Spare(state, upstream), Is.EqualTo(440_000f));
    }

    private static float Spare(PowerState state, PowerState.Network network)
        => PowerNetSystem.CalculateNetworkSparePower(state, network, 0.5f);

    private static PowerState.Network Network(PowerState state)
    {
        var network = new PowerState.Network();
        state.Networks.Allocate(out network.Id) = network;
        return network;
    }

    private static PowerState.Supply Supply(PowerState state, PowerState.Network net, float watts)
    {
        var supply = new PowerState.Supply { MaxSupply = watts, LinkedNetwork = net.Id };
        state.Supplies.Allocate(out supply.Id) = supply;
        net.Supplies.Add(supply.Id);
        return supply;
    }

    private static PowerState.Load Load(PowerState state, PowerState.Network net, float watts)
    {
        var load = new PowerState.Load { DesiredPower = watts, LinkedNetwork = net.Id };
        state.Loads.Allocate(out load.Id) = load;
        net.Loads.Add(load.Id);
        return load;
    }

    private static void Battery(PowerState state, PowerState.Network net, PowerState.Battery battery)
    {
        battery.LinkedNetworkDischarging = net.Id;
        state.Batteries.Allocate(out battery.Id) = battery;
        net.BatterySupplies.Add(battery.Id);
    }
}
