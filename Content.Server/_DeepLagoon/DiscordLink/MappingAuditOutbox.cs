using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Content.Server._DeepLagoon.DiscordLink;

internal sealed record MappingAuditItem(string Kind, string Prototype, int Count, string? Location = null);
internal sealed record MappingAuditEvent(Guid Id, DateTime Time, int Round, string Actor, Guid ActorId,
    string Action, MappingAuditItem[] Items, string? Grid = null, string? Owner = null,
    int Added = 0, int Removed = 0, int Changed = 0);

/// <summary>Separate from the identity database. Reads never consume a message.</summary>
internal sealed class MappingAuditOutbox
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _connection;

    public MappingAuditOutbox(string path)
    {
        _connection = new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 1 }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS pending(id TEXT PRIMARY KEY, payload TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    public void Add(MappingAuditEvent entry)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO pending(id,payload) VALUES ($id,$payload)";
        cmd.Parameters.AddWithValue("$id", entry.Id.ToString());
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(entry, Json));
        cmd.ExecuteNonQuery();
    }

    public List<JsonElement> Pending()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT payload FROM pending ORDER BY rowid LIMIT 20";
        using var rows = cmd.ExecuteReader();
        List<JsonElement> events = [];
        var length = 0;
        while (rows.Read())
        {
            var payload = rows.GetString(0);
            length += payload.Length;
            if (events.Count > 0 && length > 256 * 1024)
                break;
            events.Add(JsonSerializer.Deserialize<JsonElement>(payload));
        }
        return events;
    }

    public void Acknowledge(Guid[] ids)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        var parameters = ids.Select((id, i) => cmd.Parameters.AddWithValue("$id" + i, id.ToString()).ParameterName).ToArray();
        cmd.CommandText = $"DELETE FROM pending WHERE id IN ({string.Join(",", parameters)})";
        cmd.ExecuteNonQuery();
    }
}
