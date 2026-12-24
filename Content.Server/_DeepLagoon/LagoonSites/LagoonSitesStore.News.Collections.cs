namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private List<object> NewsCollections(string uid, long article = 0) => ContentRows("""
        SELECT c.id,c.title,EXISTS(SELECT 1 FROM news_collection_articles m WHERE m.collection=c.id AND m.article=$p1)
        FROM news_collections c WHERE c.uid=$p0 ORDER BY c.title,c.id
        """, row => new { id = row.GetInt64(0), title = row.GetString(1), saved = row.GetBoolean(2) }, uid, article);

    private object ChangeNewsCollection(SiteRequest req, string uid)
    {
        if (uid.Length == 0)
            throw new ArgumentException("forbidden");

        return InContentTransaction(() =>
        {
            switch (req.Action)
            {
                case "collection_save":
                    var title = CleanNewsText(req.Title, 40, singleLine: true);
                    if (title.Length == 0)
                        throw SiteRequest.Invalid();
                    if (Number("SELECT COUNT(*) FROM news_collections WHERE uid=$p0", uid) >= 12)
                        throw new ArgumentException("limit");
                    if (ExecuteContent("INSERT OR IGNORE INTO news_collections(uid,title) VALUES($p0,$p1)", uid, title) == 0)
                        throw new ArgumentException("already_done");
                    break;
                case "collection_delete":
                    if (ExecuteContent("DELETE FROM news_collections WHERE uid=$p0 AND id=$p1", uid, req.Id) == 0)
                        throw new ArgumentException("not_found");
                    break;
                case "collection_article":
                    if (Number("SELECT 1 FROM news_collections WHERE uid=$p0 AND id=$p1", uid, req.Category) == 0)
                        throw new ArgumentException("not_found");
                    if (!req.Enabled)
                    {
                        ExecuteContent("DELETE FROM news_collection_articles WHERE collection=$p0 AND article=$p1", req.Category, req.Id);
                        break;
                    }
                    if (Number($"SELECT 1 FROM news_articles a WHERE a.id=$p0 AND {NewsPublic}", req.Id) == 0)
                        throw new ArgumentException("not_found");
                    if (Number("SELECT 1 FROM news_collection_articles WHERE collection=$p0 AND article=$p1", req.Category, req.Id) == 0)
                    {
                        if (Number("SELECT COUNT(*) FROM news_collection_articles WHERE collection=$p0", req.Category) >= 100)
                            throw new ArgumentException("limit");
                        ExecuteContent("INSERT INTO news_collection_articles VALUES($p0,$p1)", req.Category, req.Id);
                    }
                    break;
                default:
                    throw SiteRequest.Invalid();
            }
            return new { ok = true };
        });
    }
}
