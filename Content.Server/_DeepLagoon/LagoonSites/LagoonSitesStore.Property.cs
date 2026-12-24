using System.Linq;
using System.Text.Json;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    internal readonly record struct PropertyScope(string Owner, int Profile, string Kind, string Property);
    internal sealed record PropertyClubBrand(long Id, string Name, string Brand, int Color);

    internal bool CanUseInteriorKit(string owner, int tier, int index) =>
        index >= 0 && index < Styles.Length && (tier >= 4 || tier >= 2 && index < 6 || CanWear(owner, "interior", Styles[index]));

    internal int[] PropertyInteriorKits(string owner, int tier) => Enumerable.Range(0, Styles.Length)
        .Where(index => CanUseInteriorKit(owner, tier, index)).ToArray();

    internal PropertyClubBrand[] PropertyClubBrands(string member, long id = 0) => ContentRows("""
        SELECT club.id,club.name,club.brand,club.color
        FROM plus_members membership JOIN plus_clubs club ON club.id=membership.club
        JOIN plus_access lease ON lease.uid=club.owner
        WHERE membership.uid=$p0 AND membership.role>0 AND club.rank>0 AND lease.tier=4 AND lease.until>$p1
          AND ($p2=0 OR club.id=$p2)
        ORDER BY club.name LIMIT 80
        """, row => new PropertyClubBrand(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetInt32(3)),
        member, Now, id).Cast<PropertyClubBrand>().ToArray();

    internal void InitProperty()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS plus_property_presets (
                uid TEXT NOT NULL, profile INTEGER NOT NULL, kind TEXT NOT NULL, property TEXT NOT NULL,
                slot INTEGER NOT NULL, name TEXT NOT NULL, data TEXT NOT NULL,
                PRIMARY KEY(uid,profile,kind,property,slot)
            );
            CREATE TABLE IF NOT EXISTS plus_guestbooks (
                owner TEXT NOT NULL, apartment TEXT NOT NULL, enabled INTEGER NOT NULL,
                PRIMARY KEY(owner,apartment)
            );
            CREATE TABLE IF NOT EXISTS plus_guestbook_entries (
                id INTEGER PRIMARY KEY AUTOINCREMENT, owner TEXT NOT NULL, apartment TEXT NOT NULL,
                visitor TEXT NOT NULL, profile INTEGER NOT NULL, name TEXT NOT NULL, body TEXT NOT NULL, at INTEGER NOT NULL,
                UNIQUE(owner,apartment,visitor,profile)
            );
            """);
    }

    internal object ListPropertyPresets(PropertyScope scope) => ContentRows("""
        SELECT slot,name FROM plus_property_presets WHERE uid=$p0 AND profile=$p1 AND kind=$p2 AND property=$p3 ORDER BY slot
        """, r => new { slot = r.GetInt32(0), title = r.GetString(1) }, scope.Owner, scope.Profile, scope.Kind, scope.Property);

    internal T ReadPropertyPreset<T>(PropertyScope scope, int slot) =>
        JsonSerializer.Deserialize<T>(PlusString("""
            SELECT data FROM plus_property_presets WHERE uid=$p0 AND profile=$p1 AND kind=$p2 AND property=$p3 AND slot=$p4
            """, scope.Owner, scope.Profile, scope.Kind, scope.Property, slot) ?? throw new ArgumentException("not_found"))
        ?? throw new ArgumentException("invalid_request");

    internal object WritePropertyPreset<T>(PropertyScope scope, int slot, string title, T preset, string action, Func<bool> alive)
    {
        var data = JsonSerializer.Serialize(preset);
        return InContentTransaction(() =>
        {
            if (!alive()) throw new ArgumentException("offline");
            ExecuteContent("""
                INSERT INTO plus_property_presets VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)
                ON CONFLICT(uid,profile,kind,property,slot) DO UPDATE SET name=excluded.name,data=excluded.data
                """, scope.Owner, scope.Profile, scope.Kind, scope.Property, slot, title, data);
            Audit(scope.Owner, action, 20, 0, 0, "");
            return ListPropertyPresets(scope);
        });
    }

    internal object DeletePropertyPreset(PropertyScope scope, int slot, string action, Func<bool> alive)
    {
        return InContentTransaction(() =>
        {
            if (!alive()) throw new ArgumentException("offline");
            if (ExecuteContent("""
                DELETE FROM plus_property_presets WHERE uid=$p0 AND profile=$p1 AND kind=$p2 AND property=$p3 AND slot=$p4
                """, scope.Owner, scope.Profile, scope.Kind, scope.Property, slot) != 0)
                Audit(scope.Owner, action, 20, 0, 0, "");
            return ListPropertyPresets(scope);
        });
    }

    internal object Guestbook(string owner, string apartment, bool ownerView)
    {
        var enabled = Number("SELECT enabled FROM plus_guestbooks WHERE owner=$p0 AND apartment=$p1", owner, apartment) != 0;
        return new
        {
            enabled,
            entries = enabled || ownerView ? ContentRows("""
                SELECT id,name,body,at FROM plus_guestbook_entries WHERE owner=$p0 AND apartment=$p1 ORDER BY at DESC LIMIT 100
                """, r => new { id = r.GetInt64(0), name = r.GetString(1), text = r.GetString(2), at = r.GetInt64(3) }, owner, apartment) : null,
        };
    }

    internal object ChangeGuestbook(string owner, string apartment, string visitor, int profile, string visitorName,
        SiteRequest command, Func<bool> alive)
    {
        return InContentTransaction(() =>
        {
            if (!alive()) throw new ArgumentException("offline");
            switch (command.Action)
            {
                case "property_guest_enable" when visitor == owner:
                    ExecuteContent("INSERT OR REPLACE INTO plus_guestbooks VALUES($p0,$p1,$p2)", owner, apartment, command.Enabled);
                    break;
                case "property_guest_delete" when visitor == owner:
                    ExecuteContent("DELETE FROM plus_guestbook_entries WHERE owner=$p0 AND apartment=$p1 AND id=$p2",
                        owner, apartment, command.Id);
                    break;
                case "property_guest_write":
                    if (Number("SELECT enabled FROM plus_guestbooks WHERE owner=$p0 AND apartment=$p1", owner, apartment) == 0)
                        throw new ArgumentException("forbidden");
                    var message = command.Text.Trim();
                    if (message.Length is < 1 or > 400 || message.Any(char.IsControl)) throw SiteRequest.Invalid();
                    if (Number("SELECT count(*) FROM plus_guestbook_entries WHERE owner=$p0 AND apartment=$p1", owner, apartment) >= 100 &&
                        Number("SELECT id FROM plus_guestbook_entries WHERE owner=$p0 AND apartment=$p1 AND visitor=$p2 AND profile=$p3",
                            owner, apartment, visitor, profile) == 0)
                        throw new ArgumentException("property_limit");
                    ExecuteContent("""
                        INSERT INTO plus_guestbook_entries(owner,apartment,visitor,profile,name,body,at) VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)
                        ON CONFLICT(owner,apartment,visitor,profile) DO UPDATE SET name=excluded.name,body=excluded.body,at=excluded.at
                        """, owner, apartment, visitor, profile, visitorName, message, Now);
                    break;
                default:
                    throw SiteRequest.Invalid();
            }
            Audit(visitor, command.Action, 20, 0, 0, "");
            return Guestbook(owner, apartment, visitor == owner);
        });
    }

    internal void AuditProperty(string owner, string action) => Audit(owner, action, 20, 0, 0, "");
}
