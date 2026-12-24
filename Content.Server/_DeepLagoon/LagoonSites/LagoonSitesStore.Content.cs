using System.Linq;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int Twinker = 12;

    // These methods run only on the store's serial worker. Identity and bans
    // are checked in queue order, including for previously remembered devices.
    private void InitializeContent()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS posts (
                id INTEGER PRIMARY KEY AUTOINCREMENT, site INTEGER NOT NULL,
                account_id INTEGER NOT NULL REFERENCES accounts(id),
                actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL, character TEXT NOT NULL,
                body TEXT NOT NULL, created INTEGER NOT NULL, hidden INTEGER NOT NULL DEFAULT 0,
                deleted INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS public_posts ON posts(site,id DESC) WHERE hidden=0 AND deleted=0;
            CREATE INDEX IF NOT EXISTS expired_posts ON posts(deleted) WHERE deleted>0;
            CREATE TABLE IF NOT EXISTS reports (
                id INTEGER PRIMARY KEY AUTOINCREMENT, post_id INTEGER NOT NULL REFERENCES posts(id),
                account_id INTEGER NOT NULL REFERENCES accounts(id), actor_uid TEXT NOT NULL,
                actor_name TEXT NOT NULL, body TEXT NOT NULL, created INTEGER NOT NULL,
                resolved INTEGER NOT NULL DEFAULT 0, resolution TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX IF NOT EXISTS report_post ON reports(post_id);
            CREATE INDEX IF NOT EXISTS report_expiry ON reports(resolved);
            -- One non-content marker prevents a different login from reporting
            -- the same post again after the resolved case itself has expired.
            CREATE TABLE IF NOT EXISTS reported (
                post_id INTEGER NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
                uid TEXT NOT NULL, PRIMARY KEY(post_id,uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS publication_bans (
                id INTEGER PRIMARY KEY AUTOINCREMENT, site INTEGER NOT NULL, post_id INTEGER NOT NULL,
                target TEXT NOT NULL, subject TEXT NOT NULL, label TEXT NOT NULL,
                reason TEXT NOT NULL, created INTEGER NOT NULL, expires INTEGER NOT NULL,
                lifted INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS publication_ban_lookup ON publication_bans(site,target,subject,expires)
                WHERE lifted=0;
            CREATE TABLE IF NOT EXISTS news_editors (
                id INTEGER PRIMARY KEY AUTOINCREMENT, uid TEXT NOT NULL UNIQUE, created INTEGER NOT NULL
            );
            """);
        InitializePhotos();
        InitializeSocial();
        InitializeCases();
        InitializeTube();
        InitializeNews();
        InitializeBreddit();
        InitializeDLChat();
        InitializeArcade();
        InitializeGuestSites();
        InitializeAppearance();
        InitializeTradeTools();
        ExecuteContent("""
            CREATE INDEX IF NOT EXISTS tw_avatar_ref ON tw_versions(avatar);
            CREATE INDEX IF NOT EXISTS tw_cover_ref ON tw_versions(cover);
            """);
    }

    private SqliteCommand ContentCommand(string sql, params object[] args)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue($"$p{i}", args[i]);
        return cmd;
    }

    private int ExecuteContent(string sql, params object[] args)
    {
        using var cmd = ContentCommand(sql, args);
        return cmd.ExecuteNonQuery();
    }

    private long Number(string sql, params object[] args)
    {
        using var cmd = ContentCommand(sql, args);
        return (long?) cmd.ExecuteScalar() ?? 0;
    }

    private List<object> ContentRows(string sql, Func<SqliteDataReader, object> read, params object[] args)
    {
        using var cmd = ContentCommand(sql, args);
        using var rows = cmd.ExecuteReader();
        var results = new List<object>();
        while (rows.Read())
            results.Add(read(rows));
        return results;
    }

    private T InContentTransaction<T>(Func<T> work)
    {
        ExecuteContent("BEGIN IMMEDIATE");
        try
        {
            var result = work();
            ExecuteContent("COMMIT");
            return result;
        }
        catch
        {
            ExecuteContent("ROLLBACK");
            throw;
        }
    }

    public void PruneContent(long now)
    {
        PruneTube(now);
        var cutoff = now - 90 * 86400;
        InContentTransaction(() =>
        {
            PruneAudit(cutoff);
            PruneCases(cutoff);
            PruneNews(cutoff);
            PruneBreddit(cutoff);
            PruneDLChat(cutoff);
            PruneArcade(cutoff);
            PruneGuestSites(cutoff);
            PruneSocial(cutoff);
            ExecuteContent("DELETE FROM reports WHERE resolved>0 AND resolved<=$p0", cutoff);
            ExecuteContent("""
                DELETE FROM posts WHERE deleted>0 AND deleted<=$p0
                    AND NOT EXISTS (SELECT 1 FROM reports WHERE post_id=posts.id)
                    AND NOT EXISTS (SELECT 1 FROM tw_comments c JOIN tw_cases k
                        ON k.kind='comment' AND k.item_id=c.id WHERE c.post_id=posts.id)
                """, cutoff);
            PrunePhotos();
            ExecuteContent("""
                DELETE FROM publication_bans WHERE (lifted>0 AND lifted<=$p0)
                    OR (expires>0 AND expires<=$p0 AND lifted=0)
                """, cutoff);
            return true;
        });
    }

    public bool IsCreator(SiteIdentity identity, string uid) =>
        Number("SELECT 1 FROM accounts WHERE id=$p0 AND site=$p1 AND owner_uid=$p2",
            identity.Id, identity.Site, uid) == 1;

    private static long Cursor(long before) => before == 0 ? long.MaxValue : before;

    public List<object> Feed(SiteIdentity? identity, string uid, long before)
    {
        return ContentRows("""
            SELECT p.id,a.login,p.body,p.created,p.account_id,
                EXISTS(SELECT 1 FROM reported r WHERE r.post_id=p.id AND r.uid=$p0)
            FROM posts p JOIN accounts a ON p.account_id=a.id
            WHERE p.site=12 AND p.hidden=0 AND p.deleted=0 AND p.id<$p1
                AND NOT EXISTS(SELECT 1 FROM tw_profiles t WHERE t.account_id=p.account_id AND t.private=1)
                AND NOT EXISTS(SELECT 1 FROM tw_reposts rp WHERE rp.post_id=p.id)
            ORDER BY p.id DESC LIMIT 20
            """, r => new
            {
                id = r.GetInt64(0), login = r.GetString(1), text = r.GetString(2), created = r.GetInt64(3),
                own = identity?.Id == r.GetInt64(4), reported = identity != null && r.GetBoolean(5),
            }, uid, Cursor(before));
    }

    public bool PublicationBlocked(SiteIdentity identity, string uid) => PublicationBlocked(identity.Site, identity.Id, uid);

    private bool PublicationBlocked(int site, long account, string uid) => Number("""
        SELECT 1 FROM publication_bans WHERE site=$p0 AND lifted=0 AND (expires=0 OR expires>$p1)
        AND ((target='account' AND subject=$p2) OR (target='player' AND subject=$p3)) LIMIT 1
        """, site, Now, account.ToString(), uid) == 1;

    public long Publish(SiteRequest request, SiteIdentity identity, SiteActor actor)
    {
        if (request.Site != Twinker || identity.Site != Twinker || !IsCurrent(identity))
            throw new ArgumentException("forbidden");

        var now = Now;
        var id = request.Id;
        return InContentTransaction(() =>
        {
            switch (request.Action)
            {
                case "post":
                    if (PublicationBlocked(identity, actor.Uid))
                        throw new ArgumentException("blocked");
                    ExecuteContent("""
                        INSERT INTO posts(site,account_id,actor_uid,actor_name,character,body,created)
                        VALUES (12,$p0,$p1,$p2,$p3,$p4,$p5)
                        """, identity.Id, actor.Uid, actor.Name, actor.Character,
                        SocialText(request.Text, SocialLimits(identity.Id).Text), now);
                    id = Number("SELECT last_insert_rowid()");
                    break;
                case "delete":
                    if (ExecuteContent("""
                            UPDATE posts SET deleted=$p0 WHERE site=12 AND id=$p1 AND account_id=$p2 AND deleted=0
                            """, now, id, identity.Id) != 1)
                        throw new ArgumentException("not_found");
                    break;
                case "report":
                    if (Number("SELECT 1 FROM posts WHERE site=12 AND id=$p0 AND hidden=0 AND deleted=0", id) != 1)
                        throw new ArgumentException("not_found");
                    if (ExecuteContent("INSERT OR IGNORE INTO reported(post_id,uid) VALUES ($p0,$p1)", id, actor.Uid) != 1)
                        throw new ArgumentException("already_done");
                    ExecuteContent("""
                        INSERT INTO reports(post_id,account_id,actor_uid,actor_name,body,created)
                        VALUES ($p0,$p1,$p2,$p3,$p4,$p5)
                        """, id, identity.Id, actor.Uid, actor.Name, request.Body(), now);
                    break;
                default:
                    throw SiteRequest.Invalid();
            }

            Audit(actor.Uid, request.Action, Twinker, identity.Id, id, actor.Name + " / " + actor.Character);
            return id;
        });
    }
}
