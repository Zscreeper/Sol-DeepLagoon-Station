using System.Linq;
using System.Text;
using System.Text.Json;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.LagoonSites;

internal readonly record struct DriveOwner(Guid User, int Profile);
internal sealed record DriveEntry(long Id, long Parent, string Name, string Kind, int Size, int Duration,
    bool Artwork, bool Writable, bool Owned, string Link = "");
internal sealed record DriveData(DriveEntry Entry, byte[] Bytes, ArtworkCredit[] Credits);
internal sealed record DriveWidget(int Id, string Kind, long Source = 0, bool Rotate = false);
internal sealed record DriveDesktopSettings(int Widgets, int Startup, int Shutdown, long Frame,
    DriveWidget[] Layout, int Limit, long Version);

public sealed partial class LagoonSitesStore
{
    internal const int DrivePageSize = 32;
    internal const int DriveMaxEntries = 4096;
    private const int DriveMaxDepth = 16;
    private const int DriveServerEntries = 250_000;
    private static readonly UTF8Encoding DriveTextEncoding = new(false, true);
    private static readonly int[] PersonalDriveMiB = [8, 16, 64, 256, 1024];
    private static readonly int[] PersonalCloudNotes = [5, 10, 30, 100, 250];
    private static readonly int[] PersonalWidgets = [2, 3, 5, 8, 12];
    private static readonly string[] LegacyWidgets = ["clock", "rates", "headlines", "frame"];
    private volatile int _driveGeneration;
    internal int DriveGeneration => _driveGeneration;
    internal void InvalidateDriveAccess() => _driveGeneration++;

    private sealed record DriveRow(long Id, long Parent, DriveOwner Owner, string Name, string Kind,
        int Size, int Duration, bool Artwork, string Link);
    private sealed record DriveFolder(DriveRow Row, bool Writable, string OwnerName);

    internal void InitDrive()
    {
        InitDrivePrints();
        AccountExecute("""
            CREATE TABLE IF NOT EXISTS lagoon_drive_entry (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                parent INTEGER NOT NULL,
                uid TEXT NOT NULL, profile INTEGER NOT NULL, owner_name TEXT NOT NULL,
                name TEXT NOT NULL, kind TEXT NOT NULL, size INTEGER NOT NULL,
                duration INTEGER NOT NULL, artwork INTEGER NOT NULL,
                link TEXT UNIQUE
            );
            CREATE INDEX IF NOT EXISTS lagoon_drive_parent ON lagoon_drive_entry (parent, id DESC);
            CREATE INDEX IF NOT EXISTS lagoon_drive_owner ON lagoon_drive_entry (uid, profile, parent, id DESC);
            CREATE TABLE IF NOT EXISTS lagoon_drive_payload (
                id INTEGER PRIMARY KEY REFERENCES lagoon_drive_entry(id) ON DELETE CASCADE,
                data BLOB NOT NULL,
                credits TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS lagoon_drive_folder_acl (
                folder INTEGER NOT NULL REFERENCES lagoon_drive_entry(id) ON DELETE CASCADE,
                organization INTEGER NOT NULL, writable INTEGER NOT NULL,
                PRIMARY KEY (folder, organization)
            );
            CREATE INDEX IF NOT EXISTS lagoon_drive_acl_org ON lagoon_drive_folder_acl (organization, folder);
            CREATE TABLE IF NOT EXISTS lagoon_drive_desktop (
                uid TEXT NOT NULL, profile INTEGER NOT NULL, widgets INTEGER NOT NULL, startup INTEGER NOT NULL,
                shutdown INTEGER NOT NULL, frame INTEGER NOT NULL, PRIMARY KEY (uid, profile)
            );
            CREATE TABLE IF NOT EXISTS lagoon_drive_widget_layout (
                uid TEXT NOT NULL, profile INTEGER NOT NULL, layout TEXT NOT NULL, version INTEGER NOT NULL,
                PRIMARY KEY (uid, profile)
            );
            CREATE TABLE IF NOT EXISTS lagoon_drive_storage (
                id INTEGER PRIMARY KEY CHECK(id = 1), used INTEGER NOT NULL, entries INTEGER NOT NULL
            );
            INSERT OR IGNORE INTO lagoon_drive_storage
                SELECT 1, COALESCE(SUM(size), 0), COUNT(*) FROM lagoon_drive_entry;
            CREATE TRIGGER IF NOT EXISTS lagoon_drive_count_insert AFTER INSERT ON lagoon_drive_entry
                BEGIN UPDATE lagoon_drive_storage SET used = used + NEW.size, entries = entries + 1 WHERE id = 1; END;
            CREATE TRIGGER IF NOT EXISTS lagoon_drive_count_delete AFTER DELETE ON lagoon_drive_entry
                BEGIN UPDATE lagoon_drive_storage SET used = used - OLD.size, entries = entries - 1 WHERE id = 1; END;
            CREATE TRIGGER IF NOT EXISTS lagoon_drive_count_change AFTER UPDATE OF size ON lagoon_drive_entry
                BEGIN UPDATE lagoon_drive_storage SET used = used + NEW.size - OLD.size WHERE id = 1; END;
            """);
    }

