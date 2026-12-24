using System.Linq;
using Content.Server._DeepLagoon.LostFound;
using Content.Server.Gravity;
using Content.Server.Mind;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LostFoundCollectionTests
{
    [TestCase("pickup")]
    [TestCase("stack")]
    [TestCase("move")]
    [TestCase("bot")]
    [TestCase("kiosk")]
    [TestCase("transfer")]
    [TestCase("absent")]
    [TestCase("unknown")]
    public async Task OriginalRemainsAvailableUntilVerifiedCommit(string scenario)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var grid = map.Grid.Owner;
        var clock = pair.Server.ResolveDependency<IGameTiming>();
        var office = em.System<LostFoundStorageSystem>();
        var bot = em.System<LostFoundBotSystem>();
        var minds = em.System<MindSystem>();
        var hands = em.System<SharedHandsSystem>();
        var here = new EntityCoordinates(grid, 1.5f, .5f);
        var away = new EntityCoordinates(grid, 3.5f, .5f);
        EntityUid original = default, first = default, second = default, stage = default;
        LostFoundZoneComponent zone = null!;
        var before = 0;
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = 1; x <= 5; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            em.EnsureComponent<GravityComponent>(grid);
            em.System<GravitySystem>().EnableGravity(grid);
            zone = em.EnsureComponent<LostFoundZoneComponent>(grid);
            zone.Terminal = new Vector2i(5, 0);
            zone.Home = new Vector2i(1, 0);
            zone.Areas["lobby"] = [new Box2i(1, 0, 3, 1)];
            zone.IndexAreas();
            bot.Step(grid, zone, map.Grid.Comp, clock.RealTime);
            before = office.Collected;
            first = em.SpawnAttachedTo("MobHuman", away);
            second = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(grid, 4.5f, .5f));
            original = em.SpawnAttachedTo("SpaceCash100", here);
            if (scenario is "transfer" or "absent" or "unknown")
            {
                var owner = minds.CreateMind(null);
                if (scenario != "unknown") minds.TransferTo(owner.Owner, first);
                Assert.That(hands.TryPickupAnyHand(first, original), Is.True);
                Assert.That(hands.TryDrop(first, original), Is.True);
                em.System<SharedTransformSystem>().SetCoordinates(original, here);
                if (scenario == "transfer") minds.TransferTo(owner.Owner, second);
                if (scenario == "absent") minds.TransferTo(owner.Owner, null, createGhost: false);
                minds.TransferTo(minds.CreateMind(null).Owner, first);
            }
        });
        // Let normal drop/hand events and temporary effects finish before
        // advancing the collector's clock to the five-minute boundary.
        if (scenario is "transfer" or "absent" or "unknown")
            await pair.RunTicksSync(clock.TickRate * 5);
        await pair.Server.WaitAssertion(() =>
        {
            var x = em.GetComponent<TransformComponent>(original);
            var children = x.ChildEnumerator;
            var parts = "";
            while (children.MoveNext(out var child))
                parts += $" {em.GetComponent<MetaDataComponent>(child).EntityPrototype?.ID}";
            Assert.That(office.CanStore(original), Is.True,
                $"After drop: location={x.Coordinates}, children={x.ChildCount} {parts}, flags={em.GetComponent<MetaDataComponent>(original).Flags}");
            bot.PromoteDue(clock.RealTime + TimeSpan.FromMinutes(5));
            Assert.That(zone.Ready.ContainsKey(zone.Home), Is.True, $"Not scheduled after dropping at {x.Coordinates}");
            bot.Step(grid, zone, map.Grid.Comp, clock.RealTime);
            Assert.That(office.IsCollecting, Is.True);
            Assert.That(em.EntityExists(original), Is.True);
            Assert.That(office.Collected, Is.EqualTo(before));
        });

        for (var i = 0; i < 180 && office.IsCollecting && office.ProbeMap == null; i++)
            await pair.RunTicksSync(1);

        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(office.ProbeMap, Is.Not.Null, "The probe never reached its isolated stage.");
            stage = office.ProbeMap!.Value;
            Assert.That(em.EntityExists(original), Is.True);
            Assert.That(office.Collected, Is.EqualTo(before));
            var transform = em.System<SharedTransformSystem>();
            switch (scenario)
            {
                case "pickup":
                    Assert.That(hands.TryPickupAnyHand(first, original), Is.True);
                    break;
                case "stack":
                    em.System<SharedStackSystem>().SetCount(original, 37);
                    break;
                case "move":
                    // Moving even within the same tile must invalidate the captured position.
                    transform.SetCoordinates(original, new EntityCoordinates(grid, 1.75f, .5f));
                    break;
                case "bot":
                    transform.SetCoordinates(zone.Bot, new EntityCoordinates(grid, 2.5f, .5f));
                    break;
                case "kiosk":
                    em.DeleteEntity(zone.TerminalUid);
                    break;
            }
        });

        for (var i = 0; i < 180 && office.IsCollecting; i++)
            await pair.RunTicksSync(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(office.IsCollecting, Is.False);
            Assert.That(em.EntityExists(stage), Is.False);
            var success = scenario is "transfer" or "absent" or "unknown";
            Assert.That(em.EntityExists(original), Is.EqualTo(!success));
            Assert.That(office.Collected, Is.EqualTo(before + (success ? 1 : 0)));
            if (!success)
            {
                if (scenario == "pickup") Assert.That(hands.EnumerateHeld(first), Does.Contain(original));
                if (scenario == "stack") Assert.That(em.GetComponent<StackComponent>(original).Count, Is.EqualTo(37));
                return;
            }

            var terminal = zone.TerminalUid;
            if (scenario == "absent")
            {
                Assert.That(office.Available(terminal, first), Is.Empty);
                office.Advance(clock.RealTime + TimeSpan.FromMinutes(11));
                Assert.That(office.Available(terminal, first).Single().Reserved, Is.EqualTo(TimeSpan.Zero));
                return;
            }

            var row = office.Available(terminal, second).Single();
            if (scenario == "transfer")
            {
                Assert.That(row.Reserved, Is.GreaterThan(TimeSpan.Zero));
                Assert.That(office.Available(terminal, first), Is.Empty);
                Assert.That(office.TryClaim(terminal, first, row.Id, out _), Is.False);
            }
            else
            {
                Assert.That(row.Reserved, Is.EqualTo(TimeSpan.Zero));
                Assert.That(office.Available(terminal, first).Single().Id, Is.EqualTo(row.Id));
            }
            Assert.That(office.TryClaim(terminal, second, row.Id, out _), Is.True);
            Assert.That(office.TryClaim(terminal, second, row.Id, out _), Is.False);
            Assert.That(em.GetComponent<StackComponent>(hands.EnumerateHeld(second).Single()).Count, Is.EqualTo(100));
        });
        await pair.CleanReturnAsync();
    }
}
