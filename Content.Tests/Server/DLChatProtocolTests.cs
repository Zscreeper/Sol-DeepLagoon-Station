#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.PdaMessenger;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.Server;

[TestFixture]
public sealed class DLChatProtocolTests
{
    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    [Test]
    public void UnicodeLimitAndSiteScopedFieldsAreEnforcedOnTheWire()
    {
        var text = string.Concat(Enumerable.Repeat("🌊", 4096));
        string Payload(string body, string action = "send", int site = 15) =>
            $$"""{"action":"{{action}}","site":{{site}},"request":42,"nonce":"a-1","text":"{{body}}"}""";
        Assert.That(SiteRequest.Parse(Payload(text)).Text, Is.EqualTo(text));
        Assert.That(Convert.ToBase64String(Encoding.UTF8.GetBytes(Payload(text))).Length,
            Is.LessThanOrEqualTo(LagoonSiteProtocol.MaxEncodedRequest));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(Payload(text + "a")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(Payload("ok", "join")));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse(Payload("ok", site: 12)));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse("""{"action":"search","request":1,"site":15,"token":"x"}"""));
        Assert.Throws<ArgumentException>(() => SiteRequest.Parse("""{"action":"join","request":1,"site":14,"token":"x"}"""));
        Assert.That(SiteRequest.Parse("""{"action":"join","request":1,"site":15,"token":"x"}""").Token, Is.EqualTo("x"));
    }

    [Test]
    public async Task PhotoTransferUsesOneBoundedBlockIndependentOfCredentials()
    {
        var data = new byte[PdaMessengerLimits.ImageBytes];
        data[^1] = 90;
        using var stream = new MemoryStream();
        await CameraMediaProtocol.WriteBlock(stream, 51, 42, data, CancellationToken.None);
        stream.Position = 0;
        var block = await DigitalCameraSystem.ReadCredentialBlock(stream, PdaMessengerLimits.ImageBytes);
        Assert.That(block!.Value.Id, Is.EqualTo(51));
        Assert.That(block.Value.Offset, Is.EqualTo(42));
        Assert.That(block.Value.Data.ToArray(), Is.EqualTo(data));
        stream.WriteByte(1);
        stream.Position = 0;
        Assert.ThrowsAsync<InvalidDataException>(() =>
            DigitalCameraSystem.ReadCredentialBlock(stream, PdaMessengerLimits.ImageBytes));
        stream.Position = 0;
        Assert.ThrowsAsync<InvalidDataException>(() => DigitalCameraSystem.ReadCredentialBlock(stream));
    }

    private static byte[] Encode(int width, int height, byte color, string type = "png")
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(color, 47, 150));
        using var output = new MemoryStream();
        switch (type)
        {
            case "gif": image.SaveAsGif(output); break;
            case "jpeg": image.SaveAsJpeg(output); break;
            default: image.SaveAsPng(output); break;
        }
        return output.ToArray();
    }

    [Test]
    public void ExternalPhotosRejectGifsCorruptionAndOversizedInputs()
    {
        foreach (var type in new[] { "png", "jpeg" })
        {
            var photo = TwinkerPhoto.PrepareExternal(Encode(1024, 512, 25, type));
            Assert.That(Image.DetectFormat(photo.Original).DefaultMimeType, Is.EqualTo("image/jpeg"));
            Assert.That(Image.Identify(photo.Original).Size, Is.EqualTo(new Size(720, 360)));
            Assert.That(Image.Identify(photo.Thumbnail).Size, Is.EqualTo(new Size(240, 120)));
            foreach (var bytes in new[] { photo.Original, photo.Thumbnail })
                Assert.That(Encoding.ASCII.GetString(bytes, 6, 6), Is.EqualTo("DLEXT1"));
        }
        foreach (var bytes in new[] { Encode(3, 10, 0, "gif"), Encode(1, 1025, 0), Encode(1025, 2, 0),
                     new byte[PdaMessengerLimits.ImageBytes + 1], new byte[] { 137, 80, 78, 71 } })
            Assert.Throws<ArgumentException>(() => TwinkerPhoto.PrepareExternal(bytes));
    }

    [Test]
    public async Task AttachmentDeduplicationQuotaRollbackRevocationAndForwardedCopies()
    {
        var folder = Directory.CreateTempSubdirectory("dlchat-photos-");
        try
        {
            var path = Path.Combine(folder.FullName, "photos.sqlite");
            using var store = new LagoonSitesStore(path);
            var alice = new SiteActor(Guid.NewGuid().ToString(), "Alice", "A");
            var bob = new SiteActor(Guid.NewGuid().ToString(), "Bob", "B");
            var one = await store.Authenticate(15, "register", "user-one", "test-password", "", alice);
            var two = await store.Authenticate(15, "register", "user-two", "test-password", "", bob);
            var photo = TwinkerPhoto.PrepareExternal(Encode(400, 300, 10));
            var other = TwinkerPhoto.PrepareExternal(Encode(400, 300, 210));
            var third = TwinkerPhoto.PrepareExternal(Encode(500, 300, 166));
            await store.Run(() =>
            {
                long Write(SiteRequest req, SiteIdentity login, params TwinkerPhoto[] photos)
                {
                    var result = JsonSerializer.SerializeToElement(store.DLChat(req with { Site = 15 }, login,
                        login == one ? alice : bob, photos, new DLChatChanges()));
                    return result.TryGetProperty("id", out var id) ? id.GetInt64() : 0;
                }
                var result = JsonSerializer.SerializeToElement(store.DLChat(
                    new SiteRequest("search", Site: 15, Query: "@USER-TWO", Kind: "handle"), one, alice, [], new DLChatChanges()));
                Assert.That(result.GetProperty("rows")[0].GetProperty("id").GetInt64(), Is.EqualTo(two.Id));
                var group = Write(new SiteRequest("group", Title: "Cabin"), one, photo);
                var invite = Write(new SiteRequest("invite", Id: group, ReplyId: two.Id), one);
                Write(new SiteRequest("accept", Id: invite), two);
                var post = Write(new SiteRequest("send", Id: group, Text: "Private text"), one, photo, photo);
                var image = new SiteRequest("image", Site: 15, Id: post, Target: "message", Slot: 1);
                Assert.That(store.DLChatImage(image, two), Is.EqualTo(photo.Original));
                var avatar = image with { Target = "chat", Id = group, Slot = 0, Preview = true };
                Assert.That(store.DLChatImage(avatar, two), Is.EqualTo(photo.Thumbnail));
                Assert.That(store.UsedDLChatPhotoBytes(), Is.EqualTo(photo.Original.Length + photo.Thumbnail.Length));

                using var fixture = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
                fixture.Open();
                using var sql = fixture.CreateCommand();
                var initial = LagoonSitesStore.DLChatPhotoCapacity - other.Original.Length - other.Thumbnail.Length;
                sql.CommandText = $"UPDATE dl_media_usage SET bytes={initial}";
                sql.ExecuteNonQuery();
                Assert.That(Assert.Throws<ArgumentException>(() =>
                    Write(new SiteRequest("send", Id: group), one, other, third))!.Message, Is.EqualTo("photo_quota"));
                Assert.That(store.UsedDLChatPhotoBytes(), Is.EqualTo(initial));
                Write(new SiteRequest("send", Id: group), one, other);
                Assert.That(store.UsedDLChatPhotoBytes(), Is.EqualTo(LagoonSitesStore.DLChatPhotoCapacity));
                Write(new SiteRequest("send", Id: group, Text: "Still allowed"), one);
                Write(new SiteRequest("react", Id: post, Reaction: "🔥"), two);
                var updated = JsonSerializer.SerializeToElement(store.DLChat(
                    new SiteRequest("chat", Site: 15, Id: group), one, alice, [], new DLChatChanges()));
                Assert.That(updated.GetProperty("rows")[0].GetProperty("reactions")[0].GetProperty("reaction").GetString(),
                    Is.EqualTo("🔥"));
                var saved = Write(new SiteRequest("favorite"), two);
                var forwarded = Write(new SiteRequest("forward", Id: saved, ReplyId: post), two);
                Write(new SiteRequest("kick", Id: group, ReplyId: two.Id), one);
                Assert.Throws<ArgumentException>(() => store.DLChatImage(image, two));
                Assert.Throws<ArgumentException>(() => store.DLChatImage(avatar, two));
                Assert.That(store.DLChatPreview(two.Id, group, post), Is.Null);
                Write(new SiteRequest("delete", Id: post, Enabled: true), one);
                Assert.Throws<ArgumentException>(() => store.DLChatImage(image, one));
                Assert.That(store.DLChatImage(image with { Id = forwarded }, two), Is.EqualTo(photo.Original));
                Assert.Throws<ArgumentException>(() => store.DLChatImage(image with { Id = forwarded }, one));
                sql.CommandText = """
                    SELECT COUNT(*) FROM lagoon_site_audit WHERE site=15 AND action='dc_send'
                        AND item_id>0 AND details=''
                    """;
                Assert.That(sql.ExecuteScalar(), Is.EqualTo(3L));
                return true;
            });
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
