using System;
using System.Numerics;
using Content.Server._DeepLagoon.Art;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.Art;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.UserInterface;
using Content.Tests._DeepLagoon;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class DigitalCameraArtworkTests : RobustIntegrationTest
{
    [TestCase("DLArtCanvas", "DLGalleryComputer")]
    [TestCase("DLArtDurableCanvas", "DLLagoonLaptop")]
    public async Task HeldPaintingScansAndArchiveRemovalHidesCopiesWithoutFreeingSpace(
        string canvasPrototype, string computerPrototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var painting = ArtDocument.Bake(
            $$"""{"version":1,"title":"Night over the lagoon","layers":[{"png":"{{ArtTestsFixturePng.Create()}}"}]}""");
        EntityUid actor = default;
        EntityUid canvas = default;
        EntityUid computer = default;
        var work = Guid.NewGuid();
        var used = 0;
        var scanCopiesFrom = 0;

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var camera = entities.System<DigitalCameraSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            actor = entities.SpawnEntity("MobHuman", map.GridCoords);
            canvas = entities.SpawnEntity(canvasPrototype, map.GridCoords);
            computer = entities.SpawnEntity(computerPrototype, map.GridCoords.Offset(new Vector2(1, 0)));
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);

            if (entities.TryGetComponent<ApcPowerReceiverComponent>(computer, out var power))
            {
                power.NeedsPower = false;
                power.Powered = true;
            }
            else
                Assert.That(camera.TrySetLaptopLid(computer, actor, true), Is.True);

            Assert.That(hands.TryPickup(actor, canvas, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(hands.IsHolding(actor, canvas, out var hand), Is.True);
            if (!hands.TryGetActiveItem(actor, out var active) || active != canvas)
                Assert.That(hands.TrySetActiveHand(actor, hand!.Name), Is.True);

            var art = entities.GetComponent<ArtCanvasComponent>(canvas);
            var attempt = new InteractUsingEvent(actor, canvas, computer, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(computer, attempt);
            Assert.That(attempt.Handled, Is.True);
            Assert.That(ui.IsUiOpen(computer, DigitalCameraUiKey.Key, actor), Is.False);
            Assert.That(camera.GetUsed(computer), Is.Zero);

            art.WorkId = work;
            art.Document = painting.Json;
            art.DraftDocument = ArtLimits.EmptyDocument;
            art.Title = painting.Title;
            art.AuthorName = "A previous character";
            art.RevisionHash = painting.Hash;
        });

        await pair.RunTicksSync(30);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var device = entities.GetComponent<DigitalCameraGalleryComponent>(computer);
            var system = entities.System<DigitalCameraSystem>();
            scanCopiesFrom = system.AddCapture((computer, device), [1], false, 0);
            var scan = new InteractUsingEvent(actor, canvas, computer, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(computer, scan);
            Assert.That(scan.Handled, Is.True);
            Assert.That(entities.System<SharedUserInterfaceSystem>().IsUiOpen(computer, DigitalCameraUiKey.Key, actor), Is.True);
        });

        await PoolManager.WaitUntil(server, async () =>
        {
            await server.WaitAssertion(() => used = server.EntMan.System<DigitalCameraSystem>().GetUsed(computer));
            return used > 1;
        }, maxTicks: 3600, tickStep: 10);

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var camera = entities.System<DigitalCameraSystem>();
            Assert.That(entities.System<SharedHandsSystem>().IsHolding(actor, canvas), Is.True);
            Assert.That(entities.GetComponent<ArtCanvasComponent>(canvas).DraftDocument, Is.EqualTo(ArtLimits.EmptyDocument));
            var destination = entities.SpawnEntity("DLGalleryComputer", map.GridCoords);
            var gallery = entities.GetComponent<DigitalCameraGalleryComponent>(destination);

            var scanId = scanCopiesFrom + 1;
            Assert.That(camera.CopyFile(computer, scanId, (destination, gallery)), Is.Positive);
            var copyUsed = camera.GetUsed(destination);
            camera.HideArchivedArtwork(work, painting.Hash);
            Assert.That(camera.CopyFile(computer, scanId, (destination, gallery)), Is.Null);
            Assert.That(camera.GetUsed(computer), Is.EqualTo(used));
            Assert.That(camera.GetUsed(destination), Is.EqualTo(copyUsed));
            Assert.That(camera.CopyFile(computer, scanCopiesFrom, (destination, gallery)), Is.Positive);
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
        });
        await pair.CleanReturnAsync();
    }
}
