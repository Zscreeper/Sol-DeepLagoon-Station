namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object ChangeNewsPreference(SiteRequest req, string uid)
    {
        if (uid.Length == 0)
            throw new ArgumentException("forbidden");

        var bookmark = req.Action == "bookmark";
        var table = bookmark ? "news_bookmarks" : "news_followed_categories";
        var column = bookmark ? "article_id" : "category_id";
        if (!req.Enabled)
        {
            ExecuteContent($"DELETE FROM {table} WHERE uid=$p0 AND {column}=$p1", uid, req.Id);
            return new { ok = true, enabled = false };
        }

        var source = bookmark ? $"news_articles a WHERE a.id=$p1 AND {NewsPublic}" : "news_categories a WHERE a.id=$p1";
        if (Number($"SELECT 1 FROM {source}", uid, req.Id) == 0)
            throw new ArgumentException("not_found");
        if (Number($"SELECT 1 FROM {table} WHERE uid=$p0 AND {column}=$p1", uid, req.Id) == 0)
        {
            if (Number($"SELECT COUNT(*) FROM {table} WHERE uid=$p0", uid) >= (bookmark ? 200 : 50))
                throw new ArgumentException("limit");
            ExecuteContent($"INSERT INTO {table}(uid,{column}) VALUES($p0,$p1)", uid, req.Id);
        }
        return new { ok = true, enabled = true };
    }

    private object SearchLagoon(string query)
    {
        query = query.Trim();
        if (query.Length is 0 or > 120 || System.Linq.Enumerable.Any(query, char.IsControl))
            return new { ok = true, rows = Array.Empty<object>() };

        var rows = ContentRows($"""
            SELECT a.id,v.title,substr(v.lead,1,160) FROM news_articles a
            JOIN news_versions v ON v.id=a.published_version
            WHERE {NewsPublic} AND (lagoon_contains(v.title,$p0) OR lagoon_contains(v.lead,$p0) OR lagoon_contains(v.body,$p0))
            ORDER BY a.published_order DESC LIMIT 6
            """, r => new { kind = "news", id = r.GetInt64(0), title = r.GetString(1), lead = r.GetString(2) }, query);
        rows.AddRange(ContentRows("""
            SELECT a.id,COALESCE(NULLIF(v.display,''),a.login),a.login FROM accounts a
            LEFT JOIN tw_profiles pr ON pr.account_id=a.id
            LEFT JOIN tw_versions v ON v.id=pr.version_id AND v.account_id=a.id AND v.hidden=0
            WHERE a.site=12 AND COALESCE(pr.private,0)=0
                AND (lagoon_contains(a.login,$p0) OR lagoon_contains(COALESCE(v.display,''),$p0))
            ORDER BY a.id DESC LIMIT 5
            """, r => new { kind = "profile", id = r.GetInt64(0), title = r.GetString(1), lead = "@" + r.GetString(2) },
            query.TrimStart('@') is { Length: > 0 } name ? name : query));
        rows.AddRange(ContentRows($"""
            SELECT p.id,a.login,substr(p.body,1,160) FROM posts p JOIN accounts a ON a.id=p.account_id
            LEFT JOIN tw_profiles pr ON pr.account_id=p.account_id
            WHERE {VisibleTwinkerPost} AND COALESCE(pr.private,0)=0 AND lagoon_contains(p.body,$p1)
            ORDER BY p.id DESC LIMIT 5
            """, r => new { kind = "post", id = r.GetInt64(0), title = "@" + r.GetString(1), lead = r.GetString(2) }, 0, query));
        rows.AddRange(ContentRows("""
            SELECT v.id,v.title,substr(v.description,1,160) FROM tube_videos v JOIN tube_channels c ON c.id=v.channel_id
            WHERE v.live=0 AND v.asset IS NOT NULL AND v.rotated=0 AND v.hidden=0 AND v.deleted=0 AND c.hidden=0
                AND (lagoon_tube_match(v.title,$p0) OR lagoon_tube_match(v.description,$p0))
            ORDER BY v.id DESC LIMIT 5
            """, r => new { kind = "video", id = r.GetInt64(0), title = r.GetString(1), lead = r.GetString(2) }, query));
        return new { ok = true, rows };
    }
}