    internal int DriveWidgetLimit(int tier) => PremiumLimit("desktop_widgets", tier, PersonalWidgets);
    internal int DriveNoteLimit(int tier) => PremiumLimit("drive_notes", tier, PersonalCloudNotes);

    internal DriveDesktopSettings DriveDesktop(DriveOwner owner, int tier)
    {
        using var command = AccountCommand("""
            SELECT d.widgets,d.startup,d.shutdown,d.frame,l.layout,l.version
            FROM lagoon_drive_desktop d LEFT JOIN lagoon_drive_widget_layout l ON l.uid=d.uid AND l.profile=d.profile
            WHERE d.uid=$uid AND d.profile=$profile
            """, ("$uid", owner.User.ToString("D")), ("$profile", owner.Profile));
        using var rows = command.ExecuteReader();
        var limit = DriveWidgetLimit(tier);
        if (!rows.Read())
            return new DriveDesktopSettings(0, 0, 0, 0, [], limit, 0);

        var legacy = rows.GetInt32(0);
        var frame = rows.GetInt64(3);
        var layout = rows.IsDBNull(4)
            ? LegacyWidgets.Select((kind, index) => new DriveWidget(index + 1, kind, kind == "frame" ? frame : 0))
                .Where(widget => (legacy & (1 << (widget.Id - 1))) != 0).ToArray()
            : JsonSerializer.Deserialize<DriveWidget[]>(rows.GetString(4)) ?? [];
        return new DriveDesktopSettings(legacy, rows.GetInt32(1), rows.GetInt32(2), frame,
            layout, limit, rows.IsDBNull(5) ? 0 : rows.GetInt64(5));
    }

