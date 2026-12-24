using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private static readonly Regex BredditQuotePattern = new(@">>([1-9][0-9]{0,18})(?![0-9])",
        RegexOptions.CultureInvariant);

    public object Breddit(SiteRequest req, SiteIdentity? account, SiteActor actor, TwinkerPhoto[] photos)
    {
        if (req.Site != BredditSite || account != null && (account.Site != BredditSite || !IsCurrent(account)))
            throw new ArgumentException("forbidden");
        var uid = BredditUid(actor.Uid);
        var accountId = account?.Id ?? 0;
        switch (req.Action)
        {
            case "page":
                return new { ok = true, boards = BredditBoards(), rows = Array.Empty<object>() };
            case "board":
                return BredditCatalog(req, accountId);
            case "thread":
                return BredditThread(req, uid, accountId);
            case "search":
                return BredditSearch(req, uid, accountId);
            case "report":
                return ReportBreddit(req, actor);
            case "collection" when account != null:
                return BredditCollection(req, account.Id);
            case "replies" when account != null:
                return BredditReplies(req, account.Id);
        }

        return InContentTransaction(() => req.Action switch
        {
            "create" or "reply" => WriteBreddit(req, account, actor, uid, photos),
            "delete" => DeleteBreddit(req, uid, accountId),
            "collect" or "collection_save" or "collection_delete" or "br_theme" or "replies_read" when account != null =>
                ChangeBredditPreferences(req, account.Id, uid),
            _ => throw SiteRequest.Invalid(),
        });
    }

    private object ChangeBredditPreferences(SiteRequest req, long account, string uid)
    {
        var tier = OwnerTier(account);
        switch (req.Action)
        {
            case "collect":
                var named = req.ReplyId != 0;
                if (named)
                    RequireBredditCollection(req.ReplyId, account);
                if (!req.Enabled)
                {
                    if (named)
                        ExecuteContent("DELETE FROM br_named_collection_threads WHERE collection_id=$p0 AND thread_id=$p1", req.ReplyId, req.Id);
                    else
                        ExecuteContent("DELETE FROM br_collections WHERE account_id=$p0 AND thread_id=$p1", account, req.Id);
                    break;
                }
                if (tier < 1)
                    throw new ArgumentException("forbidden");
                if (Number($"""
                        SELECT 1 FROM br_threads t JOIN br_boards b ON t.board_id=b.id JOIN br_posts p ON p.id=t.id
                        WHERE t.id=$p0 AND {BredditPublicPost} AND (t.archived=0 OR t.archived>$p1)
                        """, req.Id, Now - BredditRetention) == 0)
                    throw new ArgumentException("not_found");
                var container = named ? req.ReplyId : account;
                var table = named ? "br_named_collection_threads" : "br_collections";
                var column = named ? "collection_id" : "account_id";
                if (Number($"SELECT 1 FROM {table} WHERE {column}=$p0 AND thread_id=$p1", container, req.Id) > 0)
                    break;
                if (Number($"SELECT COUNT(*) FROM {table} WHERE {column}=$p0", container) >= 100)
                    throw new ArgumentException("limit");
                ExecuteContent($"INSERT INTO {table} VALUES($p0,$p1)", container, req.Id);
                break;
            case "collection_save":
                var title = req.Title.Trim();
                if (title.EnumerateRunes().Count() is < 1 or > 48 || title.Any(char.IsControl))
                    throw SiteRequest.Invalid();
                if (Number("SELECT 1 FROM br_named_collections WHERE account_id=$p0 AND title=$p1 AND id<>$p2", account, title, req.Id) != 0)
                    throw new ArgumentException("already_done");
                if (req.Id > 0)
                {
                    RequireBredditCollection(req.Id, account);
                    ExecuteContent("UPDATE br_named_collections SET title=$p1 WHERE id=$p0", req.Id, title);
                    break;
                }
                if (tier < 1)
                    throw new ArgumentException("forbidden");
                if (Number("SELECT COUNT(*) FROM br_named_collections WHERE account_id=$p0", account) >= 10)
                    throw new ArgumentException("limit");
                ExecuteContent("INSERT INTO br_named_collections(account_id,title) VALUES($p0,$p1)", account, title);
                break;
            case "collection_delete":
                RequireBredditCollection(req.Id, account);
                ExecuteContent("DELETE FROM br_named_collections WHERE id=$p0", req.Id);
                break;
            case "br_theme":
                if (tier < 1 || BredditPublicationBlocked(uid, account, Now))
                    throw new ArgumentException("forbidden");
                if (req.Target is not ("" or "paper" or "dusk" or "ocean") || req.Kind is not ("" or "amber" or "lagoon" or "violet"))
                    throw SiteRequest.Invalid();
                ExecuteContent("""
                    INSERT INTO br_display VALUES($p0,$p1,$p2) ON CONFLICT(account_id) DO UPDATE SET
                        theme=excluded.theme,accent=excluded.accent
                    """, account, req.Target, req.Kind);
                break;
            case "replies_read":
                ExecuteContent("""
                    INSERT INTO br_notice_reads(account_id,seen) SELECT $p0,COALESCE(MAX(id),0) FROM br_posts WHERE 1
                    ON CONFLICT(account_id) DO UPDATE SET seen=excluded.seen
                    """, account);
                break;
        }
        return new { ok = true };
    }

    private void RequireBredditCollection(long id, long account)
    {
        if (Number("SELECT 1 FROM br_named_collections WHERE id=$p0 AND account_id=$p1", id, account) == 0)
            throw new ArgumentException("not_found");
    }

    private List<object> BredditCollectionList(long account, long thread = 0) => account == 0 ? [] : ContentRows("""
        SELECT l.id,l.title,EXISTS(SELECT 1 FROM br_named_collection_threads member WHERE member.collection_id=l.id AND member.thread_id=$p1)
        FROM br_named_collections l WHERE l.account_id=$p0 ORDER BY l.id LIMIT 10
        """, row => new { id = row.GetInt64(0), title = row.GetString(1), collected = row.GetBoolean(2) }, account, thread);

    internal object BredditCapabilities(long account)
    {
        var tier = account > 0 ? OwnerTier(account) : 0;
        var styles = tier > 0 ? ContentRows("SELECT theme,accent FROM br_display WHERE account_id=$p0",
            row => new { theme = row.GetString(0), accent = row.GetString(1) }, account).SingleOrDefault() : null;
        var saved = tier >= 1 || account > 0 && Number("""
            SELECT EXISTS(SELECT 1 FROM br_collections WHERE account_id=$p0)
                OR EXISTS(SELECT 1 FROM br_named_collections WHERE account_id=$p0)
            """, account) > 0;
        return new { collection = tier >= 1, saved, filters = tier >= 1, theme = tier >= 1, style = styles, replies = tier >= 1 };
    }

    private static string BredditUid(string uid) =>
        Guid.TryParseExact(uid, "D", out var guid) && guid != Guid.Empty ? guid.ToString() : "";

    private void CheckBredditCooldown(string uid, string action, long now, int seconds)
    {
        if (Number("SELECT at FROM br_cooldowns WHERE actor_uid=$p0 AND action=$p1", uid, action) > now - seconds)
            throw new ArgumentException("rate_limited");
    }

    private void SetBredditCooldown(string uid, string action, long now) => ExecuteContent("""
        INSERT INTO br_cooldowns(actor_uid,action,at) VALUES($p0,$p1,$p2)
        ON CONFLICT(actor_uid,action) DO UPDATE SET at=excluded.at
        """, uid, action, now);

    public void CheckBredditWrite(SiteRequest req, SiteIdentity? account, SiteActor actor)
    {
        if (req.Site != BredditSite || req.Action is not ("create" or "reply"))
            throw SiteRequest.Invalid();
        if (account != null && (account.Site != BredditSite || !IsCurrent(account)))
            throw new ArgumentException("forbidden");
        CheckBredditWrite(req, account, BredditUid(actor.Uid), Now);
        if (req.Action == "create" && BredditText(req, title: true).Length == 0 ||
            BredditText(req, title: false).Length == 0 && req.Photos is not { Length: > 0 })
            throw SiteRequest.Invalid();
    }

    private void CheckBredditWrite(SiteRequest req, SiteIdentity? account, string uid, long now)
    {
        if (uid.Length == 0 || req.Signed && account == null)
            throw new ArgumentException("forbidden");
        if (BredditPublicationBlocked(uid, account?.Id ?? 0, now))
            throw new ArgumentException("blocked");
        CheckBredditCooldown(uid, req.Action, now, req.Action == "create" ? 300 : 10);
        if (req.Action == "create")
        {
            RequireBredditBoard(req.Board);
            return;
        }

        using var command = ContentCommand("""
            SELECT t.archived,t.closed FROM br_threads t JOIN br_boards b ON b.id=t.board_id
            WHERE t.id=$p0 AND t.hidden=0 AND b.hidden=0
            """, req.Id);
        using var row = command.ExecuteReader();
        if (!row.Read())
            throw new ArgumentException("not_found");
        if (row.GetInt64(0) != 0)
            throw new ArgumentException("archived");
        if (row.GetInt64(1) != 0)
            throw new ArgumentException("closed");
    }

    private static string BredditText(SiteRequest req, bool title)
    {
        var value = title ? req.Title : req.Text;
        if (value.Any(c => char.IsControl(c) && (title || c is not ('\t' or '\n' or '\r'))) ||
            (title ? value.Length > 128 : value.EnumerateRunes().Count() > 2000))
            throw SiteRequest.Invalid();
        return value.Trim();
    }

    private object WriteBreddit(SiteRequest req, SiteIdentity? account, SiteActor actor, string uid, TwinkerPhoto[] photos)
    {
        var now = Now;
        CheckBredditWrite(req, account, uid, now);
        var create = req.Action == "create";
        var title = create ? BredditText(req, title: true) : "";
        var text = BredditText(req, title: false);
        if (create && title.Length == 0 || photos.Length > 4 || text.Length == 0 && photos.Length == 0)
            throw SiteRequest.Invalid();

        var anon = !create && !req.Signed ? BredditAnonymousId(req.Id, uid) : "";
        ExecuteContent("""
            INSERT INTO br_posts(thread_id,account_id,actor_uid,actor_name,character,anon_id,login,title,body,created,spoiler)
            VALUES(NULLIF($p0,0),NULLIF($p1,0),$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10)
            """, create ? 0 : req.Id, account?.Id ?? 0, uid, actor.Name, actor.Character, anon,
            req.Signed ? account!.Login : "", title, text, now, req.Spoiler);
        var id = Number("SELECT last_insert_rowid()");
        var thread = create ? id : req.Id;
        if (create)
        {
            ExecuteContent("""
                INSERT INTO br_threads(id,board_id,created,bumped,bump_order) VALUES($p0,$p1,$p2,$p2,$p0)
                """, id, req.Board, now);
            if (!req.Signed)
                anon = BredditAnonymousId(id, uid);
            ExecuteContent("UPDATE br_posts SET thread_id=$p0,anon_id=$p1 WHERE id=$p0", id, anon);
            TrimBredditBoard(req.Board, now);
        }
        else
        {
            ExecuteContent("""
                UPDATE br_threads SET
                    bumped=CASE WHEN NOT $p1 AND reply_count<$p2 THEN $p3 ELSE bumped END,
                    bump_order=CASE WHEN NOT $p1 AND reply_count<$p2 THEN $p4 ELSE bump_order END,
                    reply_count=reply_count+1
                WHERE id=$p0
                """, thread, req.Sage, BredditBumpLimit, now, id);
        }

        SaveBredditPhotos(id, photos);
        SaveBredditQuotes(thread, id, text);
        SetBredditCooldown(uid, req.Action, now);
        Audit(uid, "breddit_" + req.Action, BredditSite, account?.Id ?? 0, id, actor.Name + " / " + actor.Character);
        return new { ok = true, id, thread_id = thread };
    }

    private string BredditAnonymousId(long thread, string uid)
    {
        var existing = TubeString("SELECT anon_id FROM br_anonymous WHERE thread_id=$p0 AND actor_uid=$p1",
            thread, uid);
        if (existing != null)
            return existing;

        // A random value is scoped to one thread. In particular it is not derived
        // from the player, login or account, so it cannot link anonymous posts across threads.
        while (true)
        {
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
            if (ExecuteContent("INSERT OR IGNORE INTO br_anonymous VALUES($p0,$p1,$p2)", thread, uid, id) == 1)
                return id;
        }
    }

    private void SaveBredditQuotes(long thread, long id, string text)
    {
        var targets = new HashSet<long>();
        foreach (Match match in BredditQuotePattern.Matches(text))
        {
            if (long.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var target) &&
                target < id)
                targets.Add(target);
        }
        if (targets.Count == 0)
            return;

        var arguments = new List<object>(targets.Count + 2) { id, thread };
        arguments.AddRange(targets.Select(target => (object) target));
        var parameters = string.Join(",", Enumerable.Range(2, targets.Count).Select(i => $"$p{i}"));
        ExecuteContent($"""
            INSERT INTO br_quotes(source_id,target_id)
            SELECT $p0,id FROM br_posts WHERE thread_id=$p1 AND hidden=0 AND deleted=0 AND id IN ({parameters})
            """, arguments.ToArray());
    }

    private object DeleteBreddit(SiteRequest req, string uid, long account)
    {
        var now = Now;
        if (uid.Length == 0)
            throw new ArgumentException("forbidden");
        var changed = ExecuteContent("""
            UPDATE br_posts AS p SET deleted=$p1
            WHERE p.id=$p0 AND p.deleted=0
                AND ((p.login='' AND p.actor_uid=$p2) OR (p.login<>'' AND p.account_id=$p3))
                AND EXISTS (SELECT 1 FROM br_threads t JOIN br_boards b ON b.id=t.board_id
                    WHERE t.id=p.thread_id AND t.archived=0 AND t.hidden=0 AND b.hidden=0)
            """, req.Id, now, uid, account);
        if (changed != 1)
            throw new ArgumentException("not_found");
        Audit(uid, "breddit_delete", BredditSite, account, req.Id, "");
        return new { ok = true, id = req.Id };
    }
}
