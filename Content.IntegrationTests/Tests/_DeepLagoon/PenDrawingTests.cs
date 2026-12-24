using System.Linq;
using Content.Server._DeepLagoon.Construction;
using Content.Server._DeepLagoon.Tattoos;
using Content.Shared._DeepLagoon.Tattoos;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Paper;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Localization;
using Color = Robust.Shared.Maths.Color;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class PenDrawingTests
{
    [Test]
    public async Task PenUsesItsInkKeepsPermanentTattoosAndRejectsWashedDraftsAndDisabledPlayers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        EntityUid artist = default, target = default, pen = default;
        NetEntity targetNet = default;
        Tattoo saved = null;
        var oldRevision = 0;
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            artist = e.SpawnEntity("MobHuman", map.GridCoords); target = e.SpawnEntity("MobHuman", map.GridCoords);
            targetNet = e.GetNetEntity(target);
            pen = e.SpawnEntity("Pen", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), artist);
            Assert.That(e.System<SharedHandsSystem>().TryPickupAnyHand(artist, pen, animate: false), Is.True);
            e.GetComponent<StampComponent>(pen).StampedColor = Color.FromHex("#2456AB");
            var body = e.GetComponent<HumanoidAppearanceComponent>(target);
            var permanent = Content.Tests._DeepLagoon.TattooTests.Drawing(); body.Tattoos = [permanent];
            var click = new AfterInteractEvent(artist, pen, target, map.GridCoords, true);
            e.EventBus.RaiseLocalEvent(pen, click);
            Assert.That(click.Handled, Is.False, "Normal pen interactions are preserved");
            var verbs = new GetVerbsEvent<InteractionVerb>(artist, target, pen, e.GetComponent<HandsComponent>(artist), true, true, true, []);
            e.EventBus.RaiseLocalEvent(target, verbs);
            var draw = verbs.Verbs.Single(v => v.Text == Loc.GetString("dl-pen-draw-verb")); draw.Act!();
            var ui = e.System<UserInterfaceSystem>();
            Assert.That(ui.TryGetUiState<TattooMachineState>(pen, TattooMachineUiKey.Key, out var state), Is.True);
            Assert.That(state!.Washable, Is.True); Assert.That(state.Tattoos, Is.Empty);
            var drawing = Content.Tests._DeepLagoon.TattooTests.Drawing();
            drawing.Strokes[0].Glow = true; drawing.Strokes[0].Color = "#FF0000FF";
            e.EventBus.RaiseLocalEvent(pen, new TattooMachineApplyMessage([drawing], state.Revision) { Actor = artist, UiKey = TattooMachineUiKey.Key });
            saved = body.PenDrawings.Single().Clone();
            Assert.That(saved.Strokes[0].Color, Is.EqualTo("#2456ABFF")); Assert.That(saved.Strokes[0].Glow, Is.False);
            Assert.That(saved.GlowBitmap, Is.Empty); Assert.That(body.Tattoos.Single().ContentEquals(permanent), Is.True);
            Assert.That(ui.TryGetUiState<TattooMachineState>(pen, TattooMachineUiKey.Key, out state), Is.True);
            oldRevision = state!.Revision;
            var serializer = pair.Server.ResolveDependency<ISerializationManager>();
            var restored = serializer.Read<HumanoidAppearanceComponent>(serializer.WriteValue(body, alwaysWrite: true));
            Assert.That(restored.PenDrawings, Is.Empty, "Body/map persistence must not carry pen ink into another round");
            Assert.That(restored.Tattoos.Single().ContentEquals(permanent), Is.True);
        });
        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan; var uid = e.GetEntity(targetNet);
            var body = e.GetComponent<HumanoidAppearanceComponent>(uid);
            Assert.That(body.PenDrawings, Has.Count.EqualTo(1)); Assert.That(body.Tattoos, Has.Count.EqualTo(1));
            Assert.That(e.GetComponent<Robust.Client.GameObjects.SpriteComponent>(uid).LayerMapTryGet("dl-tattoo/" + saved.Id + "/False", out _), Is.True);
        });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan; var body = e.GetComponent<HumanoidAppearanceComponent>(target);
            e.System<ReactiveSystem>().DoEntityReaction(target, new Solution("Water", 1), ReactionMethod.Touch);
            Assert.That(body.PenDrawings, Is.Empty);
            e.EventBus.RaiseLocalEvent(pen, new TattooMachineApplyMessage([saved], oldRevision) { Actor = artist, UiKey = TattooMachineUiKey.Key });
            Assert.That(body.PenDrawings, Is.Empty, "Washing invalidates already-open drafts");
        });
        await pair.Client.WaitPost(() => pair.Client.CfgMan.SetCVar(TattooCVars.Enabled, false));
        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var verbs = new GetVerbsEvent<InteractionVerb>(artist, target, pen, e.GetComponent<HandsComponent>(artist), true, true, true, []);
            e.EventBus.RaiseLocalEvent(target, verbs); Assert.That(verbs.Verbs.Any(v => v.Text == Loc.GetString("dl-pen-draw-verb")), Is.False);
            e.System<UserInterfaceSystem>().TryGetUiState<TattooMachineState>(pen, TattooMachineUiKey.Key, out var state);
            e.EventBus.RaiseLocalEvent(pen, new TattooMachineApplyMessage([saved], state!.Revision) { Actor = artist, UiKey = TattooMachineUiKey.Key });
            Assert.That(e.GetComponent<HumanoidAppearanceComponent>(target).PenDrawings, Is.Empty);
        });
        await pair.Client.WaitPost(() => pair.Client.CfgMan.SetCVar(TattooCVars.Enabled, true));
        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan; var body = e.GetComponent<HumanoidAppearanceComponent>(target); body.TattoosEnabled = false;
            var verbs = new GetVerbsEvent<InteractionVerb>(artist, target, pen, e.GetComponent<HandsComponent>(artist), true, true, true, []);
            e.EventBus.RaiseLocalEvent(target, verbs); Assert.That(verbs.Verbs.Any(v => v.Text == Loc.GetString("dl-pen-draw-verb")), Is.False, "The target's preference is mandatory too");
            e.System<UserInterfaceSystem>().TryGetUiState<TattooMachineState>(pen, TattooMachineUiKey.Key, out var state);
            e.EventBus.RaiseLocalEvent(pen, new TattooMachineApplyMessage([saved], state!.Revision) { Actor = artist, UiKey = TattooMachineUiKey.Key });
            Assert.That(body.PenDrawings, Is.Empty); body.TattoosEnabled = true;
            e.DeleteEntity(pen); e.DeleteEntity(target); e.DeleteEntity(artist);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("Water")]
    [TestCase("SpaceCleaner")]
    [TestCase("Blood")]
    [TestCase("Ethanol")]
    public async Task AnyExternalLiquidWashesInkButDrinkingAndEmptySolutionsDoNot(string reagent)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan; var uid = e.SpawnEntity("MobHuman", Robust.Shared.Map.MapCoordinates.Nullspace);
            var body = e.GetComponent<HumanoidAppearanceComponent>(uid);
            var permanent = Content.Tests._DeepLagoon.TattooTests.Drawing(); body.Tattoos = [permanent]; body.PenDrawings = [permanent.Clone()];
            var chemistry = e.System<ReactiveSystem>();
            chemistry.DoEntityReaction(uid, new Solution(), ReactionMethod.Touch); Assert.That(body.PenDrawings, Has.Count.EqualTo(1));
            chemistry.DoEntityReaction(uid, new Solution(reagent, 1), ReactionMethod.Ingestion); Assert.That(body.PenDrawings, Has.Count.EqualTo(1));
            body.HiddenLayers[HumanoidVisualLayers.Chest] = Content.Shared.Inventory.SlotFlags.OUTERCLOTHING;
            chemistry.DoEntityReaction(uid, new Solution(reagent, 1), ReactionMethod.Touch);
            Assert.That(body.PenDrawings, Is.Empty); Assert.That(body.Tattoos.Single().ContentEquals(permanent), Is.True);
            e.DeleteEntity(uid);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SinkBucketAndRunningShowerWashInkWithoutDeletingPermanentTattoos()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan; var bodyUid = e.SpawnEntity("MobHuman", map.GridCoords);
            var body = e.GetComponent<HumanoidAppearanceComponent>(bodyUid);
            body.Tattoos = [Content.Tests._DeepLagoon.TattooTests.Drawing()];
            var sink = e.SpawnEntity("Sink", map.GridCoords);
            var washing = e.System<PenDrawingWashSystem>(); body.PenDrawings = [Content.Tests._DeepLagoon.TattooTests.Drawing()];
            Assert.That(washing.WashAtSink(sink, bodyUid), Is.True); Assert.That(body.PenDrawings, Is.Empty);
            var bucket = e.SpawnEntity("Bucket", map.GridCoords);
            Assert.That(e.System<SharedHandsSystem>().TryPickupAnyHand(bodyUid, bucket, animate: false), Is.True);
            Assert.That(washing.PourOnSelf(bodyUid, bucket), Is.False, "Empty buckets cannot wash");
            var solutions = e.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetDrainableSolution(bucket, out var source, out _), Is.True);
            solutions.TryAddSolution(source.Value, new Solution("Ethanol", 5)); body.PenDrawings = [Content.Tests._DeepLagoon.TattooTests.Drawing()];
            Assert.That(washing.PourOnSelf(bodyUid, bucket), Is.True); Assert.That(body.PenDrawings, Is.Empty);
            var shower = e.SpawnEntity("DLShower", map.GridCoords);
            e.System<SharedTransformSystem>().AnchorEntity(shower);
            body.PenDrawings = [Content.Tests._DeepLagoon.TattooTests.Drawing()];
            var showerSystem = e.System<ShowerSystem>(); showerSystem.SetRunning(shower, true); showerSystem.Update(0);
            Assert.That(body.PenDrawings, Is.Empty); Assert.That(body.Tattoos, Has.Count.EqualTo(1));
            e.DeleteEntity(shower); e.DeleteEntity(bucket); e.DeleteEntity(sink); e.DeleteEntity(bodyUid);
        });
        await pair.CleanReturnAsync();
    }
}
