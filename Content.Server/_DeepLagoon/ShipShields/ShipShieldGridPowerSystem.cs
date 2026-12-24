using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._Crescent.ShipShields;
using Content.Server._DeepLagoon.ShipShields.Components;

namespace Content.Server._DeepLagoon.ShipShields;

public sealed partial class ShipShieldGridPowerSystem : EntitySystem
{
    private const float UpdateInterval = 0.5f;

    [Dependency] private PowerNetSystem _power = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(PowerNetSystem));

        SubscribeLocalEvent<ShipShieldGridPowerComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ShipShieldGridPowerComponent, ShipShieldEmitterComponent>();
        while (query.MoveNext(out var uid, out var grid, out var emitter))
        {
            grid.Accumulator += frameTime;

            if (grid.Accumulator < UpdateInterval)
                continue;

            grid.Accumulator -= UpdateInterval;
            // Extension cables already resolve the provider and its actual APC network.
            // A grid can contain multiple independent power networks.
            grid.Surplus = TryComp<ApcPowerReceiverComponent>(uid, out var receiver)
                           && receiver.NetworkLoad.Enabled && !receiver.NetworkLoad.Paused
                           && receiver.Provider?.Net is { } net
                           && receiver.NetworkLoad.LinkedNetwork == net.NetworkNode.Id
                ? _power.GetNetworkSparePower(net)
                : 0f;

            var target = CalculateBonus(grid, grid.Surplus);

            grid.Bonus = MathHelper.Lerp(grid.Bonus, target, Math.Clamp(grid.Smoothing, 0f, 1f));

            var multiplier = 1f + grid.Bonus;

            if (MathHelper.CloseToPercent(emitter.MaxDrawMultiplier, multiplier))
                continue;

            emitter.MaxDrawMultiplier = multiplier;
            emitter.DamageLimitMultiplier = multiplier;
        }
    }

    private void OnShutdown(Entity<ShipShieldGridPowerComponent> ent, ref ComponentShutdown args)
    {
        if (!TryComp<ShipShieldEmitterComponent>(ent, out var emitter))
            return;

        emitter.MaxDrawMultiplier = 1f;
        emitter.DamageLimitMultiplier = 1f;
    }

    private static float CalculateBonus(ShipShieldGridPowerComponent grid, float surplus)
    {
        if (grid.ReferenceSurplus <= 0f || grid.MaxBonus <= 0f)
            return 0f;

        return grid.MaxBonus * Math.Clamp(surplus / grid.ReferenceSurplus, 0f, 1f);
    }
}
