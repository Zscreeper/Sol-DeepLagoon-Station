#nullable enable

using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonRoomMediaTests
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
    public async Task MusicCollectionConsultsNativeDeepTubeVisibilityAfterWithdrawal()
    {
        var root = Directory.CreateTempSubdirectory("lagoon-room-music-");
        try
        {
            using var store = new LagoonSitesStore(":memory:", tubeOptions: new TubeOptions(
                Path.Combine(root.FullName, "archive"), Path.Combine(root.FullName, "cache")));
            var actor = new SiteActor(Guid.NewGuid().ToString(), "Owner", "Resident");
            var channel = await store.Authenticate(13, "register", "resident", Guid.NewGuid().ToString(), "", actor);
            await store.Run(() =>
            {
                var response = store.Tube(new SiteRequest("publish", Site: 13, File: 1, Title: "Ocean"),
                    channel, actor, new TubeAssets([1, 2, 3], 1000), []);
                var clip = JsonSerializer.SerializeToElement(response).GetProperty("id").GetInt64();
                JsonElement Current() => JsonSerializer.SerializeToElement(store.RoomMusicTracks([clip, clip + 1]));
                Assert.That(Current()[0].GetProperty("title").GetString(), Is.EqualTo("Ocean"));
                Assert.That(Current()[1].GetProperty("available").GetBoolean(), Is.False);
                store.Tube(new SiteRequest("delete", Site: 13, Id: clip), channel, actor, new TubeAssets(), []);
                Assert.That(Current()[0].GetProperty("available").GetBoolean(), Is.False);
                Assert.That(Current()[0].GetProperty("title").ValueKind, Is.EqualTo(JsonValueKind.Null));
                return true;
            });
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
