namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    internal List<object> PublishedEventAnnouncements() => ContentRows($"""
        SELECT a.id,v.title,a.first_published FROM news_articles a
        JOIN news_versions v ON v.id=a.published_version
        JOIN news_categories c ON c.id=v.category_id
        WHERE {NewsPublic} AND (lagoon_contains(c.name,'мероприят') OR lagoon_contains(c.name,'events'))
        ORDER BY a.published_order DESC LIMIT 5
        """, row => new { id = row.GetInt64(0), title = row.GetString(1), published = row.GetInt64(2) });
}