    internal DriveDesktopSettings SetDriveDesktop(DriveOwner owner, int tier, SiteRequest req, Func<bool> permitted)
    {
        if (req.Slot is < 0 or > 3 || req.File is < 0 or > 3 || !permitted())
            throw DriveError("invalid_request");

        DriveWidget[] layout;
        try
        {
            layout = JsonSerializer.Deserialize<DriveWidget[]>(req.Text, new JsonSerializerOptions { MaxDepth = 3 })
                ?? throw DriveError("invalid_request");
        }
        catch (JsonException)
        {
            throw DriveError("invalid_request");
        }

        var previous = DriveDesktop(owner, tier);
        if (req.Version != previous.Version)
            throw DriveError("drive_stale");
        if (layout.Length > Math.Max(previous.Layout.Length, Math.Max(12, previous.Limit)) ||
            layout.Any(widget => widget == null || widget.Id is <= 0 or > 1_000_000 ||
                widget.Kind is not ("clock" or "rates" or "headlines" or "frame" or "twinker" or "calendar" or "notes" or "gallery" or "ship" or "weather") ||
                widget.Rotate && widget.Kind != "frame" ||
                widget.Source < 0 || widget.Source > 0 && widget.Kind != "frame") ||
            layout.Select(widget => widget.Id).Distinct().Count() != layout.Length)
            throw DriveError("invalid_request");
        if (layout.Length > previous.Limit &&
            layout.Any(widget => !previous.Layout.Any(old => old.Id == widget.Id)))
            throw DriveError("drive_widget_limit");
        foreach (var widget in layout)
            if (widget.Source > 0 && !previous.Layout.Any(old => old.Id == widget.Id && old.Source == widget.Source) &&
                OwnedDriveRow(owner, widget.Source).Kind is not ("photo" or "wallpaper"))
                throw DriveError("invalid_request");

        var version = previous.Version + 1;
        var legacy = LegacyWidgets.Select((kind, index) => layout.Any(widget => widget.Kind == kind) ? 1 << index : 0)
            .Aggregate(0, (mask, flag) => mask | flag);
        var frame = layout.FirstOrDefault(widget => widget.Kind == "frame")?.Source ?? 0;
        var uid = owner.User.ToString("D");
        InContentTransaction(() =>
        {
            ExecuteContent("""
                INSERT INTO lagoon_drive_desktop (uid, profile, widgets, startup, shutdown, frame)
                VALUES ($p0, $p1, $p2, $p3, $p4, $p5)
                ON CONFLICT(uid, profile) DO UPDATE SET widgets=excluded.widgets, startup=excluded.startup,
                    shutdown=excluded.shutdown, frame=excluded.frame
                """, uid, owner.Profile, legacy, req.Slot, req.File, frame);
            ExecuteContent("""
                INSERT INTO lagoon_drive_widget_layout (uid, profile, layout, version) VALUES ($p0, $p1, $p2, $p3)
                ON CONFLICT(uid, profile) DO UPDATE SET layout=excluded.layout,version=excluded.version
                """, uid, owner.Profile, JsonSerializer.Serialize(layout), version);
            if (!permitted())
                throw DriveError("forbidden");
            return true;
        });
        return new DriveDesktopSettings(legacy, req.Slot, req.File, frame, layout, previous.Limit, version);
    }

    internal object DriveWidgetNotes(DriveOwner owner)
    {
        using var command = AccountCommand("""
            SELECT id,name FROM lagoon_drive_entry WHERE uid=$uid AND profile=$profile AND kind='note'
            ORDER BY id DESC LIMIT 4
            """, ("$uid", owner.User.ToString("D")), ("$profile", owner.Profile));
        using var rows = command.ExecuteReader();
        var result = new List<object>();
        while (rows.Read())
            result.Add(new { id = rows.GetInt64(0), title = rows.GetString(1) });
        return result;
    }

    internal object DriveWidgetTwinker() => ContentRows($"""
        SELECT p.id,a.login,substr(p.body,1,120) FROM posts p
        JOIN accounts a ON a.id=p.account_id AND a.site=12
        LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
        WHERE {VisibleTwinkerPost} AND COALESCE(pr.private,0)=0
        ORDER BY p.id DESC LIMIT 4
        """, row => new { id = row.GetInt64(0), login = row.GetString(1), title = row.GetString(2) }, 0L);

    private int CountDriveNotes(DriveOwner owner) => (int) DriveScalar("""
        SELECT COUNT(*) FROM lagoon_drive_entry WHERE uid=$uid AND profile=$profile AND kind='note'
        """, ("$uid", owner.User.ToString("D")), ("$profile", owner.Profile));

