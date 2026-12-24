#nullable enable annotations

using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Content.Server._DeepLagoon.Apartments;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class DeepTubeGalleryTests : RobustIntegrationTest
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public async Task PairedGalleryPublishesIndependentVideoAndControlCanReadItAfterModeration()
    {
        var fixture = Environment.GetEnvironmentVariable("DEEPLAGOON_CAMERA_WEBM_FIXTURE");
        // The gallery boundary receives media after camera validation. Use the
        // signed recorder's sample when supplied, with deterministic bytes otherwise.
        var bytes = string.IsNullOrEmpty(fixture) ? new byte[] { 1, 2, 3, 4 } : File.ReadAllBytes(fixture);
        var duration = string.IsNullOrEmpty(fixture) ? 1000 : DigitalCameraLimits.MaxDurationMs;
        if (!string.IsNullOrEmpty(fixture))
            Assert.That(CameraMediaValidation.TryValidate(true, duration, bytes, out _), Is.True);

        var root = Directory.CreateTempSubdirectory("deeptube-gallery-");
        try
        {
            using var store = new LagoonSitesStore(Path.Combine(root.FullName, "sites.db"), tubeOptions: new TubeOptions(
                Path.Combine(root.FullName, "archive"), Path.Combine(root.FullName, "cache")));
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
            var server = pair.Server;
            var map = await pair.CreateTestMap();
            var entities = server.EntMan;
            var ui = entities.System<SharedUserInterfaceSystem>();
            var sites = entities.System<DigitalCameraSystem>();
            var player = pair.Player!;
            var user = new SiteActor(player.UserId.UserId.ToString(), player.Name, "Gallery tester");
            var identity = await store.Authenticate(13, "register", "gallery-tester", "Local gallery fixture password", "", user);
            var replies = new ConcurrentDictionary<int, string>();
            var network = pair.Client.ResolveDependency<IEntityManager>().EntityNetManager!;
            var storeField = typeof(DigitalCameraSystem).GetField("_siteStore", PrivateInstance)!;
            var sessionsField = typeof(DigitalCameraSystem).GetField("_siteSessions", PrivateInstance)!;
            var loginType = typeof(DigitalCameraSystem).GetNestedType("SiteLogin", BindingFlags.NonPublic)!;
            LagoonSitesStore? previous = null;
            var actor = EntityUid.Invalid;
            var camera = EntityUid.Invalid;
            var computer = EntityUid.Invalid;
            var otherComputer = EntityUid.Invalid;
            var cameraVideo = 0;
            var otherVideo = 0;

            void Record(object? sender, object message)
            {
                if (message.GetType().Name == "BoundUIWrapMessage" &&
                    message.GetType().GetField("Message")?.GetValue(message) is LagoonSiteReply reply && reply.Request > 0)
                    replies[reply.Request] = reply.Json;
            }

            void Send(EntityUid device, object body)
            {
                var json = JsonSerializer.SerializeToUtf8Bytes(body);
                var encoded = Convert.ToBase64String(json).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                ui.RaiseUiMessage(device, DigitalCameraUiKey.Key, new LagoonSiteMessage(encoded) { Actor = actor });
            }

            async Task<JsonElement> Reply(int id)
            {
                await PumpUntil(pair, () => replies.ContainsKey(id));
                using var document = JsonDocument.Parse(replies[id]);
                return document.RootElement.Clone();
            }

            async Task<JsonElement> Control(object body)
            {
                Task<object> response = null!;
                await server.WaitPost(() => response = sites.ControlSites(JsonSerializer.SerializeToElement(body)));
                await PumpUntil(pair, () => response.IsCompleted);
                return JsonSerializer.SerializeToElement(await response);
            }

            async Task VerifyArchive(long id)
            {
                using var output = new MemoryStream();
                while (output.Length < bytes.Length)
                {
                    var result = await Control(new
                    {
                        site = 13, action = "media_preview", target = "video", id, after = output.Length,
                        actor_name = "Gallery test operator"
                    });
                    Assert.That(result.GetProperty("ok").GetBoolean(), Is.True, result.ToString());
                    Assert.That(result.GetProperty("size").GetInt64(), Is.EqualTo(bytes.LongLength));
                    var chunk = result.GetProperty("data").GetBytesFromBase64();
                    Assert.That(chunk, Is.Not.Empty);
                    output.Write(chunk);
                }
                Assert.That(output.ToArray(), Is.EqualTo(bytes));
            }

            await pair.Client.WaitPost(() => network.ReceivedSystemMessage += Record);
            try
            {
                await server.WaitAssertion(() =>
                {
                    previous = (LagoonSitesStore?) storeField.GetValue(sites);
                    storeField.SetValue(sites, store);
                    entities.EnsureComponent<ApartmentHubComponent>(map.Grid.Owner);
                    actor = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                    camera = entities.SpawnAttachedTo("DLDigitalCamera", map.GridCoords);
                    computer = entities.SpawnAttachedTo("DLGalleryComputer", map.GridCoords);
                    otherComputer = entities.SpawnAttachedTo("DLGalleryComputer", map.GridCoords);
                    server.PlayerMan.SetAttachedEntity(player, actor);

                    // This is the remembered session established by native
                    // credentials, so the test needs no external HTTPS service.
                    var sessions = (IDictionary) sessionsField.GetValue(sites)!;
                    sessions.Add((computer, 13), Activator.CreateInstance(loginType, 1L, identity, true, "Gallery PC")!);
                    cameraVideo = sites.AddCapture((camera, entities.GetComponent<DigitalCameraGalleryComponent>(camera)),
                        bytes, true, duration);
                    otherVideo = sites.AddCapture((otherComputer, entities.GetComponent<DigitalCameraGalleryComponent>(otherComputer)),
                        bytes, true, duration);
                    Assert.That(cameraVideo, Is.Positive);
                    Assert.That(otherVideo, Is.Positive);
                    OpenComputer(entities, ui, computer, actor);
                    Send(computer, new { request = 1, site = 13, action = "page", target = "new" });
                });
                var page = await Reply(1);
                Assert.That(page.GetProperty("account_id").GetInt64(), Is.EqualTo(identity.Id));

                await server.WaitAssertion(() =>
                {
                    var hands = entities.System<SharedHandsSystem>();
                    Assert.That(hands.TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
                    var connect = new InteractUsingEvent(actor, camera, computer, map.GridCoords);
                    entities.EventBus.RaiseLocalEvent(computer, connect);
                    Assert.That(connect.Handled, Is.True);
                    Send(computer, new { request = 2, site = 13, action = "gallery" });
                });
                var gallery = (await Reply(2)).GetProperty("rows").EnumerateArray().ToArray();
                Assert.That(gallery.Select(row => row.GetProperty("id").GetInt32()), Is.EqualTo(new[] { cameraVideo }));
                Assert.That(gallery[0].GetProperty("camera").GetBoolean(), Is.True);

                await server.WaitPost(() => Send(computer, new
                {
                    request = 3, site = 13, action = "publish", file = cameraVideo, title = "Paired clip"
                }));
                var published = await Reply(3);
                Assert.That(published.GetProperty("ok").GetBoolean(), Is.True, published.ToString());
                var video = published.GetProperty("id").GetInt64();
                await server.WaitAssertion(() =>
                {
                    Assert.That(sites.DeleteFile(camera, cameraVideo), Is.True);
                    entities.DeleteEntity(camera);
                    entities.DeleteEntity(computer);
                    var sessions = (IDictionary) sessionsField.GetValue(sites)!;
                    sessions.Add((otherComputer, 13), Activator.CreateInstance(loginType, 2L, identity, true, "Other PC")!);
                    OpenComputer(entities, ui, otherComputer, actor);
                    Send(otherComputer, new { request = 4, site = 13, action = "watch", id = video });
                });
                var watch = await Reply(4);
                Assert.That(watch.GetProperty("video").GetProperty("duration_ms").GetInt32(), Is.EqualTo(duration));
                await VerifyArchive(video);

                await server.WaitPost(() => Send(otherComputer, new
                {
                    request = 5, site = 13, action = "publish", file = cameraVideo, title = "Foreign source"
                }));
                Assert.That((await Reply(5)).GetProperty("error").GetString(), Is.EqualTo("invalid_video"));
                var hidden = await Control(new
                {
                    site = 13, action = "hide", kind = "video", id = video,
                    text = "Fixture moderation", actor_name = "Gallery test operator"
                });
                Assert.That(hidden.GetProperty("ok").GetBoolean(), Is.True, hidden.ToString());
                await server.WaitPost(() => Send(otherComputer, new { request = 6, site = 13, action = "watch", id = video }));
                Assert.That((await Reply(6)).GetProperty("error").GetString(), Is.EqualTo("not_found"));
                await VerifyArchive(video);
            }
            finally
            {
                await pair.Client.WaitPost(() => network.ReceivedSystemMessage -= Record);
                await server.WaitPost(() =>
                {
                    if (entities.EntityExists(otherComputer))
                        entities.DeleteEntity(otherComputer);
                    if (entities.EntityExists(computer))
                        entities.DeleteEntity(computer);
                    if (entities.EntityExists(camera))
                        entities.DeleteEntity(camera);
                    server.PlayerMan.SetAttachedEntity(player, null);
                    storeField.SetValue(sites, previous);
                });
            }
            await pair.CleanReturnAsync();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void OpenComputer(IEntityManager entities, SharedUserInterfaceSystem ui, EntityUid device, EntityUid actor)
    {
        var power = entities.GetComponent<ApcPowerReceiverComponent>(device);
        power.NeedsPower = false;
        power.Powered = true;
        entities.EventBus.RaiseLocalEvent(device, new ActivateInWorldEvent(actor, device, true));
        Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, actor), Is.True);
    }

    private static async Task PumpUntil(RobustIntegrationTest.TestPair pair, Func<bool> completed)
    {
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (completed())
                return;
            await pair.RunTicksSync(5);
        }
        Assert.Fail("DeepTube did not complete the request within 600 ticks.");
    }
}
