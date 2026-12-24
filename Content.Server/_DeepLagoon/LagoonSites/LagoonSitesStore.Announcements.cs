namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    // Created lazily, inside the publication transaction. A pre-existing player
    // account with the same handle must never become the official publisher.
    private long NewsPublisher()
    {
        const string owner = "system:caelestinus-news";
        const string display = "Caelestinus News";
        var id = Number("SELECT id FROM accounts WHERE site=12 AND owner_uid=$p0 LIMIT 1", owner);
        if (id > 0)
            return id;

        var login = "Caelestinus.News";
        if (Number("SELECT id FROM accounts WHERE site=12 AND login_key=$p0", login.ToUpperInvariant()) != 0)
            login += "." + Guid.NewGuid().ToString("N")[..10];
        ExecuteContent("""
            INSERT INTO accounts(site,login,login_key,owner_uid,owner_name,owner_character,created,password_iterations)
            VALUES(12,$p0,$p1,$p2,$p3,$p3,$p4,$p5)
            """, login, login.ToUpperInvariant(), owner, display, Now, PasswordIterations);
        id = Number("SELECT last_insert_rowid()");
        ExecuteContent("""
            INSERT INTO tw_versions(account_id,display,bio,created,actor_uid,actor_name,character)
            VALUES($p0,$p1,'news.dl',$p2,$p3,$p1,$p1)
            """, id, display, Now, owner);
        ExecuteContent("INSERT INTO tw_profiles(account_id,version_id) VALUES($p0,last_insert_rowid())", id);
        return id;
    }

    // One stable thread per article. The normal Twinker moderation flag is
    // independent of editorial withdrawal, so re-publishing cannot clear it.
    private void SyncNewsAnnouncement(long articleId)
    {
        using var command = ContentCommand("""
            SELECT a.post_id,a.hidden,a.removed,a.author_uid,a.signature,v.title,v.lead
            FROM news_articles a LEFT JOIN news_versions v ON v.id=a.published_version AND v.article_id=a.id
            WHERE a.id=$p0
            """, articleId);
        using var row = command.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        var post = row.GetInt64(0);
        if (row.GetInt64(1) != 0 || row.GetInt64(2) != 0 || row.IsDBNull(5))
        {
            row.Close();
            if (post > 0)
                ExecuteContent("UPDATE posts SET deleted=-1 WHERE id=$p0 AND site=12 AND deleted=0", post);
            return;
        }

        var uid = row.GetString(3);
        var signature = row.GetString(4);
        var title = row.GetString(5);
        var lead = row.GetString(6);
        row.Close();
        var body = title;
        if (lead.Length > 0)
        {
            var limit = Math.Min(lead.Length, 498 - title.Length);
            if (limit < lead.Length && char.IsHighSurrogate(lead[limit - 1]))
                limit--;
            body += "\n" + lead[..limit] + (limit < lead.Length ? "…" : "");
        }
        if (post == 0)
        {
            var publisher = NewsPublisher();
            ExecuteContent("""
                INSERT INTO posts(site,account_id,actor_uid,actor_name,character,body,created)
                VALUES(12,$p0,$p1,'Caelestinus News',$p2,$p3,$p4)
                """, publisher, uid, signature, body, Now);
            post = Number("SELECT last_insert_rowid()");
            ExecuteContent("UPDATE news_articles SET post_id=$p0 WHERE id=$p1", post, articleId);
        }
        else
            ExecuteContent("UPDATE posts SET body=$p0,deleted=0 WHERE id=$p1 AND site=12 AND deleted IN (0,-1)", body, post);
        Audit(uid, "news_announce", 16, 0, articleId, post.ToString());
    }
}