    internal object DriveFrames(DriveOwner owner)
    {
        using var command = AccountCommand("""
            SELECT id,name FROM lagoon_drive_entry WHERE uid=$uid AND profile=$profile AND kind IN ('photo','wallpaper')
            ORDER BY id DESC LIMIT 128
            """, ("$uid", owner.User.ToString("D")), ("$profile", owner.Profile));
        using var rows = command.ExecuteReader();
        var result = new List<object>();
        while (rows.Read())
            result.Add(new { id = rows.GetInt64(0), name = rows.GetString(1) });
        return result;
    }

    internal object DriveNews()
    {
        using var command = AccountCommand($"""
            SELECT a.id, v.title
            FROM news_articles a JOIN news_versions v ON v.id=a.published_version
            WHERE {NewsPublic}
            ORDER BY a.published_order DESC LIMIT 3
            """);
        using var rows = command.ExecuteReader();
        var result = new List<object>();
        while (rows.Read())
            result.Add(new { id = rows.GetInt64(0), title = rows.GetString(1) });
        return result;
    }

    private static ArgumentException DriveError(string error) => new(error);

    private long DriveScalar(string sql, params (string Key, object Value)[] parameters)
    {
        using var command = AccountCommand(sql, parameters);
        return (long) (command.ExecuteScalar() ?? 0L);
    }

    private (long Used, int Count) DriveUsage(DriveOwner owner)
    {
        using var command = AccountCommand("""
            SELECT COALESCE(SUM(size), 0), COUNT(*) FROM lagoon_drive_entry WHERE uid=$uid AND profile=$profile
            """, ("$uid", owner.User.ToString("D")), ("$profile", owner.Profile));
        using var rows = command.ExecuteReader();
        rows.Read();
        return (rows.GetInt64(0), rows.GetInt32(1));
    }

    internal long DriveLimit(int tier)
        => Math.Max(0, PremiumLimit("drive_mib", tier, PersonalDriveMiB)) * 1_048_576L;

    private static DriveRow ReadDriveRow(Microsoft.Data.Sqlite.SqliteDataReader row) => new(
        row.GetInt64(0), row.GetInt64(1), new DriveOwner(Guid.Parse(row.GetString(2)), row.GetInt32(3)),
        row.GetString(4), row.GetString(5), row.GetInt32(6), row.GetInt32(7), row.GetBoolean(8),
        row.IsDBNull(9) ? "" : row.GetString(9));

    private const string DriveColumns = "id, parent, uid, profile, name, kind, size, duration, artwork, link";

    private DriveRow DriveRowById(long id)
    {
        using var command = AccountCommand($"SELECT {DriveColumns} FROM lagoon_drive_entry WHERE id=$id", ("$id", id));
        using var row = command.ExecuteReader();
        return row.Read() ? ReadDriveRow(row) : throw DriveError("not_found");
    }

    private DriveRow DriveRowByLink(string token)
    {
        if (!Guid.TryParseExact(token, "N", out var key))
            throw DriveError("not_found");
        using var command = AccountCommand($"SELECT {DriveColumns} FROM lagoon_drive_entry WHERE link=$token", ("$token", key.ToString("N")));
        using var row = command.ExecuteReader();
        return row.Read() ? ReadDriveRow(row) : throw DriveError("not_found");
    }

    private (long Id, bool Writable)[] DriveShares(long folder)
    {
        using var command = AccountCommand("""
            SELECT organization, writable FROM lagoon_drive_folder_acl WHERE folder=$folder ORDER BY organization
            """, ("$folder", folder));
        using var rows = command.ExecuteReader();
        var result = new List<(long, bool)>();
        while (rows.Read())
            result.Add((rows.GetInt64(0), rows.GetBoolean(1)));
        return result.ToArray();
    }

    private bool DriveCanUseOrganization(long organization, DriveOwner viewer, bool edit)
        => OrgLevel(organization) >= 4 && IsOrgMember(organization, viewer.User.ToString("D"), editor: edit);

