using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Rejuvenate;
using Content.Shared.Standing;
using Robust.Shared.Audio;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    private static readonly SoundPathSpecifier WhipSound = new("/Audio/_DeepLagoon/Weapons/whip.ogg");

    private void InitializeCrop()
    {
        SubscribeLocalEvent<LustWishCropEffectComponent, DownedEvent>((uid, effect, _) => SetCropResting(uid, effect, true));
        SubscribeLocalEvent<LustWishCropEffectComponent, StoodEvent>((uid, effect, _) => SetCropResting(uid, effect, false));
        SubscribeLocalEvent<LustWishCropEffectComponent, RejuvenateEvent>((uid, _, _) => RemCompDeferred<LustWishCropEffectComponent>(uid));
    }

    private float CropStrike(EntityUid target, int variant)
    {
        _studioAudio.PlayPvs(WhipSound, target);
        // MOLOT bdsm_whip and ridingcrop deal 15/30 LUST_DAMAGE. The two soft variants are local.
        var strength = variant % 2 == 0 ? 1f : .5f;
        var effect = EnsureComp<LustWishCropEffectComponent>(target);
        effect.LastHit = _timing.CurTime;
        effect.Resting = _studioStanding.IsDown(target);
        // Jitter(10) and Dizzy(10) each set a minimum rather than adding stacks.
        // Standing recovers 2 and 1 units respectively per two-second life tick.
        var duration = TimeSpan.FromSeconds(10 * strength / (effect.Resting ? LustWishCropEffectComponent.RestRate : 1));
        if (effect.JitterUntil < effect.LastHit + duration) effect.JitterUntil = effect.LastHit + duration;
        if (effect.DizzyUntil < effect.LastHit + duration * 2) effect.DizzyUntil = effect.LastHit + duration * 2;
        Dirty(target, effect);
        RefreshCropJitter(target, effect);
        return (variant < 2 ? 15f : 30f) * strength;
    }

    private void SetCropResting(EntityUid target, LustWishCropEffectComponent effect, bool resting)
    {
        if (effect.Resting == resting) return;
        var now = _timing.CurTime;
        var factor = resting ? 1d / LustWishCropEffectComponent.RestRate : LustWishCropEffectComponent.RestRate;
        if (effect.JitterUntil > now) effect.JitterUntil = now + (effect.JitterUntil - now) * factor;
        if (effect.DizzyUntil > now) effect.DizzyUntil = now + (effect.DizzyUntil - now) * factor;
        effect.Resting = resting;
        Dirty(target, effect);
        RefreshCropJitter(target, effect);
    }

    private void RefreshCropJitter(EntityUid target, LustWishCropEffectComponent effect)
    {
        // Refresh in short windows so lying down speeds up recovery without shortening unrelated jitter.
        var left = (effect.JitterUntil - _timing.CurTime).TotalSeconds;
        if (left > 0) _jitter.DoJitter(target, TimeSpan.FromSeconds(Math.Min(1.25, left)), refresh: true);
    }

    private void UpdateCropEffects()
    {
        var query = EntityQueryEnumerator<LustWishCropEffectComponent>();
        while (query.MoveNext(out var target, out var effect))
        {
            if (_timing.CurTime >= effect.DizzyUntil || !Alive(target))
                RemCompDeferred<LustWishCropEffectComponent>(target);
            else
                RefreshCropJitter(target, effect);
        }
    }
}
