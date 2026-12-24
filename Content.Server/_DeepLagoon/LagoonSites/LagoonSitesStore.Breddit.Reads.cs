using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int BredditCatalogPage = 20;
    private const int BredditPostPage = 12;
    private const int BredditPostBudgetBytes = 48 * 1024;
    private const int BredditSearchWindow = 256;
    private const int BredditBacklinksShown = 60;
    private const int BredditBacklinkUpdatesShown = 128;
    private static readonly JsonSerializerOptions BredditJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // Both cursor phases must round-trip through the browser's safe integer range.
    private const long BredditPinnedCursor = 1L << 52;

    private sealed record BredditCard(long id, string board, string title, string text, long created, long bumped,
        long archived, bool closed, bool pinned, long replies, bool deleted, bool cover, bool spoiler)
    {
        internal long Order { get; init; }
    }

    private const string BredditCatalogColumns = """
        t.id,t.board_id,CASE WHEN p.deleted=0 AND p.hidden=0 THEN p.title ELSE '' END,
        CASE WHEN p.deleted=0 AND p.hidden=0 THEN substr(p.body,1,160) ELSE '' END,
        t.created,t.bumped,t.archived,t.closed<>0,t.pinned<>0,
        (SELECT COUNT(*) FROM br_posts r
            WHERE r.thread_id=t.id AND r.id<>t.id AND r.hidden=0 AND r.deleted=0),
        p.deleted<>0 OR p.hidden<>0,
        p.deleted=0 AND p.hidden=0 AND EXISTS (SELECT 1 FROM br_post_photos f WHERE f.post_id=p.id AND f.slot=0),
        p.deleted=0 AND p.hidden=0 AND p.spoiler<>0,t.bump_order
        """;

    private static BredditCard ReadBredditCard(SqliteDataReader row) => new(
        row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetInt64(4), row.GetInt64(5),
        row.GetInt64(6), row.GetBoolean(7), row.GetBoolean(8), row.GetInt64(9), row.GetBoolean(10),
        row.GetBoolean(11), row.GetBoolean(12)) { Order = row.GetInt64(13) };

    private List<object> BredditBoards() => ContentRows("""
        SELECT b.id,b.name,b.name_en,COALESCE(s.theme,''),COALESCE(s.accent,''),COALESCE(s.banner,''),COALESCE(s.banner_en,'')
        FROM br_boards b LEFT JOIN br_board_styles s ON s.board_id=b.id WHERE b.hidden=0 ORDER BY b.position,b.id
        """, row => new { id = row.GetString(0), name = row.GetString(1), name_en = row.GetString(2),
            theme = row.GetString(3), accent = row.GetString(4), banner = row.GetString(5), banner_en = row.GetString(6) });

    private void RequireBredditBoard(string board)
    {
        if (Number("SELECT 1 FROM br_boards WHERE id=$p0 AND hidden=0", board) != 1)
            throw new ArgumentException("not_found");
    }

    private object BredditCatalog(SiteRequest req, long account)
    {
        RequireBredditBoard(req.Board);
        var archive = req.Kind == "archive";
        var enhanced = req.Target != "" && account > 0 && OwnerTier(account) >= 1;
        var filter = req.Target switch
        {
            "" => "1",
            "images" when enhanced =>
                "p.hidden=0 AND p.deleted=0 AND EXISTS (SELECT 1 FROM br_post_photos f WHERE f.post_id=p.id)",
            "open" when enhanced => "t.closed=0 AND t.archived=0",
            "unanswered" when enhanced => "NOT EXISTS (SELECT 1 FROM br_posts r WHERE r.thread_id=t.id AND r.id<>t.id AND r.hidden=0 AND r.deleted=0)",
            "signed" when enhanced => "p.deleted=0 AND p.hidden=0 AND p.login<>''",
            _ => throw SiteRequest.Invalid(),
        };
        var rows = new List<object>(BredditCatalogPage + 1);
        var before = req.Before;
        if (!archive && (before == 0 || before >= BredditPinnedCursor))
        {
            rows.AddRange(ReadBredditCatalog(req.Board, $"t.archived=0 AND t.pinned>0 AND ({filter})",
                before == 0 ? long.MaxValue : before - BredditPinnedCursor, 0, BredditCatalogPage + 1));
            before = 0;
        }

        if (rows.Count <= BredditCatalogPage)
        {
            var category = archive ? "t.archived>0 AND t.archived>$p2" : "t.archived=0 AND t.pinned=0";
            rows.AddRange(ReadBredditCatalog(req.Board, $"{category} AND ({filter})", Cursor(before), Now - BredditRetention,
                BredditCatalogPage + 1 - rows.Count));
        }

        var next = 0L;
        if (rows.Count > BredditCatalogPage)
        {
            rows.RemoveAt(BredditCatalogPage);
            var last = (BredditCard) rows[^1];
            next = last.Order + (last.pinned && !archive ? BredditPinnedCursor : 0);
        }
        return new { ok = true, board = req.Board, boards = BredditBoards(), rows, next };
    }

    private object BredditCollection(SiteRequest req, long account)
    {
        var named = req.Id != 0;
        if (named)
            RequireBredditCollection(req.Id, account);
        var source = named ? "br_named_collection_threads f" : "br_collections f";
        var owner = named ? "f.collection_id" : "f.account_id";
        var rows = ContentRows($"""
            SELECT {BredditCatalogColumns} FROM {source} JOIN br_threads t ON t.id=f.thread_id
            JOIN br_posts p ON p.id=t.id JOIN br_boards b ON b.id=t.board_id
            WHERE {owner}=$p0 AND t.bump_order<$p1 AND {BredditPublicPost} AND (t.archived=0 OR t.archived>$p2)
            ORDER BY t.bump_order DESC LIMIT $p3
            """, ReadBredditCard, named ? req.Id : account, Cursor(req.Before), Now - BredditRetention, BredditCatalogPage + 1);
        var next = 0L;
        if (rows.Count > BredditCatalogPage)
        {
            rows.RemoveAt(BredditCatalogPage);
            next = ((BredditCard) rows[^1]).Order;
        }
        return new { ok = true, boards = BredditBoards(), collections = BredditCollectionList(account), rows, next };
    }

    private object BredditReplies(SiteRequest req, long account)
    {
        if (OwnerTier(account) < 1)
            throw new ArgumentException("forbidden");
        var rows = ContentRows($"""
            SELECT p.id,t.id,t.board_id,op.title,substr(p.body,1,160),p.created,
                p.id>COALESCE((SELECT seen FROM br_notice_reads WHERE account_id=$p0),0)
            FROM br_posts p JOIN br_threads t ON t.id=p.thread_id JOIN br_boards b ON b.id=t.board_id
            JOIN br_posts op ON op.id=t.id
            WHERE {BredditPublicPost} AND p.id<$p1 AND p.id<>t.id AND p.created>$p2 AND op.hidden=0 AND op.deleted=0
                AND NOT EXISTS (SELECT 1 FROM accounts own WHERE own.id=$p0 AND own.owner_uid=p.actor_uid)
                AND (op.account_id=$p0 AND op.login<>'' OR EXISTS (
                    SELECT 1 FROM br_quotes q JOIN br_posts target ON target.id=q.target_id
                    WHERE q.source_id=p.id AND target.account_id=$p0 AND target.login<>'' AND target.hidden=0 AND target.deleted=0))
            ORDER BY p.id DESC LIMIT $p3
            """, row => new
        {
            id = row.GetInt64(0), thread_id = row.GetInt64(1), board = row.GetString(2), title = row.GetString(3),
            text = row.GetString(4), created = row.GetInt64(5), unread = row.GetBoolean(6),
        }, account, Cursor(req.Before), Now - BredditRetention, BredditCatalogPage);
        return new { ok = true, boards = BredditBoards(), rows };
    }

    private List<object> ReadBredditCatalog(string board, string filter, long before, long cutoff, int limit) =>
        ContentRows($"""
            SELECT {BredditCatalogColumns}
            FROM br_threads t JOIN br_posts p ON p.id=t.id
            WHERE t.board_id=$p0 AND t.hidden=0 AND t.bump_order<$p1 AND ({filter})
            ORDER BY t.bump_order DESC LIMIT $p3
            """, ReadBredditCard, board, before, cutoff, limit);

    private const string BredditPostColumns = """
        p.id,t.id,t.board_id,
        CASE WHEN op.deleted=0 AND op.hidden=0 THEN op.title ELSE '' END,
        CASE WHEN p.deleted=0 AND p.hidden=0 THEN p.body ELSE '' END,
        CASE WHEN p.deleted=0 AND p.hidden=0 THEN p.created ELSE 0 END,
        CASE WHEN p.deleted=0 AND p.hidden=0 THEN p.login ELSE '' END,
        CASE WHEN p.deleted=0 AND p.hidden=0 THEN p.anon_id ELSE '' END,
        p.deleted=0 AND p.hidden=0 AND
            ((p.login='' AND p.actor_uid=$p0 AND $p0<>'') OR (p.login<>'' AND p.account_id=$p1)),
        p.deleted<>0 OR p.hidden<>0,
        p.deleted=0 AND p.hidden=0 AND p.spoiler<>0,
        CASE WHEN p.deleted=0 AND p.hidden=0
            THEN (SELECT COUNT(*) FROM br_post_photos f WHERE f.post_id=p.id) ELSE 0 END,
        CASE WHEN p.deleted=0 AND p.hidden=0 AND p.login<>'' THEN COALESCE(p.account_id,0) ELSE 0 END
        """;

    private sealed record BredditPost(long id, long thread_id, string board, string title, string text, long created,
        string login, string anon_id, bool own, bool deleted, bool spoiler, long photos)
    {
        public long[] quotes { get; set; } = [];
        public long[] backlinks { get; set; } = [];
        public bool backlinks_more { get; set; }
        internal long SignedAccount { get; init; }
        public string accent { get; set; } = "";
    }

    private static BredditPost ReadBredditPost(SqliteDataReader row) => new(
        row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3), row.GetString(4), row.GetInt64(5),
        row.GetString(6), row.GetString(7), row.GetBoolean(8), row.GetBoolean(9), row.GetBoolean(10), row.GetInt64(11))
        { SignedAccount = row.GetInt64(12) };

    private object BredditThread(SiteRequest req, string uid, long account)
    {
        var cutoff = Now - BredditRetention;
        if (Number("""
            SELECT 1 FROM br_threads t
            JOIN br_boards b ON b.id=t.board_id
            WHERE t.id=$p0 AND t.hidden=0 AND b.hidden=0 AND (t.archived=0 OR t.archived>$p1)
            """, req.Id, cutoff) != 1)
            throw new ArgumentException("not_found");
        var ascending = req.After > 0;
        var root = ascending ? null :
            (BredditPost) BredditThreadPosts(uid, account, req.Id, "p.id=t.id", "p.id", 0, 1)[0];
        var bytes = BredditPostBudgetBytes;
        if (root != null)
        {
            PopulateBredditLinks(root);
            bytes -= BredditPostBytes(root);
        }
        var focusedReply = !ascending && req.Before == 0 && req.ReplyId > 0 && req.ReplyId != req.Id;
        var cursor = ascending ? req.After : focusedReply ? req.ReplyId : Cursor(req.Before);
        var comparison = ascending ? "p.id>$p3" : focusedReply ? "p.id<=$p3" : "p.id<$p3";
        var filter = "p.id<>t.id AND p.hidden=0 AND p.deleted=0 AND " + comparison;
        var rows = BredditThreadPosts(uid, account, req.Id, filter, ascending ? "p.id ASC" : "p.id DESC",
            cursor, BredditPostPage);
        if (focusedReply && (rows.Count == 0 || ((BredditPost) rows[0]).id != req.ReplyId))
            throw new ArgumentException("not_found");

        LimitBredditPostBytes(rows, bytes);
        if (!ascending)
            rows.Reverse();
        var min = rows.Count == 0 ? 0 : ((BredditPost) rows[0]).id;
        var max = rows.Count == 0 ? 0 : ((BredditPost) rows[^1]).id;
        var next = min > 0 && Number("""
            SELECT 1 FROM br_posts WHERE thread_id=$p0 AND id<>$p0 AND id<$p1 AND hidden=0 AND deleted=0 LIMIT 1
            """, req.Id, min) == 1 ? min : 0;
        var prev = max > 0 && Number("""
            SELECT 1 FROM br_posts WHERE thread_id=$p0 AND id<>$p0 AND id>$p1 AND hidden=0 AND deleted=0 LIMIT 1
            """, req.Id, max) == 1 ? max : 0;

        if (ascending)
        {
            var shown = rows.Cast<BredditPost>().Select(p => p.id).ToHashSet();
            var backlinkUpdates = rows.Cast<BredditPost>().SelectMany(p => p.quotes.Select(id => (Target: id, Source: p.id)))
                .Where(q => !shown.Contains(q.Target)).GroupBy(q => q.Target)
                .Take(BredditBacklinkUpdatesShown + 1)
                .Select(g => new { id = g.Key, backlinks = g.Select(q => q.Source).ToArray() }).ToArray();
            return new
            {
                ok = true, rows, next, prev,
                backlink_updates = backlinkUpdates.Take(BredditBacklinkUpdatesShown),
                backlink_updates_more = backlinkUpdates.Length > BredditBacklinkUpdatesShown,
            };
        }

        var card = ContentRows($"""
            SELECT {BredditCatalogColumns} FROM br_threads t JOIN br_posts p ON p.id=t.id WHERE t.id=$p0
            """, ReadBredditCard, req.Id).Single();
        var collected = Number("SELECT 1 FROM br_collections WHERE account_id=$p0 AND thread_id=$p1", account, req.Id) > 0;
        return new { ok = true, boards = BredditBoards(), thread = card, root, rows, next, prev, collected,
            collections = BredditCollectionList(account, req.Id) };
    }

    private List<object> BredditThreadPosts(string uid, long account, long thread, string filter, string order,
        long cursor, int limit) => ContentRows($"""
            SELECT {BredditPostColumns} FROM br_posts p JOIN br_threads t ON t.id=p.thread_id
            JOIN br_posts op ON op.id=t.id
            WHERE p.thread_id=$p2 AND ({filter}) ORDER BY {order} LIMIT $p4
            """, ReadBredditPost, uid, account, thread, cursor, limit);

    private object BredditSearch(SiteRequest req, string uid, long account)
    {
        if (req.Board.Length > 0)
            RequireBredditBoard(req.Board);
        var query = req.Query.Trim();
        if (query.Length == 0)
            return new { ok = true, boards = BredditBoards(), rows = Array.Empty<object>(), next = 0L };

        // Advance over a bounded ID window even when nothing matches. This keeps
        // selective searches from monopolizing the shared SQLite worker.
        var before = Cursor(req.Before);
        var lower = Number("SELECT id FROM br_posts WHERE id<$p0 ORDER BY id DESC LIMIT 1 OFFSET $p1",
            before, BredditSearchWindow - 1);
        var rows = ContentRows($"""
            SELECT {BredditPostColumns} FROM br_posts p JOIN br_threads t ON t.id=p.thread_id
            JOIN br_boards b ON b.id=t.board_id JOIN br_posts op ON op.id=t.id
            WHERE {BredditPublicPost} AND p.id<$p2 AND p.id>=$p7 AND (t.archived=0 OR t.archived>$p3)
                AND ($p4='' OR t.board_id=$p4)
                AND (lagoon_contains(p.body,$p5) OR (p.id=t.id AND lagoon_contains(p.title,$p5)))
            ORDER BY p.id DESC LIMIT $p6
            """, ReadBredditPost, uid, account, before, Now - BredditRetention, req.Board, query,
            BredditPostPage + 1, lower);
        var count = rows.Count;
        if (count > BredditPostPage)
            rows.RemoveAt(BredditPostPage);
        LimitBredditPostBytes(rows, BredditPostBudgetBytes);
        var next = rows.Count < count ? ((BredditPost) rows[^1]).id : lower;
        return new { ok = true, boards = BredditBoards(), rows, next };
    }

    private static int BredditPostBytes(BredditPost post) =>
        JsonSerializer.SerializeToUtf8Bytes(post, BredditJson).Length + 1;

    private void LimitBredditPostBytes(List<object> rows, int budget)
    {
        var bytes = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var post = (BredditPost) rows[i];
            PopulateBredditLinks(post);
            bytes += BredditPostBytes(post);
            // Return at least one post so a maximal-length reply stays accessible
            // even when the thread root is also maximal.
            if (i > 0 && bytes > budget)
            {
                rows.RemoveRange(i, rows.Count - i);
                return;
            }
        }
    }

    private long[] BredditBacklinks(long id) => ContentRows("""
        SELECT q.source_id FROM br_quotes q JOIN br_posts p ON p.id=q.source_id
        WHERE q.target_id=$p0 AND p.hidden=0 AND p.deleted=0
        ORDER BY q.source_id DESC LIMIT $p1
        """, row => row.GetInt64(0), id, BredditBacklinksShown).Cast<long>().ToArray();

    private void PopulateBredditLinks(BredditPost post)
    {
        if (post.SignedAccount > 0 && OwnerTier(post.SignedAccount) > 0)
            post.accent = TubeString("SELECT accent FROM br_display WHERE account_id=$p0", post.SignedAccount) ?? "";
        if (post.deleted)
            return;
        post.quotes = ContentRows("""
            SELECT q.target_id FROM br_quotes q JOIN br_posts p ON p.id=q.target_id
            WHERE q.source_id=$p0 AND p.hidden=0 AND p.deleted=0 ORDER BY q.target_id
            """, row => row.GetInt64(0), post.id).Cast<long>().ToArray();
        post.backlinks = BredditBacklinks(post.id);
        post.backlinks_more = post.backlinks.Length == BredditBacklinksShown;
    }
}
