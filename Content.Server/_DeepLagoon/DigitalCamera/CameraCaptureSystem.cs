using System.Linq;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Chat;
using Content.Shared.Examine;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class CameraCaptureSystem : EntitySystem
{
    private const float Range = 5f;
    private const int SoundsPerTick = 8;

    [Dependency] private readonly DigitalCameraSystem _cameras = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _seen = new();
    private readonly HashSet<EntityUid> _active = new();
    private readonly HashSet<EntityUid> _speechAudio = new();

    public void CaptureSpeech(EntityUid uid, AudioComponent audio, Filter? listeners)
    {
        // Species speech uses PVS even for whispers. Only forward speech selected by the chat recipient rules.
        _speechAudio.Add(uid);
        if (listeners == null)
            return;

        foreach (var session in listeners.Recipients)
        {
            if (session.AttachedEntity is not { } actor || !_cameras.TryGetRecording(actor, out var item))
                continue;

            SendPositionalAudio(item, uid, audio, session);
        }
    }

    public bool CaptureHandheldChat(ICommonSession session, EntityUid speaker, ChatChannel channel, string message, bool hide)
    {
        if (hide || channel is not (ChatChannel.Local or ChatChannel.Emotes) || session.AttachedEntity is not { } actor ||
            !_cameras.TryGetHandheldRecording(actor, out var item) || !InRange(item, speaker))
            return false;

        SendCameraChat(session, item, speaker, channel, message);
        return true;
    }

    internal IEnumerable<(EntityUid Actor, EntityUid Camera, ICommonSession Session)> GetTripodChatTargets(EntityUid speaker)
    {
        foreach (var (actor, camera, session, _) in _cameras.GetTripodRecordings())
        {
            if (InRange(camera, speaker))
                yield return (actor, camera, session);
        }
    }

    internal void SendCameraChat(ICommonSession session, EntityUid camera, EntityUid speaker, ChatChannel channel, string message)
    {
        RaiseNetworkEvent(new CameraCaptureEvent(GetNetEntity(camera), _timing.CurTick, GetNetEntity(speaker),
            message, channel == ChatChannel.Emotes, null, 0), session);
    }

    public void CaptureBark(Filter listeners, EntityUid speaker, SoundSpecifier sound, byte range, ushort[] offsets, float[] pitches)
    {
        var path = _audio.GetAudioPath(_audio.ResolveSound(sound));
        if (path == null)
            return;

        foreach (var session in listeners.Recipients)
        {
            if (session.AttachedEntity is not { } actor || !_cameras.TryGetRecording(actor, out var item) ||
                !_transform.InRange(item, speaker, range) || !InRange(item, speaker))
                continue;

            var distance = (_transform.GetMapCoordinates(item).Position - _transform.GetMapCoordinates(speaker).Position).Length();
            var gain = DistanceGain(distance, 1.5f, 2f, -6f);
            RaiseNetworkEvent(new CameraCaptureEvent(GetNetEntity(item), _timing.CurTick, GetNetEntity(speaker),
                null, false, path, gain, offsets, pitches), session);
        }
    }

    public override void Update(float frameTime)
    {
        _speechAudio.RemoveWhere(uid => Deleted(uid));
        _active.Clear();
        var musicPeriod = (uint) Math.Max(1, (_timing.TickRate + MusicSamplesPerSecond - 1) / MusicSamplesPerSecond);
        var musicPhase = _timing.CurTick.Value % musicPeriod;
        var musicSourcesReady = false;
        foreach (var (_, item, session, captureId) in _cameras.GetRecordings())
        {
            if (!TryComp<TransformComponent>(item, out var transform) || transform.MapID == MapId.Nullspace)
                continue;
            _active.Add(item);
            var firstTick = false;
            if (!_seen.TryGetValue(item, out var seen))
            {
                firstTick = true;
                seen = new HashSet<EntityUid>();
                _seen.Add(item, seen);
            }

            var origin = _transform.GetMapCoordinates(item);
            // Join an already playing track immediately. Stagger subsequent
            // changes in position and audibility between active cameras.
            if (firstTick || (uint) item.Id % musicPeriod == musicPhase)
            {
                if (!musicSourcesReady)
                {
                    CollectMusicSources();
                    musicSourcesReady = true;
                }

                UpdateMusic(item, origin, session, captureId);
            }

            var count = 0;
            foreach (var (uid, audio) in _lookup.GetEntitiesInRange<AudioComponent>(origin, Range))
            {
                if (audio.Global || audio.IncludedEntities != null || audio.ExcludedEntity != null || _speechAudio.Contains(uid) ||
                    audio.Params.Loop || audio.Params.PlayOffsetSeconds != 0 ||
                    _timing.CurTime - audio.AudioStart > _timing.TickPeriod || IsJukeboxStream(uid) || !seen.Add(uid))
                    continue;

                if (SendPositionalAudio(item, uid, audio, session) && ++count == SoundsPerTick)
                    break;
            }

            seen.RemoveWhere(uid => Deleted(uid));
        }

        _musicSources.Clear();
        // Every active camera is in _seen. Only allocate a removal list when
        // at least one recording has actually stopped.
        if (_seen.Count == _active.Count)
            return;

        foreach (var item in _seen.Keys.Where(item => !_active.Contains(item)).ToArray())
        {
            _seen.Remove(item);
            _musicTracks.Remove(item);
        }
    }

    private bool SendPositionalAudio(EntityUid item, EntityUid uid, AudioComponent audio, ICommonSession session)
    {
        var distance = (_transform.GetMapCoordinates(uid).Position - _transform.GetMapCoordinates(item).Position).Length();
        if (distance > audio.Params.MaxDistance || !InRange(item, uid))
            return false;

        var gain = DistanceGain(distance, audio.Params.ReferenceDistance, audio.Params.RolloffFactor, audio.Params.Volume);
        RaiseNetworkEvent(new CameraCaptureEvent(GetNetEntity(item), _timing.CurTick, NetEntity.Invalid, null,
            false, audio.FileName, gain, [0], [audio.Params.Pitch]), session);
        return true;
    }

    private bool InRange(EntityUid item, EntityUid source)
    {
        var origin = _transform.GetMapCoordinates(item);
        var target = _transform.GetMapCoordinates(source);
        return origin.MapId != MapId.Nullspace && target.MapId == origin.MapId &&
               (origin.Position - target.Position).LengthSquared() <= Range * Range &&
               _examine.InRangeUnOccluded(item, source, Range + 0.1f);
    }

    private static float DistanceGain(float distance, float reference, float rolloff, float volume)
    {
        reference = MathF.Max(0.01f, reference);
        var attenuation = reference / (reference + MathF.Max(0, rolloff) * MathF.Max(0, distance - reference));
        return Math.Clamp(MathF.Pow(10, volume / 20) * attenuation, 0, 1);
    }
}
