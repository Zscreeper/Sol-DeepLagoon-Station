using Robust.Shared.Audio;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Chat;
using Content.Server.Chat.Systems;
using Content.Shared.Speech;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Random;

namespace Content.Server.Speech
{
    public sealed partial class SpeechSoundSystem : EntitySystem
    {
        [Dependency] private IGameTiming _gameTiming = default!;
        [Dependency] private IPrototypeManager _protoManager = default!;
        [Dependency] private IRobustRandom _random = default!;
        [Dependency] private SharedAudioSystem _audio = default!;
        [Dependency] private CameraCaptureSystem _cameraCapture = default!;

        public override void Initialize()
        {
            base.Initialize();

            SubscribeLocalEvent<SpeechComponent, EntitySpokeEvent>(OnEntitySpoke);
        }

        public SoundSpecifier? GetSpeechSound(Entity<SpeechComponent> ent, string message)
        {
            if (ent.Comp.EffectiveSpeechSounds is not { } sounds || message.Length == 0)
                return null;

            // Play speech sound
            SoundSpecifier? contextSound;
            var prototype = _protoManager.Index(sounds);

            // Different sounds for ask/exclaim based on last character
            contextSound = message[^1] switch
            {
                '?' => prototype.AskSound,
                '!' => prototype.ExclaimSound,
                _ => prototype.SaySound
            };

            // Use exclaim sound if most characters are uppercase.
            int uppercaseCount = 0;
            for (int i = 0; i < message.Length; i++)
            {
                if (char.IsUpper(message[i]))
                    uppercaseCount++;
            }
            if (uppercaseCount > (message.Length / 2))
            {
                contextSound = prototype.ExclaimSound;
            }

            var scale = (float) _random.NextGaussian(1, prototype.Variation);
            contextSound.Params = ent.Comp.AudioParams.WithPitchScale(scale);
            return contextSound;
        }

        private void OnEntitySpoke(EntityUid uid, SpeechComponent component, EntitySpokeEvent args)
        {
            if (args.SpeechBarks || !args.Language.SpeechOverride.RequireSpeech)
                return;

            var currentTime = _gameTiming.CurTime;
            var cooldown = TimeSpan.FromSeconds(component.SoundCooldownTime);

            // Ensure more than the cooldown time has passed since last speaking
            if (currentTime - component.LastTimeSoundPlayed < cooldown)
                return;

            var sound = GetSpeechSound((uid, component), args.Message);
            if (sound == null)
                return;
            component.LastTimeSoundPlayed = currentTime;
            var source = _audio.PlayPvs(sound, uid);
            if (source is { } playback)
                _cameraCapture.CaptureSpeech(playback.Entity, playback.Component,
                    args.IsWhisper ? null : args.CameraListeners);
        }
    }
}
