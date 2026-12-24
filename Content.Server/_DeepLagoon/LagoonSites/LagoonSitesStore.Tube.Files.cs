using System.IO;
using System.Linq;
using System.Threading;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private static string TubeFile(string root, string key) => Path.Combine(root, key + ".media");

    private static long TubeDiskAvailable(string root)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var drive = DriveInfo.GetDrives()
            .Where(item => !Path.IsPathRooted(Path.GetRelativePath(item.RootDirectory.FullName, path)) &&
                Path.GetRelativePath(item.RootDirectory.FullName, path).Split(Path.DirectorySeparatorChar)[0] != "..")
            .OrderByDescending(item => item.RootDirectory.FullName.Length)
            .FirstOrDefault();
        return drive?.AvailableFreeSpace ?? 0;
    }

    private static void WriteTubeFile(string path, byte[] bytes)
    {
        using (var stream = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static void DeleteTubeFile(string path)
    {
        File.Delete(path);
        File.Delete(path + ".tmp");
    }

    private void RetryTubeDeletes()
    {
        if (_tubeOptions is not {} options)
            return;
        foreach (var item in ContentRows("SELECT key FROM tube_assets WHERE pending=1", row => row.GetString(0)))
        {
            var key = (string) item;
            var archiveDeleted = TryDeleteTubeFile(TubeFile(options.ArchiveRoot, key));
            var cacheDeleted = TryDeleteTubeFile(TubeFile(options.CacheRoot, key));
            if (archiveDeleted && cacheDeleted)
                ExecuteContent("DELETE FROM tube_assets WHERE key=$p0 AND pending=1", key);
        }
        ExecuteContent("""
            UPDATE tube_rotations SET completed=$p0 WHERE completed=0
                AND NOT EXISTS (SELECT 1 FROM tube_assets WHERE key=tube_rotations.asset)
                AND NOT EXISTS (SELECT 1 FROM tube_assets WHERE key=tube_rotations.thumbnail)
            """, Now);
    }

    private static bool TryDeleteTubeFile(string path)
    {
        try
        {
            DeleteTubeFile(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string? StageTubeAsset(byte[]? bytes)
    {
        if (bytes == null)
            return null;
        if (_tubeOptions is not {} options)
            throw new ArgumentException("storage_unavailable");
        var key = Guid.NewGuid().ToString("N");
        ExecuteContent("INSERT INTO tube_assets(key,bytes) VALUES($p0,$p1)", key, bytes.Length);
        try
        {
            WriteTubeFile(TubeFile(options.ArchiveRoot, key), bytes);
            return key;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RetryTubeDeletes();
            throw new ArgumentException("storage_unavailable", ex);
        }
    }

    private void KeepTubeAsset(string? key)
    {
        if (key != null)
            ExecuteContent("UPDATE tube_assets SET pending=0 WHERE key=$p0", key);
    }

    private void MarkUnusedTubeAssets() => ExecuteContent("""
        UPDATE tube_assets SET pending=1 WHERE pending=0
            AND NOT EXISTS (SELECT 1 FROM tube_videos WHERE asset=key OR thumbnail=key)
            AND NOT EXISTS (SELECT 1 FROM tube_video_versions WHERE thumbnail=key)
            AND NOT EXISTS (SELECT 1 FROM tube_channels WHERE avatar=key OR cover=key)
            AND NOT EXISTS (SELECT 1 FROM tube_channel_versions WHERE avatar=key OR cover=key)
        """);

    private byte[] ReadTubeAsset(string key, bool cache)
    {
        if (_tubeOptions is not {} options)
            throw new ArgumentException("storage_unavailable");

        var cached = TubeFile(options.CacheRoot, key);
        try
        {
            if (cache && File.Exists(cached))
            {
                try
                {
                    var expected = Number("SELECT bytes FROM tube_cache WHERE key=$p0", key);
                    var existing = File.ReadAllBytes(cached);
                    if (expected > 0 && existing.LongLength == expected)
                    {
                        ExecuteContent("UPDATE tube_cache SET accessed=$p0 WHERE key=$p1", Now, key);
                        return existing;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A cache error must not prevent a read from the archive.
                }
            }
            var bytes = File.ReadAllBytes(TubeFile(options.ArchiveRoot, key));
            if (cache)
                CacheTubeAsset(options, key, bytes);
            return bytes;
        }
        catch (FileNotFoundException ex)
        {
            throw new ArgumentException("not_found", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("storage_unavailable", ex);
        }
    }

    private void CacheTubeAsset(TubeOptions options, string key, byte[] bytes)
    {
        if (bytes.Length > options.CacheBytes || options.CacheBytes <= 0 ||
            Path.GetFullPath(options.ArchiveRoot) == Path.GetFullPath(options.CacheRoot))
            return;
        try
        {
            Directory.CreateDirectory(options.CacheRoot);
            ExecuteContent("DELETE FROM tube_cache WHERE key=$p0", key);
            var used = Number("SELECT cached FROM tube_usage WHERE id=1");
            if (used > options.CacheBytes - bytes.Length ||
                TubeDiskAvailable(options.CacheRoot) - options.CacheReserveBytes < bytes.Length)
            {
                foreach (var item in ContentRows("SELECT key,bytes FROM tube_cache ORDER BY accessed,key",
                             row => (row.GetString(0), row.GetInt64(1))))
                {
                    var (victim, size) = ((string, long)) item;
                    DeleteTubeFile(TubeFile(options.CacheRoot, victim));
                    ExecuteContent("DELETE FROM tube_cache WHERE key=$p0", victim);
                    used -= size;
                    if (used <= options.CacheBytes - bytes.Length &&
                        TubeDiskAvailable(options.CacheRoot) - options.CacheReserveBytes >= bytes.Length)
                        break;
                }
            }
            if (used > options.CacheBytes - bytes.Length ||
                TubeDiskAvailable(options.CacheRoot) - options.CacheReserveBytes < bytes.Length)
                return;
            ExecuteContent("INSERT INTO tube_cache(key,bytes,accessed) VALUES($p0,$p1,$p2)", key, bytes.Length, Now);
            WriteTubeFile(TubeFile(options.CacheRoot, key), bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The archive remains authoritative. An interrupted cache write can be evicted normally.
        }
    }

    private sealed record TubeRotation(long Id, long Bytes, string Reason, string? Asset, string? Thumbnail);

    private List<TubeRotation> PlanTubeRoom(long incoming, bool newVideo, long retainVideo = 0, long restoreVideo = 0)
    {
        if (_tubeOptions is not {} options)
            throw new ArgumentException("storage_unavailable");
        if (incoming > options.ArchiveBytes || newVideo && options.PublicLimit <= 0)
            throw new ArgumentException("tube_quota");
        try
        {
            Directory.CreateDirectory(options.ArchiveRoot);
            Directory.CreateDirectory(options.CacheRoot);
            RetryTubeDeletes();
            var used = Number("SELECT archived FROM tube_usage WHERE id=1");
            var available = TubeDiskAvailable(options.ArchiveRoot);
            // Staging must fit before the catalog transaction. The reserve
            // is restored by the same operation's immediately attempted deletions.
            if (available < incoming)
                throw new ArgumentException("tube_quota");
            var free = available - options.ArchiveReserveBytes;
            var countVisibility = restoreVideo == 0 ? "hidden=0" : "(hidden=0 OR id=$p1)";
            var topLimit = Math.Max(0, options.TopLimit);
            var ordinary = Number($"""
                SELECT count(*)-min($p0,coalesce(sum(views>0),0)) FROM tube_videos
                WHERE live=0 AND {countVisibility} AND deleted=0 AND rotated=0
                """, topLimit, restoreVideo);
            var slots = ordinary + (newVideo ? 1 : 0) - options.PublicLimit;
            var bytesNeeded = Math.Max(used - (options.ArchiveBytes - incoming), incoming - free);
            if (slots <= 0 && bytesNeeded <= 0)
                return [];

            var now = Now;
            var visibility = restoreVideo == 0 ? "hidden=0" : "(hidden=0 OR id=$p4)";
            using var victims = ContentCommand($"""
                WITH top AS (
                    SELECT id FROM tube_videos WHERE live=0 AND {visibility} AND deleted=0 AND rotated=0 AND views>0
                    ORDER BY views DESC,created,id LIMIT $p0
                )
                SELECT v.id,coalesce(a.bytes,0)+CASE WHEN EXISTS(
                    SELECT 1 FROM tube_video_versions w WHERE w.thumbnail=v.thumbnail AND w.id!=v.version)
                    THEN 0 ELSE coalesce(t.bytes,0) END, v.asset,v.thumbnail
                FROM tube_videos v LEFT JOIN tube_assets a ON a.key=v.asset LEFT JOIN tube_assets t ON t.key=v.thumbnail
                WHERE v.live=0 AND {visibility} AND v.deleted=0 AND v.rotated=0
                    AND v.id!=$p1 AND v.protected_until<=$p2 AND v.id NOT IN (SELECT id FROM top)
                    AND NOT EXISTS (SELECT 1 FROM tube_reports r WHERE r.video_id=v.id AND r.resolved=0)
                ORDER BY CASE WHEN max(v.last_view,v.created)<=$p3 THEN 0 ELSE 1 END,
                    CASE WHEN max(v.last_view,v.created)<=$p3 THEN v.created ELSE max(v.last_view,v.created) END,
                    v.created,v.id
                """, topLimit, retainVideo,
                now, now - TubeColdAge, restoreVideo);
            using var rows = victims.ExecuteReader();
            var selected = new List<TubeRotation>();
            while ((slots > 0 || bytesNeeded > 0) && rows.Read())
            {
                var bytes = rows.GetInt64(1);
                selected.Add(new TubeRotation(rows.GetInt64(0), bytes, slots > 0 ? "count" : "bytes",
                    rows.IsDBNull(2) ? null : rows.GetString(2), rows.IsDBNull(3) ? null : rows.GetString(3)));
                slots--;
                bytesNeeded -= bytes;
            }
            if (slots > 0 || bytesNeeded > 0)
                throw new ArgumentException("tube_quota");
            return selected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("storage_unavailable", ex);
        }
    }

    private void ApplyTubeRotations(List<TubeRotation> rotations)
    {
        var now = Now;
        foreach (var (id, bytes, reason, asset, thumbnail) in rotations)
        {
            ExecuteContent("""
                UPDATE tube_video_versions SET thumbnail=NULL
                WHERE id=(SELECT version FROM tube_videos WHERE id=$p0)
                """, id);
            ExecuteContent("UPDATE tube_videos SET rotated=$p0,asset=NULL,thumbnail=NULL WHERE id=$p1", now, id);
            if (asset != null)
                ExecuteContent("UPDATE tube_assets SET pending=1 WHERE key=$p0", asset);
            if (thumbnail != null)
                ExecuteContent("""
                    UPDATE tube_assets SET pending=1 WHERE key=$p0
                        AND NOT EXISTS (SELECT 1 FROM tube_video_versions WHERE thumbnail=$p0)
                    """, thumbnail);
            ExecuteContent("DELETE FROM tube_viewers WHERE video_id=$p0", id);
            ExecuteContent("DELETE FROM tube_votes WHERE video_id=$p0", id);
            ExecuteContent("""
                INSERT INTO tube_rotations(video_id,at,reason,bytes,asset,thumbnail)
                VALUES($p0,$p1,$p2,$p3,$p4,(SELECT key FROM tube_assets WHERE key=$p5 AND pending=1))
                """, id, now, reason, bytes, (object?) asset ?? DBNull.Value, (object?) thumbnail ?? DBNull.Value);
            Audit("system", "rotate", DeepTube, TubeVideoAccount(id), id, $"{reason} / {bytes}");
        }
    }

    private void InvalidateTubeRotations(List<TubeRotation> rotations)
    {
        if (rotations.Count != 0)
            Interlocked.Increment(ref _tubeGeneration);
    }
}
