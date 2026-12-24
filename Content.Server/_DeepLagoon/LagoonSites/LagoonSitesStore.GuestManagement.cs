using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int GuestAdminPageSize = 20;
    private static readonly UTF8Encoding GuestUtf8 = new(false, true);
    private int _guestGeneration;
    public int GuestGeneration => Volatile.Read(ref _guestGeneration);

    public object GuestManage(SiteRequest req, string moderator, bool control)
    {
        if (req.Site != 19 || string.IsNullOrWhiteSpace(moderator))
            throw SiteRequest.Invalid();

        return req.Action switch
        {
            "list" or "versions" or "reports" or "journal" => GuestAdminPage(req),
            "draft" when control => GuestDraft(req, moderator),
            "hide" => GuestVisibility(req, moderator),
            "resolve" => GuestResolve(req, moderator),
            "publish" or "unpublish" or "restore" or "rollback" when control => GuestVisibility(req, moderator),
            _ => throw new ArgumentException("forbidden"),
        };
    }

    private object GuestAdminPage(SiteRequest req)
    {
        if (req.Offset is < 0 or > 100_000 || req.Action == "versions" && req.Id <= 0)
            throw SiteRequest.Invalid();
        const string fields = """
            s.id,s.slug,COALESCE(v.title,''),COALESCE(v.description,''),COALESCE(v.tags,''),
            COALESCE(v.listed,0),COALESCE(v.version,0),s.live_version
            """;
        var limit = GuestAdminPageSize + 1;
        var rows = req.Action switch
        {
            "list" => ContentRows($"""
                SELECT {fields},CASE WHEN s.hidden=1 THEN 'hidden' WHEN s.live_version>0 THEN 'live'
                    WHEN EXISTS(SELECT 1 FROM guest_site_versions b WHERE b.site_id=s.id AND b.retired=0)
                        THEN 'draft' ELSE 'retired' END,COALESCE(v.created,0)
                FROM guest_sites s LEFT JOIN guest_site_versions v ON v.site_id=s.id
                    AND v.version=(SELECT max(last.version) FROM guest_site_versions last WHERE last.site_id=s.id)
                ORDER BY s.slug LIMIT $p0 OFFSET $p1
                """, GuestAdminRow, limit, req.Offset),
            "versions" => ContentRows($"""
                SELECT {fields},CASE WHEN v.version=s.live_version
                    THEN CASE WHEN s.hidden=1 THEN 'hidden' ELSE 'live' END
                    WHEN v.retired>0 THEN 'retired' ELSE 'draft' END,v.created
                FROM guest_sites s JOIN guest_site_versions v ON v.site_id=s.id
                WHERE s.id=$p0 ORDER BY v.version DESC LIMIT $p1 OFFSET $p2
                """, GuestAdminRow, req.Id, limit, req.Offset),
            "reports" => ContentRows("""
                SELECT r.id,s.slug,r.version,r.actor,r.reason,r.created,r.resolved,s.id,s.live_version,
                    CASE WHEN r.version<>s.live_version THEN 'retired' WHEN s.hidden=1 THEN 'hidden' ELSE 'live' END,
                    r.resolution
                FROM guest_site_reports r JOIN guest_sites s ON s.id=r.site_id
                ORDER BY (r.resolved>0),r.id DESC LIMIT $p0 OFFSET $p1
                """, row => new
                {
                    id = row.GetInt64(0), slug = row.GetString(1), version = row.GetInt64(2),
                    reporter = row.GetString(3), reason = row.GetString(4), created = row.GetInt64(5),
                    resolved = row.GetInt64(6), siteId = row.GetInt64(7), current = row.GetInt64(8),
                    status = row.GetString(9), resolution = row.GetString(10),
                }, limit, req.Offset),
            _ => ContentRows("""
                SELECT j.id,s.slug,j.version,j.actor,j.action,j.reason,j.created
                FROM guest_site_journal j JOIN guest_sites s ON s.id=j.site_id
                ORDER BY j.id DESC LIMIT $p0 OFFSET $p1
                """, row => new
                {
                    id = row.GetInt64(0), slug = row.GetString(1), version = row.GetInt64(2),
                    actor = row.GetString(3), action = row.GetString(4), reason = row.GetString(5),
                    created = row.GetInt64(6),
                }, limit, req.Offset),
        };
        return new
        {
            ok = true, rows = rows.Take(GuestAdminPageSize).ToArray(), more = rows.Count > GuestAdminPageSize,
            usedBytes = GuestUsedBytes(), quotaBytes = MediaLimit(GuestVersionsLimit),
        };
    }

    private static object GuestAdminRow(SqliteDataReader row) => new
    {
        id = row.GetInt64(0), slug = row.GetString(1), title = row.GetString(2),
        description = row.GetString(3), tags = row.GetString(4), listed = row.GetBoolean(5),
        version = row.GetInt64(6), current = row.GetInt64(7), status = row.GetString(8),
        created = row.GetInt64(9),
    };

    private long GuestUsedBytes() => Number("SELECT used FROM guest_site_quota WHERE id=1");

    private object GuestDraft(SiteRequest req, string moderator)
    {
        if (!IsGuestSlug(req.Address) || req.Id < 0 || req.Version < 0 ||
            req.Title is not { Length: > 0 and <= 80 } || string.IsNullOrWhiteSpace(req.Title) ||
            req.Title.Any(char.IsControl) || req.Bio is not { Length: <= 500 } ||
            req.Query is not { Length: <= 120 } || req.Query.Any(char.IsControl) ||
            req.Text is not { Length: > 0 and <= ((GuestDocumentLimit + 2) / 3 * 4) })
            throw SiteRequest.Invalid();

        byte[] html;
        try
        {
            html = Convert.FromBase64String(req.Text);
            if (html.Length is 0 or > GuestDocumentLimit || html.AsSpan().Contains((byte) 0))
                throw SiteRequest.Invalid();
            GuestUtf8.GetCharCount(html);
        }
        catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
        {
            throw SiteRequest.Invalid();
        }

        return InContentTransaction(() =>
        {
            var id = req.Id;
            if (id == 0)
            {
                if (req.Version != 0 || Number("SELECT id FROM guest_sites WHERE slug=$p0", req.Address) != 0)
                    throw new ArgumentException("conflict");
                id = Number("INSERT INTO guest_sites (slug) VALUES($p0) RETURNING id", req.Address);
            }

            var version = Number("""
                UPDATE guest_sites SET last_version=last_version+1
                WHERE id=$p0 AND slug=$p1 AND live_version=$p2 RETURNING last_version
                """, id, req.Address, req.Version);
            if (version == 0)
                throw new ArgumentException("conflict");
            if (GuestUsedBytes() + html.Length > MediaLimit(GuestVersionsLimit))
                throw new ArgumentException("guest_quota");
            ExecuteContent("""
                INSERT INTO guest_site_versions(site_id,version,title,description,tags,html,listed,created)
                VALUES ($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7)
                """, id, version, req.Title.Trim(), req.Bio.Trim(), req.Query.Trim(), html, req.Enabled, Now);
            GuestJournal(id, version, "draft", moderator);
            return new { ok = true, id, version };
        });
    }

    private object GuestVisibility(SiteRequest req, string moderator)
    {
        if (req.Id <= 0 || req.Version <= 0 || req.After < 0)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        var result = InContentTransaction(() =>
        {
            long current;
            bool hidden;
            using (var command = ContentCommand("SELECT live_version,hidden FROM guest_sites WHERE id=$p0", req.Id))
            using (var rows = command.ExecuteReader())
            {
                if (!rows.Read())
                    throw new ArgumentException("not_found");
                current = rows.GetInt64(0);
                hidden = rows.GetBoolean(1);
            }

            var expected = req.Action == "hide" ? req.Version : req.After;
            if (current != expected)
                throw new ArgumentException("conflict");
            var revision = Number("""
                SELECT CASE WHEN retired=0 THEN 1 ELSE 2 END
                FROM guest_site_versions WHERE site_id=$p0 AND version=$p1
                """, req.Id, req.Version);
            if (revision == 0)
                throw new ArgumentException("not_found");

            var (next, hide) = req.Action switch
            {
                "publish" when req.Version != current && revision == 1 => (req.Version, false),
                "rollback" when req.Version != current && revision == 2 => (req.Version, false),
                "hide" when req.Version == current && !hidden => (current, true),
                "restore" when req.Version == current && hidden => (current, false),
                "unpublish" when req.Version == current => (0L, false),
                _ => throw new ArgumentException("conflict"),
            };

            if (current != 0 && current != next)
                ExecuteContent("UPDATE guest_site_versions SET retired=$p2 WHERE site_id=$p0 AND version=$p1",
                    req.Id, current, Now);
            if (next != 0 && next != current)
                ExecuteContent("UPDATE guest_site_versions SET retired=0 WHERE site_id=$p0 AND version=$p1",
                    req.Id, next);
            ExecuteContent("UPDATE guest_sites SET live_version=$p1,hidden=$p2 WHERE id=$p0", req.Id, next, hide);
            GuestJournal(req.Id, req.Version, req.Action, moderator, reason);
            return new { ok = true, id = req.Id, version = req.Version };
        });
        Interlocked.Increment(ref _guestGeneration);
        return result;
    }

    private object GuestResolve(SiteRequest req, string moderator)
    {
        if (req.Id <= 0)
            throw SiteRequest.Invalid();
        var reason = req.Body();
        return InContentTransaction(() =>
        {
            long site;
            long version;
            using (var command = ContentCommand("""
                UPDATE guest_site_reports SET resolved=$p1,resolution=$p2 WHERE id=$p0 AND resolved=0
                RETURNING site_id,version
                """, req.Id, Now, reason))
            using (var rows = command.ExecuteReader())
            {
                if (!rows.Read())
                    throw new ArgumentException("conflict");
                site = rows.GetInt64(0);
                version = rows.GetInt64(1);
            }

            GuestJournal(site, version, "resolve", moderator, reason);
            return new { ok = true };
        });
    }
}
