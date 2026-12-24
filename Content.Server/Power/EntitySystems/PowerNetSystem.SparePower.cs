using Content.Server.Power.Pow3r;
using Content.Server.Power.NodeGroups;

namespace Content.Server.Power.EntitySystems;

public sealed partial class PowerNetSystem
{
    /// <summary>
    /// Spare output capacity of this network, including charged batteries. Uses the same
    /// battery output and stored-energy limits as the solver, without counting disconnected
    /// equipment or adding together the capacities of successive voltage networks.
    /// </summary>
    public float GetNetworkSparePower(IBasePowerNet network)
    {
        // Shutdown frees solver IDs immediately; the network's member lists are rebuilt on
        // the next power tick. Do not read those IDs while a reconnect is pending.
        if (network is ApcNet apc && (apc.Removed || _apcNetReconnectQueue.Contains(apc))
            || network is PowerNet power && (power.Removed || _powerNetReconnectQueue.Contains(power)))
            return 0f;

        return CalculateNetworkSparePower(_powerState, network.NetworkNode, (float) _updateInterval.TotalSeconds);
    }

    internal static float CalculateNetworkSparePower(PowerState state, PowerState.Network network, float interval)
    {
        var supply = 0f;
        var demand = 0f;
        foreach (var id in network.Supplies)
        {
            var source = state.Supplies[id];
            if (source.Enabled && !source.Paused)
                supply += source.MaxSupply;
        }

        // LastCombinedMaxSupply omits batteries whenever generators already cover demand.
        // Count eligible batteries explicitly so a charged standby SMES still adds reserve.
        foreach (var id in network.BatterySupplies)
        {
            var battery = state.Batteries[id];
            if (!battery.Enabled || !battery.CanDischarge || battery.Paused)
                continue;

            supply += MathF.Min(battery.CurrentStorage / interval,
                battery.MaxSupply + battery.CurrentReceiving * battery.Efficiency);
        }

        foreach (var id in network.Loads)
        {
            var load = state.Loads[id];
            if (load.Enabled && !load.Paused)
                demand += load.DesiredPower;
        }

        foreach (var id in network.BatteryLoads)
        {
            var battery = state.Batteries[id];
            if (battery.Enabled && battery.CanCharge && !battery.Paused)
                demand += battery.CurrentReceiving;
        }

        return MathF.Max(0f, supply - demand);
    }
}
