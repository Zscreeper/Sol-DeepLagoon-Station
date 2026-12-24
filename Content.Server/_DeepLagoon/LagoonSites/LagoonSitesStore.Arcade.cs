using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private const int ArcadeSite = 18;
    private const int ArcadeTopSize = 100;
    private const string ArcadeVisible = "active=1 AND hidden=0";

    private void InitializeArcade() => ExecuteContent("""
        CREATE TABLE IF NOT EXISTS arcade_scores (
            id INTEGER PRIMARY KEY AUTOINCREMENT, owner_uid TEXT NOT NULL, owner_name TEXT NOT NULL,
            alias TEXT NOT NULL, alias_key TEXT NOT NULL, character TEXT NOT NULL, score INTEGER NOT NULL,
            created INTEGER NOT NULL, earned INTEGER, active INTEGER NOT NULL DEFAULT 1,
            hidden INTEGER NOT NULL DEFAULT 0, retired INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX IF NOT EXISTS arcade_owner ON arcade_scores(owner_uid) WHERE active=1;
        CREATE UNIQUE INDEX IF NOT EXISTS arcade_alias ON arcade_scores(alias_key) WHERE active=1 AND hidden=0;
        CREATE INDEX IF NOT EXISTS arcade_hidden_alias ON arcade_scores(owner_uid,alias_key) WHERE hidden=1;
        CREATE INDEX IF NOT EXISTS arcade_rank ON arcade_scores(score DESC, COALESCE(earned,id))
            WHERE active=1 AND hidden=0;
        CREATE INDEX IF NOT EXISTS arcade_retired ON arcade_scores(retired) WHERE retired>0;
        CREATE TABLE IF NOT EXISTS arcade_attempts (
            uid TEXT NOT NULL, attempt TEXT NOT NULL, submitted INTEGER NOT NULL, created INTEGER NOT NULL,
            PRIMARY KEY(uid,attempt)
        ) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS arcade_attempt_expiry ON arcade_attempts(created);
        CREATE TABLE IF NOT EXISTS arcade_reports (
            id INTEGER PRIMARY KEY AUTOINCREMENT, score_id INTEGER NOT NULL REFERENCES arcade_scores(id) ON DELETE CASCADE,
            actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL, reason TEXT NOT NULL, created INTEGER NOT NULL,
            resolved INTEGER NOT NULL DEFAULT 0, resolution TEXT NOT NULL DEFAULT '', UNIQUE(score_id,actor_uid)
        );
        CREATE INDEX IF NOT EXISTS arcade_report_resolution ON arcade_reports(resolved) WHERE resolved>0;
        CREATE TABLE IF NOT EXISTS arcade_reported (
            score_id INTEGER NOT NULL REFERENCES arcade_scores(id) ON DELETE CASCADE,
            actor_uid TEXT NOT NULL, PRIMARY KEY(score_id,actor_uid)
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS arcade_bans (
            id INTEGER PRIMARY KEY AUTOINCREMENT, score_id INTEGER NOT NULL, owner_uid TEXT NOT NULL,
            owner_name TEXT NOT NULL, reason TEXT NOT NULL, created INTEGER NOT NULL,
            expires INTEGER NOT NULL, lifted INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS arcade_banned ON arcade_bans(owner_uid,expires) WHERE lifted=0;
        """);

    private void PruneArcade(long cutoff) => ExecuteContent("""
        DELETE FROM arcade_reports WHERE resolved>0 AND resolved<$p0;
        DELETE FROM arcade_attempts WHERE created<$p0;
        DELETE FROM arcade_bans WHERE (lifted>0 AND lifted<$p0) OR (lifted=0 AND expires>0 AND expires<$p0);
        DELETE FROM arcade_scores WHERE retired>0 AND retired<$p0
            AND NOT EXISTS(SELECT 1 FROM arcade_reports WHERE score_id=arcade_scores.id);
        """, cutoff);

    private sealed record ArcadeScore(long Id, string Alias, string Character, int Score, long Created, long Earned, bool Hidden);

    private sealed record ArcadeRow(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("rank")] long? Rank,
        [property: JsonPropertyName("alias")] string Alias,
        [property: JsonPropertyName("character")] string Character,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("created")] long Created,
        [property: JsonPropertyName("hidden"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Hidden = null,
        [property: JsonPropertyName("accent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Accent = 0);

    private static ArcadeScore ReadArcadeScore(SqliteDataReader row) => new(
        row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetInt64(4),
        row.GetInt64(5), row.GetBoolean(6));

    private static ArcadeRow PublicArcadeScore(ArcadeScore score, long? rank, bool mine = false) =>
        new(score.Id, rank, score.Alias, score.Character, score.Score, score.Created, mine ? score.Hidden : null);

    private static string ArcadeUid(SiteActor actor)
    {
        if (!Guid.TryParseExact(actor.Uid, "D", out var uid) || uid == Guid.Empty)
            throw new ArgumentException("invalid_actor");
        return uid.ToString();
    }

    private static string ArcadeAlias(string value)
    {
        if (value is not { Length: <= 256 })
            throw new ArgumentException("invalid_alias");
        var trimmed = value.Trim();
        var runes = trimmed.EnumerateRunes().ToArray();
        if (StringInfo.ParseCombiningCharacters(trimmed).Length is < 1 or > 32 ||
            runes.Any(rune => rune.Value == Rune.ReplacementChar.Value ||
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned) ||
            !runes.Any(rune => Rune.GetUnicodeCategory(rune) is not
                (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.SpaceSeparator)))
            throw new ArgumentException("invalid_alias");
        return trimmed.Normalize(NormalizationForm.FormC);
    }

    private static string ArcadeAliasKey(string alias) => alias.ToUpperInvariant().Normalize(NormalizationForm.FormC);

    private bool ArcadeBanned(string uid) => Number("""
        SELECT 1 FROM arcade_bans WHERE owner_uid=$p0 AND lifted=0 AND (expires=0 OR expires>$p1) LIMIT 1
        """, uid, Now) == 1;

    private void DemandArcadePublication(string uid)
    {
        if (ArcadeBanned(uid))
            throw new ArgumentException("blocked");
    }

    private void ClaimArcadeAlias(string key, long exclude)
    {
        if (Number($"""
            SELECT 1 FROM arcade_scores WHERE {ArcadeVisible} AND alias_key=$p0 AND id<>$p1 LIMIT 1
            """, key, exclude) == 1)
            throw new ArgumentException("alias_taken");
    }

    private void DemandUnmoderatedArcadeAlias(string uid, string key)
    {
        if (Number("""
            SELECT 1 FROM arcade_scores WHERE owner_uid=$p0 AND alias_key=$p1 AND hidden=1 LIMIT 1
            """, uid, key) == 1)
            throw new ArgumentException("forbidden");
    }

    private ArcadeScore? GetArcadeScore(string uid)
    {
        using var cmd = ContentCommand("""
            SELECT id,alias,character,score,created,COALESCE(earned,id),hidden
            FROM arcade_scores WHERE owner_uid=$p0 AND active=1
            """, uid);
        using var rows = cmd.ExecuteReader();
        return rows.Read() ? ReadArcadeScore(rows) : null;
    }

    private ArcadeRow? ArcadeMine(string uid)
    {
        if (GetArcadeScore(uid) is not { } entry)
            return null;
        long? rank = entry.Hidden ? null : 1 + Number($"""
            SELECT (SELECT COUNT(*) FROM arcade_scores WHERE {ArcadeVisible} AND score>$p0)
                 + (SELECT COUNT(*) FROM arcade_scores WHERE {ArcadeVisible} AND score=$p0 AND COALESCE(earned,id)<$p1)
            """, entry.Score, entry.Earned);
        return PublicArcadeScore(entry, rank, true);
    }

    public object ArcadeBoard(SiteActor? actor)
    {
        // A moderator viewing the public top through the admin browser has no
        // game session, even when also playing on a separate computer.
        var uid = actor == null ? null : ArcadeUid(actor);
        var rank = 0;
        var rows = ContentRows($"""
            SELECT id,alias,character,score,created,COALESCE(earned,id),hidden,
                COALESCE((SELECT CAST(l.style AS INTEGER) FROM plus_looks AS l JOIN plus_access AS a ON a.uid=l.uid
                    WHERE l.uid=arcade_scores.owner_uid AND l.kind='rank' AND l.profile=0 AND a.tier>=1 AND a.until>$p1),0)
            FROM arcade_scores WHERE {ArcadeVisible} ORDER BY score DESC,COALESCE(earned,id) LIMIT $p0
            """, row => PublicArcadeScore(ReadArcadeScore(row), ++rank) with { Accent=row.GetInt32(7) }, ArcadeTopSize,Now);
        return new { ok = true, rows, mine = uid == null ? null : ArcadeMine(uid), banned = uid != null && ArcadeBanned(uid) };
    }

    public object ArcadeSubmit(SiteActor actor, string attempt, int score, string alias)
    {
        var uid = ArcadeUid(actor);
        if (attempt is not { Length: > 0 and <= 128 } || attempt.Any(char.IsControl) || score < 0)
            throw SiteRequest.Invalid();
        return InContentTransaction(() =>
        {
            var previous = Number("""
                SELECT 1+submitted FROM arcade_attempts WHERE uid=$p0 AND attempt=$p1
                """, uid, attempt);
            if (previous != 0)
                return new { ok = true, submitted = previous == 2, mine = ArcadeMine(uid) };

            var now = Now;
            var current = GetArcadeScore(uid);
            var submitted = !string.IsNullOrWhiteSpace(alias) && (current == null || score > current.Score);
            if (submitted)
            {
                DemandArcadePublication(uid);
                var name = ArcadeAlias(alias);
                var key = ArcadeAliasKey(name);
                DemandUnmoderatedArcadeAlias(uid, key);
                ClaimArcadeAlias(key, current?.Id ?? 0);
                if (current != null)
                    RetireArcadeScore(current.Id, now);
                var id = Number("""
                    INSERT INTO arcade_scores(owner_uid,owner_name,alias,alias_key,character,score,created)
                    VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6) RETURNING id
                    """, uid, LimitActorText(actor.Name), name, key, LimitActorText(actor.Character), score, now);
                Audit("player:" + uid, "submit", ArcadeSite, 0, id, name);
            }
            ExecuteContent("""
                INSERT INTO arcade_attempts(uid,attempt,submitted,created) VALUES($p0,$p1,$p2,$p3)
                """, uid, attempt, submitted ? 1 : 0, now);
            return new { ok = true, submitted, mine = ArcadeMine(uid) };
        });
    }

    private void RetireArcadeScore(long id, long now) =>
        ExecuteContent("UPDATE arcade_scores SET active=0,retired=$p1 WHERE id=$p0", id, now);

    public object ArcadeRename(SiteActor actor, long id, string alias)
    {
        var uid = ArcadeUid(actor);
        var name = ArcadeAlias(alias);
        var key = ArcadeAliasKey(name);
        return InContentTransaction(() =>
        {
            DemandArcadePublication(uid);
            if (GetArcadeScore(uid) is not { } current || current.Id != id)
                throw new ArgumentException("not_found");
            // Only a hidden result can be re-signed without achieving a new best.
            if (!current.Hidden)
                throw new ArgumentException("forbidden");
            DemandUnmoderatedArcadeAlias(uid, key);
            ClaimArcadeAlias(key, id);
            RetireArcadeScore(id, Now);
            var replacement = Number("""
                INSERT INTO arcade_scores(owner_uid,owner_name,alias,alias_key,character,score,created,earned)
                SELECT owner_uid,owner_name,$p1,$p2,character,score,created,COALESCE(earned,id) FROM arcade_scores
                WHERE id=$p0 RETURNING id
                """, id, name, key);
            Audit("player:" + uid, "rename", ArcadeSite, 0, replacement, $"#{id} / {name}");
            return new { ok = true, mine = ArcadeMine(uid) };
        });
    }

    public object ArcadeReport(SiteActor actor, long id, string reason)
    {
        var uid = ArcadeUid(actor);
        if (reason == null)
            throw new ArgumentException("invalid_reason");
        var body = new SiteRequest("report", Text: reason).Body();
        return InContentTransaction(() =>
        {
            if (Number($"""
                SELECT 1 FROM arcade_scores WHERE id=$p0 AND {ArcadeVisible}
                """, id) != 1)
                throw new ArgumentException("not_found");
            if (ExecuteContent("""
                INSERT INTO arcade_reported(score_id,actor_uid) VALUES($p0,$p1)
                ON CONFLICT(score_id,actor_uid) DO NOTHING
                """, id, uid) == 0)
                throw new ArgumentException("already_done");
            ExecuteContent("""
                INSERT INTO arcade_reports(score_id,actor_uid,actor_name,reason,created)
                VALUES($p0,$p1,$p2,$p3,$p4)
                """, id, uid, LimitActorText(actor.Name), body, Now);
            Audit("player:" + uid, "report", ArcadeSite, 0, id, body);
            return new { ok = true };
        });
    }
}
