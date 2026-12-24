using System.Linq;
using System.Security.Cryptography;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.LagoonSites;

internal readonly record struct AppearanceOwner(Guid User, int Profile);
internal sealed record DesktopPreset(int Slot, int Background, int Accent, int Windows, int Icons, bool Motion);
internal sealed record DesktopAppearance(int Version, int Active, bool Shuffle, DesktopPreset[] Presets);
internal sealed record DesktopCollectionOverride(int wallpaper, int theme);

public sealed partial class LagoonSitesStore
{
    internal long WallpaperCapacity { get; init; } = 1L << 30;

    private void InitializeAppearance() => ExecuteContent("""
        CREATE TABLE IF NOT EXISTS os_desktops(
            owner TEXT NOT NULL, profile INTEGER NOT NULL, revision INTEGER NOT NULL,
            active INTEGER NOT NULL, shuffle INTEGER NOT NULL,
            PRIMARY KEY(owner, profile)
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS os_images(
            id INTEGER PRIMARY KEY, digest BLOB NOT NULL UNIQUE, photo BLOB NOT NULL
        );
        CREATE TABLE IF NOT EXISTS os_appearance_fallbacks(
            owner TEXT NOT NULL, profile INTEGER NOT NULL, tier INTEGER NOT NULL,
            revision INTEGER NOT NULL, background INTEGER NOT NULL, accent INTEGER NOT NULL,
            PRIMARY KEY(owner, profile, tier)
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS os_appearance_overrides(
            owner TEXT NOT NULL, profile INTEGER NOT NULL, wallpaper INTEGER NOT NULL, theme INTEGER NOT NULL,
            PRIMARY KEY(owner, profile)
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS os_presets(
            owner TEXT NOT NULL, profile INTEGER NOT NULL, slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 4),
            background INTEGER NOT NULL, accent INTEGER NOT NULL, windows INTEGER NOT NULL,
            icons INTEGER NOT NULL, motion INTEGER NOT NULL, image INTEGER REFERENCES os_images(id),
            PRIMARY KEY(owner, profile, slot)
        ) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS os_image_references ON os_presets(image);
        CREATE TABLE IF NOT EXISTS os_image_usage(id INTEGER PRIMARY KEY CHECK(id=1), bytes INTEGER NOT NULL);
        INSERT OR IGNORE INTO os_image_usage VALUES(1,0);
        CREATE TRIGGER IF NOT EXISTS os_add AFTER INSERT ON os_images BEGIN
            UPDATE os_image_usage SET bytes=bytes+length(new.photo) WHERE id=1;
        END;
        CREATE TRIGGER IF NOT EXISTS os_remove AFTER DELETE ON os_images BEGIN
            UPDATE os_image_usage SET bytes=bytes-length(old.photo) WHERE id=1;
        END;
        """);

    internal long WallpaperBytes() => Number("SELECT bytes FROM os_image_usage WHERE id=1");

    internal DesktopAppearance GetAppearance(AppearanceOwner owner, int tier)
    {
        if (owner.Profile <= 0 || owner.User == Guid.Empty)
            return new(0, 0, false, []);

        var key = owner.User.ToString();
        var fallback = tier < 4 ? ReadAppearanceFallback(key, owner.Profile, tier) : null;
        if (tier <= 0)
            return fallback is { Version: > 0 } free
                ? new(free.Version, 0, false, [new DesktopPreset(0, free.Background, free.Accent, 0, 0, false)])
                : new(0, 0, false, []);
        using var header = ContentCommand("SELECT revision,active,shuffle FROM os_desktops WHERE owner=$p0 AND profile=$p1",
            key, owner.Profile);
        using var row = header.ExecuteReader();
        if (!row.Read())
            return new(0, 0, false, []);

        var presets = new List<DesktopPreset>();
        using var query = ContentCommand("""
            SELECT slot,background,accent,windows,icons,motion FROM os_presets
            WHERE owner=$p0 AND profile=$p1 AND slot<$p2 ORDER BY slot
            """, key, owner.Profile, tier >= 4 ? 5 : 1);
        using var values = query.ExecuteReader();
        while (values.Read())
        {
            var background = values.GetInt32(1);
            var accent = values.GetInt32(2);
            presets.Add(new(values.GetInt32(0), tier < 2 && background == LagoonAppearanceCommand.CustomBackground ? fallback?.Background ?? 0 : background,
                accent >= LagoonAppearanceCommand.AccentCount(tier) ? fallback?.Accent ?? 0 : accent,
                tier >= 3 ? values.GetInt32(3) : 0, tier >= 3 ? values.GetInt32(4) : 0, tier >= 4 && values.GetBoolean(5)));
        }
        return new(row.GetInt32(0), tier >= 4 ? row.GetInt32(1) : 0, tier >= 4 && row.GetBoolean(2), presets.ToArray());
    }

