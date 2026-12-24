namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    public object FindAccounts(int site, string query, long before)
    {
        query = NormalizeAccountQuery(site, query, before);
        var siteFilter = site == 0 ? string.Empty : "AND a.site = $site";
        using var command = AccountCommand($$"""
            SELECT a.id, a.site, a.login, a.owner_uid, a.owner_name, a.created FROM accounts a
            WHERE a.owner_uid <> 'system:caelestinus-news' AND a.id < $before {{siteFilter}} AND ($query = '' OR lagoon_contains(a.login, $query) OR
                lagoon_contains(a.owner_name, $query) OR lagoon_contains(a.owner_uid, $query) OR
                lagoon_contains(a.owner_character, $query))
            ORDER BY a.id DESC LIMIT $limit
            """, ("$before", before == 0 ? long.MaxValue : before), ("$query", query), ("$limit", AccountPageSize));
        if (site != 0)
            command.Parameters.AddWithValue("$site", site);

        using var reader = command.ExecuteReader();
        var rows = new List<object>(AccountPageSize);
        while (reader.Read())
            rows.Add(new
            {
                id = reader.GetInt64(0),
                site = reader.GetInt32(1),
                login = reader.GetString(2),
                owner_uid = reader.GetString(3),
                owner_name = reader.GetString(4),
                created = reader.GetInt64(5),
            });

        return new { ok = true, rows };
    }

    public object Journal(int site, string query, long before)
    {
        query = NormalizeAccountQuery(site, query, before);
        var siteFilter = site == 0 ? string.Empty : "AND a.site = $site";
        using var command = AccountCommand($$"""
            SELECT a.id, a.at, a.actor, a.action, a.site, a.account_id, a.item_id, a.details FROM lagoon_site_audit a
            LEFT JOIN accounts owner ON owner.id = a.account_id AND owner.site = a.site
            WHERE a.id < $before {{siteFilter}} AND ($query = '' OR lagoon_contains(a.actor, $query) OR lagoon_contains(a.details, $query) OR
                lagoon_contains(coalesce(owner.login, ''), $query) OR lagoon_contains(coalesce(owner.owner_uid, ''), $query) OR
                lagoon_contains(coalesce(owner.owner_name, ''), $query) OR lagoon_contains(coalesce(owner.owner_character, ''), $query) OR
                lagoon_contains(CASE WHEN json_valid(a.details) THEN coalesce(json_extract(a.details, '$.name'), '') ELSE '' END, $query) OR
                lagoon_contains(CASE WHEN json_valid(a.details) THEN coalesce(json_extract(a.details, '$.character'), '') ELSE '' END, $query))
            ORDER BY a.id DESC LIMIT $limit
            """, ("$before", before == 0 ? long.MaxValue : before), ("$query", query), ("$limit", AccountPageSize));
        if (site != 0)
            command.Parameters.AddWithValue("$site", site);

        using var reader = command.ExecuteReader();
        var rows = new List<object>(AccountPageSize);
        while (reader.Read())
            rows.Add(new
            {
                id = reader.GetInt64(0),
                at = reader.GetInt64(1),
                actor = reader.GetString(2),
                action = reader.GetString(3),
                site = reader.GetInt32(4),
                account_id = reader.GetInt64(5),
                item_id = reader.GetInt64(6),
                details = reader.GetString(7),
            });

        return new { ok = true, rows };
    }

    private static string NormalizeAccountQuery(int site, string query, long before)
    {
        if (site < 0 || site > byte.MaxValue)
            throw new ArgumentException("invalid_site");
        if (before < 0)
            throw new ArgumentException("invalid_cursor");

        query = query?.Trim() ?? string.Empty;
        if (query.Length > 128)
            throw new ArgumentException("invalid_query");

        return query;
    }
}
