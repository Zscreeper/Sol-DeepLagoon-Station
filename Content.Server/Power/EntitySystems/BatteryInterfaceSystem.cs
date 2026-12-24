using Content.Shared._DeepLagoon.Reconstruction;
using Content.Server.Power.Components;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Robust.Server.GameObjects;

namespace Content.Server.Power.EntitySystems;

/// <summary>
/// Handles logic for the battery interface on SMES/substations.
/// </summary>
/// <remarks>
/// <para>
/// These devices have interfaces that allow user to toggle input and output,
/// and configure charge/discharge power limits.
/// </para>
/// <para>
/// This system is not responsible for any power logic on its own,
/// it merely reconfigures parameters on <see cref="PowerNetworkBatteryComponent"/> from the UI.
/// </para>
/// </remarks>
public sealed partial class BatteryInterfaceSystem : EntitySystem
{
    private static readonly Enum BatteryUiKeyBoxed = BatteryUiKey.Key;
    [Dependency] private SharedReconstructionSystem _trace = default!;
    [Dependency] private UserInterfaceSystem _uiSystem = null!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(PowerNetSystem));

        Subs.BuiEvents<BatteryInterfaceComponent>(
            BatteryUiKeyBoxed,
            subs =>
            {
                subs.Event<BatterySetInputBreakerMessage>(HandleSetInputBreaker);
                subs.Event<BatterySetOutputBreakerMessage>(HandleSetOutputBreaker);

                subs.Event<BatterySetChargeRateMessage>(HandleSetChargeRate);
                subs.Event<BatterySetDischargeRateMessage>(HandleSetDischargeRate);
            });
    }

    private void HandleSetInputBreaker(Entity<BatteryInterfaceComponent> ent, ref BatterySetInputBreakerMessage args)
    {
        var netBattery = Comp<PowerNetworkBatteryComponent>(ent);
        if (netBattery.CanCharge == args.On)
            return;
        netBattery.CanCharge = args.On;
        _trace.Record(TraceKind.Action, args.Actor, ent.Owner, detail: args.On ? "Вход батареи включён" : "Вход батареи выключен");
    }

    private void HandleSetOutputBreaker(Entity<BatteryInterfaceComponent> ent, ref BatterySetOutputBreakerMessage args)
    {
        var netBattery = Comp<PowerNetworkBatteryComponent>(ent);
        if (netBattery.CanDischarge == args.On)
            return;
        netBattery.CanDischarge = args.On;
        _trace.Record(TraceKind.Action, args.Actor, ent.Owner, detail: args.On ? "Выход батареи включён" : "Выход батареи выключен");
    }

    private void HandleSetChargeRate(Entity<BatteryInterfaceComponent> ent, ref BatterySetChargeRateMessage args)
    {
        var netBattery = Comp<PowerNetworkBatteryComponent>(ent);
        var previous = netBattery.MaxChargeRate;
        netBattery.MaxChargeRate = Math.Clamp(args.Rate, ent.Comp.MinChargeRate, ent.Comp.MaxChargeRate);
        if (_trace.Enabled && previous != netBattery.MaxChargeRate)
            _trace.Record(TraceKind.Action, args.Actor, ent.Owner, detail: $"Мощность заряда · {netBattery.MaxChargeRate:0.##} Вт");
    }

    private void HandleSetDischargeRate(Entity<BatteryInterfaceComponent> ent, ref BatterySetDischargeRateMessage args)
    {
        var netBattery = Comp<PowerNetworkBatteryComponent>(ent);
        var previous = netBattery.MaxSupply;
        netBattery.MaxSupply = Math.Clamp(args.Rate, ent.Comp.MinSupply, ent.Comp.MaxSupply);
        if (_trace.Enabled && previous != netBattery.MaxSupply)
            _trace.Record(TraceKind.Action, args.Actor, ent.Owner, detail: $"Мощность разряда · {netBattery.MaxSupply:0.##} Вт");
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<BatteryInterfaceComponent, BatteryComponent, PowerNetworkBatteryComponent>();

        while (query.MoveNext(out var uid, out var batteryInterface, out var battery, out var netBattery))
        {
            UpdateUI(uid, batteryInterface, battery, netBattery);
        }
    }

    private void UpdateUI(
        EntityUid uid,
        BatteryInterfaceComponent batteryInterface,
        BatteryComponent battery,
        PowerNetworkBatteryComponent netBattery)
    {
        if (!_uiSystem.IsUiOpen(uid, BatteryUiKeyBoxed))
            return;

        _uiSystem.SetUiState(
            uid,
            BatteryUiKeyBoxed,
            new BatteryBuiState
            {
                Capacity = battery.MaxCharge,
                Charge = battery.CurrentCharge,
                CanCharge = netBattery.CanCharge,
                CanDischarge = netBattery.CanDischarge,
                CurrentReceiving = netBattery.CurrentReceiving,
                CurrentSupply = netBattery.CurrentSupply,
                MaxSupply = netBattery.MaxSupply,
                MaxChargeRate = netBattery.MaxChargeRate,
                Efficiency = netBattery.Efficiency,
                MaxMaxSupply = batteryInterface.MaxSupply,
                MinMaxSupply = batteryInterface.MinSupply,
                MaxMaxChargeRate = batteryInterface.MaxChargeRate,
                MinMaxChargeRate = batteryInterface.MinChargeRate,
                SupplyingNetworkHasPower = CheckHasPower<BatteryChargerComponent>(uid),
                LoadingNetworkHasPower = CheckHasPower<BatteryDischargerComponent>(uid),
            });

        return;

        bool CheckHasPower<TComp>(EntityUid entity) where TComp : BasePowerNetComponent
        {
            if (!TryComp(entity, out TComp? comp))
                return false;

            if (comp.Net == null)
                return false;

            return comp.Net.NetworkNode.LastCombinedMaxSupply > 0;
        }
    }
}
