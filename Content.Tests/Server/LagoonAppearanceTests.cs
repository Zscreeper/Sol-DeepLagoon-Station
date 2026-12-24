#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonAppearanceTests
{
    private static readonly AppearanceOwner Pilot = new(Guid.NewGuid(), 1);
    private static readonly AppearanceOwner Other = new(Guid.NewGuid(), 1);

    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static byte[] Jpeg(byte shade, int size = 16)
    {
        using var image = new Image<Rgba32>(size, size, new Rgba32(shade, 40, 100));
        using var output = new MemoryStream();
        image.SaveAsJpeg(output);
        return output.ToArray();
    }

    private static LagoonAppearanceCommand Save(int version = 0, int slot = 0, int background = 0, int accent = 0,
        int windows = 0, int icons = 0, bool motion = false, bool shuffle = false) =>
        new(1, LagoonAppearanceAction.Save, slot, background, accent, windows, icons, motion, shuffle, version: version);

    private static LagoonAppearanceCommand Read(int version, int slot = 0) =>
        new(1, LagoonAppearanceAction.Image, slot, version: version);

    private static DesktopAppearance Put(LagoonSitesStore store, AppearanceOwner owner, int tier,
        LagoonAppearanceCommand cmd, byte[]? jpeg = null) =>
        store.SaveAppearance(owner, tier, cmd, jpeg, () => true);

    [Test]
    public async Task PersistsBetweenOpeningsAndKeepsAccountsAndProfilesSeparate()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lagoon-appearance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "appearance.db");
        var otherProfile = Pilot with { Profile = 2 };
        var first = Jpeg(40);
        var second = Jpeg(120);
        try
        {
            using (var store = new LagoonSitesStore(path))
            {
                await store.Run(() =>
                {
                    Assert.That(Put(store, Pilot, 2, Save(background: 4, accent: 1), first).Version, Is.EqualTo(1));
                    Assert.That(Put(store, otherProfile, 2, Save(background: 4, accent: 2), second).Version, Is.EqualTo(1));
                    Assert.That(Put(store, Other, 2, Save(accent: 3)).Version, Is.EqualTo(1));
                    return true;
                });
            }

            using var reopened = new LagoonSitesStore(path);
            await reopened.Run(() =>
            {
                Assert.That(reopened.GetAppearance(Pilot, 2).Presets.Single().Accent, Is.EqualTo(1));
                Assert.That(reopened.GetAppearance(otherProfile, 2).Presets.Single().Accent, Is.EqualTo(2));
                Assert.That(reopened.GetAppearance(Other, 2).Presets.Single().Accent, Is.EqualTo(3));
                Assert.That(reopened.GetAppearance(Pilot with { Profile = 3 }, 2).Presets, Is.Empty);
                Assert.That(reopened.Wallpaper(Pilot, 2, Read(1)), Is.EqualTo(first));
                Assert.That(reopened.Wallpaper(otherProfile, 2, Read(1)), Is.EqualTo(second));
                Assert.Throws<ArgumentException>(() => reopened.Wallpaper(Other, 2, Read(1)));
                Assert.Throws<ArgumentException>(() => reopened.Wallpaper(Pilot with { Profile = 3 }, 2, Read(1)));
                Assert.That(reopened.WallpaperBytes(), Is.EqualTo(first.Length + second.Length));
                return true;
            });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public void CommandsEnforceBoundsAndTierCapabilities()
    {
        Assert.That(new LagoonAppearanceCommand(1, LagoonAppearanceAction.Open).Valid(0), Is.True);
        Assert.That(Save(background: 1, accent: 1).Valid(0), Is.True);
        Assert.That(Save(accent: 2).Valid(0), Is.False);
        Assert.That(Save(background: 2).Valid(0), Is.False);
        Assert.That(Save(background: 3, accent: 4).Valid(1), Is.True);
        Assert.That(Save(background: 4).Valid(1), Is.False);
        Assert.That(Read(0).Valid(1), Is.False);
        Assert.That(new LagoonAppearanceCommand(1, LagoonAppearanceAction.Import).Valid(1), Is.False);
        Assert.That(Save(background: 4).Valid(2), Is.True);
        Assert.That(Read(0).Valid(2), Is.True);
        Assert.That(new LagoonAppearanceCommand(1, LagoonAppearanceAction.Import).Valid(2), Is.True);
        Assert.That(Save(windows: 1, icons: 1).Valid(2), Is.False);
        Assert.That(Save(windows: 2, icons: 2).Valid(3), Is.True);
        Assert.That(Save(motion: true).Valid(3), Is.False);
        Assert.That(Save(shuffle: true).Valid(3), Is.False);
        Assert.That(Save(slot: 1).Valid(3), Is.False);
        Assert.That(Save(slot: 4, motion: true, shuffle: true).Valid(4), Is.True);
        Assert.That(Save(background: 24, accent: 9).Valid(1), Is.True);
        Assert.That(Save(accent: 10).Valid(1), Is.False);
        Assert.That(Save(accent: 19).Valid(2), Is.True);
        Assert.That(Save(accent: 20).Valid(2), Is.False);
        Assert.That(Save(accent: 23).Valid(3), Is.True);
        Assert.That(Save(accent: 23).Valid(4), Is.True);

        foreach (var invalid in new[]
                 {
                     Save(version: -1), Save(slot: -1), Save(slot: 5), Save(background: 25), Save(accent: 24),
                     Save(windows: 3), Save(icons: 3), new LagoonAppearanceCommand(0, LagoonAppearanceAction.Open),
                     new LagoonAppearanceCommand(1, (LagoonAppearanceAction)255),
                     new LagoonAppearanceCommand(1, LagoonAppearanceAction.Save, file: -2),
                     new LagoonAppearanceCommand(1, LagoonAppearanceAction.Save, file: 1),
                 })
        {
            Assert.That(invalid.Valid(4), Is.False);
        }
    }

    [Test]
    public async Task FreeAndLockedAccentsKeepSeparateValuesAndRevisions()
    {
        using var store = new LagoonSitesStore(":memory:");
        var photo = Jpeg(92);
        await store.Run(() =>
        {
            Put(store, Pilot, 4, Save(background: 4, accent: 23, motion: true), photo);
            var free = Put(store, Pilot, 0, Save(background: 1, accent: 1));
            Assert.That(free.Presets.Single(), Is.EqualTo(new DesktopPreset(0, 1, 1, 0, 0, false)));
            Assert.That(store.GetAppearance(Other, 0).Presets, Is.Empty);
            Assert.That(store.GetAppearance(Pilot, 4).Version, Is.EqualTo(1));
            Assert.That(store.GetAppearance(Pilot, 2).Presets.Single().Accent, Is.Zero);
            Assert.That(store.Wallpaper(Pilot, 4, Read(1)), Is.EqualTo(photo));

            var fallback = Put(store, Pilot, 1, Save(1, background: 22, accent: 9));
            Assert.That(fallback.Presets.Single(), Is.EqualTo(new DesktopPreset(0, 22, 9, 0, 0, false)));
            var lowReset = Put(store, Pilot, 1, new(1, LagoonAppearanceAction.Delete, version: 2));
            Assert.That(lowReset.Presets.Single(), Is.EqualTo(new DesktopPreset(0, 0, 0, 0, 0, false)));
            Assert.That(store.GetAppearance(Pilot, 4).Presets.Single(), Is.EqualTo(new DesktopPreset(0, 4, 23, 0, 0, true)));
            var reopenedFree = store.GetAppearance(Pilot, 0);
            Assert.That(reopenedFree.Version, Is.EqualTo(free.Version));
            Assert.That(reopenedFree.Presets, Is.EqualTo(free.Presets));
            Assert.That(store.Wallpaper(Pilot, 4, Read(3)), Is.EqualTo(photo));
            Assert.That(() => Put(store, Pilot, 0, Save(0, accent: 1)), Throws.ArgumentException);
            return true;
        });
    }

    [Test]
    public async Task OldRevisionsAndInvalidatedSessionsCannotReadOrOverwriteWallpaper()
    {
        using var store = new LagoonSitesStore(":memory:");
        var first = Jpeg(80);
        var second = Jpeg(100);
        await store.Run(() =>
        {
            Put(store, Pilot, 2, Save(background: 4), first);
            Assert.That(Assert.Throws<ArgumentException>(() => Put(store, Pilot, 2, Save(), null))!.Message,
                Is.EqualTo("stale"));
            Assert.Throws<ArgumentException>(() => store.Wallpaper(Pilot, 2, Read(0)));
            Assert.That(Assert.Throws<ArgumentException>(() =>
                store.SaveAppearance(Pilot, 2, Save(1, background: 4), second, () => false))!.Message,
                Is.EqualTo("forbidden"));

            var checks = 0;
            Assert.That(Assert.Throws<ArgumentException>(() =>
                store.SaveAppearance(Pilot, 2, Save(1, background: 4), second, () => ++checks == 1))!.Message,
                Is.EqualTo("forbidden"));
            Assert.That(checks, Is.EqualTo(2));
            Assert.That(store.GetAppearance(Pilot, 2).Version, Is.EqualTo(1));
            Assert.That(store.WallpaperBytes(), Is.EqualTo(first.Length));
            Assert.That(store.Wallpaper(Pilot, 2, Read(1)), Is.EqualTo(first));
            return true;
        });
    }

    [Test]
    public async Task WallpaperRetainsAuthorCreditUntilArtworkIsRevoked()
    {
        using var store = new LagoonSitesStore(":memory:");
        var author = new ArtworkCredit(Guid.NewGuid(), new string('A', 64), "Берег", "Ирис");
        var credited = ArtworkCredits.Attach(Jpeg(77), [author]);
        await store.Run(() =>
        {
            var preset = Put(store, Pilot, 2, Save(background: 4), credited);
            Assert.That(ArtworkCredits.Read(store.Wallpaper(Pilot, 2, Read(preset.Version))), Is.EqualTo(new[] { author }));
            store.Artwork.Hide(author.Work, new string('B', 64));
            Assert.That(store.Wallpaper(Pilot, 2, Read(preset.Version)), Is.EqualTo(credited));
            store.Artwork.Hide(author.Work, author.Hash);
            Assert.Throws<ArgumentException>(() => store.Wallpaper(Pilot, 2, Read(preset.Version)));
            Assert.Throws<ArgumentException>(() => Put(store, Other, 2, Save(background: 4), credited));
            Assert.That(store.WallpaperBytes(), Is.EqualTo(credited.Length));
            Assert.That(store.GetAppearance(Other, 2).Version, Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task SharedCopiesAreDeduplicatedAndReplacementCreditsFreedBytesInSameTransaction()
    {
        var first = Jpeg(40, 32);
        var second = Jpeg(120, 32);
        var oversized = Jpeg(220, 256);
        var capacity = Math.Max(first.Length, second.Length);
        Assert.That(oversized.Length, Is.GreaterThan(capacity));
        using var store = new LagoonSitesStore(":memory:") { WallpaperCapacity = capacity };
        await store.Run(() =>
        {
            Put(store, Pilot, 2, Save(background: 4), first);
            Put(store, Other, 2, Save(background: 4), first);
            Assert.That(store.WallpaperBytes(), Is.EqualTo(first.Length));
            Assert.That(Assert.Throws<ArgumentException>(() => Put(store, Pilot, 2, Save(1, background: 4), second))!.Message,
                Is.EqualTo("quota"));
            Assert.That(store.Wallpaper(Pilot, 2, Read(1)), Is.EqualTo(first));
            Assert.That(store.Wallpaper(Other, 2, Read(1)), Is.EqualTo(first));

            Put(store, Other, 2, new(1, LagoonAppearanceAction.Delete, version: 1));
            Assert.That(store.WallpaperBytes(), Is.EqualTo(first.Length));
            Put(store, Pilot, 2, Save(1, background: 4), second);
            Assert.That(store.WallpaperBytes(), Is.EqualTo(second.Length));
            Assert.That(store.Wallpaper(Pilot, 2, Read(2)), Is.EqualTo(second));
            Assert.That(Assert.Throws<ArgumentException>(() => Put(store, Pilot, 2, Save(2, background: 4), oversized))!.Message,
                Is.EqualTo("quota"));
            Assert.That(store.WallpaperBytes(), Is.EqualTo(second.Length));
            Assert.That(store.Wallpaper(Pilot, 2, Read(2)), Is.EqualTo(second));
            Put(store, Pilot, 2, new(1, LagoonAppearanceAction.Delete, version: 2));
            Assert.That(store.WallpaperBytes(), Is.Zero);
            return true;
        });
    }

    [Test]
    public async Task FivePresetsAndLockedOptionsSurviveDowngradeAndReturn()
    {
        using var store = new LagoonSitesStore(":memory:");
        var photo = Jpeg(40);
        await store.Run(() =>
        {
            Put(store, Pilot, 4, Save(background: 4, accent: 1, windows: 2, icons: 2, motion: true), photo);
            for (var slot = 1; slot < 5; slot++)
                Put(store, Pilot, 4, Save(slot, slot, accent: slot, windows: 1, motion: true, shuffle: true));

            var original = store.GetAppearance(Pilot, 4);
            Assert.That(original.Version, Is.EqualTo(5));
            Assert.That(original.Active, Is.EqualTo(4));
            Assert.That(original.Shuffle, Is.True);
            Assert.That(original.Presets.Select(preset => preset.Slot), Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
            Assert.That(store.GetAppearance(Pilot, 0).Presets, Is.Empty);
            Assert.That(store.GetAppearance(Pilot, 1).Presets.Single(), Is.EqualTo(new DesktopPreset(0, 0, 1, 0, 0, false)));
            Assert.That(store.GetAppearance(Pilot, 2).Presets.Single().Background, Is.EqualTo(4));
            Assert.That(store.GetAppearance(Pilot, 3).Presets.Single().Windows, Is.EqualTo(2));
            Assert.Throws<ArgumentException>(() => store.Wallpaper(Pilot, 1, Read(5)));
            Assert.Throws<ArgumentException>(() => Put(store, Pilot, 3, Save(5, slot: 1)));

            var downgraded = Put(store, Pilot, 1, Save(5, accent: 3));
            Assert.That(downgraded.Active, Is.Zero);
            Assert.That(downgraded.Shuffle, Is.False);
            var restored = store.GetAppearance(Pilot, 4);
            Assert.That(restored.Active, Is.EqualTo(original.Active));
            Assert.That(restored.Shuffle, Is.EqualTo(original.Shuffle));
            Assert.That(restored.Presets, Is.EqualTo(original.Presets.Select(preset =>
                preset.Slot == 0 ? preset with { Accent = 3 } : preset).ToArray()));
            Assert.That(store.Wallpaper(Pilot, 4, Read(6)), Is.EqualTo(photo));
            var removed = Put(store, Pilot, 4, new LagoonAppearanceCommand(2, LagoonAppearanceAction.Delete, 2, version: 6));
            Assert.That(removed.Active, Is.EqualTo(4));
            Assert.That(removed.Shuffle, Is.True);
            Assert.That(removed.Presets.Any(item => item.Slot == 2), Is.False);
            return true;
        });
    }

    [Test]
    public async Task QueuedWritesIsolateRevisionsAndKeepOnlyOneCopyOfRepeatedPhotos()
    {
        using var store = new LagoonSitesStore(":memory:");
        var photo = Jpeg(66);
        var owners = Enumerable.Range(1, 24).Select(profile => Pilot with { Profile = profile }).ToArray();
        foreach (var version in Enumerable.Range(0, 4))
        {
            var updates = await Task.WhenAll(owners.Select(owner => store.Run(() =>
                Put(store, owner, 2, Save(version, background: 4, accent: version), photo))));
            Assert.That(updates.Select(update => update.Version), Is.All.EqualTo(version + 1));
        }

        await store.Run(() =>
        {
            Assert.That(store.WallpaperBytes(), Is.EqualTo(photo.Length));
            foreach (var owner in owners)
                Assert.That(store.Wallpaper(owner, 2, Read(4)), Is.EqualTo(photo));
            return true;
        });
    }
}