    private bool DriveCanAccess(DriveRow row, DriveOwner viewer, bool write = false)
    {
        if (row.Owner == viewer)
            return true;
        for (var depth = 0; depth < DriveMaxDepth; depth++)
        {
            if (row.Kind == "folder" && DriveShares(row.Id).Any(
                    grant => (!write || grant.Writable) && DriveCanUseOrganization(grant.Id, viewer, write)))
                return true;
            if (row.Parent == 0)
                return false;
            row = DriveRowById(row.Parent);
        }
        return false;
    }

    private static DriveEntry DriveSummary(DriveRow row, DriveOwner owner, bool writable) =>
        new(row.Id, row.Parent, row.Name, row.Kind, row.Size, row.Duration, row.Artwork,
            writable, row.Owner == owner, row.Owner == owner ? row.Link : "");

    internal object ListDrive(DriveOwner owner, int tier, long parent, long before)
    {
        var owned = parent == 0;
        var writable = owned;
        var destination = owner;
        string folder = "";
        long up = 0;
        if (!owned)
        {
            var row = DriveRowById(parent);
            if (row.Kind != "folder" || !DriveCanAccess(row, owner))
                throw DriveError("not_found");
            writable = DriveCanAccess(row, owner, write: true);
            destination = row.Owner;
            folder = row.Name;
            if (row.Parent != 0 && DriveCanAccess(DriveRowById(row.Parent), owner))
                up = row.Parent;
        }

        var (used, _) = DriveUsage(owner);
        var notes = CountDriveNotes(owner);
        var noteLimit = DriveNoteLimit(tier);
        var canAddNote = destination == owner ? notes < noteLimit :
            CountDriveNotes(destination) < DriveNoteLimit(UserTier(destination.User.ToString("D")));
        using var command = AccountCommand($"""
            SELECT {DriveColumns}
            FROM lagoon_drive_entry
            WHERE parent=$parent AND id<$before AND ($parent!=0 OR uid=$uid AND profile=$profile)
            ORDER BY id DESC LIMIT {DrivePageSize + 1}
            """, ("$parent", parent), ("$before", before > 0 ? before : long.MaxValue),
            ("$uid", owner.User.ToString("D")), ("$profile", owner.Profile));
        using var rows = command.ExecuteReader();
        var entries = new List<DriveEntry>();
        while (rows.Read())
            entries.Add(DriveSummary(ReadDriveRow(rows), owner, writable));

        var next = entries.Count > DrivePageSize ? entries[DrivePageSize - 1].Id : 0;
        if (next != 0)
            entries.RemoveAt(DrivePageSize);
        return new { ok = true, used, limit = DriveLimit(tier), projects = tier >= 3, folder, parent, up, writable, next, entries,
            notes, note_limit = noteLimit, can_add_note = canAddNote };
    }

