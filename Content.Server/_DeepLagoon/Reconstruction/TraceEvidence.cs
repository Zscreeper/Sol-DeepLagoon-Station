using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Content.Shared._DeepLagoon.Reconstruction;

namespace Content.Server._DeepLagoon.Reconstruction;

public sealed record EvidenceFrame(long At, int Map, float X, float Y, int Radius, TraceMarker[] Markers,
    TraceRow[] Events, Dictionary<int, string[]> Inventory);
public sealed record EvidenceClip(int Round, EvidenceFrame[] Frames);
public sealed record EvidenceLink(string Url, string Id, long Expires);

public sealed partial class TraceReader
{
    private bool IsGhost(int uid) => uid > 0 && (_ghosts.Contains(uid) || _world.Get(uid).Count == (int)TraceShape.Ghost);

    // Clip an actual flight segment at BOTH edges, including an incoming shot from outside the selection.
    private static bool ClipSegment(ref TraceRow row, Vector2 center, float radius)
    {
        var t0=0d;
        var t1=1d;
        bool Axis(double start, double delta)
        {
            if (delta==0) return Math.Abs(start)<=radius;
            var a=(-radius-start)/delta;
            var b=(radius-start)/delta;
            t0=Math.Max(t0, Math.Min(a,b));
            t1=Math.Min(t1, Math.Max(a,b));
            return t0<=t1;
        }
        var dx=(double)row.EndX-row.X;
        var dy=(double)row.EndY-row.Y;
        if (!Axis(row.X-center.X,dx) || !Axis(row.Y-center.Y,dy)) return false;
        row=row with { X=(float)(row.X+t0*dx), Y=(float)(row.Y+t0*dy),
            EndX=(float)(row.X+t1*dx), EndY=(float)(row.Y+t1*dy) };
        return true;
    }

    // Do not export the leader's search results, global feed, history, raw log text or user IDs.
    // Preview and publication refer to the very same immutable selection.
    public EvidenceClip Prepare(TraceRequest q)
    {
        if (q.Map <= 0 || q.Radius is < 4 or > 24 || q.Seconds is < 1 or > 60)
            throw new InvalidDataException("Для фрагмента нужен радиус до 24 м и длительность 1–60 с.");
        using var db = TraceArchive.Open(TraceArchive.FileName(directory, q.Round), false);
        var (start, end) = Bounds(db);
        var stop = Math.Min(end, q.At);
        var first = Math.Max(start, stop - 1000L * q.Seconds + 1);
        if (first > stop) throw new InvalidDataException("Выберите время в границах записи.");
        var frames = new List<EvidenceFrame>();
        var center = new Vector2(q.X, q.Y);
        var bytes = 0;
        for (var since = first; since <= stop; since += 1000)
        {
            var at = Math.Min(stop, since + 999);
            Advance(db, q.Round, at);
            if (_reduced)
                throw new InvalidDataException("Для этого времени часть маршрутов уже удалена при ротации.");
            if (_world.Gap || !_world.Ready || _overflowAt >= since || _recent.Any(f => f.Time >= since && f.Kind is TraceKind.Gap or TraceKind.Resume))
                throw new InvalidDataException("Пробел в записи. Выберите другой интервал.");
            var markers = _world.Area(q.Map, center, q.Radius).Where(m => m.Shape != TraceShape.Ghost)
                .Take(3501).Select(m => m.Shape == TraceShape.Grid && (m.Name.StartsWith("ATAM-", StringComparison.Ordinal) ||
                    m.Name.StartsWith("ATAG-", StringComparison.Ordinal)) ? m with { Name = "Грид" } : m).ToArray();
            if (markers.Length > 3500) throw new InvalidDataException("Слишком много объектов. Уменьшите радиус.");
            var inventory = new Dictionary<int, string[]>();
            var participants = new HashSet<int>();
            foreach (var m in markers)
            {
                if (m.Id == 0 || m.Shape is not (TraceShape.Person or TraceShape.Npc or TraceShape.Body)) continue;
                participants.Add(m.Id);
                var items = Inventory(m.Id, publish: true).Take(301).Select(x => x.Text).ToArray();
                if (items.Length > 300) throw new InvalidDataException("Инвентарь превышает лимит фрагмента.");
                inventory[m.Id] = items;
            }
            var events = new List<TraceRow>();
            foreach (var f in _recent)
            {
                if (f.Time < since || f.Time > at || f.Kind is TraceKind.Attach or TraceKind.Detach or TraceKind.Log or TraceKind.Checkpoint or
                    TraceKind.Alias or TraceKind.Flag or TraceKind.Store or TraceKind.Restore) continue;
                if (f.Kind == TraceKind.Origin && (f.User != default || f.Detail is not ("Рынок" or "распаковка" or "начальное снаряжение"))) continue;
                if (IsGhost(f.Actor) || IsGhost(f.Subject) || IsGhost(f.TargetEntity) || IsGhost(f.SourceEntity)) continue;
                if (f.Kind == TraceKind.Chat && (
                    f.Detail?.StartsWith("OOC · ", StringComparison.Ordinal) == true ||
                    f.Detail?.StartsWith("LOOC · ", StringComparison.Ordinal) == true ||
                    f.Detail?.StartsWith("Чат мёртвых · ", StringComparison.Ordinal) == true)) continue;
                var speech = f.Kind is TraceKind.Chat or TraceKind.Document or TraceKind.Announcement;
                if (speech && !participants.Contains(f.Actor)) continue;
                var flight = f.Kind is TraceKind.Ray or TraceKind.FlightSegment;
                if (!Visible(f, q.Map, center, q.Radius) && !(speech && f.Map == 0) && !(flight && f.Map==q.Map)) continue;
                var row = Row(f);
                if (f.Map == 0) row = row with { Map = q.Map, X = q.X, Y = q.Y, EndX = q.X, EndY = q.Y };
                if (!ClipSegment(ref row,center,q.Radius)) continue;
                events.Add(row);
            }
            var frame = new EvidenceFrame(at, q.Map, q.X, q.Y, q.Radius, markers, events.ToArray(), inventory);
            if (markers.Any(m => TraceEvidence.ContainsLink(m.Name)) || events.Any(e => TraceEvidence.ContainsLink(e.Text)) ||
                inventory.Values.Any(items => items.Any(TraceEvidence.ContainsLink)))
                throw new InvalidDataException("В тексте обнаружена ссылка на другой фрагмент. Выберите другой интервал.");
            bytes += JsonSerializer.SerializeToUtf8Bytes(frame, TraceEvidence.Json).Length;
            if (bytes > TraceEvidence.MaxBytes - 1024) throw new InvalidDataException("Больше 16 МиБ. Сократите интервал или область.");
            frames.Add(frame);
        }
        return new(q.Round, frames.ToArray());
    }
}

