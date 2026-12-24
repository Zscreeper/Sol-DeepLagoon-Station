using Content.Server.Chemistry.EntitySystems;
using Content.Shared._NF.Bed.Sleep;
using Content.Shared.Bed.Sleep;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rejuvenate;
using Content.Shared.StatusEffect;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.LustWish;

[RegisterComponent]
public sealed partial class LustWishSleepInjectorComponent : Component;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class LustWishSedationComponent : Component
{
    [AutoPausedField]
    public TimeSpan StartsAt;

    public bool Applied;
}

public sealed partial class LustWishSleepInjectorSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private StatusEffectsSystem _status = default!;
    [Dependency] private SleepingSystem _sleep = default!;

    private const string SleepStatus = "ForcedSleep";
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);

    public override void Initialize()
    {
        SubscribeLocalEvent<LustWishSleepInjectorComponent, HyposprayInjectedEvent>(OnInjected);
        SubscribeLocalEvent<LustWishSedationComponent, StatusEffectEndedEvent>(OnStatusEnded);
        SubscribeLocalEvent<LustWishSedationComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<LustWishSedationComponent, RejuvenateEvent>(OnRejuvenate);
    }

    private void OnInjected(Entity<LustWishSleepInjectorComponent> ent, ref HyposprayInjectedEvent args)
    {
        // The cartridge is spent even if the target could only accept a partial dose.
        _solutions.RemoveAllSolution(args.Source);
        var target = args.Target;
        if (_mobs.IsDead(target) || HasComp<LustWishSedationComponent>(target) || HasComp<ForcedSleepingComponent>(target))
            return;

        AddComp<LustWishSedationComponent>(target).StartsAt = _timing.CurTime + Delay;
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<LustWishSedationComponent>();
        while (query.MoveNext(out var uid, out var dose))
        {
            if (dose.Applied || now < dose.StartsAt)
                continue;

            if (HasComp<ForcedSleepingComponent>(uid) ||
                !_status.TryAddStatusEffect<ForcedSleepingComponent>(uid, SleepStatus, Duration, true))
            {
                RemComp<LustWishSedationComponent>(uid);
                continue;
            }

            // ForcedSleeping starts normal sleep, which the species may veto.
            dose.Applied = true;
            if (!HasComp<SleepingComponent>(uid))
            {
                _status.TryRemoveStatusEffect(uid, SleepStatus);
                continue;
            }

            // NPCs have their own short automatic wake-up timer.
            if (TryComp<AutoWakeUpComponent>(uid, out var wake))
            {
                wake.NextWakeUp = now + Duration;
                Dirty(uid, wake);
            }
        }
    }

    private void OnStatusEnded(EntityUid uid, LustWishSedationComponent dose, StatusEffectEndedEvent args)
    {
        if (!dose.Applied || args.Key != SleepStatus)
            return;

        RemComp<LustWishSedationComponent>(uid);
        _sleep.TryWaking(uid);
    }

    private void OnMobStateChanged(EntityUid uid, LustWishSedationComponent dose, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            Clear((uid, dose));
    }

    private void OnRejuvenate(EntityUid uid, LustWishSedationComponent dose, RejuvenateEvent args) =>
        Clear((uid, dose));

    private void Clear(Entity<LustWishSedationComponent> ent)
    {
        if (ent.Comp.Applied)
            _status.TryRemoveStatusEffect(ent, SleepStatus);
        else
            RemComp<LustWishSedationComponent>(ent);
    }
}
