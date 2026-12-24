using System.Security.Cryptography;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    internal const long DefaultPhotoCapacity = 20L * 1024 * 1024 * 1024;
    private readonly long _photoCapacity;

    private void InitializePhotos()
    {
        // Blobs and their references are committed together, even across a
        // crash between the first and fourth image of a new post.
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS tw_media (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                digest BLOB NOT NULL UNIQUE,
                original BLOB NOT NULL,
                thumbnail BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS tw_usage (
                id INTEGER PRIMARY KEY CHECK(id=1), bytes INTEGER NOT NULL CHECK(bytes>=0)
            );
            INSERT OR IGNORE INTO tw_usage VALUES(1,0);
            CREATE TRIGGER IF NOT EXISTS tw_usage_add AFTER INSERT ON tw_media BEGIN
                UPDATE tw_usage SET bytes=bytes+length(new.original)+length(new.thumbnail) WHERE id=1;
            END;
            CREATE TRIGGER IF NOT EXISTS tw_usage_remove AFTER DELETE ON tw_media BEGIN
                UPDATE tw_usage SET bytes=bytes-length(old.original)-length(old.thumbnail) WHERE id=1;
            END;
            CREATE TABLE IF NOT EXISTS tw_post_photos (
                post_id INTEGER NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 3),
                media_id INTEGER NOT NULL REFERENCES tw_media(id),
                PRIMARY KEY(post_id,slot)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS tw_photo_references ON tw_post_photos(media_id);
            """);
    }

    internal long UsedPhotoBytes() => Number("SELECT bytes FROM tw_usage WHERE id=1");

    private long SavePhoto(TwinkerPhoto photo)
    {
        var digest = SHA256.HashData(photo.Original);
        var existing = Number("SELECT id FROM tw_media WHERE digest=$p0", digest);
        if (existing != 0)
            return existing;
        if (photo.Original.Length + photo.Thumbnail.Length > _photoCapacity - UsedPhotoBytes())
            throw new ArgumentException("photo_quota");

        ExecuteContent("INSERT INTO tw_media(digest,original,thumbnail) VALUES($p0,$p1,$p2)",
            digest, photo.Original, photo.Thumbnail);
        return Number("SELECT last_insert_rowid()");
    }

    private void PrunePhotos()
    {
        ExecuteContent("""
            DELETE FROM tw_media WHERE
              NOT EXISTS (SELECT 1 FROM tw_post_photos WHERE media_id=tw_media.id)
              AND NOT EXISTS (SELECT 1 FROM tw_work_photos WHERE media_id=tw_media.id)
              AND NOT EXISTS (SELECT 1 FROM tw_versions WHERE avatar=tw_media.id)
              AND NOT EXISTS (SELECT 1 FROM tw_versions WHERE cover=tw_media.id)
            """);
    }

    // Clients request a visible object and a slot, never a global blob ID.
    // The same photo may appear in public, private and historical objects.
    public byte[] ReadPhoto(SiteRequest req, SiteIdentity? viewer, bool moderate = false)
    {
        if (req.Id <= 0 || req.Site is not (0 or 12) || req.Slot is < 0 or > 3 ||
            !moderate && viewer != null && (viewer.Site != Twinker || !IsCurrent(viewer)))
            throw new ArgumentException("not_found");
        var viewerId = viewer?.Id ?? 0;
        long media;
        switch (req.Target)
        {
            case "post":
                if (!moderate && !CanViewPost(req.Id, viewerId))
                    throw new ArgumentException("not_found");
                media = Number("SELECT media_id FROM tw_post_photos WHERE post_id=$p0 AND slot=$p1", req.Id, req.Slot);
                break;
            case "work" when viewerId > 0 && !moderate:
                media = Number("""
                    SELECT f.media_id FROM tw_work_photos f JOIN tw_work w ON w.id=f.work_id
                    WHERE w.id=$p0 AND f.slot=$p1 AND w.account_id=$p2
                    """, req.Id, req.Slot, viewerId);
                break;
            case "avatar" or "cover":
                var profile = Number("""
                    SELECT v.account_id FROM tw_versions v JOIN tw_profiles p ON v.account_id=p.account_id
                    WHERE v.id=$p0 AND ($p1 OR (v.hidden=0 AND p.version_id=v.id))
                    """, req.Id, moderate);
                if (profile == 0 || !moderate && req.Target == "cover" && !CanViewProfile(profile, viewerId))
                    throw new ArgumentException("not_found");
                media = Number(req.Target == "avatar"
                    ? "SELECT avatar FROM tw_versions WHERE id=$p0"
                    : "SELECT cover FROM tw_versions WHERE id=$p0", req.Id);
                break;
            default:
                throw SiteRequest.Invalid();
        }

        using var cmd = ContentCommand(req.Preview
            ? "SELECT thumbnail FROM tw_media WHERE id=$p0"
            : "SELECT original FROM tw_media WHERE id=$p0", media);
        return VisiblePhoto(cmd.ExecuteScalar() as byte[], moderate);
    }

    private object AdminImage(SiteRequest req) =>
        new { ok = true, data = Convert.ToBase64String(ReadPhoto(req, null, moderate: true)) };
}
