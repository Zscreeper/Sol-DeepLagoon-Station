using System.Security.Cryptography;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private bool OwnsNewsPhoto(string uid, long media) => Number("""
        SELECT 1 WHERE EXISTS (SELECT 1 FROM news_photo_uploads WHERE author_uid=$p0 AND media_id=$p1)
            OR EXISTS (SELECT 1 FROM news_version_photos f
                JOIN news_versions v ON v.id=f.version_id
                JOIN news_articles a ON a.id=v.article_id
                WHERE f.media_id=$p1 AND a.author_uid=$p0 AND a.removed=0)
        """, uid, media) == 1;

    private void RequireNewsPhoto(string uid, long media)
    {
        if (!OwnsNewsPhoto(uid, media))
            throw new ArgumentException("invalid_photo");
    }

    internal long UsedNewsPhotoBytes() => Number("SELECT bytes FROM news_media_usage WHERE id=1");

    private object UploadNewsPhoto(TwinkerPhoto photo, string uid)
    {
        var digest = SHA256.HashData(photo.Original);
        var id = Number("SELECT id FROM news_media WHERE digest=$p0", digest);
        if (id == 0)
        {
            if (photo.Original.LongLength + photo.Thumbnail.LongLength > MediaLimit(NewsPhotoCapacity) - UsedNewsPhotoBytes())
                throw new ArgumentException("photo_quota");
            ExecuteContent("INSERT INTO news_media(digest,original,thumbnail) VALUES($p0,$p1,$p2)",
                digest, photo.Original, photo.Thumbnail);
            id = Number("SELECT last_insert_rowid()");
        }

        ExecuteContent("""
            INSERT INTO news_photo_uploads(author_uid,media_id,touched) VALUES($p0,$p1,$p2)
            ON CONFLICT(author_uid,media_id) DO UPDATE SET touched=excluded.touched
            """, uid, id, Now);
        return new { ok = true, id };
    }

    public byte[] NewsImage(SiteRequest req, string uid, bool moderator = false)
    {
        if (req.Site != NewsSite || req.Id <= 0 || req.Slot is < 0 or > 7)
            throw new ArgumentException("not_found");

        uid = NewsUid(uid);
        var editor = IsNewsEditor(uid);
        long media;
        if (req.Target == "upload")
        {
            if (!editor || !OwnsNewsPhoto(uid, req.Id))
                throw new ArgumentException("not_found");
            media = req.Id;
        }
        else
        {
            media = Number($"""
                SELECT f.media_id FROM news_articles a
                JOIN news_versions v ON v.article_id=a.id AND v.id=COALESCE(NULLIF($p1,0),a.published_version)
                JOIN news_version_photos f ON f.version_id=v.id AND f.slot=$p2
                WHERE a.id=$p0 AND ($p3 OR ({NewsPublic} AND v.published>0 AND (v.retired=0 OR v.retired>$p6))
                    OR ($p4 AND a.author_uid=$p5 AND a.removed=0 AND v.id=a.working_version))
                """, req.Id, req.Version, req.Slot, moderator, editor, uid, Now - NewsRetentionSeconds);
        }

        using var command = ContentCommand(req.Preview
            ? "SELECT thumbnail FROM news_media WHERE id=$p0"
            : "SELECT original FROM news_media WHERE id=$p0", media);
        return VisiblePhoto(command.ExecuteScalar() as byte[], moderator);
    }
}
