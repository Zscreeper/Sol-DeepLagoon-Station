using System.Linq;
using System.Reflection;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Server.VendingMachines;
using Content.Shared._DeepLagoon.Reconstruction;
using Content.Shared.Paper;
using Content.Shared.VendingMachines;
using Moq;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class TerminalReconstructionTests
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: vendingMachineInventory
  id: DLReconstructionVendPack
  startingInventory:
    Paper: 4294967295
- type: entity
  id: DLReconstructionVend
  components:
  - type: VendingMachine
    pack: DLReconstructionVendPack
    requiresCash: false
  - type: Appearance
  - type: CreditReceiver
  - type: ItemSlots
  - type: ContainerContainer
    containers:
      cash_slot: !type:ContainerSlot
";

    [Test]
    public async Task DispenseRecordsRealInstanceAfterAnimationAndPaperRecordsOnlyAcceptedText()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var vending = em.System<VendingMachineSystem>();
            var paper = em.System<PaperSystem>();
            var lifecycle = em.System<TerminalTraceSystem>();
            var systems = new EntitySystem[] { vending, paper, lifecycle };
            var fields = systems.Select(system =>
                system.GetType().GetField("_trace", BindingFlags.Instance | BindingFlags.NonPublic)!).ToArray();
            var original = fields.Select((field, i) => field.GetValue(systems[i])).ToArray();
            var sink = new Mock<SharedReconstructionSystem>();
            sink.SetupGet(t => t.Enabled).Returns(true);
            long next = 0;
            sink.Setup(t => t.NewLink()).Returns(() => ++next);
            try
            {
                for (var i = 0; i < fields.Length; i++)
                    fields[i].SetValue(systems[i], sink.Object);
                var buyer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var vendor = em.SpawnAttachedTo("DLReconstructionVend", map.GridCoords);
                var component = em.GetComponent<VendingMachineComponent>(vendor);
                vending.AuthorizedVend(vendor, buyer, InventoryType.Regular, "Paper", component);
                Assert.That(component.Ejecting, Is.True);
                var rejected = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                vending.AuthorizedVend(vendor, rejected, InventoryType.Regular, "Paper", component);
                Assert.That(sink.Invocations.Any(i => i.Method.Name == nameof(SharedReconstructionSystem.Record) &&
                    (TraceKind) i.Arguments[0] == TraceKind.Dispense), Is.False);
                vending.Update(component.EjectDelay + .1f);
                var records = sink.Invocations.Where(i => i.Method.Name == nameof(SharedReconstructionSystem.Record))
                    .Select(i => (Kind: (TraceKind) i.Arguments[0], Actor: (EntityUid?) i.Arguments[1],
                        Subject: (EntityUid?) i.Arguments[2], Source: (EntityUid?) i.Arguments[4], Link: (long) i.Arguments[8])).ToArray();
                var issued = records.Single(x => x.Kind == TraceKind.Dispense);
                Assert.That(issued.Actor, Is.EqualTo(buyer));
                Assert.That(issued.Source, Is.EqualTo(vendor));
                Assert.That(issued.Link, Is.EqualTo(records.Single(x => x.Kind == TraceKind.Order && x.Actor == buyer).Link));
                Assert.That(records.Single(x => x.Kind == TraceKind.Refusal).Actor, Is.EqualTo(rejected));
                Assert.That(records.Any(x => x.Kind == TraceKind.Payment), Is.False);
                var page = issued.Subject!.Value;
                var ui = em.System<SharedUserInterfaceSystem>();
                sink.Invocations.Clear();
                var document = em.GetComponent<PaperComponent>(page);
                document.Writer = buyer;
                document.Mode = PaperComponent.PaperAction.Write;
                ui.OpenUi(page, PaperComponent.PaperUiKey.Key, buyer);
                var tooLong = new string('x', em.GetComponent<PaperComponent>(page).ContentSize + 1);
                em.EventBus.RaiseLocalEvent(page, new PaperComponent.PaperInputTextMessage("Текст") { Actor = buyer });
                document.Writer = buyer;
                document.Mode = PaperComponent.PaperAction.Write;
                em.EventBus.RaiseLocalEvent(page, new PaperComponent.PaperInputTextMessage(tooLong) { Actor = buyer });
                ui.CloseUi(page, PaperComponent.PaperUiKey.Key, buyer);
                var edits = sink.Invocations.Where(i => i.Method.Name == nameof(SharedReconstructionSystem.Record))
                    .Select(i => (Kind: (TraceKind) i.Arguments[0], Detail: i.Arguments[5] as string)).ToArray();
                Assert.That(edits.Select(x => x.Kind), Is.EqualTo(new[]
                    { TraceKind.Open, TraceKind.Document, TraceKind.Refusal, TraceKind.Close }));
                Assert.That(edits[1].Detail, Is.EqualTo("Текст"));
                Assert.That(edits.Any(x => x.Detail == tooLong), Is.False);
            }
            finally
            {
                for (var i = 0; i < fields.Length; i++)
                    fields[i].SetValue(systems[i], original[i]);
            }
        });
        await pair.CleanReturnAsync();
    }
}