    internal object DriveShared(DriveOwner owner, long before)
    {
        var rowsById = new SortedDictionary<long, DriveFolder>();
        foreach (var (organization, _) in MyOrganizations(owner.User.ToString("D")))
        {
            if (!DriveCanUseOrganization(organization, owner, edit: false))
                continue;
            var canEdit = DriveCanUseOrganization(organization, owner, edit: true);
            using var command = AccountCommand($"""
                SELECT e.id, e.parent, e.uid, e.profile, e.name, e.kind, e.size, e.duration, e.artwork, e.link,
                    a.writable, e.owner_name
                FROM lagoon_drive_folder_acl a JOIN lagoon_drive_entry e ON e.id=a.folder
                WHERE a.organization=$org AND e.id<$before
                ORDER BY e.id DESC LIMIT {DrivePageSize + 1}
                """, ("$org", organization), ("$before", before > 0 ? before : long.MaxValue));
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                var row = ReadDriveRow(rows);
                var writable = row.Owner == owner || rows.GetBoolean(10) && canEdit ||
                    rowsById.GetValueOrDefault(row.Id)?.Writable == true;
                rowsById[row.Id] = new DriveFolder(row, writable, rows.GetString(11));
            }
        }
        var entries = rowsById.Reverse().Take(DrivePageSize + 1).Select(pair =>
            new { folder = DriveSummary(pair.Value.Row, owner, pair.Value.Writable), name = pair.Value.OwnerName }).ToArray();
        var next = entries.Length > DrivePageSize ? entries[DrivePageSize - 1].folder.Id : 0;
        return new { ok = true, next, entries = entries.Take(DrivePageSize) };
    }

    private DriveRow OwnedDriveRow(DriveOwner owner, long id)
    {
        var row = DriveRowById(id);
        return row.Owner == owner ? row : throw DriveError("forbidden");
    }

    private DriveOwner DriveDestination(DriveOwner actor, long parent, long excluded = 0, int subtree = 0)
    {
        if (parent == 0)
            return actor;
        var destination = DriveRowById(parent);
        if (destination.Kind != "folder" || !DriveCanAccess(destination, actor, write: true))
            throw DriveError("forbidden");

        var row = destination;
        for (var depth = 1; depth + subtree < DriveMaxDepth; depth++)
        {
            if (row.Id == excluded)
                throw DriveError("invalid_request");
            if (row.Parent == 0)
                return destination.Owner;
            row = DriveRowById(row.Parent);
        }
        throw DriveError("drive_depth");
    }

    private static string DriveName(string name) =>
        LagoonNoteLimits.IsValidTitle(name) ? name.Trim() : throw DriveError("drive_name");

    private static byte[] EncodeDriveText(string body)
    {
        if (!LagoonNoteLimits.IsValidBody(body))
            throw DriveError("invalid_request");
        return DriveTextEncoding.GetBytes(body);
    }

    internal static string DecodeDriveText(byte[] body) => DriveTextEncoding.GetString(body);

    internal long WriteDrive(DriveOwner actor, string actorName, int tier, long parent, long id, string name, string kind,
        byte[] bytes, int duration, bool artwork, ArtworkCredit[] credits, Func<bool> permitted)
    {
        if (!permitted())
            throw DriveError("forbidden");
        name = DriveName(name);
        if (kind is not ("folder" or "document" or "note" or "template" or "photo" or "video" or "wallpaper" or "project") ||
            kind == "folder" && bytes.Length != 0 || bytes.Length > DigitalCameraLimits.MaxVideoBytes ||
            kind == "project" && tier < 3)
            throw DriveError("forbidden");
        if (DriveArtworkHidden(credits))
            throw DriveError("not_found");

        // A shared folder grows against its owner's quota. New members may add
        // entries to it only while they are editors. Existing files belong to
        // the folder's owner and can be changed by that character.
        var existing = id > 0 ? OwnedDriveRow(actor, id) : null;
        if (existing != null && (kind is not ("document" or "note" or "template" or "project") || kind != existing.Kind))
            throw DriveError("forbidden");
        if (existing == null && DriveScalar("SELECT entries FROM lagoon_drive_storage WHERE id=1") >= DriveServerEntries)
            throw DriveError("drive_full");
        var owner = existing?.Owner ?? DriveDestination(actor, parent);
        var (used, count) = DriveUsage(owner);
        var ownerTier = owner == actor ? tier : UserTier(owner.User.ToString("D"));
        if (existing == null && kind == "note" && CountDriveNotes(owner) >= DriveNoteLimit(ownerTier))
            throw DriveError("drive_note_limit");

        var capacity = DriveLimit(ownerTier);
        var delta = bytes.Length - (existing?.Size ?? 0);
        // A retained cloud note can still be edited when a lower plan leaves
        // its owner over quota. Text remains bounded by LagoonNoteLimits.
        var retainedNote = existing?.Kind == "note" && used > capacity;
        if (id == 0 && count >= DriveMaxEntries ||
            (existing == null || delta > 0) && used + delta > capacity && !retainedNote)
            throw DriveError("drive_quota");
        if (delta > 0 && DriveScalar("SELECT used FROM lagoon_drive_storage WHERE id=1") + delta > DriveCapacity)
            throw DriveError("drive_full");

        if (owner != actor)
        {
            using var ownerName = AccountCommand("SELECT owner_name FROM lagoon_drive_entry WHERE id=$parent", ("$parent", parent));
            actorName = (string) ownerName.ExecuteScalar()!;
        }

        using var transaction = _db.BeginTransaction();
        if (id == 0)
        {
            using var insert = AccountCommand("""
                INSERT INTO lagoon_drive_entry (parent, uid, profile, owner_name, name, kind, size, duration, artwork)
                VALUES ($parent, $uid, $profile, $owner, $name, $kind, $size, $duration, $artwork)
                RETURNING id
                """, ("$parent", parent), ("$uid", owner.User.ToString("D")), ("$profile", owner.Profile),
                ("$owner", actorName), ("$name", name), ("$kind", kind), ("$size", bytes.Length),
                ("$duration", duration), ("$artwork", artwork));
            insert.Transaction = transaction;
            id = (long) insert.ExecuteScalar()!;
        }
        else
        {
            using var update = AccountCommand("""
                UPDATE lagoon_drive_entry SET size=$size, name=$name WHERE id=$id
                """, ("$size", bytes.Length), ("$name", name), ("$id", id));
            update.Transaction = transaction;
            update.ExecuteNonQuery();
        }

        if (kind != "folder")
        {
            using var payload = AccountCommand("""
                INSERT INTO lagoon_drive_payload (id, data, credits) VALUES ($id, $data, $credits)
                ON CONFLICT(id) DO UPDATE SET data=excluded.data, credits=excluded.credits
                """, ("$id", id), ("$data", bytes), ("$credits", JsonSerializer.Serialize(credits)));
            payload.Transaction = transaction;
            payload.ExecuteNonQuery();
        }

        if (!permitted() || DriveArtworkHidden(credits))
            throw DriveError("forbidden");
        transaction.Commit();
        if (existing != null)
            _driveGeneration++;
        return id;
    }

    internal object StoreDriveText(DriveOwner owner, string actorName, int tier, SiteRequest req, Func<bool> permitted)
    {
        if (req.Kind is not ("document" or "note" or "template"))
            throw DriveError("invalid_request");
        var id = WriteDrive(owner, actorName, tier, req.Before, req.Id, req.Title, req.Kind,
            EncodeDriveText(req.Text), 0, false, [], permitted);
        return new { ok = true, id };
    }

    private bool DriveArtworkHidden(ArtworkCredit[] credits) =>
        credits.Any(credit => Artwork.Hidden(credit.Work, credit.Hash));

    private (ArtworkCredit[] Credits, byte[]? Bytes) DrivePayload(long id, bool data)
    {
        using var command = AccountCommand($"SELECT credits{(data ? ", data" : "")} FROM lagoon_drive_payload WHERE id=$id", ("$id", id));
        using var row = command.ExecuteReader();
        if (!row.Read())
            throw DriveError("not_found");
        var credits = JsonSerializer.Deserialize<ArtworkCredit[]>(row.GetString(0)) ?? [];
        return (credits, data ? (byte[]) row.GetValue(1) : null);
    }

    internal DriveData ReadDrive(DriveOwner owner, long id, string link = "")
    {
        var row = link == "" ? DriveRowById(id) : DriveRowByLink(link);
        if (row.Kind == "folder" || link == "" && !DriveCanAccess(row, owner))
            throw DriveError("not_found");
        var (credits, data) = DrivePayload(row.Id, true);
        if (DriveArtworkHidden(credits))
            throw DriveError("media_unavailable");
        return new DriveData(DriveSummary(row, owner, row.Owner == owner), data!, credits);
    }

    internal object LookupDriveLink(DriveOwner owner, string token)
    {
        var row = DriveRowByLink(token);
        if (DriveArtworkHidden(DrivePayload(row.Id, false).Credits))
            throw DriveError("media_unavailable");
        return new { ok = true, entry = DriveSummary(row, owner, false) };
    }

    internal object MutateDrive(DriveOwner owner, int tier, SiteRequest req, Func<bool> permitted)
    {
        var row = OwnedDriveRow(owner, req.Id);
        if (!permitted())
            throw DriveError("forbidden");
        switch (req.Action)
        {
            case "drive_delete":
                if (row.Kind == "folder" && DriveScalar("SELECT COUNT(*) FROM lagoon_drive_entry WHERE parent=$id", ("$id", row.Id)) > 0)
                    throw DriveError("drive_not_empty");
                AccountExecute("DELETE FROM lagoon_drive_entry WHERE id=$id", ("$id", row.Id));
                break;
            case "drive_rename":
                AccountExecute("UPDATE lagoon_drive_entry SET name=$name WHERE id=$id", ("$name", DriveName(req.Title)), ("$id", row.Id));
                break;
            case "drive_move":
                var subtree = row.Kind == "folder" ? (int) DriveScalar("""
                    WITH RECURSIVE tree(id, depth) AS (
                        SELECT $id, 0
                        UNION ALL
                        SELECT e.id, t.depth+1 FROM lagoon_drive_entry e JOIN tree t ON e.parent=t.id
                    )
                    SELECT MAX(depth) FROM tree
                    """, ("$id", row.Id)) : 0;
                if (DriveDestination(owner, req.Before, row.Id, subtree) != owner)
                    throw DriveError("forbidden");
                AccountExecute("UPDATE lagoon_drive_entry SET parent=$parent WHERE id=$id", ("$parent", req.Before), ("$id", row.Id));
                break;
            case "drive_link":
                if (row.Kind == "folder")
                    throw DriveError("forbidden");
                if (req.Enabled)
                {
                    if (DriveArtworkHidden(DrivePayload(row.Id, false).Credits))
                        throw DriveError("media_unavailable");
                    var link = row.Link == "" ? Guid.NewGuid().ToString("N") : row.Link;
                    AccountExecute("UPDATE lagoon_drive_entry SET link=$link WHERE id=$id", ("$link", link), ("$id", row.Id));
                    return new { ok = true, link };
                }
                AccountExecute("UPDATE lagoon_drive_entry SET link=NULL WHERE id=$id", ("$id", row.Id));
                break;
            case "drive_share":
                if (row.Kind != "folder" || req.After <= 0)
                    throw DriveError("forbidden");
                if (req.Kind == "remove")
                    AccountExecute("DELETE FROM lagoon_drive_folder_acl WHERE folder=$id AND organization=$org",
                        ("$id", row.Id), ("$org", req.After));
                else
                {
                    if (req.Kind is not ("view" or "edit") || !DriveCanUseOrganization(req.After, owner, edit: true))
                        throw DriveError("forbidden");
                    AccountExecute("""
                        INSERT INTO lagoon_drive_folder_acl (folder, organization, writable) VALUES ($id, $org, $write)
                        ON CONFLICT(folder, organization) DO UPDATE SET writable=excluded.writable
                        """, ("$id", row.Id), ("$org", req.After), ("$write", req.Kind == "edit"));
                }
                break;
            case "drive_shares":
                if (row.Kind != "folder")
                    throw DriveError("invalid_request");
                var existing = DriveShares(row.Id).ToDictionary(grant => grant.Id, grant => grant.Writable ? "edit" : "view");
                var organizations = MyOrganizations(owner.User.ToString("D")).Where(org =>
                    DriveCanUseOrganization(org.Id, owner, edit: true)).ToDictionary(org => org.Id, org => org.Name);
                return new { ok = true, rows = organizations.Keys.Union(existing.Keys).Select(id =>
                    new { id, name = organizations.GetValueOrDefault(id), mode = existing.GetValueOrDefault(id, "remove") }) };
            default:
                throw DriveError("invalid_request");
        }

        _driveGeneration++;
        return new { ok = true };
    }
}