    private (int Version, int Background, int Accent)? ReadAppearanceFallback(string owner, int profile, int tier)
    {
        using var select = ContentCommand("SELECT revision,background,accent FROM os_appearance_fallbacks WHERE owner=$p0 AND profile=$p1 AND tier=$p2",
            owner, profile, tier);
        using var row = select.ExecuteReader();
        return row.Read() ? (row.GetInt32(0), row.GetInt32(1), row.GetInt32(2)) : null;
    }

    private void SaveAppearanceFallback(string owner, int profile, int tier, int version, int background, int accent)
    {
        ExecuteContent("""
            INSERT INTO os_appearance_fallbacks VALUES($p0,$p1,$p2,$p3,$p4,$p5)
            ON CONFLICT(owner,profile,tier) DO UPDATE SET revision=excluded.revision,background=excluded.background,accent=excluded.accent
            """, owner, profile, tier, version, background, accent);
    }

    internal DesktopCollectionOverride? AppearanceOverrides(AppearanceOwner owner)
    {
        using var select = ContentCommand("SELECT wallpaper,theme FROM os_appearance_overrides WHERE owner=$p0 AND profile=$p1",
            owner.User.ToString(), owner.Profile);
        using var row = select.ExecuteReader();
        return row.Read() ? new(row.GetInt32(0), row.GetInt32(1)) : null;
    }

    // Re-check the owner and slot for every download, even for deduplicated images.
    internal byte[] Wallpaper(AppearanceOwner owner, int tier, LagoonAppearanceCommand cmd)
    {
        if (!cmd.Valid(tier) || cmd.Action != LagoonAppearanceAction.Image || owner.Profile <= 0 || owner.User == Guid.Empty)
            throw new ArgumentException("forbidden");
        using var query = ContentCommand("""
            SELECT i.photo FROM os_presets p JOIN os_desktops d USING(owner,profile) JOIN os_images i ON p.image=i.id
            WHERE p.owner=$p0 AND p.profile=$p1 AND p.slot=$p2 AND d.revision=$p3 AND p.background=4
            """, owner.User.ToString(), owner.Profile, cmd.Slot, cmd.Version);
        return VisiblePhoto(query.ExecuteScalar() as byte[]);
    }