public static class TraceEvidence
{
    public const int MaxBytes = 16 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const string Prefix = "https://deep-lagoon-ss14.ru/evidence/#";

    internal static bool ContainsLink(string text) => text.Contains("/evidence/#", StringComparison.OrdinalIgnoreCase);
    public static EvidenceLink Publish(string root, EvidenceClip clip, int hours, long now)
    {
        if (hours is < 1 or > 168 || !Path.IsPathFullyQualified(root) || !Directory.Exists(root))
            throw new InvalidDataException("Каталог публикации недоступен или срок вне 1–168 ч.");
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var expires = checked(now + hours * 3600000L);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { expires, clip.Round, clip.Frames }, Json);
        if (payload.Length > MaxBytes) throw new InvalidDataException("Фрагмент превышает 16 МиБ.");
        var dest = Path.Combine(root, id + ".json");
        var tmp = dest + ".tmp";
        try
        {
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
                file.Write(payload); file.Flush(true);
            }
            File.Move(tmp, dest);
        }
        finally { File.Delete(tmp); }
        return new(Prefix + token, id, expires);
    }

    public static void Revoke(string root, string id)
    {
        if (!Path.IsPathFullyQualified(root) || id.Length != 64 || !id.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Неверный код отзыва.");
        var file = Path.Combine(root, id + ".json");
        if (!File.Exists(file)) throw new InvalidDataException("Ссылка уже недоступна.");
        File.Delete(file);
    }

    public static void Prune(string root, long now)
    {
        if (!Path.IsPathFullyQualified(root) || !Directory.Exists(root)) return;
        var header = new byte[128];
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*.json"))
        {
            if (file.Name.Length != 69 || !file.Name[..64].All(char.IsAsciiHexDigit) || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            try
            {
                using var input = file.OpenRead();
                var json = new Utf8JsonReader(header.AsSpan(0, input.Read(header)), false, default);
                if (json.Read() && json.Read() && json.ValueTextEquals("expires") && json.Read() &&
                    json.TryGetInt64(out var expires) && expires <= now)
                { input.Dispose(); file.Delete(); }
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
    }
}
