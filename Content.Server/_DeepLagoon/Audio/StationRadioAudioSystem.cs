using Content.Goobstation.Shared.StationRadio.Components;
using Robust.Shared.Audio.Components;

namespace Content.Server._DeepLagoon.Audio;

/// <summary>Keep station audio references valid when playback ends or a parked device is restored.</summary>
public sealed class StationRadioAudioSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AudioComponent, EntityTerminatingEvent>(OnSoundTerminating);
        SubscribeLocalEvent<AudioComponent, ComponentShutdown>(OnSoundShutdown);
        SubscribeLocalEvent<VinylPlayerComponent, ComponentStartup>(OnPlayerStartup);
        SubscribeLocalEvent<StationRadioReceiverComponent, ComponentStartup>(OnReceiverStartup);
    }

    private bool IsLive(EntityUid uid)
        => TryComp(uid, out MetaDataComponent? metadata) && metadata.EntityLifeStage < EntityLifeStage.Terminating;

    private void OnPlayerStartup(EntityUid uid, VinylPlayerComponent component, ComponentStartup args)
    {
        if (component.SoundEntity is not { } sound || IsLive(sound)) return;
        component.SoundEntity = null;
        Dirty(uid, component);
    }

    private void OnReceiverStartup(EntityUid uid, StationRadioReceiverComponent component, ComponentStartup args)
    {
        if (component.SoundEntity is not { } sound || IsLive(sound)) return;
        component.SoundEntity = null;
        Dirty(uid, component);
    }

    private void OnSoundTerminating(EntityUid uid, AudioComponent component, ref EntityTerminatingEvent args)
        => ClearReferences(uid);

    private void OnSoundShutdown(EntityUid uid, AudioComponent component, ComponentShutdown args)
        => ClearReferences(uid);

    private void ClearReferences(EntityUid sound)
    {
        // Paused grids can retain references too; a frame update would skip them.
        var players = AllEntityQuery<VinylPlayerComponent>();
        while (players.MoveNext(out var uid, out var player))
        {
            if (player.SoundEntity != sound || !IsLive(uid)) continue;
            player.SoundEntity = null;
            Dirty(uid, player);
        }
        var receivers = AllEntityQuery<StationRadioReceiverComponent>();
        while (receivers.MoveNext(out var uid, out var receiver))
        {
            if (receiver.SoundEntity != sound || !IsLive(uid)) continue;
            receiver.SoundEntity = null;
            Dirty(uid, receiver);
        }
    }
}