    internal DesktopAppearance SaveAppearance(AppearanceOwner owner, int tier, LagoonAppearanceCommand cmd,
        byte[]? jpeg, Func<bool> current)
    {
        if (owner.User == Guid.Empty || owner.Profile <= 0 || !cmd.Valid(tier) ||
            cmd.Action is not (LagoonAppearanceAction.Save or LagoonAppearanceAction.Delete) ||
            jpeg != null && (cmd.Action != LagoonAppearanceAction.Save || cmd.Background != 4 ||
                jpeg.Length is 0 or > DigitalCameraLimits.MaxPhotoBytes || Artwork.Hidden(jpeg)))
            throw new ArgumentException("forbidden");

        var key = owner.User.ToString();
        return InContentTransaction(() =>
        {
            if (!current()) throw new ArgumentException("forbidden");
            var removing = cmd.Action == LagoonAppearanceAction.Delete;
            if (tier <= 0)
            {
                var previousFree = ReadAppearanceFallback(key, owner.Profile, tier)?.Version ?? 0;
                if (previousFree != cmd.Version) throw new ArgumentException("stale");
                SaveAppearanceFallback(key, owner.Profile, tier, checked(previousFree + 1), removing ? 0 : cmd.Background, removing ? 0 : cmd.Accent);
                if (!current()) throw new ArgumentException("forbidden");
                return GetAppearance(owner, tier);
            }

            var previous = GetAppearance(owner, 4);
            if (previous.Version != cmd.Version) throw new ArgumentException("stale");
            var image = Number("SELECT image FROM os_presets WHERE owner=$p0 AND profile=$p1 AND slot=$p2 AND image IS NOT NULL",
                key, owner.Profile, cmd.Slot);
            var prior = previous.Presets.FirstOrDefault(x => x.Slot == cmd.Slot);
            var select = tier == 4 && cmd.Action == LagoonAppearanceAction.Save;
            var active = select ? cmd.Slot : previous.Active;
            var shuffle = select ? cmd.Shuffle : previous.Shuffle;
            var retainWallpaper = tier < 2 && prior?.Background == LagoonAppearanceCommand.CustomBackground;
            var retainAccent = prior != null && prior.Accent >= LagoonAppearanceCommand.AccentCount(tier);
            var retainWindows = tier < 3 && prior != null && (prior.Windows != 0 || prior.Icons != 0);
            var retainMotion = tier < 4 && prior?.Motion == true;
            if (retainWallpaper || retainAccent)
                SaveAppearanceFallback(key, owner.Profile, tier, 0, removing ? 0 : cmd.Background, removing ? 0 : cmd.Accent);
            ExecuteContent("DELETE FROM os_presets WHERE owner=$p0 AND profile=$p1 AND slot=$p2", key, owner.Profile, cmd.Slot);
            if (removing && !retainWallpaper && !retainAccent && !retainWindows && !retainMotion)
            {
                if (active == cmd.Slot)
                    active = previous.Presets.FirstOrDefault(x => x.Slot != cmd.Slot)?.Slot ?? 0;
            }
            else
            {
                var kept = image;
                if (jpeg != null)
                {
                    var digest = SHA256.HashData(jpeg);
                    ExecuteContent("INSERT OR IGNORE INTO os_images(digest,photo) VALUES($p0,$p1)", digest, jpeg);
                    kept = Number("SELECT id FROM os_images WHERE digest=$p0", digest);
                }
                else if (!removing && cmd.Background == LagoonAppearanceCommand.CustomBackground && kept == 0)
                    throw new ArgumentException("missing");

                // Editing colors after a downgrade must not erase the locked parts.
                var background = retainWallpaper ? LagoonAppearanceCommand.CustomBackground : removing ? 0 : cmd.Background;
                var accent = retainAccent ? prior!.Accent : removing ? 0 : cmd.Accent;
                if (background != LagoonAppearanceCommand.CustomBackground) kept = 0;
                ExecuteContent("""
                    INSERT INTO os_presets VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,NULLIF($p8,0))
                    """, key, owner.Profile, cmd.Slot, background, accent,
                    tier >= 3 ? removing ? 0 : cmd.Windows : prior?.Windows ?? 0,
                    tier >= 3 ? removing ? 0 : cmd.Icons : prior?.Icons ?? 0,
                    tier >= 4 ? !removing && cmd.Motion : prior?.Motion ?? false, kept);
            }
            if (image != 0)
                ExecuteContent("DELETE FROM os_images WHERE id=$p0 AND NOT EXISTS(SELECT 1 FROM os_presets WHERE image=$p0)", image);

            // Account for replaced and shared copies in the same transaction.
            if (WallpaperBytes() > WallpaperCapacity)
                throw new ArgumentException("quota");
            if (!current()) throw new ArgumentException("forbidden");
            ExecuteContent("INSERT OR REPLACE INTO os_desktops VALUES($p0,$p1,$p2,$p3,$p4)",
                key, owner.Profile, checked(previous.Version + 1), active, shuffle);
            if (!removing)
                ExecuteContent("INSERT OR REPLACE INTO os_appearance_overrides VALUES($p0,$p1,$p2,$p3)", key,
                    owner.Profile, SelectedStyle(key, owner.Profile, "wallpaper"), SelectedStyle(key, owner.Profile, "theme"));
            return GetAppearance(owner, tier);
        });
    }
}
