using System.Buffers.Binary;
using System.IO;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

/// <summary>Checks the bounded VP8/Opus WebM profile emitted by the camera recorder.</summary>
internal static class CameraMediaWebm
{
    private const uint Header = 0x1A45DFA3;
    private const uint Segment = 0x18538067;
    private const uint Info = 0x1549A966;
    private const uint Tracks = 0x1654AE6B;
    private const uint Cluster = 0x1F43B675;
    private const int TimestampToleranceMs = 1000;

    public static bool HasCameraProfile(ReadOnlySpan<byte> file, int captureDurationMs) =>
        HasProfile(file, captureDurationMs, false);

    public static bool HasTubeProfile(ReadOnlySpan<byte> file) =>
        file.Length <= TubeSourceProtocol.MaxSegmentBytes && HasProfile(file, TubeSourceProtocol.SegmentMilliseconds, true);

    private static bool HasProfile(ReadOnlySpan<byte> file, int captureDurationMs, bool tube)
    {
        if (captureDurationMs is <= 0 or > DigitalCameraLimits.MaxDurationMs)
            return false;

        try
        {
            return new Reader(file, captureDurationMs, tube).Read();
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private ref struct Reader(ReadOnlySpan<byte> file, int captureDurationMs, bool tube)
    {
        private readonly ReadOnlySpan<byte> _file = file;
        private readonly int _durationLimit = Math.Min(captureDurationMs + TimestampToleranceMs,
            DigitalCameraLimits.MaxDurationMs);
        private double _declaredDuration;
        private int _position;
        private int _elements;
        private int _videoFrames;
        private int _audioPackets;
        private ulong _videoTrack;
        private ulong _audioTrack;
        private double _videoFrameMs;
        private double _audioDelayMs;
        private long _lastVideoTimestamp = -1;
        private long _lastAudioTimestamp = -1;

        public bool Read()
        {
            var header = Next(_file.Length);
            if (header.Id != Header || header.Unknown || !ReadHeader(header.End))
                return false;

            var segment = Next(_file.Length);
            if (segment.Id != Segment || segment.End != _file.Length)
                return false;

            var info = false;
            var tracks = false;
            var clusters = false;
            while (_position < segment.End)
            {
                var element = Next(segment.End);
                switch (element.Id)
                {
                    case Info when !element.Unknown && !info && !clusters:
                        ReadInfo(element.End);
                        info = true;
                        break;
                    case Tracks when !element.Unknown && !tracks && !clusters:
                        ReadTracks(element.End);
                        tracks = true;
                        break;
                    case Cluster when info && tracks:
                        ReadCluster(element);
                        clusters = true;
                        break;
                    case 0x114D9B74 or 0x1C53BB6B or 0xEC or 0xBF when !element.Unknown:
                        _position = element.End;
                        break;
                    default:
                        return false;
                }
            }

            return tube
                ? _declaredDuration == captureDurationMs && _videoFrames == 30 && _audioPackets is >= 99 and <= 101 &&
                  _lastVideoTimestamp == 1933 && _lastAudioTimestamp is >= 1980 and <= 2000
                : _videoFrames > 0 && _audioPackets > 0;
        }

        private bool ReadHeader(int end)
        {
            var typeSeen = false;
            while (_position < end)
            {
                var e = NextKnown(end);
                if (e.Id == 0x4282)
                {
                    if (typeSeen || !Data(e).SequenceEqual("webm"u8))
                        return false;

                    typeSeen = true;
                }
                _position = e.End;
            }
            return typeSeen;
        }

        private void ReadInfo(int end)
        {
            var seenScale = false;
            while (_position < end)
            {
                var e = NextKnown(end);
                if (e.Id == 0x2AD7B1)
                {
                    if (seenScale || Unsigned(e) != 1_000_000)
                        throw new InvalidDataException();
                    seenScale = true;
                }
                else if (e.Id == 0x4489)
                {
                    var duration = Float(e);
                    if (tube && _declaredDuration != 0)
                        throw new InvalidDataException();
                    _declaredDuration = duration;
                    if (!double.IsFinite(duration) || duration <= 0 || duration > _durationLimit)
                        throw new InvalidDataException();
                }
                _position = e.End;
            }
        }

        private void ReadTracks(int end)
        {
            while (_position < end)
            {
                var e = NextKnown(end);
                if (e.Id == 0xAE)
                    ReadTrack(e.End);
                else if (e.Id is not (0xEC or 0xBF))
                    throw new InvalidDataException();
                _position = e.End;
            }

            if (_videoTrack == 0 || _audioTrack == 0 || _videoTrack == _audioTrack)
                throw new InvalidDataException();
        }

        private void ReadTrack(int end)
        {
            ulong number = 0;
            ulong type = 0;
            ulong defaultDuration = 0;
            ulong codecDelay = 0;
            var video = false;
            var audio = false;
            ReadOnlySpan<byte> codec = default;
            ReadOnlySpan<byte> codecPrivate = default;
            while (_position < end)
            {
                var e = NextKnown(end);
                switch (e.Id)
                {
                    case 0xD7 when number == 0:
                        number = Unsigned(e);
                        break;
                    case 0x83 when type == 0:
                        type = Unsigned(e);
                        break;
                    case 0x86 when codec.IsEmpty:
                        codec = Data(e);
                        break;
                    case 0x63A2 when codecPrivate.IsEmpty:
                        codecPrivate = Data(e);
                        break;
                    case 0x23E383 when defaultDuration == 0:
                        defaultDuration = Unsigned(e);
                        break;
                    case 0x56AA when codecDelay == 0:
                        codecDelay = Unsigned(e);
                        break;
                    case 0xE0 when !video:
                        ReadVideo(e.End);
                        video = true;
                        break;
                    case 0xE1 when !audio:
                        ReadAudio(e.End);
                        audio = true;
                        break;
                    case 0x73C5 or 0x55EE or 0x9C or 0x56BB or 0xEC or 0xBF:
                        break;
                    default:
                        throw new InvalidDataException();
                }
                _position = e.End;
            }

            if (number is 0 or > 126 || defaultDuration > 1_000_000_000 || codecDelay > 120_000_000)
                throw new InvalidDataException();

            if (type == 1 && video && !audio && codec.SequenceEqual("V_VP8"u8) &&
                codecPrivate.IsEmpty && codecDelay == 0 && _videoTrack == 0)
            {
                _videoTrack = number;
                _videoFrameMs = defaultDuration / 1_000_000d;
                return;
            }

            if (type == 2 && audio && !video && codec.SequenceEqual("A_OPUS"u8) && _audioTrack == 0 &&
                codecPrivate.Length == 19 && codecPrivate[..8].SequenceEqual("OpusHead"u8) &&
                codecPrivate[8] == 1 && codecPrivate[9] == 1 && codecPrivate[18] == 0)
            {
                _audioTrack = number;
                _audioDelayMs = codecDelay / 1_000_000d;
                return;
            }

            throw new InvalidDataException();
        }

        private void ReadVideo(int end)
        {
            ulong width = 0;
            ulong height = 0;
            while (_position < end)
            {
                var e = NextKnown(end);
                switch (e.Id)
                {
                    case 0xB0 when width == 0:
                        width = Unsigned(e);
                        break;
                    case 0xBA when height == 0:
                        height = Unsigned(e);
                        break;
                    case 0x54B0 when Unsigned(e) == CameraMediaLimits.Width:
                    case 0x54BA when Unsigned(e) == CameraMediaLimits.Height:
                    case 0x53C0 or 0x55B0 or 0xEC or 0xBF:
                        break;
                    default:
                        throw new InvalidDataException();
                }
                _position = e.End;
            }

            if (width != CameraMediaLimits.Width || height != CameraMediaLimits.Height)
                throw new InvalidDataException();
        }

        private void ReadAudio(int end)
        {
            var channelCount = 1UL; // Default in Matroska.
            var sampleRate = 0d;
            while (_position < end)
            {
                var e = NextKnown(end);
                switch (e.Id)
                {
                    case 0x9F:
                        channelCount = Unsigned(e);
                        break;
                    case 0xB5:
                        sampleRate = Float(e);
                        break;
                    case 0x6264 or 0xEC or 0xBF:
                        break;
                    default:
                        throw new InvalidDataException();
                }
                _position = e.End;
            }

            if (channelCount != 1 || sampleRate != 48_000)
                throw new InvalidDataException();
        }

        private void ReadCluster(Element cluster)
        {
            var timestamp = -1L;
            while (_position < cluster.End)
            {
                var start = _position;
                var e = Next(cluster.End);
                if (cluster.Unknown && e.Id is Cluster or Info or Tracks or 0x1C53BB6B or 0x114D9B74)
                {
                    _position = start;
                    break;
                }
                if (e.Unknown)
                    throw new InvalidDataException();

                switch (e.Id)
                {
                    case 0xE7 when timestamp == -1:
                        var time = Unsigned(e);
                        if (time > (ulong) _durationLimit)
                            throw new InvalidDataException();
                        timestamp = (long) time;
                        break;
                    case 0xA3 when timestamp >= 0:
                        ReadBlock(Data(e), timestamp);
                        break;
                    case 0xA0 when timestamp >= 0:
                        ReadBlockGroup(e.End, timestamp);
                        break;
                    case 0xA7 or 0xAB or 0xEC or 0xBF:
                        break;
                    default:
                        throw new InvalidDataException();
                }
                _position = e.End;
            }
            if (timestamp < 0)
                throw new InvalidDataException();
        }

        private void ReadBlockGroup(int end, long timestamp)
        {
            ReadOnlySpan<byte> block = default;
            ulong duration = 0;
            long padding = 0;
            var alpha = false;
            while (_position < end)
            {
                var e = NextKnown(end);
                switch (e.Id)
                {
                    case 0xA1 when block.IsEmpty:
                        block = Data(e);
                        break;
                    case 0x9B when duration == 0:
                        duration = Unsigned(e);
                        break;
                    case 0x75A2 when padding == 0:
                        padding = Signed(e);
                        break;
                    case 0x75A1 when !alpha:
                        ReadAlpha(e.End);
                        alpha = true;
                        break;
                    case 0xFB or 0xEC or 0xBF:
                        break;
                    default:
                        throw new InvalidDataException();
                }
                _position = e.End;
            }
            if (block.IsEmpty || duration > 1000)
                throw new InvalidDataException();
            if (!ReadBlock(block, timestamp, duration, padding / 1_000_000d) && alpha)
                throw new InvalidDataException();
        }

        // Chromium can put a second VP8 bitstream for alpha in a video BlockGroup.
        private void ReadAlpha(int end)
        {
            var more = NextKnown(end);
            if (more.Id != 0xA6 || more.End != end)
                throw new InvalidDataException();

            var found = false;
            while (_position < more.End)
            {
                var e = NextKnown(more.End);
                switch (e.Id)
                {
                    case 0xEE when Unsigned(e) == 1: // BlockAddID for VP8 alpha.
                        break;
                    case 0xA5 when !found:
                        ReadVp8(Data(e), requireKeyFrame: _videoFrames == 0);
                        found = true;
                        break;
                    default:
                        throw new InvalidDataException();
                }
                _position = e.End;
            }
            if (!found)
                throw new InvalidDataException();
        }

        private bool ReadBlock(ReadOnlySpan<byte> block, long clusterTimestamp,
            double blockDuration = 0, double discardPadding = 0)
        {
            var offset = 0;
            var track = Vint(block, ref offset, false, 1, out _);
            if (block.Length - offset < 4 || (block[offset + 2] & 0x06) != 0)
                throw new InvalidDataException();

            var time = clusterTimestamp + BinaryPrimitives.ReadInt16BigEndian(block[offset..]);
            if (time < 0 || time > _durationLimit)
                throw new InvalidDataException();

            var payload = block[(offset + 3)..];
            if (track == _videoTrack)
            {
                var duration = blockDuration > 0 ? blockDuration : _videoFrameMs;
                if (time < _lastVideoTimestamp || ++_videoFrames > 3700 || discardPadding != 0 ||
                    time + duration > _durationLimit + 0.5)
                    throw new InvalidDataException();

                if (tube && time != (long) Math.Round((_videoFrames - 1) * 1000d / 15))
                    throw new InvalidDataException();
                ReadVp8(payload, requireKeyFrame: _videoFrames == 1);
                _lastVideoTimestamp = time;
                return true;
            }

            if (track != _audioTrack || time < _lastAudioTimestamp || ++_audioPackets > 25_000 ||
                payload.Length is < 2 or > 16_384 || (payload[0] & 4) != 0)
                throw new InvalidDataException();

            var packetDuration = OpusDurationMs(payload);
            if (Math.Abs(discardPadding) > packetDuration ||
                time + packetDuration - _audioDelayMs - Math.Max(0, discardPadding) > _durationLimit + 0.5)
                throw new InvalidDataException();
            _lastAudioTimestamp = time;
            return false;
        }

        private static void ReadVp8(ReadOnlySpan<byte> frame, bool requireKeyFrame)
        {
            if (frame.Length < 4)
                throw new InvalidDataException();

            var keyFrame = (frame[0] & 1) == 0;
            var headerBytes = keyFrame ? 10 : 3;
            var partitionBytes = (frame[0] | frame[1] << 8 | frame[2] << 16) >> 5;
            if (frame.Length < headerBytes || partitionBytes == 0 || partitionBytes > frame.Length - headerBytes ||
                (!keyFrame && requireKeyFrame) || (keyFrame && !ValidVp8KeyFrame(frame)))
                throw new InvalidDataException();
        }

        private static bool ValidVp8KeyFrame(ReadOnlySpan<byte> frame) =>
            frame[3] == 0x9d && frame[4] == 0x01 && frame[5] == 0x2a &&
            BinaryPrimitives.ReadUInt16LittleEndian(frame[6..]) == CameraMediaLimits.Width &&
            BinaryPrimitives.ReadUInt16LittleEndian(frame[8..]) == CameraMediaLimits.Height;

        private static double OpusDurationMs(ReadOnlySpan<byte> packet)
        {
            var config = packet[0] >> 3;
            var frameMs = config switch
            {
                >= 16 => 2.5 * (1 << (config & 3)),
                >= 12 => 10 * (1 << (config & 1)),
                _ when (config & 3) == 3 => 60,
                _ => 10 * (1 << (config & 3)),
            };
            var frames = (packet[0] & 3) switch
            {
                0 => 1,
                3 => packet[1] & 0x3f,
                _ => 2,
            };
            var duration = frameMs * frames;
            if (duration is <= 0 or > 120)
                throw new InvalidDataException();
            return duration;
        }

        private readonly ReadOnlySpan<byte> Data(Element e) => _file[_position..e.End];

        private readonly ulong Unsigned(Element e)
        {
            var bytes = Data(e);
            if (bytes.Length is < 1 or > 8)
                throw new InvalidDataException();
            ulong value = 0;
            foreach (var b in bytes)
                value = (value << 8) | b;
            return value;
        }

        private readonly long Signed(Element e)
        {
            var value = Unsigned(e);
            var shift = (8 - Data(e).Length) * 8;
            return unchecked((long) (value << shift)) >> shift;
        }

        private readonly double Float(Element e) => Data(e) switch
        {
            { Length: 4 } data => BinaryPrimitives.ReadSingleBigEndian(data),
            { Length: 8 } data => BinaryPrimitives.ReadDoubleBigEndian(data),
            _ => throw new InvalidDataException(),
        };

        private Element NextKnown(int end)
        {
            var element = Next(end);
            if (element.Unknown)
                throw new InvalidDataException();
            return element;
        }

        private Element Next(int end)
        {
            if (++_elements > 65_536)
                throw new InvalidDataException();
            var data = _file[..end];
            var id = Vint(data, ref _position, true, 4, out _);
            var length = Vint(data, ref _position, false, 8, out var unknown);
            if (!unknown && length > (ulong) (end - _position))
                throw new InvalidDataException();
            return new Element((uint) id, unknown ? end : _position + (int) length, unknown);
        }

        private static ulong Vint(ReadOnlySpan<byte> data, ref int offset, bool keepMarker, int maxBytes, out bool unknown)
        {
            if ((uint) offset >= (uint) data.Length || data[offset] == 0)
                throw new InvalidDataException();
            var marker = 0x80;
            var width = 1;
            while ((data[offset] & marker) == 0)
            {
                marker >>= 1;
                width++;
            }
            if (width > maxBytes || width > data.Length - offset)
                throw new InvalidDataException();

            ulong result = keepMarker ? data[offset] : (uint) (data[offset] & (marker - 1));
            for (var i = 1; i < width; i++)
                result = (result << 8) | data[offset + i];
            offset += width;
            unknown = !keepMarker && result == (1UL << (7 * width)) - 1;
            return result;
        }

        private readonly record struct Element(uint Id, int End, bool Unknown);
    }
}
