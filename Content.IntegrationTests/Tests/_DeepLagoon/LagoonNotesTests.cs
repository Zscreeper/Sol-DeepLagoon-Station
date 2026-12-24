using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.PowerCell.Components;
using Robust.Shared.GameObjects;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture]
public sealed class LagoonNotesTests : RobustIntegrationTest
{
    [TestCase("DLGalleryComputer")]
    [TestCase("DLLagoonLaptop")]
    public async Task NotesFollowDeviceAcrossUsersAndAreClearedAtRoundEnd(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var server = pair.Server;
        var recipientSession = await server.AddDummySession();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var devices = entities.System<DigitalCameraSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            var coords = map.GridCoords;
            var author = entities.SpawnEntity("MobHuman", coords);
            var recipient = entities.SpawnEntity("MobHuman", coords.Offset(new Vector2(0, 1)));
            var device = entities.SpawnEntity(prototype, coords);
            var camera = entities.SpawnEntity("DLDigitalCamera", coords);
            var spare = entities.SpawnEntity(prototype, coords.Offset(new Vector2(1, 0)));
            server.PlayerMan.SetAttachedEntity(pair.Player!, author);
            server.PlayerMan.SetAttachedEntity(recipientSession, recipient);
            EnablePower(device);
            EnablePower(spare);

            void EnablePower(EntityUid target)
            {
                if (!entities.TryGetComponent<ApcPowerReceiverComponent>(target, out var receiver))
                    return;

                receiver.NeedsPower = false;
                receiver.Powered = true;
            }

            void Open(EntityUid target, EntityUid actor)
            {
                entities.EventBus.RaiseLocalEvent(target, new ActivateInWorldEvent(actor, target, true));
                Assert.That(ui.IsUiOpen(target, DigitalCameraUiKey.Key, actor), Is.True);
            }

            void Command(EntityUid target, EntityUid actor, LagoonNoteAction action, int request, int id = 0,
                string title = "", string body = "")
            {
                ui.RaiseUiMessage(target, DigitalCameraUiKey.Key,
                    new LagoonNoteCommandMessage(action, request, id, title, body) { Actor = actor });
            }

            Open(device, author);
            entities.EventBus.RaiseLocalEvent(device, new ActivateInWorldEvent(recipient, device, true));
            Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, recipient), Is.False);
            Command(device, recipient, LagoonNoteAction.Create, 1, title: "Чужая заметка");
            Assert.That(devices.GetNotes(device), Is.Empty);

            Command(device, author, LagoonNoteAction.Create, 1, title: "План", body: "Первая строка");
            Command(device, author, LagoonNoteAction.Create, 1, title: "План", body: "Первая строка");
            var notes = devices.GetNotes(device);
            Assert.That(notes, Has.Length.EqualTo(1));
            var id = notes[0].Id;
            Assert.That(devices.TryGetNote(device, id, out var title, out var body), Is.True);
            Assert.That((title, body), Is.EqualTo(("План", "Первая строка")));
            Assert.That(devices.GetNotes(spare), Is.Empty);

            const string prefix = "Первая строка 🎥\n";
            var savedBody = prefix + new string('я', LagoonNoteLimits.MaxBodyChars - prefix.Length);
            Command(device, author, LagoonNoteAction.Save, 2, id, "Обновлённый план", savedBody);
            Command(device, author, LagoonNoteAction.Save, 3, id, "Лишний символ", savedBody + "я");
            Command(device, author, LagoonNoteAction.Save, 2, id, "Старый запрос", "Устаревший текст");
            var transform = entities.System<SharedTransformSystem>();
            transform.SetCoordinates(author, coords.Offset(new Vector2(8, 0)));
            var attempt = new BoundUserInterfaceMessageAttempt(author, device, DigitalCameraUiKey.Key,
                new LagoonNoteCommandMessage(LagoonNoteAction.Delete, 4, id));
            entities.EventBus.RaiseLocalEvent(device, ref attempt);
            Assert.That(attempt.Cancelled, Is.True);
            transform.SetCoordinates(author, coords);

            ui.CloseUi(device, DigitalCameraUiKey.Key, author);
            if (entities.HasComponent<LagoonLaptopComponent>(device))
            {
                var slots = entities.System<ItemSlotsSystem>();
                var slot = entities.GetComponent<PowerCellSlotComponent>(device).CellSlotId;
                Assert.That(slots.TryEject(device, slot, user: null, out var cell), Is.True);
                Assert.That(slots.TryInsert(device, slot, cell!.Value, user: null), Is.True);
            }

            Open(device, recipient);
            Command(device, author, LagoonNoteAction.Delete, 5, id);
            Assert.That(devices.TryGetNote(device, id, out title, out body), Is.True);
            Assert.That((title, body), Is.EqualTo(("Обновлённый план", savedBody)));
            Command(device, recipient, LagoonNoteAction.Delete, 1, id);
            Assert.That(devices.GetNotes(device), Is.Empty);
            Command(device, recipient, LagoonNoteAction.Create, 2, title: "Новый план");
            Assert.That(devices.GetNotes(device), Has.Length.EqualTo(1));

            Open(spare, author);
            Command(spare, author, LagoonNoteAction.Create, 1, title: "Другой компьютер");
            Assert.That(devices.GetNotes(spare), Has.Length.EqualTo(1));
            entities.DeleteEntity(spare);
            Assert.That(devices.GetNotes(spare), Is.Empty);
            Assert.That(devices.GetNotes(device), Has.Length.EqualTo(1));

            Assert.That(entities.System<SharedHandsSystem>().TryPickup(author, camera, checkActionBlocker: false, animate: false), Is.True);
            Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, author), Is.True);
            Command(camera, author, LagoonNoteAction.Create, 1, title: "Заметка на камере");
            Assert.That(devices.GetNotes(camera), Is.Empty);

            entities.EventBus.RaiseEvent(EventSource.Local, new RoundEndedEvent(0, TimeSpan.FromSeconds(30)));
            Assert.That(devices.GetNotes(device), Is.Empty);
            Assert.That(ui.IsUiOpen(device, DigitalCameraUiKey.Key, recipient), Is.False);
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            server.PlayerMan.SetAttachedEntity(recipientSession, null);
        });

        await pair.CleanReturnAsync();
    }
}
