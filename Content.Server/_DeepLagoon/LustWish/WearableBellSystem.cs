using Content.Shared.Clothing;
using Content.Shared.Movement.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;

namespace Content.Server._DeepLagoon.LustWish;

[RegisterComponent]
public sealed partial class WearableBellComponent : Component
{
    public EntityUid? Wearer;
}

[RegisterComponent, UnsavedComponent]
public sealed partial class BellWearerComponent : Component
{
    public readonly HashSet<EntityUid> Bells = new();
    public int StepsRemaining;
}

/// <summary>All equipped bells share one cadence. The normal footstep sound still plays.</summary>
public sealed partial class WearableBellSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IRobustRandom _random = default!;
    private static readonly SoundSpecifier Ring = new SoundCollectionSpecifier("FootstepBells");

    public override void Initialize()
    {
        SubscribeLocalEvent<WearableBellComponent, ClothingGotEquippedEvent>(OnEquip);
        SubscribeLocalEvent<WearableBellComponent, ClothingGotUnequippedEvent>(OnUnequip);
        SubscribeLocalEvent<WearableBellComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BellWearerComponent, FootstepTakenEvent>(OnStep);
    }

    private void OnEquip(Entity<WearableBellComponent> bell, ref ClothingGotEquippedEvent args)
    {
        bell.Comp.Wearer = args.Wearer;
        var wearer = EnsureComp<BellWearerComponent>(args.Wearer);
        if (wearer.Bells.Add(bell.Owner) && wearer.Bells.Count == 1)
            wearer.StepsRemaining = _random.Next(3, 6);
    }

    private void OnUnequip(Entity<WearableBellComponent> bell, ref ClothingGotUnequippedEvent args) => Detach(bell);

    private void OnShutdown(Entity<WearableBellComponent> bell, ref ComponentShutdown args) => Detach(bell);

    private void Detach(Entity<WearableBellComponent> bell)
    {
        if (bell.Comp.Wearer is not { } uid)
            return;
        bell.Comp.Wearer = null;
        if (TryComp<BellWearerComponent>(uid, out var wearer) && wearer.Bells.Remove(bell.Owner) && wearer.Bells.Count == 0)
            RemCompDeferred<BellWearerComponent>(uid);
    }

    private void OnStep(Entity<BellWearerComponent> wearer, ref FootstepTakenEvent args)
    {
        if (wearer.Comp.Bells.Count == 0 || --wearer.Comp.StepsRemaining > 0)
            return;
        wearer.Comp.StepsRemaining = _random.Next(3, 6);
        _audio.PlayPvs(Ring, wearer.Owner, AudioParams.Default.WithVolume(-5f));
    }
}
