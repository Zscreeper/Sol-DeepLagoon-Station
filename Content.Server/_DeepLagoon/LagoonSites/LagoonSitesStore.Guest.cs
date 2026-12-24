using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    public sealed record GuestDocument(long Id, long Version, string Title, byte[] Bytes, string Save, long SaveVersion);

    public const int GuestDocumentLimit = 2 * 1024 * 1024;
    public const int GuestSaveLimit = 8192;
    private const long GuestVersionsLimit = 256L * 1024 * 1024;
    private const int GuestPageSize = 25;

    private void InitializeGuestSites() => ExecuteContent("""
        CREATE TABLE IF NOT EXISTS guest_sites (
            id INTEGER PRIMARY KEY AUTOINCREMENT, slug TEXT NOT NULL UNIQUE,
            last_version INTEGER NOT NULL DEFAULT 0, live_version INTEGER NOT NULL DEFAULT 0,
            hidden INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS guest_site_versions (
            site_id INTEGER NOT NULL REFERENCES guest_sites(id), version INTEGER NOT NULL,
            title TEXT NOT NULL, description TEXT NOT NULL, tags TEXT NOT NULL,
            listed INTEGER NOT NULL, created INTEGER NOT NULL, retired INTEGER NOT NULL DEFAULT 0,
            html BLOB NOT NULL,
            PRIMARY KEY(site_id, version)
        ) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS guest_versions_expiry ON guest_site_versions(retired) WHERE retired>0;
        CREATE INDEX IF NOT EXISTS guest_draft_revisions ON guest_site_versions(site_id,version) WHERE retired=0;
        CREATE TABLE IF NOT EXISTS guest_site_quota (
            id INTEGER PRIMARY KEY CHECK(id=1), used INTEGER NOT NULL CHECK(used>=0)
        );
        INSERT INTO guest_site_quota(id,used)
        SELECT 1,(SELECT COALESCE(sum(length(html)),0) FROM guest_site_versions)
        WHERE NOT EXISTS (SELECT 1 FROM guest_site_quota WHERE id=1);
        CREATE TRIGGER IF NOT EXISTS guest_quota_insert AFTER INSERT ON guest_site_versions
        BEGIN
            UPDATE guest_site_quota SET used=used+length(NEW.html) WHERE id=1;
        END;
        CREATE TRIGGER IF NOT EXISTS guest_quota_delete AFTER DELETE ON guest_site_versions
        BEGIN
            UPDATE guest_site_quota SET used=used-length(OLD.html) WHERE id=1;
        END;
        CREATE TABLE IF NOT EXISTS guest_site_saves (
            site_id INTEGER NOT NULL REFERENCES guest_sites(id), uid TEXT NOT NULL, profile INTEGER NOT NULL,
            version INTEGER NOT NULL, data TEXT NOT NULL,
            PRIMARY KEY(site_id, uid, profile)
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS guest_site_reports (
            id INTEGER PRIMARY KEY AUTOINCREMENT, site_id INTEGER NOT NULL REFERENCES guest_sites(id),
            version INTEGER NOT NULL, uid TEXT NOT NULL, actor TEXT NOT NULL, reason TEXT NOT NULL,
            created INTEGER NOT NULL, resolved INTEGER NOT NULL DEFAULT 0, resolution TEXT NOT NULL DEFAULT '',
            UNIQUE(site_id, version, uid)
        );
        CREATE INDEX IF NOT EXISTS guest_reports_expiry ON guest_site_reports(resolved) WHERE resolved>0;
        CREATE INDEX IF NOT EXISTS guest_reports_revision ON guest_site_reports(site_id,version);
        CREATE TABLE IF NOT EXISTS guest_site_journal (
            id INTEGER PRIMARY KEY AUTOINCREMENT, site_id INTEGER NOT NULL REFERENCES guest_sites(id),
            version INTEGER NOT NULL, action TEXT NOT NULL, actor TEXT NOT NULL,
            reason TEXT NOT NULL, created INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS guest_journal_expiry ON guest_site_journal(created);
        """);

    private void PruneGuestSites(long cutoff) => ExecuteContent("""
        DELETE FROM guest_site_reports WHERE resolved>0 AND resolved<=$p0;
        DELETE FROM guest_site_journal WHERE created<=$p0;
        DELETE FROM guest_site_versions WHERE (
            retired>0 AND retired<=$p0 OR retired=0 AND created<=$p0 AND version < (
                SELECT max(d.version) FROM guest_site_versions d JOIN guest_sites s ON s.id=d.site_id
                WHERE d.site_id=guest_site_versions.site_id AND d.retired=0 AND d.version<>s.live_version
            )) AND NOT EXISTS (
            SELECT 1 FROM guest_sites s WHERE s.id=guest_site_versions.site_id AND s.live_version=guest_site_versions.version
        ) AND NOT EXISTS (
            SELECT 1 FROM guest_site_reports r WHERE r.site_id=guest_site_versions.site_id
              AND r.version=guest_site_versions.version
        );
        """, cutoff);

    internal static bool IsGuestSlug(string? slug) =>
        slug is { Length: > 0 and <= 32 } && slug[0] != '-' && slug[^1] != '-' &&
        slug.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static string GuestUid(SiteActor actor)
    {
        if (!Guid.TryParseExact(actor.Uid, "D", out var uid) || uid == Guid.Empty)
            throw new ArgumentException("invalid_actor");
        return uid.ToString();
    }

    public object GuestSearch(string query, int offset)
    {
        if (query is not { Length: <= 120 } || offset is < 0 or > 100_000)
            throw SiteRequest.Invalid();
        var rows = ContentRows("""
            SELECT s.id,s.slug,v.title,v.description,v.tags,v.version
            FROM guest_sites s JOIN guest_site_versions v ON v.site_id=s.id AND v.version=s.live_version
            WHERE s.hidden=0 AND v.listed=1 AND ($p0='' OR lagoon_contains(s.slug,$p0)
                OR lagoon_contains(v.title,$p0) OR lagoon_contains(v.description,$p0) OR lagoon_contains(v.tags,$p0))
            ORDER BY s.slug LIMIT $p1 OFFSET $p2
            """, GuestSearchRow, query.Trim(), GuestPageSize + 1, offset);
        return new { ok = true, rows = rows.Take(GuestPageSize).ToArray(), more = rows.Count > GuestPageSize };
    }

    public long GuestCurrent(string slug)
    {
        if (!IsGuestSlug(slug))
            throw SiteRequest.Invalid();
        return Number("SELECT live_version FROM guest_sites WHERE slug=$p0 AND hidden=0", slug);
    }

    private static object GuestSearchRow(SqliteDataReader row) => new
    {
        id = row.GetInt64(0),
        slug = row.GetString(1),
        title = row.GetString(2),
        description = row.GetString(3),
        tags = row.GetString(4),
        version = row.GetInt64(5),
    };

    public GuestDocument GuestOpen(string slug, long version, SiteActor? actor, int profile, bool admin,
        string previewActor = "")
    {
        if (!IsGuestSlug(slug) || version < 0 || !admin && version != 0 ||
            profile < 0 || admin && (actor != null || profile != 0) || !admin && actor == null)
            throw SiteRequest.Invalid();
        var uid = actor == null ? "" : GuestUid(actor);
        GuestDocument document;
        using (var command = ContentCommand("""
            SELECT s.id,v.version,v.title,v.html,COALESCE(p.data,'{}'),COALESCE(p.version,0)
            FROM guest_sites s JOIN guest_site_versions v ON v.site_id=s.id
                AND v.version=CASE WHEN $p1=0 THEN s.live_version ELSE $p1 END
            LEFT JOIN guest_site_saves p ON p.site_id=s.id AND p.uid=$p2 AND p.profile=$p3
            WHERE s.slug=$p0 AND ($p4 OR s.hidden=0)
            """, slug, version, uid, profile, admin))
        using (var rows = command.ExecuteReader())
        {
            if (!rows.Read())
                throw new ArgumentException("not_found");
            document = new GuestDocument(rows.GetInt64(0), rows.GetInt64(1), rows.GetString(2),
                rows.GetFieldValue<byte[]>(3), rows.GetString(4), rows.GetInt64(5));
        }

        document = DecorateOrganizationPage(document);
        GuestJournal(document.Id, document.Version, admin ? "preview" : "open", admin ? previewActor : uid);
        return document;
    }

    public object GuestSave(long id, long version, SiteActor actor, int profile, long expected, string save)
    {
        if (id <= 0 || version <= 0 || profile <= 0 || expected is < 0 or long.MaxValue ||
            save is not { Length: > 0 and <= GuestSaveLimit } ||
            Encoding.UTF8.GetByteCount(save) > GuestSaveLimit)
            throw SiteRequest.Invalid();
        ValidateGuestSave(save);
        var uid = GuestUid(actor);
        return InContentTransaction(() =>
        {
            DemandLiveGuestSite(id, version);
            var changed = expected == 0
                ? ExecuteContent("""
                    INSERT INTO guest_site_saves(site_id,uid,profile,version,data) VALUES($p0,$p1,$p2,1,$p3)
                    ON CONFLICT(site_id,uid,profile) DO NOTHING
                    """, id, uid, profile, save)
                : ExecuteContent("""
                    UPDATE guest_site_saves SET version=version+1,data=$p4
                    WHERE site_id=$p0 AND uid=$p1 AND profile=$p2 AND version=$p3
                    """, id, uid, profile, expected, save);
            if (changed != 1)
                throw new ArgumentException("conflict");
            return new { ok = true, saveVersion = expected + 1 };
        });
    }

    private static void ValidateGuestSave(string save)
    {
        try
        {
            using var json = JsonDocument.Parse(save, new JsonDocumentOptions { MaxDepth = 2 });
            if (json.RootElement.ValueKind != JsonValueKind.Object)
                throw SiteRequest.Invalid();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (!keys.Add(property.Name) || property.Value.ValueKind != JsonValueKind.String)
                    throw SiteRequest.Invalid();
                // Force surrogate validation before accepting an escaped JSON string.
                _ = property.Value.GetString();
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw SiteRequest.Invalid();
        }
    }

    public object GuestReport(long id, long version, SiteActor actor, string reason)
    {
        if (id <= 0 || version <= 0)
            throw SiteRequest.Invalid();
        var body = new SiteRequest("report", Text: reason).Body();
        var uid = GuestUid(actor);
        return InContentTransaction(() =>
        {
            DemandLiveGuestSite(id, version);
            var inserted = ExecuteContent("""
                INSERT INTO guest_site_reports(site_id,version,uid,actor,reason,created)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5) ON CONFLICT(site_id,version,uid) DO NOTHING
                """, id, version, uid, LimitActorText(actor.Name), body, Now);
            if (inserted > 0)
                GuestJournal(id, version, "report", uid);
            return new { ok = true };
        });
    }

    private void DemandLiveGuestSite(long id, long version)
    {
        if (Number("SELECT live_version FROM guest_sites WHERE id=$p0 AND hidden=0", id) != version)
            throw new ArgumentException("conflict");
    }

    private void GuestJournal(long id, long version, string action, string actor, string reason = "") =>
        ExecuteContent("""
            INSERT INTO guest_site_journal(site_id,version,action,actor,reason,created) VALUES($p0,$p1,$p2,$p3,$p4,$p5)
            """, id, version, action, actor, reason, Now);
}
