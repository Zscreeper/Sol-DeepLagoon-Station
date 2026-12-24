using System.Buffers;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Persistence;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed record SiteIdentity(int Site, long Id, string Login, int Revision);
public sealed record SiteActor(string Uid, string Name, string Character);

public sealed partial class LagoonSitesStore : IDisposable
{
    private const int AccountPageSize = 20;
    private const int PasswordIterations = 600_000;
    private const int MaxPasswordLength = 128;
    private const int ResetLifetimeSeconds = 15 * 60;
    private const int MaxPendingDatabaseOperations = 1024;
    private static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(32);

    private readonly string _databasePath;
    private readonly SerialPersistenceQueue _queue = new();
    private readonly SemaphoreSlim _passwordWorkers = new(Math.Clamp(Environment.ProcessorCount / 4, 1, 2));
    private readonly AccountThrottle _accountThrottle = new();
    private SqliteConnection _db = null!;
    private int _pendingDatabaseOperations;
    private int _disposed;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public LagoonSitesStore(string databasePath, long photoCapacity = DefaultPhotoCapacity, TubeOptions? tubeOptions = null)
    {
        _databasePath = databasePath;
        _photoCapacity = Math.Max(0, photoCapacity);
        _tubeOptions = tubeOptions;
    }

    public async Task<T> Run<T>(Func<T> work)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Increment(ref _pendingDatabaseOperations) > MaxPendingDatabaseOperations)
        {
            Interlocked.Decrement(ref _pendingDatabaseOperations);
            throw new ArgumentException("busy");
        }

        try
        {
            return await _queue.Enqueue(() =>
            {
                EnsureAccountSchema();
                return work();
            }).ConfigureAwait(false);
        }
        catch (SqliteException e) when (e.SqliteErrorCode == 19 && e.Message.Contains("extra_quota", StringComparison.Ordinal))
        {
            throw new ArgumentException("extra_quota");
        }
        finally
        {
            Interlocked.Decrement(ref _pendingDatabaseOperations);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _queue.Dispose();
        _db?.Dispose();
    }

    private void EnsureAccountSchema()
    {
        if (_db != null)
            return;

#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#endif
        if (_databasePath != ":memory:")
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_databasePath))!);

        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Pooling = false,
            DefaultTimeout = 2,
            ForeignKeys = true,
        }.ToString());
        try
        {
            _db.Open();
            _db.CreateFunction<string, string, bool>("lagoon_contains",
                static (value, query) => value.Contains(query, StringComparison.OrdinalIgnoreCase), isDeterministic: true);
            // SQLite REPLACE must also fire the deletion side of the media counters.
            AccountExecute("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA recursive_triggers=ON;");
            InContentTransaction(() =>
            {
                AccountExecute("""
                    CREATE TABLE IF NOT EXISTS accounts (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        site INTEGER NOT NULL CHECK(site BETWEEN 12 AND 15),
                        login TEXT NOT NULL,
                        login_key TEXT NOT NULL,
                        owner_uid TEXT NOT NULL,
                        owner_name TEXT NOT NULL,
                        owner_character TEXT NOT NULL,
                        created INTEGER NOT NULL,
                        revision INTEGER NOT NULL DEFAULT 1,
                        password_hash BLOB,
                        password_salt BLOB,
                        password_iterations INTEGER NOT NULL,
                        reset_digest BLOB,
                        reset_expires INTEGER,
                        UNIQUE(site, login_key),
                        CHECK((password_hash IS NULL) = (password_salt IS NULL)),
                        CHECK((reset_digest IS NULL) = (reset_expires IS NULL))
                    );
                    CREATE INDEX IF NOT EXISTS lagoon_accounts_site_id ON accounts(site, id);
                    CREATE TABLE IF NOT EXISTS lagoon_site_audit (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        at INTEGER NOT NULL,
                        actor TEXT NOT NULL,
                        action TEXT NOT NULL,
                        site INTEGER NOT NULL,
                        account_id INTEGER NOT NULL,
                        item_id INTEGER NOT NULL,
                        details TEXT NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS lagoon_site_audit_site_id ON lagoon_site_audit(site, id);
                    CREATE INDEX IF NOT EXISTS lagoon_site_audit_at ON lagoon_site_audit(at);
                    """);
                InitializeContent();
                InitWorkshop();
                InitDrive();
                InitProperty();
                InitializeExtraStorage();
                return true;
            });
            RecoverTube();
        }
        catch
        {
            _db.Dispose();
            _db = null!;
            throw;
        }
    }

    public async Task<SiteIdentity> Authenticate(int site, string action, string login, string password, string code,
        SiteActor actor, Func<bool>? stillConnected = null)
    {
        if (site is < 12 or > 15)
            throw new ArgumentException("invalid_site");
        if (action is not ("register" or "login" or "reset"))
            throw new ArgumentException("invalid_action");
        if (actor == null || string.IsNullOrWhiteSpace(actor.Uid) || actor.Uid.Length > 128)
            throw new ArgumentException("invalid_actor");

        login = login?.Trim() ?? string.Empty;
        var loginKey = login.Length is >= 3 and <= 32 && login.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
            ? login.ToUpperInvariant()
            : string.Empty;
        if (!_passwordWorkers.Wait(0))
            throw new ArgumentException("busy");

        try
        {
            if (!_accountThrottle.TryTake(actor.Uid, action, site, loginKey))
                throw new ArgumentException("rate_limited");

            return await AuthenticateAccepted(site, action, login, loginKey, password, code, actor, stillConnected).ConfigureAwait(false);
        }
        finally
        {
            _passwordWorkers.Release();
        }
    }

    private async Task<SiteIdentity> AuthenticateAccepted(int site, string action, string login, string loginKey,
        string password, string code, SiteActor actor, Func<bool>? stillConnected)
    {
        void CheckSession()
        {
            if (stillConnected?.Invoke() == false)
                throw new ArgumentException("offline");
        }

        try
        {
            if (loginKey.Length == 0)
                throw new ArgumentException("invalid_login");
            if (!ValidPassword(password, action == "login" ? 1 : 12))
                throw new ArgumentException(action == "login" ? "invalid_credentials" : "invalid_password");

            if (action == "register")
            {
                var (salt, hash) = await NewPassword(password).ConfigureAwait(false);
                return await Run(() =>
                {
                    CheckSession();
                    return Register(site, login, loginKey, actor, salt, hash);
                }).ConfigureAwait(false);
            }

            var account = await Run(() => ReadAccount(site, loginKey)).ConfigureAwait(false);
            if (action == "login")
            {
                var hash = await DerivePassword(password, account?.Salt ?? DummySalt,
                    account?.Iterations ?? PasswordIterations).ConfigureAwait(false);
                var verified = account?.Hash != null && CryptographicOperations.FixedTimeEquals(hash, account.Hash);
                CryptographicOperations.ZeroMemory(hash);
                if (!verified || account == null)
                    throw new ArgumentException("invalid_credentials");

                return await Run(() => InContentTransaction(() =>
                {
                    CheckSession();
                    if (!IsCurrent(account.Identity))
                        throw new ArgumentException("invalid_credentials");

                    AuditActor(actor, "login", account.Identity);
                    return account.Identity;
                })).ConfigureAwait(false);
            }

            var digest = ResetDigest(code);
            if (account == null || !MatchesReset(account, actor, digest))
                throw new ArgumentException("invalid_reset");

            var (newSalt, newHash) = await NewPassword(password).ConfigureAwait(false);
            return await Run(() =>
            {
                CheckSession();
                return RedeemReset(site, loginKey, actor, digest!, account.Identity.Revision, newSalt, newHash);
            }).ConfigureAwait(false);
        }
        catch (ArgumentException error) when (error.Message is "invalid_login" or "invalid_password" or
            "invalid_credentials" or "invalid_reset" or "login_taken")
        {
            var details = JsonSerializer.Serialize(new
            {
                name = LimitActorText(actor.Name),
                character = LimitActorText(actor.Character),
                outcome = error.Message,
            });
            await Run(() =>
            {
                Audit(actor.Uid, action + "_failed", site, 0, 0, details);
                return true;
            }).ConfigureAwait(false);
            throw;
        }
    }

    private static bool ValidPassword(string password, int minimum)
    {
        if (password == null || password.Length < minimum || password.Length > MaxPasswordLength * 2)
            return false;

        var remaining = password.AsSpan();
        var length = 0;
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out var consumed) != OperationStatus.Done || ++length > MaxPasswordLength)
                return false;

            remaining = remaining[consumed..];
        }

        return length >= minimum;
    }

    private static Task<byte[]> DerivePassword(string password, byte[] salt, int iterations) =>
        Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32));

    private static async Task<(byte[] Salt, byte[] Hash)> NewPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        return (salt, await DerivePassword(password, salt, PasswordIterations).ConfigureAwait(false));
    }

    private SiteIdentity Register(int site, string login, string loginKey, SiteActor actor, byte[] salt, byte[] hash) =>
        InContentTransaction(() =>
        {
            using var command = AccountCommand("""
                INSERT INTO accounts (site, login, login_key, owner_uid, owner_name, owner_character, created,
                                      password_hash, password_salt, password_iterations)
                VALUES ($site, $login, $key, $uid, $name, $character, $at, $hash, $salt, $iterations)
                ON CONFLICT(site, login_key) DO NOTHING RETURNING id
                """, ("$site", site), ("$login", login), ("$key", loginKey), ("$uid", actor.Uid),
                ("$name", LimitActorText(actor.Name)), ("$character", LimitActorText(actor.Character)), ("$at", Now),
                ("$salt", salt), ("$hash", hash), ("$iterations", PasswordIterations));
            if (command.ExecuteScalar() is not long id)
                throw new ArgumentException("login_taken");

            var identity = new SiteIdentity(site, id, login, 1);
            AuditActor(actor, "register", identity);
            return identity;
        });

    private sealed record AccountSecrets(SiteIdentity Identity, string OwnerUid, byte[]? Hash, byte[]? Salt,
        int Iterations, byte[]? ResetDigest, long ResetExpires);

    private AccountSecrets? ReadAccount(int site, string loginKey)
    {
        using var command = AccountCommand("""
            SELECT id, login, revision, owner_uid, password_hash, password_salt, password_iterations, reset_digest, reset_expires
            FROM accounts WHERE site = $site AND login_key = $key
            """, ("$site", site), ("$key", loginKey));
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;

        return new AccountSecrets(new SiteIdentity(site, reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2)),
            reader.GetString(3), ReadBlob(reader, 4), ReadBlob(reader, 5), reader.GetInt32(6), ReadBlob(reader, 7),
            reader.IsDBNull(8) ? 0 : reader.GetInt64(8));
    }

    private static byte[]? ReadBlob(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetFieldValue<byte[]>(column);

    private static byte[]? ResetDigest(string code)
    {
        code = code?.Trim() ?? string.Empty;
        return code.Length == 32 && code.All(char.IsAsciiHexDigit)
            ? SHA256.HashData(Encoding.ASCII.GetBytes(code.ToUpperInvariant()))
            : null;
    }

    private static bool MatchesReset(AccountSecrets account, SiteActor actor, byte[]? digest) =>
        account.OwnerUid == actor.Uid && account.ResetExpires > Now && account.ResetDigest != null && digest != null &&
        CryptographicOperations.FixedTimeEquals(account.ResetDigest, digest);

    public string IssueReset(long accountId, string moderator) => InContentTransaction(() =>
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        using var command = AccountCommand("""
            UPDATE accounts SET password_hash = NULL, password_salt = NULL, revision = revision + 1,
                                reset_digest = $digest, reset_expires = $expires
            WHERE id = $id AND owner_uid <> 'system:caelestinus-news' RETURNING site
            """, ("$digest", ResetDigest(code)!), ("$expires", Now + ResetLifetimeSeconds), ("$id", accountId));
        if (command.ExecuteScalar() is not long site)
            throw new ArgumentException("account_not_found");

        Audit(moderator, "reset_issued", (int) site, accountId, 0, string.Empty);
        return code;
    });

    private SiteIdentity RedeemReset(int site, string loginKey, SiteActor actor, byte[] digest, int previousRevision, byte[] salt, byte[] hash) =>
        InContentTransaction(() =>
        {
            var account = ReadAccount(site, loginKey);
            if (account == null || account.Identity.Revision != previousRevision || !MatchesReset(account, actor, digest))
                throw new ArgumentException("invalid_reset");

            var identity = account.Identity with { Revision = checked(previousRevision + 1) };
            AccountExecute("""
                UPDATE accounts SET password_hash = $hash, password_salt = $salt, password_iterations = $iterations,
                                    revision = $revision, reset_digest = NULL, reset_expires = NULL WHERE id = $id
                """, ("$hash", hash), ("$salt", salt), ("$iterations", PasswordIterations),
                ("$revision", identity.Revision), ("$id", identity.Id));
            AuditActor(actor, "reset", identity);
            return identity;
        });

    public bool IsCurrent(SiteIdentity identity)
    {
        using var command = AccountCommand("""
            SELECT 1 FROM accounts WHERE site = $site AND id = $id AND revision = $revision AND password_hash IS NOT NULL
            """, ("$site", identity.Site), ("$id", identity.Id), ("$revision", identity.Revision));
        return command.ExecuteScalar() != null;
    }

    public void Event(string actor, string action, SiteIdentity identity) =>
        Audit(actor, action, identity.Site, identity.Id, 0, string.Empty);

    private void AuditActor(SiteActor actor, string action, SiteIdentity identity) =>
        Audit(actor.Uid, action, identity.Site, identity.Id, 0, JsonSerializer.Serialize(new
        {
            name = LimitActorText(actor.Name),
            character = LimitActorText(actor.Character),
        }));

    private static string LimitActorText(string? value) => (value ?? string.Empty)[..Math.Min(value?.Length ?? 0, 128)];

    private void Audit(string actor, string action, int site, long accountId, long itemId, string details) =>
        AccountExecute("""
            INSERT INTO lagoon_site_audit (at, actor, action, site, account_id, item_id, details)
            VALUES ($at, $actor, $action, $site, $account, $item, $details)
            """, ("$at", Now), ("$actor", actor), ("$action", action), ("$site", site), ("$account", accountId),
            ("$item", itemId), ("$details", details));

    public void PruneAudit(long cutoff) => AccountExecute("DELETE FROM lagoon_site_audit WHERE at < $cutoff", ("$cutoff", cutoff));

    private SqliteCommand AccountCommand(string sql, params (string Key, object Value)[] parameters)
    {
        var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (key, value) in parameters)
            command.Parameters.AddWithValue(key, value);

        return command;
    }

    private void AccountExecute(string sql, params (string Key, object Value)[] parameters)
    {
        using var command = AccountCommand(sql, parameters);
        command.ExecuteNonQuery();
    }
}
