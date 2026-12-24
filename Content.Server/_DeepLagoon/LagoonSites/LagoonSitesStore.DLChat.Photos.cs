using System.Security.Cryptography;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    internal long UsedDLChatPhotoBytes() => Number("SELECT bytes FROM dl_media_usage WHERE id=1");

    // Called in the same transaction as the message or profile. A quota
    // failure on the last attachment must roll back the other three as well.
    private long SaveDLChatPhoto(TwinkerPhoto photo)
    {
        var digest = SHA256.HashData(photo.Original);
        var existing = Number("SELECT id FROM dl_media WHERE digest=$p0", digest);
        if (existing != 0)
            return existing;
        if (photo.Original.LongLength + photo.Thumbnail.LongLength > MediaLimit(DLChatPhotoCapacity) - UsedDLChatPhotoBytes())
            throw new ArgumentException("photo_quota");
        return Number("INSERT INTO dl_media(digest,original,thumbnail) VALUES($p0,$p1,$p2) RETURNING id",
            digest, photo.Original, photo.Thumbnail);
    }

    private void SaveDLChatPhotos(long message, TwinkerPhoto[] photos)
    {
        for (var slot = 0; slot < photos.Length; slot++)
            ExecuteContent("INSERT INTO dl_message_photos VALUES($p0,$p1,$p2)", message, slot, SaveDLChatPhoto(photos[slot]));
    }

    public byte[] DLChatImage(SiteRequest req, SiteIdentity account)
    {
        RequireDLChatAccount(account);
        if (req.Site != DLChatSite || req.Id <= 0 || req.Slot is < 0 or > 3)
            throw SiteRequest.Invalid();
        // Clients never receive a blob ID. Each occurrence, including an
        // independently forwarded message, has its own visibility boundary.
        var photo = req.Target switch
        {
            "message" when CanReadDLChatMessage(0, req.Id, account.Id) =>
                Number("SELECT media_id FROM dl_message_photos WHERE message_id=$p0 AND slot=$p1", req.Id, req.Slot),
            "avatar" when req.Slot == 0 =>
                Number("SELECT avatar FROM dl_profiles WHERE account_id=$p0 AND appearance_hidden=0", req.Id),
            "banner" when req.Slot == 0 && OwnerTier(req.Id) >= 2 && !DLChatBlocked(req.Id, account.Id) => Number("""
                SELECT s.banner FROM dl_styles s LEFT JOIN dl_profiles p ON p.account_id=s.account_id
                WHERE s.account_id=$p0 AND COALESCE(p.appearance_hidden,0)=0
                """, req.Id),
            "background" when req.Slot == 0 && req.Id == account.Id && OwnerTier(account.Id) >= 2 => Number("""
                SELECT s.background_photo FROM dl_styles s LEFT JOIN dl_profiles p ON p.account_id=s.account_id
                WHERE s.account_id=$p0 AND COALESCE(p.appearance_hidden,0)=0
                """, account.Id),
            "sticker" when req.Slot == 0 => Number("""
                SELECT s.media_id FROM dl_stickers s JOIN dl_sticker_packs p ON p.id=s.pack_id
                WHERE s.id=$p0 AND p.account_id=$p1
                """, req.Id, account.Id),
            "orgbanner" when req.Slot == 0 && CanViewDLChatCommunity(req.Id, account.Id) && DLChatOrganizationRank(req.Id) >= 1 =>
                Number("""
                    SELECT s.banner FROM dl_org_styles s JOIN dl_chats c ON c.id=s.chat_id WHERE c.id=$p0 AND c.appearance_hidden=0
                    """, req.Id),
            "orgsticker" when req.Slot == 0 => DLChatOrganizationStickerImage(req.Id, account.Id),
            "chat" when req.Slot == 0 && CanViewDLChatCommunity(req.Id, account.Id) =>
                Number("SELECT avatar FROM dl_chats WHERE id=$p0 AND appearance_hidden=0", req.Id),
            _ => 0,
        };
        if (photo == 0)
            throw new ArgumentException("not_found");
        using var cmd = ContentCommand(req.Preview
            ? "SELECT thumbnail FROM dl_media WHERE id=$p0"
            : "SELECT original FROM dl_media WHERE id=$p0", photo);
        return VisiblePhoto(cmd.ExecuteScalar() as byte[], false);
    }

    private void PruneDLChatMessages(long cutoff)
    {
        ExecuteContent("""
            DELETE FROM dl_messages WHERE deleted>0 AND deleted<=$p0 AND moderated=0;
            DELETE FROM dl_chats WHERE deleted>0 AND deleted<=$p0 AND moderated=0
                AND NOT EXISTS (SELECT 1 FROM dl_messages WHERE chat_id=dl_chats.id);
            DELETE FROM dl_media AS m
            WHERE NOT EXISTS (SELECT 1 FROM dl_message_photos WHERE media_id=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_case_photos WHERE media_id=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_profiles WHERE avatar>0 AND avatar=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_chats WHERE avatar>0 AND avatar=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_styles WHERE banner>0 AND banner=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_styles WHERE background_photo>0 AND background_photo=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_stickers WHERE media_id=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_org_styles WHERE banner>0 AND banner=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_org_stickers WHERE media_id=m.id)
                AND NOT EXISTS (SELECT 1 FROM dl_scheduled_photos WHERE media_id=m.id);
            """, cutoff);
    }
}
