using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Client._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class TwinkerPhotoTests
{
    private static readonly SiteActor Pilot = new(Guid.NewGuid().ToString(), "pilot", "Pilot");
    private static readonly SiteActor Reader = new(Guid.NewGuid().ToString(), "reader", "Reader");

    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static Task<SiteIdentity> Register(LagoonSitesStore store, SiteActor actor) =>
        store.Authenticate(12, "register", actor.Name, Guid.NewGuid().ToString(), "", actor);

    private static byte[] Jpeg(byte shade)
    {
        using var image = new Image<Rgba32>(640, 360, new Rgba32(shade, 40, 100));
        for (var y = 0; y < image.Height; y++)
        for (var x = 320; x < image.Width; x++)
            image[x, y] = new Rgba32(12, shade, 15);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    private static JsonElement Act(LagoonSitesStore store, SiteIdentity identity, SiteRequest req, TwinkerImages images = null)
    {
        var actor = identity.Login == Reader.Name ? Reader : Pilot;
        return JsonSerializer.SerializeToElement(store.Social(req, identity, actor, images ?? TwinkerImages.Empty, new HashSet<long>()));
    }

    private static SiteRequest Cmd(string action, long id = 0) => new(action, 1, 12, id);
    private static SiteRequest Photo(long id, string kind = "post") => Cmd("image", id) with { Target = kind };

    [Test]
    public async Task ArtworkRevocationHidesOnlyRelatedMediaAndPreservesEvidence()
    {
        var credit = new ArtworkCredit(Guid.NewGuid(), new string('A', 64), "Берег", "Ирис");
        var second = new ArtworkCredit(Guid.NewGuid(), new string('B', 64), "Волны", "Анна");
        using var painting = new Image<Rgba32>(768, 768, new Rgba32(100, 177, 201));
        using var stream = new MemoryStream();
        painting.SaveAsJpeg(stream);
        var scan = ArtworkCredits.Attach(stream.ToArray(), [credit]);
        var other = ArtworkCredits.Attach(stream.ToArray(), [second]);
        var montage = ArtworkCredits.Combine(Jpeg(90), [scan, other, scan], true);
        var lineage = ArtworkCredits.Read(montage);
        Assert.That(lineage, Is.EqualTo(new[] { credit with { Montage = true }, second }));
        foreach (var kind in new[] { "post", "avatar", "cover" })
        {
            var photo = TwinkerPhoto.Prepare(scan, kind);
            Assert.That(ArtworkCredits.Read(photo.Original), Is.EqualTo(new[] { credit }));
            Assert.That(ArtworkCredits.Read(photo.Thumbnail), Is.EqualTo(new[] { credit }));
        }
        var external = TwinkerPhoto.PrepareExternal(scan);
        Assert.That(ArtworkCredits.Read(external.Original), Is.Empty);
        Assert.That(ArtworkCredits.Read(external.Thumbnail), Is.Empty);

        using var store = new LagoonSitesStore(":memory:");
        var account = await Register(store, Pilot);
        await store.Run(() =>
        {
            Act(store, account, Cmd("post") with { Text = "Exhibition", Photos = [7, 8, 9] },
                new TwinkerImages([TwinkerPhoto.Prepare(scan), TwinkerPhoto.Prepare(montage),
                    TwinkerPhoto.Prepare(other)], null, null));
            var post = Act(store, account, Cmd("page")).GetProperty("rows")[0].GetProperty("id").GetInt64();
            var usage = store.UsedPhotoBytes();
            store.Artwork.Hide(credit.Work, new string('C', 64));
            Assert.That(store.ReadPhoto(Photo(post), null), Is.EqualTo(scan));
            store.Artwork.Hide(credit.Work, credit.Hash);
            foreach (var slot in new[] { 0, 1 })
            foreach (var preview in new[] { false, true })
            {
                var request = Photo(post) with { Slot = slot, Preview = preview };
                Assert.Throws<ArgumentException>(() => store.ReadPhoto(request, account));
                Assert.Throws<ArgumentException>(() => store.ReadPhoto(request, null));
                Assert.That(ArtworkCredits.Read(store.ReadPhoto(request, null, true))[0].Work, Is.EqualTo(credit.Work));
            }
            Assert.That(store.ReadPhoto(Photo(post) with { Slot = 2 }, null), Is.EqualTo(other));
            Assert.That(Act(store, account, Cmd("page")).GetProperty("rows")[0].GetProperty("text").GetString(),
                Is.EqualTo("Exhibition"));
            Assert.That(store.UsedPhotoBytes(), Is.EqualTo(usage));
            return true;
        });
    }

    [Test]
    public void InvalidOrExcessiveArtworkMetadataCannotDiscardCredits()
    {
        var credit = new ArtworkCredit(Guid.NewGuid(), new string('D', 64), "A", "B");
        var bytes = Jpeg(40);
        var sources = Enumerable.Range(0, 17)
            .Select(_ => ArtworkCredits.Attach(bytes, [credit with { Work = Guid.NewGuid() }])).ToArray();
        Assert.Throws<ArgumentException>(() => ArtworkCredits.Combine(bytes, sources));
        var index = new ArtworkVisibility();
        Assert.That(index.Hidden(bytes), Is.False);
        Assert.That(index.Hidden(sources[0]), Is.True);
        index.Ready = true;
        Assert.That(index.Hidden(sources[0]), Is.False);
        sources[0][4] = 255;
        Assert.That(index.Hidden(sources[0]), Is.True);
    }

    [Test]
    public void GalleryTransportDoesNotSharePlaybackOrAcceptExternalSources()
    {
        var bridge = new CameraBridge();
        bridge.SetSitePhoto(1, [5, 6]);
        bridge.SetPlayback(1, [9]);
        Assert.That(bridge.TakeSitePhoto(2), Is.Null);
        Assert.That(bridge.TakePlayback(1), Is.EqualTo(new byte[] { 9 }));
        Assert.That(bridge.TakeSitePhoto(1), Is.EqualTo(new byte[] { 5, 6 }));
        Assert.That(bridge.TakeSitePhoto(1), Is.Null);
        bridge.SetSitePhoto(7, [1]);
        bridge.Close();
        Assert.That(bridge.TakeSitePhoto(7), Is.Null);
        foreach (var suffix in new[] { "\"photos\":[1,2,3,4,5]", "\"photos\":[1,1]", "\"avatar_zoom\":401", "\"slot\":4" })
            Assert.Throws<ArgumentException>(() => SiteRequest.Parse("{\"request\":1,\"site\":12,\"action\":\"post\"," + suffix + "}"));
        Assert.Throws<JsonException>(() => SiteRequest.Parse("""{"action":"post","site":12,"request":1,"photos":["https://outside.test"]}"""));
        Assert.Throws<ArgumentException>(() => TwinkerPhoto.Prepare([1, 2, 3]));
    }

    [Test]
    public async Task PrivatePhotosAreCheckedAtReadTimeAndOldProfileEvidenceIsRetained()
    {
        var input = Jpeg(235);
        var avatar = TwinkerPhoto.Prepare(input, "avatar", 0, 0, 400);
        var cover = TwinkerPhoto.Prepare(input, "cover", 1000, 1000, 400);
        using var left = Image.Load<Rgba32>(avatar.Original);
        using var right = Image.Load<Rgba32>(cover.Original);
        Assert.That((left.Width, left.Height), Is.EqualTo((128, 128)));
        Assert.That((right.Width, right.Height), Is.EqualTo((640, 200)));
        Assert.That(left[5, 5].R, Is.GreaterThan(210));
        Assert.That(right[5, 5].G, Is.GreaterThan(210));
        using var store = new LagoonSitesStore(":memory:");
        var owner = await Register(store, Pilot);
        var reader = await Register(store, Reader);
        await store.Run(() =>
        {
            Act(store, owner, Cmd("profile_save") with { Display = "Pilot", Avatar = 12, Cover = 13 },
                new TwinkerImages([], avatar, cover));
            var version = Act(store, owner, Cmd("profile")).GetProperty("profile").GetProperty("version").GetInt64();
            Act(store, owner, Cmd("post") with { Photos = [7] }, new TwinkerImages([TwinkerPhoto.Prepare(input)], null, null));
            var post = Act(store, reader, Cmd("page")).GetProperty("rows")[0].GetProperty("id").GetInt64();
            Assert.That(store.ReadPhoto(Photo(post), null), Is.EqualTo(input));
            Act(store, owner, Cmd("privacy") with { Enabled = true });
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Photo(post), null));
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Photo(post) with { Preview = true }, reader));
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Photo(version, "cover"), reader));
            Assert.That(store.ReadPhoto(Photo(version, "avatar"), null), Is.EqualTo(avatar.Original));
            Act(store, reader, Cmd("follow", owner.Id));
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Photo(post), reader));
            Act(store, owner, Cmd("approve", reader.Id));
            Assert.That(store.ReadPhoto(Photo(post), reader), Is.EqualTo(input));
            Assert.That(store.ReadPhoto(Photo(version, "cover"), reader), Is.EqualTo(cover.Original));
            Act(store, owner, Cmd("remove_follower", reader.Id));
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Photo(post), reader));
            store.ReportCase(Cmd("report_profile", version) with { Text = "avatar" }, reader, Reader);
            Act(store, owner, Cmd("profile_save") with { Avatar = -1, Cover = -1, Display = "Changed" });
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Photo(version, "avatar"), owner));
            store.PruneContent(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 91 * 86400);
            var view = Cmd("media_preview", version) with { Target = "avatar" };
            Assert.Throws<ArgumentException>(() => store.Moderate(view, "admin", false));
            var preview = JsonSerializer.SerializeToElement(store.Moderate(view, "control", true));
            Assert.That(preview.GetProperty("data").GetBytesFromBase64(), Is.EqualTo(avatar.Original));
            Assert.Throws<ArgumentException>(() => store.Moderate(view with { Target = "gallery" }, "control", true));
            store.Moderate(Cmd("resolve_case", 1) with { Text = "closed" }, "admin", false);
            store.PruneContent(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 91 * 86400);
            Assert.Throws<ArgumentException>(() => store.ReadPhoto(Photo(version, "avatar"), null, true));
            return true;
        });
    }

    [Test]
    public async Task QuotaCountsUniquePhotosAndRollsBackAWholePostWithoutEviction()
    {
        var images = new byte[] { 100, 120, 140, 160, 180 }.Select(c => TwinkerPhoto.Prepare(Jpeg(c))).ToArray();
        var capacity = images.Take(4).Sum(x => x.Original.Length + x.Thumbnail.Length);
        using var store = new LagoonSitesStore(":memory:", capacity);
        var account = await Register(store, Pilot);
        await store.Run(() =>
        {
            var photoPost = Cmd("post") with { Photos = [1,2,3,4] };
            Act(store, account, photoPost, new TwinkerImages(images[..4], null, null));
            Assert.That(store.UsedPhotoBytes(), Is.EqualTo(capacity));
            Act(store, account, photoPost, new TwinkerImages(images[..4], null, null));
            Assert.That(store.UsedPhotoBytes(), Is.EqualTo(capacity));
            var error = Assert.Throws<ArgumentException>(() =>
                Act(store, account, photoPost, new TwinkerImages(images[1..], null, null)));
            Assert.That(error.Message, Is.EqualTo("photo_quota"));
            Assert.That(store.UsedPhotoBytes(), Is.EqualTo(capacity));
            Act(store, account, Cmd("post") with { Text = "still writable" });
            var rows = Act(store, account, Cmd("page")).GetProperty("rows");
            Assert.That(rows.GetArrayLength(), Is.EqualTo(3));
            Assert.That(rows[1].GetProperty("photos").GetInt32(), Is.EqualTo(4));
            for (var i = 0; i < 4; i++)
                Assert.That(store.ReadPhoto(Photo(1) with { Slot = i }, null), Is.EqualTo(images[i].Original));
            Act(store, account, Cmd("delete", 1));
            store.PruneContent(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 91 * 86400);
            Assert.That(store.UsedPhotoBytes(), Is.EqualTo(capacity));
            Act(store, account, Cmd("delete", 2));
            store.PruneContent(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 91 * 86400);
            Assert.That(store.UsedPhotoBytes(), Is.Zero);
            return true;
        });
    }
}
