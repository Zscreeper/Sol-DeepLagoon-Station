using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client._DeepLagoon.Climbing;
using Content.Client.Interaction;
using Content.Server.Gravity;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.ActionBlocker;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Cuffs;
using Content.Shared.Damage;
using Content.Shared.DragDrop;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Traits.Assorted.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class TableClimbTests
{
    [Test]
    public async Task SelfDropUsesTableRulesWithoutChangingOtherDragActions()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { Destructive = true, Connected = true, PreloadClientResources = true });
        var map = await pair.CreateTestMap();
        var weightlessMap = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid floating = default, floatingGlass = default;
        var actors = new EntityUid[9];
        var tables = new EntityUid[actors.Length];
        NetEntity player = default, table = default, pole = default, item = default;
        EntityUid bystander = default, helper = default;
        EntityCoordinates At(int lane, int x = 0) => new(map.Grid, x + .5f, lane * 2 + .5f);
        ClimbingComponent State(int lane) => e.GetComponent<ClimbingComponent>(actors[lane]);
        ClimbableComponent Surface(int lane) => e.GetComponent<ClimbableComponent>(tables[lane]);
        void Drop(int lane, EntityUid? user = null)
        {
            var drop = new DragDropTargetEvent(user ?? actors[lane], actors[lane]);
            e.EventBus.RaiseLocalEvent(tables[lane], ref drop);
            Assert.That(drop.Handled, Is.True, $"drop in lane {lane}");
        }

        await pair.Server.WaitAssertion(() =>
        {
            e.System<SharedMapSystem>().SetTile(weightlessMap.Grid, new Vector2i(1, 0), weightlessMap.Tile.Tile);
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(weightlessMap.Grid);
            floating = e.SpawnEntity("MobHuman", new EntityCoordinates(weightlessMap.Grid, .5f, .5f));
            floatingGlass = e.SpawnEntity("TableGlass", new EntityCoordinates(weightlessMap.Grid, 1.5f, .5f));
            for (var y = 0; y <= 16; y++)
            for (var x = -1; x <= 5; x++)
                e.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            e.System<GravitySystem>().EnableGravity(map.Grid);
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            for (var i = 0; i < actors.Length; i++)
            {
                actors[i] = e.SpawnEntity("MobHuman", At(i));
                tables[i] = e.SpawnEntity(i is 3 or 8 ? "TableGlass" : "Table", At(i, 1));
            }
            e.SpawnEntity("Table", At(0, 2));
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), actors[0]);
            player = e.GetNetEntity(actors[0]);
            table = e.GetNetEntity(tables[0]);
            pole = e.GetNetEntity(e.SpawnEntity("DLLustWishDancePole", At(0, 1)));
            item = e.GetNetEntity(e.SpawnEntity("Paper", At(0, 1)));
            bystander = e.SpawnEntity("MobHuman", At(1, 2));
            helper = e.SpawnEntity("MobHuman", At(7).Offset(Vector2.UnitY));
            var cuffs = e.SpawnEntity("Handcuffs", At(2));
            Assert.That(e.System<SharedCuffableSystem>().TryAddNewCuffs(actors[2], actors[2], cuffs), Is.True);
            var heavy = actors[4];
            var fixtures = e.GetComponent<FixturesComponent>(heavy);
            var fixture = fixtures.Fixtures["fix1"];
            e.System<SharedPhysicsSystem>().SetDensity(heavy, "fix1", fixture, fixture.Density * 2.1f, manager: fixtures);
            e.EnsureComponent<FlightComponent>(actors[8]).On = true;
        });

        await pair.RunTicksSync(18);
        await pair.Client.WaitAssertion(() =>
        {
            var c = pair.Client.EntMan;
            var drag = c.System<DragDropSystem>();
            var resolve = typeof(DragDropSystem).GetMethod("ResolveDrop", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var body = c.GetEntity(player);
            var canDrag = new CanDragEvent();
            c.EventBus.RaiseLocalEvent(body, ref canDrag);
            Assert.That(canDrag.Handled, Is.True);
            foreach (var target in new[] { table, pole, item })
            {
                var result = resolve.Invoke(drag, [body, body, new[] { c.GetEntity(target) }, false]);
                Assert.That(result, Is.EqualTo(c.GetEntity(table)), $"target {target}");
            }
            c.RaisePredictiveEvent(new DragDropRequestEvent(player, table));
        });
        await pair.Server.WaitAssertion(() =>
        {
            var climb = e.System<ClimbSystem>();
            Assert.That(climb.TableClimbDelay(floating).TotalSeconds, Is.EqualTo(.4).Within(.001));
            climb.TryClimbTable(floating, floatingGlass, e.GetComponent<ClimbableComponent>(floatingGlass));
            Assert.That(climb.TableClimbDelay(actors[0]).TotalSeconds, Is.EqualTo(2));
            var xeno = e.SpawnEntity("MobXeno", At(0, 5));
            Assert.That(climb.TableClimbDelay(xeno).TotalSeconds, Is.LessThan(2));
            e.DeleteEntity(xeno);
            Assert.That(climb.TableClimbDelay(actors[2]).TotalSeconds, Is.EqualTo(4));
            Assert.That(e.System<ActionBlockerSystem>().CanInteract(actors[2], tables[2]), Is.False);
            Assert.That(climb.CanClimbTable(actors[2], tables[2], Surface(2)), Is.True);
            Assert.That(climb.TableClimbDelay(actors[4]).TotalSeconds, Is.EqualTo(4));
            var body = e.GetComponent<HumanoidAppearanceComponent>(actors[6]);
            body.Height = .6f;
            e.EnsureComponent<ClimbDelayModifierComponent>(actors[6]).ClimbDelayMultiplier = .5f;
            Assert.That(climb.TableClimbDelay(actors[6]).TotalSeconds, Is.EqualTo(1.4).Within(.001));
            e.EnsureComponent<LustWishWornEffectsComponent>(actors[6]).HandsBlocked = true;
            Assert.That(climb.TableClimbDelay(actors[6]).TotalSeconds, Is.EqualTo(2.8).Within(.001));
            Assert.That(e.System<ActionBlockerSystem>().CanInteract(actors[6], tables[6]), Is.False);
            Assert.That(climb.CanClimbTable(actors[6], tables[6], Surface(6)), Is.True);
            var examine = new ExaminedEvent(new FormattedMessage(), tables[3], actors[3], true, true);
            e.EventBus.RaiseLocalEvent(tables[3], examine);
            Assert.That(examine.GetTotalMessage().ToString(), Does.Contain("веса").Or.Contain("weight"));
            for (var lane = 1; lane <= 6; lane++)
                Drop(lane);
            Drop(7, helper);
            Drop(8);
        });

        await pair.RunSeconds(.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.GetComponent<ClimbingComponent>(floating).IsClimbing, Is.True);
            Assert.That(e.HasComponent<StunnedComponent>(floating) || e.Deleted(floatingGlass), Is.False);
            Assert.That(Surface(0).TableAttempt, Is.Not.Null, "client request reached the server");
            var push = new InteractHandEvent(bystander, tables[1]);
            e.EventBus.RaiseLocalEvent(tables[1], push);
            Assert.That(push.Handled, Is.True);
            Assert.That(e.HasComponent<KnockedDownComponent>(actors[1]), Is.True);
            e.System<SharedTransformSystem>().SetCoordinates(actors[5], At(5, -1));
            var damage = new DamageSpecifier();
            damage.DamageDict["Blunt"] = 10;
            e.System<DamageableSystem>().TryChangeDamage(actors[6], damage);
        });
        await pair.RunSeconds(1.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.Deleted(floatingGlass) || e.HasComponent<KnockedDownComponent>(floating), Is.False);
            Assert.That(State(0).IsClimbing, Is.False);
            Assert.That(State(7).IsClimbing, Is.True, "the usual assisted climb still takes 1.5 s");
            Assert.That(e.HasComponent<StunnedComponent>(actors[7]), Is.False);
            Assert.That(Surface(5).TableAttempt, Is.Null);
            Assert.That(Surface(6).TableAttempt, Is.Null);
        });
        await pair.RunSeconds(.7f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(State(0).IsClimbing, Is.True);
            Assert.That(e.HasComponent<StunnedComponent>(actors[0]), Is.True);
            Assert.That(e.System<StandingStateSystem>().IsDown(actors[0]), Is.False);
            Assert.That(State(1).IsClimbing || State(2).IsClimbing || State(4).IsClimbing, Is.False);
            Assert.That(e.Deleted(tables[3]), Is.True);
            Assert.That(e.HasComponent<KnockedDownComponent>(actors[3]), Is.True);
            Assert.That(e.GetComponent<DamageableComponent>(actors[3]).TotalDamage.Float(), Is.Positive);
            Assert.That(e.Deleted(tables[8]), Is.False);
        });
        await pair.Client.WaitAssertion(() =>
        {
            var c = pair.Client.EntMan;
            var body = c.GetEntity(player);
            var sprite = c.GetComponent<SpriteComponent>(body);
            c.System<SpriteSystem>().SetOffset((body, sprite), Vector2.Zero);
            c.System<TableClimbVisualSystem>().FrameUpdate(0);
            c.System<Content.Client._DeepLagoon.LustWish.LustWishDancePoleVisualSystem>().FrameUpdate(0);
            Assert.That(sprite.Offset.Y * 32, Is.EqualTo(9), "do not stack table and pole offsets");
        });
        await pair.RunSeconds(2.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.HasComponent<StunnedComponent>(actors[0]), Is.False);
            Assert.That(State(2).IsClimbing, Is.True);
            Assert.That(e.Deleted(tables[4]), Is.True);
            Assert.That(e.HasComponent<KnockedDownComponent>(actors[1]), Is.False);
            Assert.That(e.HasComponent<KnockedDownComponent>(actors[3]), Is.True);
            e.System<SharedMoverController>().SetVelocityDirection((actors[0], e.GetComponent<InputMoverComponent>(actors[0])),
                Direction.East, 0, true);
        });
        await pair.RunSeconds(.23f);
        await pair.Client.WaitAssertion(() =>
        {
            var c = pair.Client.EntMan;
            var body = c.GetEntity(player);
            var sprite = c.GetComponent<SpriteComponent>(body);
            c.System<SpriteSystem>().SetOffset((body, sprite), Vector2.Zero);
            c.System<TableClimbVisualSystem>().FrameUpdate(0);
            Assert.That(sprite.Offset.Y * 32, Is.EqualTo(8), "stepped onto the adjacent table");
        });
        await pair.RunSeconds(.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(State(0).IsClimbing, Is.False);
            Assert.That(State(0).DisabledFixtureMasks, Is.Empty);
            Assert.That(e.GetComponent<DamageableComponent>(floating).TotalDamage.Float(), Is.Zero);
        });
        await pair.CleanReturnAsync();
    }
}
