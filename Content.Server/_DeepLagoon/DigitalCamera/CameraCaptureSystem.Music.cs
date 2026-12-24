using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Audio.Jukebox;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class CameraCaptureSystem
{
    private const int MusicSamplesPerSecond = 5;
    private const float MusicGainThreshold = 0.01f;

    [Dependency] private readonly IConfigurationManager _configuration = default!;

    private readonly Dictionary<EntityUid, MusicTrack> _musicTracks = new();
    private readonly List<MusicSource> _musicSources = new();
    private Attenuation _musicAttenuation;

    // AudioStart stays fixed as a track plays and changes when it is repositioned.
    private readonly record struct MusicTrack(int CaptureId, EntityUid Stream, TimeSpan AudioStart, float Gain);

    private readonly record struct MusicSource(EntityUid Stream, AudioComponent Audio, MapCoordinates Coordinates);

    private bool IsJukeboxStream(EntityUid uid)
    {
        // A replaced/stopped stream can still exist until the end of the tick.
        return EntityManager.IsQueuedForDeletion(uid) ||
            TryComp<JukeboxComponent>(Transform(uid).ParentUid, out var jukebox) && jukebox.AudioStream == uid;
    }

    private void CollectMusicSources()
    {
        _musicAttenuation = (Attenuation) _configuration.GetCVar(CVars.AudioAttenuation);

        // The stream's transform includes the wallmount offset and resolves through held jukeboxes.
        // Share this pass over the playing jukeboxes between all cameras sampled this tick.
        var jukeboxes = EntityQueryEnumerator<JukeboxComponent>();
        while (jukeboxes.MoveNext(out var jukebox))
        {
            if (jukebox.AudioStream is not { } stream || !TryComp<AudioComponent>(stream, out var audio) ||
                audio.State != AudioState.Playing || EntityManager.IsQueuedForDeletion(stream))
                continue;

            var path = audio.FileName;
            if (!path.StartsWith("/Audio/", StringComparison.Ordinal) ||
                !path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                continue;

            _musicSources.Add(new MusicSource(stream, audio, _transform.GetMapCoordinates(stream)));
        }
    }

    private void UpdateMusic(EntityUid camera, MapCoordinates origin, ICommonSession session, int captureId)
    {
        MusicSource? loudest = null;
        var loudestGain = 0f;
        foreach (var source in _musicSources)
        {
            if (origin.MapId == MapId.Nullspace || source.Coordinates.MapId != origin.MapId)
                continue;

            var distanceSquared = (source.Coordinates.Position - origin.Position).LengthSquared();
            if (distanceSquared > Range * Range)
                continue;

            var gain = MusicGain(MathF.Sqrt(distanceSquared), source.Audio.Params);
            if (gain <= 0f || gain < loudestGain ||
                gain == loudestGain && loudest is { } current && source.Stream.Id > current.Stream.Id ||
                !_examine.InRangeUnOccluded(origin, source.Coordinates, Range, predicate: null))
                continue;

            loudest = source;
            loudestGain = gain;
        }

        if (loudest is not { } selected)
        {
            if (_musicTracks.Remove(camera, out var stopped) && stopped.CaptureId == captureId)
                RaiseNetworkEvent(new CameraMusicEvent(GetNetEntity(camera), _timing.CurTick, null, 0, 0), session);

            return;
        }

        var next = new MusicTrack(captureId, selected.Stream, selected.Audio.AudioStart, loudestGain);
        if (_musicTracks.TryGetValue(camera, out var previous) && previous.CaptureId == captureId &&
            previous.Stream == next.Stream && previous.AudioStart == next.AudioStart &&
            Math.Abs(previous.Gain - next.Gain) < MusicGainThreshold)
            return;

        _musicTracks[camera] = next;
        var position = Math.Max(0, (float) (_timing.CurTime - next.AudioStart).TotalSeconds);
        RaiseNetworkEvent(new CameraMusicEvent(GetNetEntity(camera), _timing.CurTick,
            selected.Audio.FileName, next.Gain, position), session);
    }

    private float MusicGain(float distance, AudioParams audio)
    {
        distance = _audio.GetAudioDistance(distance);
        var max = _audio.GetAudioDistance(audio.MaxDistance);
        if (distance > max)
            return 0f;

        // Use the positional audio model configured on the server, including its listener Z offset.
        var reference = MathF.Max(0.01f, _audio.GetAudioDistance(audio.ReferenceDistance));
        if (_musicAttenuation is Attenuation.LinearDistanceClamped or Attenuation.InverseDistanceClamped or
            Attenuation.ExponentDistanceClamped)
            distance = MathF.Max(reference, distance);

        var attenuation = _musicAttenuation switch
        {
            Attenuation.LinearDistance or Attenuation.LinearDistanceClamped when max > reference =>
                1f - audio.RolloffFactor * ((distance - reference) / (max - reference)),
            Attenuation.InverseDistance or Attenuation.InverseDistanceClamped =>
                reference / (reference + audio.RolloffFactor * (distance - reference)),
            Attenuation.ExponentDistance or Attenuation.ExponentDistanceClamped =>
                MathF.Pow(distance / reference, -audio.RolloffFactor),
            _ => 1f,
        };

        var gain = SharedAudioSystem.VolumeToGain(audio.Volume) * attenuation;
        return float.IsNaN(gain) ? 0f : Math.Clamp(gain, 0, 1);
    }
}
