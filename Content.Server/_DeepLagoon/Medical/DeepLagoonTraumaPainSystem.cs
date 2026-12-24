using Content.Server.Popups;
using Content.Shared._DeepLagoon.Medical;
using Content.Shared._Shitmed.CCVar;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Components;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Pain;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Components;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Movement.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.Medical;

public sealed class DeepLagoonTraumaPainSystem : EntitySystem
{
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private DeepLagoonNerveEffectsSystem _anatomy = default!;
    [Dependency] private TraumaSystem _trauma = default!;
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private ConsciousnessSystem _consciousness = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private PainSystem _pain = default!;

    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    private readonly HashSet<EntityUid> _activeAcute = new();
    private readonly List<EntityUid> _finished = new();

    private bool CanFeel(EntityUid body) => HasComp<ActorComponent>(body)
        && HasComp<DeepLagoonOrganicPhysiologyComponent>(body)
        && _cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled)
        && _cfg.GetCVar(SurgeryCVars.DeepLagoonPainEnabled)
        && _mob.IsAlive(body) && !HasComp<PainNumbnessComponent>(body)
        && (!TryComp<ConsciousnessComponent>(body, out var c) || c.IsConscious);

    private float Relief(EntityUid body) => 1f - _pain.GetPainMultiplier(body);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DeepLagoonReducedPainSensitivityComponent, ComponentStartup>(OnSensitivityStartup);
        Subs.CVar(_cfg, SurgeryCVars.DeepLagoonPainEnabled, OnPainModeChanged);
    }

    private void OnPainModeChanged(bool enabled)
    {
        if (enabled)
            return;

        var acuteQuery = EntityQueryEnumerator<DeepLagoonAcutePainComponent>();
        while (acuteQuery.MoveNext(out var uid, out var acute))
        {
            if (TerminatingOrDeleted(uid))
                continue;
            SetAcuteSpeed(uid, acute, 1f);
            RemComp<DeepLagoonAcutePainComponent>(uid);
        }
        _activeAcute.Clear();
        var query = EntityQueryEnumerator<DeepLagoonTraumaPainComponent>();
        while (query.MoveNext(out var uid, out var pain))
        {
            if (TerminatingOrDeleted(uid))
                continue;
            SetIntensity(uid, pain, 0f);
            SetSkullDizziness(uid, pain, 0f);
            SetPersistentSpeed(uid, pain, 1f);
            RemComp<DeepLagoonTraumaPainComponent>(uid);
        }
    }

    private void OnSensitivityStartup(EntityUid uid, DeepLagoonReducedPainSensitivityComponent component, ComponentStartup args)
    {
        RefreshSensitivity(uid);
    }

    public void RefreshSensitivity(EntityUid body)
    {
        _pain.RefreshPainRelief(body);
        if (TryComp<DeepLagoonTraumaPainComponent>(body, out var pain))
            pain.NextUpdate = default;
        Process(body);
    }

    public void OnImpact(EntityUid body, DamageChangedEvent args)
    {
        if (!CanFeel(body) || args.DamageDelta == null || !args.DamageIncreased
            || args.OriginFlag is DamageableSystem.DamageOriginFlag.Chemical
                or DamageableSystem.DamageOriginFlag.BodyInsurance
                or DamageableSystem.DamageOriginFlag.BloodFeeding
                or DamageableSystem.DamageOriginFlag.Barotrauma)
            return;

        var damage = 0f;
        foreach (var (type, delta) in args.DamageDelta.DamageDict)
            if (type is "Blunt" or "Slash" or "Piercing" or "Heat" or "Cold" or "Shock" or "Caustic")
                damage += MathF.Max(0f, delta.Float());
        var effective = damage * (1f - Relief(body));
        if (effective < 5f)
            return;

        var state = EnsureComp<DeepLagoonAcutePainComponent>(body);
        var now = _timing.CurTime;
        if (now < state.ShockUntil)
            return;
        var strong = effective >= 20f;
        if (strong && now >= state.NextHeavy && now >= state.NextShock)
        {
            if (now >= state.HeavyWindowUntil)
            {
                state.HeavyHits = 0;
                state.HeavyWindowUntil = now + TimeSpan.FromSeconds(8);
            }
            state.NextHeavy = now + TimeSpan.FromSeconds(0.6);
            if (++state.HeavyHits >= 3)
            {
                state.ShockUntil = now + TimeSpan.FromSeconds(60);
                _pain.RefreshPainRelief(body);
                state.NextShock = state.ShockUntil + TimeSpan.FromMinutes(35);
                state.HeavyHits = 0;
                state.PainUntil = now;
                state.RawPenalty = state.RawIntensity = 0f;
                SetAcuteSpeed(body, state, 1f);
                var visual = EnsureComp<DeepLagoonTraumaPainComponent>(body);
                SetIntensity(body, visual, 0f);
                SetSkullDizziness(body, visual, 0f);
                SetPersistentSpeed(body, visual, 1f);
                _popup.PopupEntity(Loc.GetString("dl-trauma-shock-start"), body, body);
                return;
            }
        }

        if (now < state.PainUntil && (!strong || state.RawPenalty >= 0.15f))
            return;
        if (now >= state.PainUntil && now < state.NextPain)
            return;
        state.RawPenalty = strong ? 0.15f : 0.05f;
        state.RawIntensity = strong ? 0.12f : 0.05f;
        state.PainUntil = now + TimeSpan.FromSeconds(strong ? 2 : 3);
        state.NextPain = state.PainUntil + TimeSpan.FromSeconds(1);
        _activeAcute.Add(body);
        SetAcuteSpeed(body, state, 1f - state.RawPenalty * (1f - Relief(body)));
        _popup.PopupEntity(Loc.GetString(strong ? "dl-trauma-impact-strong" : "dl-trauma-impact-mild"), body, body);
        var pain = EnsureComp<DeepLagoonTraumaPainComponent>(body);
        SetIntensity(body, pain, MathF.Max(pain.Intensity, state.RawIntensity * (1f - Relief(body))));
    }

    // Only currently slowed patients are visited; no world-wide entity query.
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        _finished.Clear();
        foreach (var body in _activeAcute)
        {
            if (!TryComp<DeepLagoonAcutePainComponent>(body, out var state) || TerminatingOrDeleted(body))
            {
                _finished.Add(body);
                continue;
            }
            if (now >= state.PainUntil || !CanFeel(body))
            {
                state.RawPenalty = state.RawIntensity = 0f;
                state.PainUntil = now;
                SetAcuteSpeed(body, state, 1f);
                if (TryComp<DeepLagoonTraumaPainComponent>(body, out var pain))
                    pain.NextUpdate = now;
                _finished.Add(body);
                continue;
            }
            SetAcuteSpeed(body, state, 1f - state.RawPenalty * (1f - Relief(body)));
        }
        foreach (var body in _finished)
        {
            _activeAcute.Remove(body);
            if (!TerminatingOrDeleted(body))
                Process(body);
        }
    }

    private void SetAcuteSpeed(EntityUid body, DeepLagoonAcutePainComponent state, float speed)
    {
        if (state.SpeedMultiplier == speed)
            return;
        state.SpeedMultiplier = speed;
        Dirty(body, state);
        _movement.RefreshMovementSpeedModifiers(body);
    }

    // Persistent pain balance.
    private const float CrackWeight = 0.5f;
    private const float FractureWeight = 2f;
    private const float ShrapnelWeight = 1f;
    private const float BleedingWeight = 1.5f;
    private const float MildThreshold = 0.5f;
    private const float StrongThreshold = 7f;
    private const float SevereThreshold = 12f;
    private const float MaxIntensity = 0.18f;
    private const float MaxPersistentPenalty = 0.15f;
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(2);

    // Called from the existing bloodstream interval, never from a new world-wide Update.
    public void Process(EntityUid body)
    {
        if (!HasComp<ActorComponent>(body) || !HasComp<DeepLagoonOrganicPhysiologyComponent>(body)
            || !_cfg.GetCVar(SurgeryCVars.DeepLagoonSurgeryEnabled)
            || !_cfg.GetCVar(SurgeryCVars.DeepLagoonPainEnabled))
        {
            if (TryComp<DeepLagoonTraumaPainComponent>(body, out var previous))
            {
                SetPersistentSpeed(body, previous, 1f);
                RemComp<DeepLagoonTraumaPainComponent>(body);
            }
            return;
        }

        var state = EnsureComp<DeepLagoonTraumaPainComponent>(body);
        if (!_mob.IsAlive(body) || HasComp<PainNumbnessComponent>(body)
            || TryComp<ConsciousnessComponent>(body, out var conscious) && !conscious.IsConscious)
        {
            SetIntensity(body, state, 0f);
            SetSkullDizziness(body, state, 0f);
            SetPersistentSpeed(body, state, 1f);
            state.NextUpdate = default;
            return;
        }

        var now = _timing.CurTime;
        TryComp<DeepLagoonAcutePainComponent>(body, out var acute);
        if (acute != null && now < acute.ShockUntil)
        {
            SetIntensity(body, state, 0f);
            SetSkullDizziness(body, state, 0f);
            SetPersistentSpeed(body, state, 1f);
            state.NextUpdate = default;
            return;
        }
        if (now < state.NextUpdate)
            return;
        state.NextUpdate = now + UpdateInterval;

        var score = 0f;
        var brokenSkull = false;
        foreach (var (part, bodyPart) in _body.GetBodyChildren(body))
        {
            if (!_anatomy.IsOrganicPart(part) || !TryComp<WoundableComponent>(part, out var woundable))
                continue;

            var partScore = 0f;
            if (woundable.Bone != null)
            {
                foreach (var bone in woundable.Bone.ContainedEntities)
                {
                    if (TerminatingOrDeleted(bone) || EntityManager.IsQueuedForDeletion(bone)
                        || !TryComp<BoneComponent>(bone, out var boneComp))
                        continue;
                    if (bodyPart.PartType == BodyPartType.Head && boneComp.BoneSeverity == BoneSeverity.Broken)
                        brokenSkull = true;
                    partScore += boneComp.BoneSeverity switch
                    {
                        BoneSeverity.Broken => FractureWeight,
                        BoneSeverity.Cracked => CrackWeight,
                        _ => 0f,
                    };
                }
            }

            // Count each actual active injury, even when its host wound has healed to zero.
            if (woundable.Wounds != null)
            {
                foreach (var wound in woundable.Wounds.ContainedEntities)
                {
                    if (TerminatingOrDeleted(wound) || EntityManager.IsQueuedForDeletion(wound))
                        continue;
                    foreach (var injury in _trauma.GetAllWoundTraumas(wound))
                    {
                        if (injury.Comp.HoldingWoundable != part)
                            continue;
                        if (injury.Comp.TraumaType.Id == "Shrapnel")
                            partScore += ShrapnelWeight;
                        else if (injury.Comp.TraumaType.Id == "VeinsDamage")
                            partScore += HasComp<DeepLagoonStabilizedBleedingComponent>(injury.Owner)
                                ? BleedingWeight * 0.1f : BleedingWeight;
                    }
                }
            }

            if (TryComp<NerveComponent>(part, out var nerve))
                partScore *= Math.Clamp(nerve.PainFeels.Float(), 0f, 1f);
            score += partScore;
        }

        // Respect the existing traumatic-pain multipliers (e.g. pain suppressants).
        if (_consciousness.TryGetNerveSystem(body, out var nerveSystem))
        {
            var sum = 0f;
            var count = 0;
            foreach (var modifier in nerveSystem.Value.Comp.Multipliers.Values)
            {
                if (modifier.PainDamageType != PainDamageTypes.TraumaticPain)
                    continue;
                sum += modifier.Change.Float();
                count++;
            }
            if (count > 0)
                score *= Math.Clamp(sum / count, 0f, 1f);
        }

        score *= 1f - Relief(body);
        // Match the existing analgesic/sensitivity balance, without adding drunk status time.
        SetSkullDizziness(body, state, brokenSkull ? 0.18f * (1f - Relief(body)) : 0f);

        var band = score >= SevereThreshold ? 3 : score >= StrongThreshold ? 2 : score >= MildThreshold ? 1 : 0;
        var intensity = band == 0 ? 0f : Math.Clamp(0.06f + MathF.Max(0f, score - 3f) * 0.014f, 0f, MaxIntensity);
        if (acute != null && now < acute.PainUntil)
            intensity = MathF.Max(intensity, acute.RawIntensity * (1f - Relief(body)));
        SetIntensity(body, state, intensity);

        // Use the already mitigated chronic score, not the combined screen intensity.
        // Minor injuries now register as pain, but keep the original speed curve
        // for scores of 3 or more. Full analgesia still yields zero penalty.
        var penalty = score < MildThreshold ? 0f :
            Math.Clamp(MathF.Floor(score - 2f) * 0.01f, 0.01f, MaxPersistentPenalty);
        SetPersistentSpeed(body, state, 1f - penalty);
        if (band == 0)
        {
            return;
        }

        // First onset is immediate; subsequent messages are rate limited even when the band changes.
        if (now >= state.NextMessage)
        {
            var key = band switch
            {
                3 => "dl-trauma-pain-severe",
                2 => "dl-trauma-pain-strong",
                _ => "dl-trauma-pain-mild",
            };
            _popup.PopupEntity(Loc.GetString(key), body, body);
            state.NextMessage = now + TimeSpan.FromSeconds(band == 3 ? 20 : band == 2 ? 30 : 45);
        }
    }

    private void SetPersistentSpeed(EntityUid body, DeepLagoonTraumaPainComponent state, float speed)
    {
        if (state.SpeedMultiplier == speed)
            return;
        state.SpeedMultiplier = speed;
        Dirty(body, state);
        _movement.RefreshMovementSpeedModifiers(body);
    }

    private void SetSkullDizziness(EntityUid body, DeepLagoonTraumaPainComponent state, float intensity)
    {
        if (state.SkullDizziness == intensity)
            return;
        state.SkullDizziness = intensity;
        Dirty(body, state);
    }

    private void SetIntensity(EntityUid body, DeepLagoonTraumaPainComponent state, float intensity)
    {
        if (state.Intensity == intensity)
            return;
        state.Intensity = intensity;
        Dirty(body, state);
    }
}
