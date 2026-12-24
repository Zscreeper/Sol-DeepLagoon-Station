using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    // Count only new authoring payloads. A photo referenced from an existing site or
    // Drive is already charged to that store. Indexes and WAL use the separate reserve.
    private void InitializeExtraStorage()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS plus_usage (kind TEXT PRIMARY KEY, bytes INTEGER NOT NULL CHECK(bytes>=0));
            """);
        Track("plus_pages", "title","body");
        Track("plus_scenes", "name","caption","logo","ticker");
        Track("plus_clubs", "brand","name");
        Track("plus_guestbook_entries", "body","name");
        Track("plus_property_presets", "name","data");
        Track("plus_polls", "question");
        Track("plus_lists", "title");
        Track("tw_work", "body");
        Track("dl_scheduled","body");
        Track("dl_business","greeting","hours","card","prices","auto_text");
        Track("dl_business_templates","label","body");

        void Track(string table, params string[] fields)
        {
            // Identifiers are constants above. Temporary triggers bind the current server's quota
            // to this connection without writing a production or test profile into the database.
            string Size(string prefix) => string.Join("+",fields.Select(x=>$"coalesce(length(CAST({prefix}{x} AS BLOB)),0)"));
            if (Number("SELECT 1 FROM plus_usage WHERE kind=$p0",table)==0)
                ExecuteContent($"INSERT INTO plus_usage(kind,bytes) SELECT $p0,coalesce(sum({Size("")}),0) FROM {table}",table);
            var added=Size("NEW.");
            var removed=Size("OLD.");
            var guard=$"SELECT CASE WHEN (SELECT sum(bytes) FROM plus_usage)>{ExtraCapacity} THEN raise(ABORT,'extra_quota') END;";
            ExecuteContent($"""
                CREATE TEMP TRIGGER {table}_quota_ins AFTER INSERT ON {table} BEGIN
                    UPDATE plus_usage SET bytes=bytes+({added}) WHERE kind='{table}';
                    {guard}
                END;
                CREATE TEMP TRIGGER {table}_quota_del AFTER DELETE ON {table} BEGIN
                    UPDATE plus_usage SET bytes=bytes-({removed}) WHERE kind='{table}';
                END;
                CREATE TEMP TRIGGER {table}_quota_up AFTER UPDATE OF {string.Join(",",fields)} ON {table} BEGIN
                    UPDATE plus_usage SET bytes=bytes+({added})-({removed}) WHERE kind='{table}';
                    SELECT CASE WHEN ({added})>({removed}) AND (SELECT sum(bytes) FROM plus_usage)>{ExtraCapacity}
                        THEN raise(ABORT,'extra_quota') END;
                END;
                """);
        }
    }
}
