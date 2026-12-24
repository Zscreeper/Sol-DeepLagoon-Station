using System.Security.Cryptography;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    internal long UsedBredditPhotoBytes() => Number("SELECT bytes FROM br_media_usage WHERE id=1");

    private void SaveBredditPhotos(long post, TwinkerPhoto[] photos)
    {
        for (var slot = 0; slot < photos.Length; slot++)
        {
            var photo = photos[slot];
            var digest = SHA256.HashData(photo.Original);
            var id = Number("SELECT id FROM br_media WHERE digest=$p0", digest);
            if (id == 0)
            {
                if (photo.Original.LongLength + photo.Thumbnail.LongLength > MediaLimit(BredditPhotoCapacity) - UsedBredditPhotoBytes())
                    throw new ArgumentException("photo_quota");
                ExecuteContent("INSERT INTO br_media(digest,original,thumbnail) VALUES($p0,$p1,$p2)",
                    digest, photo.Original, photo.Thumbnail);
                id = Number("SELECT last_insert_rowid()");
            }
            ExecuteContent("INSERT INTO br_post_photos VALUES($p0,$p1,$p2)", post, slot, id);
        }
    }

    public byte[] BredditImage(SiteRequest req, bool moderate = false)
    {
        if (req.Site != BredditSite || req.Target != "post" || req.Id <= 0 || req.Slot is < 0 or > 3)
            throw new ArgumentException("not_found");
        var image = req.Preview ? "m.thumbnail" : "m.original";
        using var command = ContentCommand($"""
            SELECT {image} FROM br_post_photos f JOIN br_media m ON m.id=f.media_id
            JOIN br_posts p ON p.id=f.post_id JOIN br_threads t ON t.id=p.thread_id
            JOIN br_boards b ON b.id=t.board_id
            WHERE f.post_id=$p0 AND f.slot=$p1 AND ($p2 OR
                ({BredditPublicPost} AND (t.archived=0 OR t.archived>$p3)))
            """, req.Id, req.Slot, moderate, Now - BredditRetention);
        return VisiblePhoto(command.ExecuteScalar() as byte[], moderate);
    }
}
