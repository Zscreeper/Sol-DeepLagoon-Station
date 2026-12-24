using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

internal readonly record struct DrivePrintTicket(DriveOwner Owner, Guid Nonce, Guid Attempt);
internal enum DrivePrintState : byte { Missing, Reserved, Delivered }

public sealed partial class LagoonSitesStore
{
    private void InitDrivePrints()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS lagoon_drive_print (
                uid TEXT NOT NULL, nonce TEXT NOT NULL, kind TEXT NOT NULL, profile INTEGER NOT NULL,
                delivered INTEGER NOT NULL DEFAULT 0, at INTEGER NOT NULL, attempt TEXT NOT NULL DEFAULT '',
                PRIMARY KEY(uid, nonce)
            );
            CREATE TABLE IF NOT EXISTS lagoon_drive_exhibit (
                uid TEXT NOT NULL, profile INTEGER NOT NULL, post INTEGER PRIMARY KEY
                    REFERENCES posts(id) ON DELETE CASCADE
            );
            """);
        if (Number("SELECT COUNT(*) FROM pragma_table_info('lagoon_drive_print') WHERE name='attempt'") == 0)
            ExecuteContent("ALTER TABLE lagoon_drive_print ADD COLUMN attempt TEXT NOT NULL DEFAULT ''");

        // A reservation whose printer never completed can be returned after a
        // server restart. Its old physical stamp must never validate. A new
        // attempt, even under the same request nonce, gets a different stamp.
        ExecuteContent("""
            UPDATE plus_assets SET qty=qty+(SELECT count(*) FROM lagoon_drive_print d
                WHERE d.uid=plus_assets.uid AND d.kind=plus_assets.sku AND d.delivered=0)
            WHERE sku IN ('photo','poster') AND target='' AND until=0;
            DELETE FROM lagoon_drive_print WHERE delivered=0;
            """);
    }

    internal object DrivePrintCredits(DriveOwner owner)
    {
        var uid = owner.User.ToString("D");
        var photo = Number("SELECT qty FROM plus_assets WHERE uid=$p0 AND sku='photo' AND target='' AND until=0", uid);
        var poster = Number("SELECT qty FROM plus_assets WHERE uid=$p0 AND sku='poster' AND target='' AND until=0", uid);
        return new { ok = true, photo, poster };
    }

    internal bool DrivePrintIsReplay(DriveOwner owner, string kind, Guid nonce)
    {
        if (kind is not ("photo" or "poster") || nonce == Guid.Empty)
            throw DriveError("invalid_request");

        using var command = ContentCommand(
            "SELECT kind,profile,delivered FROM lagoon_drive_print WHERE uid=$p0 AND nonce=$p1",
            owner.User.ToString("D"), nonce.ToString("N"));
        using var rows = command.ExecuteReader();
        if (!rows.Read())
            return false;
        if (rows.GetString(0) != kind || rows.GetInt32(1) != owner.Profile)
            throw DriveError("invalid_request");
        return rows.GetBoolean(2) ? true : throw DriveError("busy");
    }

    internal bool ReserveDrivePrint(DrivePrintTicket ticket, string kind, Func<bool> allowed) =>
        InContentTransaction(() =>
        {
            if (ticket.Attempt == Guid.Empty)
                throw DriveError("invalid_request");
            if (!allowed())
                throw DriveError("forbidden");
            if (DrivePrintIsReplay(ticket.Owner, kind, ticket.Nonce))
                return false;

            var uid = ticket.Owner.User.ToString("D");
            var consumed = ExecuteContent("""
                UPDATE plus_assets SET qty=qty-1 WHERE uid=$p0 AND sku=$p1 AND target='' AND until=0 AND qty>0
                """, uid, kind);
            if (consumed == 0)
                throw DriveError("drive_print_credit");

            ExecuteContent("""
                INSERT INTO lagoon_drive_print(uid,nonce,kind,profile,at,attempt) VALUES($p0,$p1,$p2,$p3,$p4,$p5)
                """, uid, ticket.Nonce.ToString("N"), kind, ticket.Owner.Profile, Now, ticket.Attempt.ToString("N"));
            if (!allowed())
                throw DriveError("forbidden");
            return true;
        });

    // A repeat may arrive after an ambiguous SQLite response. The same stamp
    // stays final, but a refunded reservation or a different attempt cannot
    // acquire someone else's completed receipt.
    internal bool CompleteDrivePrint(DrivePrintTicket ticket) =>
        ExecuteContent("""
            UPDATE lagoon_drive_print SET delivered=1
            WHERE uid=$p0 AND nonce=$p1 AND profile=$p2 AND attempt=$p3
            """, ticket.Owner.User.ToString("D"), ticket.Nonce.ToString("N"), ticket.Owner.Profile,
            ticket.Attempt.ToString("N")) == 1;

    internal DrivePrintState ReadDrivePrintState(DrivePrintTicket ticket) =>
        ticket.Attempt == Guid.Empty ? DrivePrintState.Missing :
            (DrivePrintState) Number("""
                SELECT delivered+1 FROM lagoon_drive_print WHERE uid=$p0 AND nonce=$p1 AND profile=$p2 AND attempt=$p3
                """, ticket.Owner.User.ToString("D"), ticket.Nonce.ToString("N"), ticket.Owner.Profile,
                ticket.Attempt.ToString("N"));

    internal void RefundDrivePrint(DrivePrintTicket ticket) => InContentTransaction(() =>
    {
        var uid = ticket.Owner.User.ToString("D");
        using var command = ContentCommand("""
            DELETE FROM lagoon_drive_print WHERE uid=$p0 AND nonce=$p1 AND profile=$p2 AND attempt=$p3
                AND delivered=0 RETURNING kind
            """, uid, ticket.Nonce.ToString("N"), ticket.Owner.Profile, ticket.Attempt.ToString("N"));
        var kind = command.ExecuteScalar() as string;
        if (kind != null)
            ExecuteContent("UPDATE plus_assets SET qty=qty+1 WHERE uid=$p0 AND sku=$p1 AND target='' AND until=0",
                uid, kind);
        return true;
    });

    internal object ManageDriveExhibit(DriveOwner owner, int tier, SiteRequest req, Func<bool> allowed)
    {
        var uid = owner.User.ToString("D");
        if (req.Action == "drive_exhibit")
        {
            if (!allowed())
                throw DriveError("forbidden");
            if (!req.Enabled)
                ExecuteContent("DELETE FROM lagoon_drive_exhibit WHERE uid=$p0 AND profile=$p1 AND post=$p2",
                    uid, owner.Profile, req.Id);
            else
            {
                if (tier < 4 || Number($"""
                    SELECT 1 FROM posts p JOIN accounts a ON p.account_id=a.id
                    LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
                    WHERE {VisibleTwinkerPost} AND p.id=$p1 AND a.owner_uid=$p2
                    AND EXISTS (SELECT 1 FROM tw_post_photos ph WHERE ph.post_id=p.id)
                    """, 0L, req.Id, uid) == 0)
                    throw DriveError("forbidden");
                if (Number("SELECT COUNT(*) FROM lagoon_drive_exhibit WHERE uid=$p0 AND profile=$p1", uid, owner.Profile) >= 24)
                    throw DriveError("drive_exhibit_full");
                ExecuteContent("INSERT OR IGNORE INTO lagoon_drive_exhibit VALUES($p0,$p1,$p2)", uid, owner.Profile, req.Id);
            }
            return new { ok = true };
        }

        // Every browse consults the live Twinker visibility rule. No private
        // image or unpublished description is copied into the exhibition.
        var candidates = ContentRows($"""
            SELECT p.id,a.login,substr(p.body,1,160),COALESCE(e.uid=$p1 AND e.profile=$p2,0),e.post IS NOT NULL
            FROM posts p JOIN accounts a ON a.id=p.account_id LEFT JOIN tw_profiles pr ON pr.account_id=a.id
            LEFT JOIN lagoon_drive_exhibit e ON e.post=p.id
            WHERE {VisibleTwinkerPost} AND (e.post IS NOT NULL OR $p3 AND a.owner_uid=$p1)
            AND EXISTS (SELECT 1 FROM tw_post_photos ph WHERE ph.post_id=p.id)
            ORDER BY p.id DESC LIMIT 32
            """, row => new { id = row.GetInt64(0), login = row.GetString(1), title = row.GetString(2),
                mine = row.GetBoolean(3), published = row.GetBoolean(4) }, 0L, uid, owner.Profile, req.Enabled);

        return new { ok = true, rows = candidates, publish = tier >= 4 };
    }
}
