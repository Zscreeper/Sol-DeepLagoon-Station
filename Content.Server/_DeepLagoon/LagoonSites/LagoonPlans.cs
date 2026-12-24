using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Robust.Shared.Configuration;

namespace Content.Server._DeepLagoon.LagoonSites;

[CVarDefs]
public sealed class LagoonPlanCVars
{
    public static readonly CVarDef<bool> Test = CVarDef.Create("lagoon.test_storage", false, CVar.SERVERONLY);
    public static readonly CVarDef<int> Disk = CVarDef.Create("lagoon.storage_gb", 300, CVar.SERVERONLY);
    public static readonly CVarDef<int> Drive = CVarDef.Create("lagoon.drive_gb", 70, CVar.SERVERONLY);
    public static readonly CVarDef<int> Extra = CVarDef.Create("lagoon.extra_gb", 10, CVar.SERVERONLY);
    public static readonly CVarDef<string> Rules = CVarDef.Create("lagoon.plan_rules", "{}", CVar.SERVERONLY);
}

// Prices and level tables are server configuration, never supplied by a client.
internal sealed class LagoonPlans
{
    internal readonly record struct Allocation(long Drive, long Extra, long Reserve);
    internal static Allocation Storage(long disk,long photos,long archive,long drive,long extra,bool test)
    {
        // 5 GiB News, 4 GiB Breddit, 6 GiB DLChat, 1 GiB wallpaper, 256 MiB HTML.
        var fixedBytes = photos + (16L << 30) + (256L << 20) + archive;
        var available = disk - fixedBytes - 20_000_000_000L;
        if (available < 0 || photos<0 || archive<0 || drive<0 || extra<0)
            throw new InvalidDataException("LagoonNet media quotas exceed the storage budget");
        extra = Math.Min(extra,available);
        drive = Math.Min(drive,available-extra);
        var divisor = test ? 16 : 1;
        return new Allocation(drive/divisor,extra/divisor,(disk-fixedBytes-drive-extra)/divisor);
    }

    internal static readonly Dictionary<string,int> Prices = new(StringComparer.Ordinal)
    {
        ["promote"]=5, ["banner"]=15, ["photo"]=1, ["poster"]=3, ["wallpaper"]=15, ["theme"]=30,
        ["camera"]=40, ["laptop"]=60, ["interior"]=100, ["archive"]=150, ["domain"]=50, ["slot"]=50
    };
    private readonly Dictionary<string,int[]> _limits;
    internal LagoonPlans(string json = "{}")
    {
        _limits = JsonSerializer.Deserialize<Dictionary<string,int[]>>(json) ?? throw new InvalidDataException("lagoon.plan_rules");
        foreach (var (key, values) in _limits)
        {
            if (string.IsNullOrWhiteSpace(key) || values == null || values.Length != (Prices.ContainsKey(key) ? 1 : 5) ||
                values.Any(x => x < 0 || x > 100_000) || Prices.ContainsKey(key) && values[0] == 0)
                throw new InvalidDataException("Invalid Lagoon plan setting: " + key);
        }
    }

    internal int Price(string key) => !Prices.ContainsKey(key) ? throw SiteRequest.Invalid() :
        _limits.TryGetValue(key, out var value) ? value[0] : Prices[key];

    internal int Limit(string key, int tier, params int[] defaults)
    {
        var values = _limits.GetValueOrDefault(key, defaults);
        return values[Math.Clamp(tier, 0, values.Length - 1)];
    }
}

public sealed partial record SiteRequest
{
    private SiteRequest ValidateWorkshop(bool control)
    {
        if (control || Request <= 0 || Action is not { Length: > 0 and <= 24 } || Uid != "" || ActorName != "" ||
            Text == null || Encoding.UTF8.GetByteCount(Text) > 12288 || Id < 0 || Offset < 0 || File < -1 ||
            Before < 0 || After < 0 || Slot < 0 || Version < 0 || Category < 0 || ReplyId < 0 ||
            Target is not { Length: <= 128 } || Query is not { Length: <= 120 } || Title is not { Length: <= 128 } ||
            Target.Any(char.IsControl) || Title.Any(char.IsControl) || Query.Any(char.IsControl) ||
            Address is not { Length: <= 80 } || Kind is not { Length: <= 32 } || Nonce is not { Length: <= 64 } ||
            Token is not { Length: <= 128 } || Bio is not { Length: <= 600 } || Display is not { Length: <= 96 } ||
            Photos is { Length: > 8 } || Videos is { Length: > 16 } ||
            !(Action.StartsWith("room_", StringComparison.Ordinal) || Action.StartsWith("drive_", StringComparison.Ordinal) || Action.StartsWith("property_", StringComparison.Ordinal) || Action is
               "home" or "buy" or "org_create" or "org_invite" or "org_accept" or "org_remove" or "org_leave" or
               "org_boost" or "org_design" or "org_emoji" or "site_design" or "browser_theme" or "app_icon" or "gift" or "collect" or "style" or "page_save" or "page_open" or
               "page_release" or "page_remove" or "page_link" or "page_member" or "page_team" or "page_read" or "page_list" or
               "tube_studio" or "tube_audience" or "tube_style" or "tube_scene" or "tube_playlist" or "tube_item" or "tube_air" or
               "tube_team" or "tube_poll" or "tube_vote" or "tube_switch" or "tube_view" or "tube_bind" or
               "gallery" or "exhibit" or "org_list" or "org_join" or "org_members" or "org_brand" or "purchase"))
            throw Invalid();
        return this;
    }
}

public sealed partial class LagoonSitesStore
{
    internal LagoonPlans Plans { get; init; } = new();
    internal bool SmallStorage { get; init; }
    internal long DriveCapacity { get; init; } = 70_000_000_000L;
    internal long ExtraCapacity { get; init; } = 10_000_000_000L;
    internal long MediaLimit(long capacity) => SmallStorage ? capacity / 16 : capacity;
    internal int PremiumLimit(string key, int tier, params int[] defaults) => Plans.Limit(key, tier, defaults);
    internal int OwnerTier(long accountId) => (int) Number("""
        SELECT CASE WHEN p.until > $p1 THEN p.tier ELSE 0 END
        FROM accounts a JOIN plus_access p ON p.uid=a.owner_uid WHERE a.id=$p0
        """, accountId, Now);
    internal int UserTier(string uid) => (int) Number("SELECT tier FROM plus_access WHERE uid=$p0 AND until>$p1",uid,Now);
    internal void UpdateAccess(string uid, int tier, long until, long tenure)
    {
        ExecuteContent("""
            INSERT INTO plus_access(uid,tier,until,tenure) VALUES($p0,$p1,$p2,$p3)
            ON CONFLICT(uid) DO UPDATE SET tier=excluded.tier,until=excluded.until,tenure=max(tenure,excluded.tenure)
            WHERE tier<>excluded.tier OR until<>excluded.until OR tenure<excluded.tenure
            """,uid, Math.Clamp(tier,0,4),until,Math.Max(0,tenure));
    }
}
