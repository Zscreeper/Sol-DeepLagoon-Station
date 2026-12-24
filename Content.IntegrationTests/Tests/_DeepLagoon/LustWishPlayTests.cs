using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client._DeepLagoon.LustWish;
using Content.Client.UserInterface.Systems.Chat;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Server._DeepLagoon.LustWish;
using Content.Server.PowerCell;
using Content.Shared._DeepLagoon.BodyCustomization;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Bed.Sleep;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.StatusEffect;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.VendingMachines;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using ClientSprite = Robust.Client.GameObjects.SpriteComponent;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LustWishPlayTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void Hold(IEntityManager e, EntityUid user, EntityUid item)
    {
        var hands = e.System<SharedHandsSystem>();
        foreach (var hand in hands.EnumerateHands(user).ToArray())
            if (hand.HeldEntity != null) hands.TryDrop(user, hand, checkActionBlocker: false);
        Assert.That(hands.TryPickupAnyHand(user, item), Is.True);
        Assert.That(hands.IsHolding(user, item, out var held), Is.True);
        hands.SetActiveHand(user, held);
    }

    private static void Click(IEntityManager e, EntityUid user, EntityUid target, EntityUid item)
    {
        var click = new AfterInteractEvent(user, item, target, e.GetComponent<TransformComponent>(target).Coordinates, true);
        e.EventBus.RaiseLocalEvent(item, click);
        Assert.That(click.Handled, Is.True);
    }

    internal static void Press(IEntityManager e, EntityUid user, EntityUid item, string key)
    {
        var id = e.GetComponent<LustWishStudioComponent>(item).ItemActions[key];
        var action = e.GetComponent<InstantActionComponent>(id);
        Assert.That(action.AttachedEntity, Is.EqualTo(user), key);
        e.System<SharedActionsSystem>().PerformAction(user, null, id, action, action.Event, TimeSpan.Zero);
        Assert.That(action.Event!.Handled, Is.True, key);
    }

    [Test]
    public async Task SleepInjectorIsSingleUseAndRepeatedDosesDoNotExtendSleep()
    {
        const string product = "DLLustWishSleepInjector";
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid user = default, target = default, observer = default;
        var solutions = e.System<SharedSolutionContainerSystem>();
        var status = e.System<StatusEffectsSystem>();

        EntityUid Inject(EntityUid recipient)
        {
            var pen = e.SpawnEntity(product, map.GridCoords);
            Hold(e, user, pen);
            if (user == recipient)
            {
                var use = new UseInHandEvent(user);
                e.EventBus.RaiseLocalEvent(pen, use);
                Assert.That(use.Handled, Is.True);
            }
            else
                Click(e, user, recipient, pen);

            Assert.That(solutions.TryGetSolution(pen, "pen", out _, out var contents), Is.True);
            Assert.That(contents!.Volume.Float(), Is.Zero);
            return pen;
        }

        await pair.Server.WaitAssertion(() =>
        {
            var pack = pair.Server.ResolveDependency<IPrototypeManager>()
                .Index<VendingMachineInventoryPrototype>("DLLustWishInventory");
            Assert.That(pack.StartingInventory[product], Is.EqualTo(4));
            Assert.That(pack.Categories.Single(c => c.Name.Id == "dl-lustwish-vending-chemistry").Items.Contains(product), Is.True);
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            target = e.SpawnEntity("MobHuman", map.GridCoords);
            observer = e.SpawnEntity("MobHuman", map.GridCoords);
            var spent = Inject(target);
            Assert.That(e.HasComponent<LustWishSedationComponent>(target), Is.True);
            Assert.That(e.HasComponent<SleepingComponent>(target), Is.False);
            var beaker = e.SpawnEntity("CryoxadoneBeakerSmall", map.GridCoords);
            Assert.That(solutions.TryGetDrawableSolution(beaker, out _, out _), Is.True);
            e.EventBus.RaiseLocalEvent(spent, new AfterInteractEvent(user, spent, beaker, map.GridCoords, true));
            Click(e, user, observer, spent);
            Assert.That(e.HasComponent<LustWishSedationComponent>(observer), Is.False);
            Assert.That(solutions.TryGetSolution(spent, "pen", out _, out var empty), Is.True);
            Assert.That(empty!.Volume.Float(), Is.Zero);
        });

        await pair.RunSeconds(2.8f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.HasComponent<SleepingComponent>(target), Is.False);
            Inject(target);
        });
        await pair.RunSeconds(.4f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.HasComponent<SleepingComponent>(target), Is.True);
            Assert.That(e.HasComponent<ForcedSleepingComponent>(target), Is.True);
            Assert.That(e.System<SleepingSystem>().TryWaking(target, user: user), Is.False);
            Assert.That(status.TryGetTime(target, "ForcedSleep", out var before), Is.True);
            Assert.That(before!.Value.Item2 - before.Value.Item1, Is.EqualTo(TimeSpan.FromSeconds(60)));
            Inject(target);
            Assert.That(status.TryGetTime(target, "ForcedSleep", out var after), Is.True);
            Assert.That(after, Is.EqualTo(before));
            Inject(user);
        });
        await pair.RunSeconds(3.2f);
        await pair.Server.WaitAssertion(() => Assert.That(e.HasComponent<ForcedSleepingComponent>(user), Is.True));
        await pair.RunSeconds(56.3f);
        await pair.Server.WaitAssertion(() => Assert.That(e.HasComponent<SleepingComponent>(target), Is.True));
        await pair.RunSeconds(.6f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.HasComponent<SleepingComponent>(target), Is.False);
            Assert.That(e.HasComponent<ForcedSleepingComponent>(target), Is.False);
            Assert.That(e.HasComponent<LustWishSedationComponent>(target), Is.False);
            Assert.That(e.HasComponent<SleepingComponent>(user), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DancePoleOnTableSupportsOneDancerAndReleasesOnMovement()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { Destructive = true, Connected = true, PreloadClientResources = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        var center = new EntityCoordinates(map.Grid, .5f, .5f);
        var side = center.Offset(Vector2.UnitX);
        EntityUid table = default, pole = default, user = default, builder = default;
        NetEntity poleNet = default, tableNet = default, userNet = default;
        void Dance(EntityUid who)
        {
            var click = new InteractHandEvent(who, pole);
            e.EventBus.RaiseLocalEvent(pole, click);
            Assert.That(click.Handled, Is.True);
        }

        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Gravity.GravitySystem>().EnableGravity(map.Grid);
            for (var x = -3; x <= 2; x++)
                e.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            e.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(0, 1), map.Tile.Tile);
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            table = e.SpawnEntity("Table", center);
            builder = e.SpawnEntity("MobHuman", center);
            user = e.SpawnEntity("MobHuman", side);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
            userNet = e.GetNetEntity(user);
            tableNet = e.GetNetEntity(table);
            Assert.That(e.System<LustWishDancePoleSystem>().CanInstall(builder), Is.False);
            e.System<Content.Shared.Climbing.Systems.ClimbSystem>().Climb(builder, builder, table, silent: true);
            var kit = e.SpawnEntity("DLLustWishDancePoleKit", center);
            Hold(e, builder, kit);
            var use = new Content.Shared.Interaction.Events.UseInHandEvent(builder);
            e.EventBus.RaiseLocalEvent(kit, use);
            Assert.That(use.Handled, Is.True);
        });
        await pair.RunSeconds(3.3f);
        await pair.Server.WaitAssertion(() =>
        {
            pole = e.EntityQuery<LustWishDancePoleComponent>().Single().Owner;
            poleNet = e.GetNetEntity(pole);
            Assert.That(e.GetComponent<Robust.Shared.Physics.Components.PhysicsComponent>(pole).CanCollide, Is.False);
            Assert.That(e.GetComponent<Robust.Shared.Physics.Components.PhysicsComponent>(table).CanCollide, Is.True);
            Assert.That(e.System<LustWishDancePoleSystem>().CanInstall(builder), Is.False);
            e.System<SharedTransformSystem>().SetCoordinates(builder, center.Offset(Vector2.UnitY));
            Dance(user);
            Dance(builder);
            Assert.That(e.GetComponent<LustWishDancePoleComponent>(pole).Dancer, Is.EqualTo(user));
            Assert.That(e.HasComponent<LustWishPoleDancerComponent>(builder), Is.False);
            Assert.That(e.GetComponent<Content.Shared.Climbing.Components.ClimbingComponent>(user).IsClimbing, Is.True);
            Assert.That(e.GetComponent<TransformComponent>(user).Coordinates, Is.EqualTo(center));
            Assert.That(e.System<ActionBlockerSystem>().CanMove(user), Is.True);
        });

        void CheckPose(bool behind, float minHeight)
        {
            var c = pair.Client.EntMan;
            var body = c.GetEntity(userNet);
            var sprite = c.GetComponent<Robust.Client.GameObjects.SpriteComponent>(body);
            var poleSprite = c.GetComponent<Robust.Client.GameObjects.SpriteComponent>(c.GetEntity(poleNet));
            var tableSprite = c.GetComponent<Robust.Client.GameObjects.SpriteComponent>(c.GetEntity(tableNet));
            c.System<Robust.Client.GameObjects.SpriteSystem>().SetOffset((body, sprite), Vector2.Zero);
            c.System<LustWishDancePoleVisualSystem>().FrameUpdate(0);
            Assert.That(poleSprite.DrawDepth, Is.GreaterThan(tableSprite.DrawDepth));
            Assert.That(poleSprite.DrawDepth > sprite.DrawDepth, Is.EqualTo(behind));
            Assert.That(sprite.Offset.Y * 32, Is.GreaterThanOrEqualTo(minHeight));
        }

        await pair.RunSeconds(2.6f);
        await pair.Client.WaitAssertion(() => CheckPose(false, 17));
        await pair.RunSeconds(.9f);
        await pair.Client.WaitAssertion(() =>
        {
            CheckPose(true, 18);
            var client = pair.Client.EntMan;
            var body = client.GetEntity(userNet);
            var sprite = client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(body);
            var dance = client.GetComponent<LustWishPoleDancerComponent>(body);
            var started = dance.Started;
            var now = pair.Client.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime;
            // Sample the final 0.6 seconds as rendered at 60 FPS, independent of server ticks.
            var x = new float[37];
            for (var frame = 0; frame < x.Length; frame++)
            {
                dance.Started = now - TimeSpan.FromSeconds(5 + frame / 60d);
                client.System<Robust.Client.GameObjects.SpriteSystem>().SetOffset((body, sprite), Vector2.Zero);
                client.System<LustWishDancePoleVisualSystem>().FrameUpdate(0);
                x[frame] = sprite.Offset.X * 32;
                Assert.That(sprite.Offset.Y * 32, Is.EqualTo(9f).Within(.01f));
            }
            dance.Started = started;
            Assert.That(x[0], Is.Zero);
            Assert.That(x[^1], Is.Zero);
            Assert.That(x.Max(), Is.EqualTo(2f).Within(.05f));
            Assert.That(x.Min(), Is.EqualTo(-2f).Within(.05f));
            Assert.That(x.Take(18).All(value => value >= 0), Is.True);
            Assert.That(x.Skip(19).All(value => value <= 0), Is.True);
            Assert.That(x.Zip(x.Skip(1), (a, b) => MathF.Abs(b - a)).Max(), Is.LessThan(.55f));
            Assert.That(MathF.Abs(x[1]) + MathF.Abs(x[^2]), Is.LessThan(.08f));
        });
        await pair.RunSeconds(2.4f);
        await pair.Client.WaitAssertion(() => CheckPose(false, 9));
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.GetComponent<LustWishDancePoleComponent>(pole).Dancer, Is.Null);
            Assert.That(e.HasComponent<LustWishPoleDancerComponent>(user), Is.False);
            Assert.That(e.GetComponent<TransformComponent>(user).LocalRotation, Is.EqualTo(Angle.Zero));
            Dance(user);
            var input = e.GetComponent<InputMoverComponent>(user);
            var mover = e.System<Content.Shared.Movement.Systems.SharedMoverController>();
            mover.SetVelocityDirection((user, input), Direction.East, 0, true);
            mover.SetVelocityDirection((user, input), Direction.East, 0, false);
            Assert.That(e.GetComponent<LustWishDancePoleComponent>(pole).Dancer, Is.Null);
            Dance(user);
            e.System<SharedTransformSystem>().SetCoordinates(user, side);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.HasComponent<LustWishPoleDancerComponent>(user), Is.False);
            Assert.That(e.GetComponent<Content.Shared.Climbing.Components.ClimbingComponent>(user).IsClimbing, Is.False);
            Dance(builder);
            Assert.That(e.GetComponent<LustWishDancePoleComponent>(pole).Dancer, Is.EqualTo(builder));
            e.DeleteEntity(pole);
            Assert.That(e.HasComponent<LustWishPoleDancerComponent>(builder), Is.False);
            e.DeleteEntity(builder);
            e.DeleteEntity(table);
            pole = e.SpawnEntity("DLLustWishDancePole", center);
            e.System<Content.Shared.Movement.Systems.SharedMoverController>()
                .SetVelocityDirection((user, e.GetComponent<InputMoverComponent>(user)), Direction.West, 0, true);
        });
        await pair.RunSeconds(.65f);
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Shared.Movement.Systems.SharedMoverController>()
                .SetVelocityDirection((user, e.GetComponent<InputMoverComponent>(user)), Direction.West, 0, false);
            Assert.That(e.GetComponent<TransformComponent>(user).LocalPosition.X, Is.LessThan(0f),
                "A floor pole must not stop a walking player.");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CropUsesMolotSoundAndEffectsWithoutDamage()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { Destructive = true, Connected = true, PreloadClientResources = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid user = default, target = default, crop = default;
        NetEntity targetNet = default;
        int Sounds() => e.EntityQuery<Robust.Shared.Audio.Components.AudioComponent>()
            .Count(a => a.FileName == "/Audio/_DeepLagoon/Weapons/whip.ogg");
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            var expected = new[] { 15f, 7.5f, 30f, 15f };
            for (var i = 3; i >= 0; i--)
            {
                crop = e.SpawnEntity("DLLustWishCrop", map.GridCoords);
                target = e.SpawnEntity("MobHuman", map.GridCoords);
                e.System<LustWishEquipmentSystem>().ConfigureStudio(crop, i, "");
                Hold(e, user, crop);
                var damage = e.GetComponent<Content.Shared.Damage.DamageableComponent>(target).TotalDamage;
                var sounds = Sounds();
                if (i == 2)
                    typeof(LustWishEquipmentSystem).GetMethod("HandleStudioRequest", Private)!
                        .Invoke(e.System<LustWishEquipmentSystem>(), [user, target,
                            new LustWishGearRequestEvent(e.GetNetEntity(target), "studio-held")]);
                else
                    Click(e, user, target, crop);
                Click(e, user, target, crop);
                Assert.That(Sounds(), Is.EqualTo(sounds + 1), "Only one sound during the cooldown");
                Assert.That(e.GetComponent<InteractionPanelArousalComponent>(target).Current, Is.EqualTo(expected[i]));
                Assert.That(e.GetComponent<Content.Shared.Damage.DamageableComponent>(target).TotalDamage, Is.EqualTo(damage));
                Assert.That(e.HasComponent<Content.Shared.Jittering.JitteringComponent>(target), Is.True);
                var effect = e.GetComponent<LustWishCropEffectComponent>(target);
                var seconds = i % 2 == 0 ? 10 : 5;
                Assert.That(effect.JitterUntil - effect.LastHit, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
                Assert.That(effect.DizzyUntil - effect.LastHit, Is.EqualTo(TimeSpan.FromSeconds(seconds * 2)));
                Assert.That(e.GetComponent<LustWishStudioComponent>(crop).NextUse - effect.LastHit,
                    Is.EqualTo(TimeSpan.FromSeconds(2)));
            }
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), target);
            targetNet = e.GetNetEntity(target);
        });
        await pair.RunTicksSync(24);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var body = client.GetEntity(targetNet);
            Assert.That(client.HasComponent<LustWishCropEffectComponent>(body), Is.True);
            var settings = pair.Client.ResolveDependency<Robust.Shared.Configuration.IConfigurationManager>();
            Vector2 Offset(float intensity)
            {
                settings.SetCVar(Content.Shared.CCVar.CCVars.ScreenShakeIntensity, intensity);
                var ev = new Content.Shared.Camera.GetEyeOffsetEvent();
                client.EventBus.RaiseLocalEvent(body, ref ev);
                return ev.Offset;
            }
            var baseline = Offset(0);
            var displacement = (Offset(1) - baseline).Length();
            Assert.That(displacement, Is.InRange(.001f, .251f));
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            var effect = e.GetComponent<LustWishCropEffectComponent>(target);
            var previous = effect.LastHit;
            Click(e, user, target, crop);
            Assert.That(effect.LastHit, Is.GreaterThan(previous));
            Assert.That(effect.DizzyUntil - effect.LastHit, Is.EqualTo(TimeSpan.FromSeconds(20)));
            Assert.That(e.System<Content.Shared.Standing.StandingStateSystem>().Down(target, playSound: false), Is.True);
            Assert.That(effect.DizzyUntil - effect.LastHit, Is.EqualTo(TimeSpan.FromSeconds(4)));
            Assert.That(effect.JitterUntil - effect.LastHit, Is.EqualTo(TimeSpan.FromSeconds(2)));
            var mouth = new BeforeRangedInteractEvent(user, crop, user, map.GridCoords, true);
            e.EventBus.RaiseLocalEvent(crop, mouth);
            Assert.That(mouth.Handled, Is.True);
            Assert.That(e.System<InventorySystem>().TryGetSlotEntity(user, "mask", out var held), Is.True);
            Assert.That(held, Is.EqualTo(crop));
            Assert.That(e.HasComponent<LustWishCropEffectComponent>(user), Is.False);
        });
        await pair.RunSeconds(5.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.HasComponent<LustWishCropEffectComponent>(target), Is.False);
            Assert.That(e.HasComponent<Content.Shared.Jittering.JitteringComponent>(target), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TailWithoutProfileFeatureHasIndependentRemovalAction()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        var client = pair.Client.EntMan;
        EntityUid user = default, tail = default, collar = default;
        NetEntity tailNet = default, collarNet = default, userNet = default;
        LustWishAccessoryComponent Gear() => server.GetComponent<LustWishAccessoryComponent>(tail);
        void ClickSelf() => server.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, user);

        await pair.Server.WaitAssertion(() =>
        {
            server.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = server.SpawnEntity("MobSynth", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
            server.GetComponent<HumanoidAppearanceComponent>(user).BodyFeatures = [];
            Assert.That(server.System<InteractionPanelArousalSystem>().CanExposePart(user, "anus"), Is.False);
            var uniform = server.SpawnEntity("ClothingUniformJumpsuitColorGrey", map.GridCoords);
            var inventory = server.System<InventorySystem>();
            Hold(server, user, uniform);
            Assert.That(inventory.TryEquip(user, uniform, "jumpsuit"), Is.True);
            tail = server.SpawnEntity("DLLustWishTailPlug", map.GridCoords);
            userNet = server.GetNetEntity(user);
            tailNet = server.GetNetEntity(tail);
            Hold(server, user, tail);
            ClickSelf();
            Assert.That(server.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishWearEvent), Is.False);
            Assert.That(Gear().RemoveAction, Is.Null);
            Assert.That(inventory.TryUnequip(user, "jumpsuit"), Is.True);
            var suit = server.SpawnEntity("ClothingOuterHardsuitBasic", map.GridCoords);
            Hold(server, user, suit);
            Assert.That(inventory.TryEquip(user, suit, "outerClothing"), Is.True);
            Hold(server, user, tail);
            ClickSelf();
            Assert.That(server.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishWearEvent), Is.False);
            Assert.That(inventory.TryUnequip(user, "outerClothing"), Is.True);
            var briefs = server.SpawnEntity("DLLustWishLatexBriefs", map.GridCoords);
            Hold(server, user, briefs);
            Assert.That(inventory.TryEquip(user, briefs, "underwearbottom"), Is.True);
            var coat = server.SpawnEntity("ClothingOuterCoatLab", map.GridCoords);
            Hold(server, user, coat);
            Assert.That(inventory.TryEquip(user, coat, "outerClothing"), Is.True);
            Hold(server, user, tail);
            ClickSelf();
        });
        await pair.RunSeconds(1.7f);
        await pair.Server.WaitAssertion(() => Assert.That(Gear().Wearer, Is.Null));
        await pair.RunSeconds(.6f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Gear().Wearer, Is.EqualTo(user));
            Assert.That(server.System<InteractionPanelArousalSystem>().CanExposePart(user, "anus"), Is.False);
            collar = server.SpawnEntity("DLLustWishTagCollar", map.GridCoords);
            collarNet = server.GetNetEntity(collar);
            Hold(server, user, collar);
            ClickSelf();
            Assert.That(server.GetComponent<LustWishAccessoryComponent>(collar).Wearer, Is.EqualTo(user));
            server.System<LustWishEquipmentSystem>().Refresh(user);
        });
        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var actions = client.System<Content.Client.Actions.ActionsSystem>();
            var sprite = client.GetComponent<ClientSprite>(client.GetEntity(userNet));
            sprite.EnableDirectionOverride = true;
            foreach (var (direction, pixels) in new[] { (Direction.East, 1), (Direction.West, -1), (Direction.North, 0) })
            {
                sprite.DirectionOverride = direction;
                client.System<LustWishVisualSystem>().FrameUpdate(0);
                Assert.That(sprite.LayerMapTryGet("lustwish/plug", out var index), Is.True);
                Assert.That(sprite.LayerData[index].Offset.X * 32, Is.EqualTo(pixels));
            }
            sprite.EnableDirectionOverride = false;
            var provided = actions.GetClientActions().Where(a => a.Comp.Container == client.GetEntity(tailNet)).ToArray();
            Assert.That(provided.Select(a => client.GetComponent<MetaDataComponent>(a.Id).EntityPrototype?.ID),
                Is.EquivalentTo(new[] { "ActionLustWishRemove", "ActionLustWishChooseColor", "ActionLustWishVariant" }));
            var remove = provided.Single(a => a.Comp is InstantActionComponent { Event: LustWishRemoveActionEvent });
            Assert.That(remove.Comp.AutoPopulate, Is.True);
            Assert.That(actions.GetClientActions().Count(a => a.Comp is InstantActionComponent { Event: LustWishRemoveActionEvent }), Is.EqualTo(2));
            actions.TriggerAction(remove.Id, remove.Comp);
        });
        await pair.RunSeconds(1.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Gear().Wearer, Is.EqualTo(user));
            Assert.That(server.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishRemoveAccessoryEvent && d.Args.Delay == TimeSpan.FromSeconds(2)), Is.True);
        });
        await pair.RunSeconds(1f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Gear().Wearer, Is.Null);
            Assert.That(server.GetComponent<LustWishAccessoryComponent>(collar).Wearer, Is.EqualTo(user));
        });
        await pair.Client.WaitAssertion(() =>
        {
            var remaining = client.System<Content.Client.Actions.ActionsSystem>().GetClientActions()
                .Single(a => a.Comp is InstantActionComponent { Event: LustWishRemoveActionEvent });
            Assert.That(remaining.Comp.Container, Is.EqualTo(client.GetEntity(collarNet)));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SleepbagHopsAndStandRestraints()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        var pos = new EntityCoordinates(map.Grid, new Vector2(.5f, .5f));
        EntityUid user = default, helper = default, stand = default, bag = default;
        NetEntity standNet = default;
        Vector2 Position() => e.GetComponent<TransformComponent>(user).LocalPosition;
        var start = Vector2.Zero;
        void Move(bool on, bool sprint = false)
        {
            var mover = e.System<SharedMoverController>();
            var input = e.GetComponent<InputMoverComponent>(user);
            mover.SetSprinting((user, input), 0, sprint);
            mover.SetVelocityDirection((user, input), Direction.East, 0, on);
        }
        void Verb(EntityUid actor, string key) => e.System<Content.Shared.Verbs.SharedVerbSystem>()
            .GetLocalVerbs(stand, actor, typeof(Content.Shared.Verbs.Verb)).Single(v => v.Text == Loc.GetString(key)).Act!();
        bool Escaping() => e.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
            !d.Cancelled && d.Args.Event is LustWishStandEscapeEvent && d.Args.Delay == TimeSpan.FromMinutes(2));
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            for (var x = -2; x <= 5; x++)
                e.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            e.System<Content.Server.Gravity.GravitySystem>().EnableGravity(map.Grid);
            user = e.SpawnEntity("MobHuman", pos);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
            bag = e.SpawnEntity("DLLustWishSleepbag", pos);
            Hold(e, user, bag);
            Press(e, user, bag, "Fold");
            e.System<SharedInteractionSystem>().UserInteraction(user, pos, user);
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(user).HandsBlocked, Is.True);
            Assert.That(e.HasComponent<LustWishSleepbagMovementComponent>(user), Is.True);
            start = Position();
            Move(true);
        });
        await pair.RunSeconds(.6f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Position().X - start.X, Is.InRange(.35f, .65f));
            start = Position();
            Move(false);
            Move(true, true);
            Press(e, user, bag, "Inflate");
        });
        await pair.RunSeconds(.42f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Position().X, Is.EqualTo(start.X).Within(.04f));
            Press(e, user, bag, "Inflate");
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(user).HandsBlocked, Is.True);
        });
        await pair.RunSeconds(.78f);
        await pair.Server.WaitAssertion(() =>
        {
            Move(false);
            Assert.That(Position().X - start.X, Is.InRange(.35f, .65f));
            var spot = new EntityCoordinates(map.Grid, new Vector2(1.5f, .5f));
            stand = e.SpawnEntity("DLLustWishXStand", spot);
            standNet = e.GetNetEntity(stand);
            helper = e.SpawnEntity("MobHuman", pos);
            Assert.That(e.System<SharedBuckleSystem>().TryBuckle(user, helper, stand), Is.True);
        });
        await pair.RunSeconds(.5f);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            client.System<LustWishFurnitureVisualSystem>().FrameUpdate(0);
            var front = client.EntityQuery<ClientSprite>().Single(s =>
                client.GetComponent<TransformComponent>(s.Owner).ParentUid == client.GetEntity(standNet) &&
                s.LayerData.Count > 0 && s[0].RsiState.Name == "straps");
            Assert.That(front.LayerData.Count, Is.EqualTo(9));
            Assert.That(front.DrawDepth, Is.EqualTo((int) Content.Shared.DrawDepth.DrawDepth.OverMobs));
        });
        await pair.Server.WaitAssertion(() =>
        {
            var buckle = e.System<SharedBuckleSystem>();
            Assert.That(buckle.TryUnbuckle(user, user), Is.False);
            Assert.That(Escaping(), Is.True);
            Verb(helper, "dl-studio-stand-tighten");
            Assert.That(Escaping(), Is.False);
            Assert.That(buckle.TryUnbuckle(user, helper), Is.False);
            Assert.That(buckle.TryUnbuckle(user, user), Is.False);
            Assert.That(Escaping(), Is.False);
            Verb(user, "dl-hypno-ooc-escape");
            Assert.That(e.GetComponent<BuckleComponent>(user).Buckled, Is.False);
            Assert.That(e.GetComponent<LustWishXStandComponent>(stand).Reinforced, Is.False);
            Assert.That(buckle.TryBuckle(user, helper, stand), Is.True);
        });
        await pair.RunSeconds(.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.System<SharedBuckleSystem>().TryUnbuckle(user, helper), Is.True);
            var id = e.GetComponent<LustWishAccessoryComponent>(bag).RemoveAction!.Value;
            var action = e.GetComponent<InstantActionComponent>(id);
            e.System<SharedActionsSystem>().PerformAction(user, null, id, action, action.Event, TimeSpan.Zero);
            Assert.That(e.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishRemoveAccessoryEvent && d.Args.Delay == TimeSpan.FromSeconds(2)), Is.True);
        });
        await pair.RunSeconds(2.3f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.HasComponent<LustWishSleepbagMovementComponent>(user), Is.False);
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(user).HandsBlocked, Is.False);
            Assert.That(e.System<SharedBuckleSystem>().TryBuckle(user, helper, stand), Is.True);
        });
        await pair.RunSeconds(.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.System<SharedBuckleSystem>().TryUnbuckle(user, user), Is.False);
            Assert.That(Escaping(), Is.True);
        });
        await pair.RunSeconds(119.5f);
        await pair.Server.WaitAssertion(() => Assert.That(e.GetComponent<BuckleComponent>(user).Buckled, Is.True));
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() => Assert.That(e.GetComponent<BuckleComponent>(user).Buckled, Is.False));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PillowPilePreservesItemsAndPose()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        var pos = new EntityCoordinates(map.Grid, new Vector2(.5f, .5f));
        await pair.Server.WaitAssertion(() =>
        {
            var user = e.SpawnEntity("MobHuman", pos);
            EntityUid Take()
            {
                var item = e.SpawnEntity("DLLustWishPillow", pos);
                Hold(e, user, item);
                return item;
            }
            var bottom = Take();
            Press(e, user, bottom, "PillowShape");
            e.EventBus.RaiseLocalEvent(bottom, new UseInHandEvent(user));
            var pile = e.EntityQuery<LustWishPillowPileComponent>().Single();
            Assert.That(pile.State, Is.EqualTo("pink-square"));
            var strap = e.GetComponent<StrapComponent>(pile.Owner);
            Assert.That(strap.Position, Is.EqualTo(StrapPosition.Down));
            void Add(EntityUid item) => e.EventBus.RaiseLocalEvent(pile.Owner, new InteractUsingEvent(user, item, pile.Owner, pos));
            var other = Take();
            Press(e, user, other, "PillowColor");
            Add(other);
            Assert.That(pile.State, Is.EqualTo("pink-square"));
            var middle = Take();
            Add(middle);
            Assert.That(pile.State, Is.EqualTo("small-pink"));
            Assert.That(strap.Position, Is.EqualTo(StrapPosition.Stand));
            var last = Take();
            Assert.That(e.System<SharedBuckleSystem>().TryBuckle(user, user, pile.Owner), Is.True);
            Add(last);
            Assert.That(pile.State, Is.EqualTo("small-pink"));
            e.System<SharedBuckleSystem>().Unbuckle((user, null), user);
            e.EventBus.RaiseLocalEvent(last, new UseInHandEvent(user));
            Assert.That(pile.State, Is.EqualTo("large-pink"));
            Assert.That(strap.Position, Is.EqualTo(StrapPosition.Down));
            foreach (var item in new[] { last, middle, bottom })
            {
                e.System<Content.Shared.Verbs.SharedVerbSystem>().GetLocalVerbs(pile.Owner, user, typeof(Content.Shared.Verbs.AlternativeVerb))
                    .Single(v => v.Text == Loc.GetString("dl-studio-pillow-take")).Act!();
                var hands = e.System<SharedHandsSystem>();
                Assert.That(hands.IsHolding(user, item, out var hand), Is.True);
                hands.TryDrop(user, hand);
            }
            Assert.That(e.IsQueuedForDeletion(pile.Owner), Is.True);
            Assert.That(e.GetComponent<LustWishStudioComponent>(bottom).Variant, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BothHandsSelfWearAndFacingSeat()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid user = default, rider = default, toy = default, tail = default;
        var coords = new EntityCoordinates(map.Grid, new Vector2(.5f, .5f));
        void Self(EntityUid item)
        {
            Hold(e, user, item);
            var click = new BeforeRangedInteractEvent(user, item, user, coords, true);
            e.EventBus.RaiseLocalEvent(item, click);
            Assert.That(click.Handled, Is.True);
        }
        void Drag(EntityUid first, EntityUid second)
        {
            var drag = new Content.Shared.DragDrop.DragDropDraggedEvent(first, second);
            e.EventBus.RaiseLocalEvent(first, ref drag);
            Assert.That(drag.Handled, Is.True);
        }
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            for (var x = -3; x <= 6; x++)
                e.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            e.System<Content.Server.Gravity.GravitySystem>().EnableGravity(map.Grid);
            user = e.SpawnEntity("MobHuman", coords);
            rider = e.SpawnEntity("MobHuman", coords);
            var rear = BodyCustomizationCatalog.Default("anus");
            rear.Enabled = true;
            e.GetComponent<HumanoidAppearanceComponent>(user).BodyFeatures = [rear];
            var left = e.SpawnEntity("DLLustWishFilterMask", coords);
            var right = e.SpawnEntity("DLLustWishFilterMask", coords);
            var hands = e.System<SharedHandsSystem>();
            Hold(e, user, left);
            Assert.That(hands.TryPickupAnyHand(user, right), Is.True);
            Assert.That(hands.IsHolding(user, right, out var hand), Is.True);
            hands.SetActiveHand(user, hand);
            Press(e, user, left, "Mute");
            Assert.That(e.GetComponent<LustWishStudioComponent>(left).Open, Is.True);
            Assert.That(e.GetComponent<LustWishStudioComponent>(right).Open, Is.False);
            var id = e.GetComponent<LustWishStudioComponent>(left).ItemActions["Mute"];
            Assert.That(hands.TryDrop(user, left), Is.True);
            Assert.That(e.GetComponent<InstantActionComponent>(id).AttachedEntity, Is.Null);
            Hold(e, rider, left);
            Press(e, rider, left, "Mute");
            Assert.That(e.GetComponent<LustWishStudioComponent>(left).Open, Is.False);
            tail = e.SpawnEntity("DLLustWishTailPlug", coords);
            Self(tail);
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(tail).Wearer, Is.EqualTo(user));
            Press(e, user, tail, "Variant");
            Assert.That(e.GetComponent<LustWishStudioComponent>(tail).Variant, Is.EqualTo(1));
            toy = e.SpawnEntity("DLLustWishDouble", coords);
            Self(toy);
        });
        await pair.RunSeconds(2.2f);
        foreach (var reverse in new[] { false, true })
        {
            await pair.Server.WaitAssertion(() => Drag(reverse ? user : rider, reverse ? rider : user));
            await pair.RunSeconds(2.7f);
            await pair.Server.WaitAssertion(() => Assert.That(e.GetComponent<BuckleComponent>(rider).Buckled, Is.False));
            await pair.RunSeconds(.6f);
            if (reverse)
            {
                var start = Vector2.Zero;
                await pair.Server.WaitAssertion(() =>
                {
                    pair.Server.ResolveDependency<Robust.Shared.Configuration.IConfigurationManager>()
                        .SetCVar(Content.Shared.CCVar.CCVars.MovementMobPushing, true);
                    start = e.GetComponent<TransformComponent>(user).LocalPosition;
                    var mover = e.System<SharedMoverController>();
                    var input = e.GetComponent<InputMoverComponent>(user);
                    mover.SetSprinting((user, input), 0, true);
                    mover.SetVelocityDirection((user, input), Direction.East, 0, true);
                });
                await pair.RunSeconds(.6f);
                await pair.Server.WaitAssertion(() =>
                {
                    e.System<SharedMoverController>().SetVelocityDirection((user, e.GetComponent<InputMoverComponent>(user)), Direction.East, 0, false);
                    Assert.That(e.GetComponent<MobCollisionComponent>(user).Colliding, Is.False);
                    Assert.That(e.GetComponent<TransformComponent>(user).LocalPosition.X, Is.GreaterThan(start.X + .5f));
                });
            }
            await pair.Server.WaitAssertion(() =>
            {
                var buckle = e.GetComponent<BuckleComponent>(rider);
                Assert.That(buckle.BuckledTo, Is.EqualTo(user));
                Assert.That(Math.Abs(e.GetComponent<TransformComponent>(rider).LocalRotation.Degrees), Is.EqualTo(180).Within(.1));
                e.System<SharedBuckleSystem>().Unbuckle((rider, buckle), null);
                Assert.That(e.GetComponent<LustWishStudioComponent>(toy).Participant, Is.Null);
            });
            await pair.RunSeconds(1f);
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StrapAddsIndependentInteractionAlternatives()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var e = pair.Server.EntMan;
            var woman = e.SpawnEntity("MobHuman", map.GridCoords);
            var partner = e.SpawnEntity("MobHuman", map.GridCoords);
            var item = e.SpawnEntity("DLLustWishStrap", map.GridCoords);
            e.System<SharedHumanoidAppearanceSystem>().SetSex(woman, Sex.Female);
            var body = e.GetComponent<HumanoidAppearanceComponent>(woman);
            body.BodyFeatures = [];
            foreach (var id in new[] { woman, partner })
            {
                var prefs = e.GetComponent<InteractionPanelPreferencesComponent>(id);
                prefs.Profile = prefs.Profile.WithInteractionPanelConsent(InteractionPanelCategory.Erotic, InteractionPanelConsent.Yes);
            }
            var panel = e.System<InteractionPanelSystem>();
            var all = InteractionPanelActionCatalog.WithAccessories(pair.Server.ProtoMan).ToDictionary(a => a.Id);
            bool Allowed(EntityUid user, EntityUid target, string id) =>
                (bool)typeof(InteractionPanelSystem).GetMethod("Allowed", Private)!.Invoke(panel, [user, target, all["molot-lewd-" + id]])!;
            Assert.That(Allowed(woman, woman, "jack-user-strap"), Is.False);
            Hold(e, woman, item);
            var click = new BeforeRangedInteractEvent(woman, item, woman, map.GridCoords, true);
            e.EventBus.RaiseLocalEvent(item, click);
            Assert.That(click.Handled, Is.True);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(item).Wearer, Is.Null);
            Assert.That(e.System<InventorySystem>().TryEquip(woman, item, "belt"), Is.True);
            Assert.That(body.Sex, Is.EqualTo(Sex.Female));
            Assert.That(body.BodyFeatures, Is.Empty);
            Assert.That(Allowed(woman, woman, "jack-user-strap"), Is.True);
            Assert.That(Allowed(partner, woman, "handjob-target-strap"), Is.True);
            Assert.That(Allowed(woman, woman, "jack"), Is.False);
            var feature = BodyCustomizationCatalog.Default("penis");
            feature.Enabled = true;
            body.BodyFeatures = [feature];
            Assert.That(Allowed(woman, woman, "jack"), Is.True);
            Assert.That(Allowed(woman, woman, "jack-user-strap"), Is.True);
            Assert.That(e.System<InventorySystem>().TryUnequip(woman, "belt", force: true), Is.True);
            Assert.That(Allowed(woman, woman, "jack-user-strap"), Is.False);
            Assert.That(Allowed(woman, woman, "jack"), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PortalToolsAndMassagerUseTheSelectedWearer()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid user = default, wearer = default, wand = default;
        NetEntity userNet = default;
        float Gain(EntityUid id) => e.GetComponent<InteractionPanelArousalComponent>(id).Current;
        EntityUid Tool(string type)
        {
            var item = e.SpawnEntity("DLLustWish" + type, map.GridCoords);
            Hold(e, user, item);
            return item;
        }
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            wearer = e.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
            var feature = BodyCustomizationCatalog.Default("vagina");
            feature.Enabled = true;
            e.GetComponent<HumanoidAppearanceComponent>(user).BodyFeatures = [feature];
            userNet = e.GetNetEntity(user);
            var poly = Tool("Poly");
            e.GetComponent<TargetingComponent>(user).Target = TargetBodyPart.Groin;
            e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, user);
            Assert.That(Gain(user), Is.EqualTo(12));
            var handset = Tool("PortalHandset");
            var briefs = e.SpawnEntity("DLLustWishPortalBriefs", map.GridCoords);
            e.EventBus.RaiseLocalEvent(briefs, new InteractUsingEvent(user, handset, briefs, map.GridCoords));
            Hold(e, wearer, briefs);
            Assert.That(e.System<InventorySystem>().TryEquip(wearer, briefs, "underwearbottom"), Is.True);
            Assert.That(e.GetComponent<LustWishStudioComponent>(handset).ItemActions.ContainsKey("Power"), Is.False);
            Assert.That(e.GetComponent<LustWishStudioComponent>(briefs).ItemActions.Keys
                .Where(key => key is "Power" or "Detach"), Is.Empty);
            Assert.That(e.GetComponent<LustWishStudioComponent>(handset).Peer, Is.EqualTo(briefs));
            Assert.That(e.GetComponent<LustWishPortalDeviceComponent>(briefs).Links, Does.Contain(handset));
            Assert.That(e.System<InteractionPanelArousalSystem>().CanExposePart(wearer, "anus", false, briefs), Is.True);
            foreach (var type in new[] { "Double", "Strap", "Poly", "Massager" })
            {
                var item = Tool(type);
                if (type == "Massager") Press(e, user, item, "Power");
                var via = type is "Double" or "Massager" ? briefs : handset;
                var before = Gain(wearer);
                if (via == handset)
                    e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, via);
                else
                {
                    var use = new InteractUsingEvent(user, item, via, map.GridCoords);
                    e.EventBus.RaiseLocalEvent(via, use);
                    Assert.That(use.Handled, Is.True, type);
                }
                Assert.That(e.GetComponent<LustWishStudioComponent>(item).NextUse, Is.GreaterThan(TimeSpan.Zero), type);
                Assert.That(Gain(wearer) - before, Is.EqualTo(12).Within(.001f), type);
                Assert.That(e.System<SharedHandsSystem>().IsHolding(user, item, out _), Is.True);
            }
            var transform = e.System<SharedTransformSystem>();
            transform.SetCoordinates(wearer, new EntityCoordinates(map.Grid, new Vector2(32, 0)));
            int Hearts(EntityUid body) => e.EntityQuery<MetaDataComponent>().Count(m =>
                m.EntityPrototype?.ID == "DeepLagoonInteractionPanelHearts" &&
                e.GetComponent<TransformComponent>(m.Owner).ParentUid == body);
            var here = Hearts(user);
            var there = Hearts(wearer);
            Tool("Poly");
            e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, handset);
            Assert.That(Hearts(user), Is.EqualTo(here + 1));
            Assert.That(Hearts(wearer), Is.EqualTo(there + 1));
            var remoteWand = Tool("Massager");
            Press(e, user, remoteWand, "Power");
            var remoteBefore = Gain(wearer);
            e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, handset);
            Assert.That(Gain(wearer) - remoteBefore, Is.EqualTo(12).Within(.001f));
            transform.SetCoordinates(wearer, map.GridCoords);
            var light = Tool("Massager");
            Press(e, user, light, "Level");
            Press(e, user, light, "Level");
            Press(e, user, light, "Power");
            e.System<InteractionPanelSystem>().OpenPanel(user, wearer);
            var priorPanel = Gain(wearer);
            typeof(LustWishEquipmentSystem).GetMethod("OnRequest", Private)!.Invoke(e.System<LustWishEquipmentSystem>(),
                [new LustWishGearRequestEvent(e.GetNetEntity(wearer), "studio-portal", "underwearbottom"),
                    new EntitySessionEventArgs(pair.Server.PlayerMan.Sessions.Single())]);
            Assert.That(Gain(wearer) - priorPanel, Is.EqualTo(6).Within(.001f));
            e.GetComponent<LustWishPortalDeviceComponent>(briefs).Dnd = true;
            var blocked = Tool("Poly");
            var prior = Gain(wearer);
            e.EventBus.RaiseLocalEvent(handset, new InteractUsingEvent(user, blocked, handset, map.GridCoords));
            Assert.That(Gain(wearer), Is.EqualTo(prior));
            wand = Tool("Massager");
            Press(e, user, wand, "Power");
            Press(e, user, wand, "Level");
            var drag = new Content.Shared.DragDrop.DragDropDraggedEvent(user, user);
            e.EventBus.RaiseLocalEvent(wand, ref drag);
            Assert.That(drag.Handled, Is.True);
            Assert.That(Gain(user), Is.EqualTo(30).Within(.001f));
            var underwear = e.SpawnEntity("DLLustWishLatexBriefs", map.GridCoords);
            Assert.That(e.System<InventorySystem>().TryEquip(user, underwear, "underwearbottom"), Is.True);
            var strap = Tool("Strap");
            var beforeBlocked = Gain(user);
            Click(e, user, user, strap);
            Assert.That(Gain(user), Is.EqualTo(beforeBlocked), "Ordinary clicks should respect underwear.");
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(strap).Wearer, Is.Null);
            Hold(e, user, wand);
            e.System<InteractionPanelSystem>().OpenPanel(user, user);
            typeof(LustWishEquipmentSystem).GetMethod("OnRequest", Private)!.Invoke(e.System<LustWishEquipmentSystem>(),
                [new LustWishGearRequestEvent(e.GetNetEntity(user), "attach"), new EntitySessionEventArgs(pair.Server.PlayerMan.Sessions.Single())]);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(wand).Wearer, Is.EqualTo(user));
        });
        await pair.RunSeconds(5.9f);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            client.System<LustWishVisualSystem>().FrameUpdate(0);
            var sprite = client.GetComponent<ClientSprite>(client.GetEntity(userNet));
            Assert.That(sprite.LayerMapTryGet("lustwish/massager", out var layer), Is.True);
            Assert.That(sprite[layer].RsiState.Name, Is.EqualTo("worn-active"));
            Assert.That(sprite.LayerMapTryGet("underwearbottom", out var underwear), Is.True);
            Assert.That(layer, Is.LessThan(underwear));
        });
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Gain(user), Is.GreaterThan(40));
            Press(e, user, wand, "Power");
            Assert.That(e.GetComponent<LustWishStudioComponent>(wand).Enabled, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PortalOverflowRoutesBothWaysAndKeepsTheWearerMessageAnonymous()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        var session = pair.Server.PlayerMan.Sessions.Single();
        EntityUid user = default, wearer = default, handset = default, briefs = default;
        string deviceName = "", remoteMessage = "", localMessage = "", reset = "";
        const string operatorName = "Handset Operator";
        const string remoteName = "Portal Wearer";
        string[] Emotes() => pair.Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>()
            .History.Where(entry => entry.Msg.Channel == ChatChannel.Emotes).Select(entry => entry.Msg.Message).ToArray();
        void Fill(EntityUid sender)
        {
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            e.GetComponent<BlueMoonPhysiologyComponent>(sender).LastEmission["penis"] = now - TimeSpan.FromSeconds(150);
            e.GetComponent<InteractionPanelArousalComponent>(sender).Current = e.System<InteractionPanelArousalSystem>().Maximum(sender);
        }
        void ClickAndCheck(EntityUid recipient)
        {
            e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, user);
            Assert.That(e.System<SharedSolutionContainerSystem>().TryGetSolution(recipient, "bluemoon-internal-anus",
                out _, out var contents), Is.True);
            Assert.That(contents!.GetTotalPrototypeQuantity("DLSemen"), Is.EqualTo(FixedPoint2.New(10)));
        }

        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            wearer = e.SpawnEntity("MobHuman", map.GridCoords);
            e.System<MetaDataSystem>().SetEntityName(user, operatorName);
            e.System<MetaDataSystem>().SetEntityName(wearer, remoteName);
            pair.Server.PlayerMan.SetAttachedEntity(session, wearer);
            foreach (var id in new[] { user, wearer })
            {
                var prefs = e.GetComponent<InteractionPanelPreferencesComponent>(id);
                prefs.Profile = prefs.Profile.WithArousalPreferences(new BlueMoonPreferences { ReceiveFluids = true });
                e.GetComponent<HumanoidAppearanceComponent>(id).BodyFeatures = new[] { "penis", "testicles" }.Select(part =>
                {
                    var feature = BodyCustomizationCatalog.Default(part);
                    feature.Enabled = true;
                    return feature;
                }).ToList();
            }
            handset = e.SpawnEntity("DLLustWishPortalHandset", map.GridCoords);
            briefs = e.SpawnEntity("DLLustWishPortalBriefs", map.GridCoords);
            Hold(e, user, handset);
            e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, briefs);
            Hold(e, wearer, briefs);
            Assert.That(e.System<InventorySystem>().TryEquip(wearer, briefs, "underwearbottom"), Is.True);
            e.GetComponent<TargetingComponent>(user).Target = TargetBodyPart.Groin;
            e.GetComponent<LustWishPortalDeviceComponent>(handset).Target = "penis";
            deviceName = e.GetComponent<MetaDataComponent>(handset).EntityName;
            remoteMessage = Loc.GetString("dl-portal-anonymous", ("device", deviceName),
                ("action", Loc.GetString("dl-portal-contact-penis-anus-wearer", ("instrument", Loc.GetString("dl-portal-penis-genitive")))));
            localMessage = Loc.GetString("dl-portal-contact-anus-penis-self", ("device", deviceName));
            reset = Loc.GetString("dl-portal-reset-penis-anus");
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitAssertion(() =>
        {
            Fill(user);
            ClickAndCheck(wearer);
        });
        await pair.RunTicksSync(8);
        await pair.Client.WaitAssertion(() =>
        {
            var lines = Emotes();
            Assert.That(lines.Count(line => line == remoteMessage), Is.EqualTo(1));
            Assert.That(lines.Count(line => line == reset), Is.EqualTo(1));
            Assert.That(lines.Any(line => line.Contains(operatorName) || line.Contains(remoteName) || line.Contains('↔')),
                Is.False, string.Join("\n", lines));
        });

        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.PlayerMan.SetAttachedEntity(session, user);
            e.GetComponent<LustWishPortalDeviceComponent>(handset).Target = "anus";
            e.GetComponent<LustWishPortalDeviceComponent>(briefs).Target = "penis";
            e.GetComponent<LustWishStudioComponent>(handset).NextUse = TimeSpan.Zero;
        });
        await pair.RunTicksSync(8);
        await pair.Server.WaitAssertion(() =>
        {
            Fill(wearer);
            ClickAndCheck(user);
        });
        await pair.RunTicksSync(8);
        await pair.Client.WaitAssertion(() =>
        {
            var lines = Emotes();
            Assert.That(lines.Count(line => line.Contains(localMessage)), Is.EqualTo(1));
            Assert.That(Array.LastIndexOf(lines, reset), Is.GreaterThan(Array.FindIndex(lines, line => line.Contains(localMessage))));
            Assert.That(lines.Any(line => line.Contains(remoteName)), Is.False, string.Join("\n", lines));
        });

        const string otherName = "Local Target";
        await pair.Server.WaitAssertion(() =>
        {
            var other = e.SpawnEntity("MobHuman", map.GridCoords);
            e.System<MetaDataSystem>().SetEntityName(other, otherName);
            e.GetComponent<TargetingComponent>(user).Target = TargetBodyPart.LeftHand;
            e.GetComponent<LustWishStudioComponent>(handset).NextUse = TimeSpan.Zero;
            e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, other);
        });
        await pair.RunTicksSync(8);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(Emotes().Count(line => line.Contains(operatorName) && line.Contains(otherName)
                && line.Contains(deviceName) && !line.Contains(remoteName)), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ReadyHandsetUsesAimInsteadOfMountingOnSelfClick()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid user = default, wearer = default, handset = default, briefs = default;
        float Gain(EntityUid id) => e.GetComponent<InteractionPanelArousalComponent>(id).Current;
        void ClickBody(EntityUid target) => e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, target);
        void Aim(TargetBodyPart aim) => e.GetComponent<TargetingComponent>(user).Target = aim;

        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            wearer = e.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
            e.GetComponent<HumanoidAppearanceComponent>(user).BodyFeatures = [];
            handset = e.SpawnEntity("DLLustWishPortalHandset", map.GridCoords);
            briefs = e.SpawnEntity("DLLustWishPortalBriefs", map.GridCoords);
            Hold(e, user, handset);
            e.EventBus.RaiseLocalEvent(briefs, new InteractUsingEvent(user, handset, briefs, map.GridCoords));
            Assert.That(e.GetComponent<LustWishStudioComponent>(handset).Peer, Is.EqualTo(briefs));
            Hold(e, wearer, briefs);
            Assert.That(e.System<InventorySystem>().TryEquip(wearer, briefs, "underwearbottom"), Is.True);

            var coverage = e.System<InteractionPanelCoverageSystem>();
            Assert.That(coverage.IsCovered(wearer, "anus"), Is.True, "Unrelated interactions still see normal underwear.");
            Assert.That(coverage.IsCovered(wearer, "anus", briefs), Is.False);
            Aim(TargetBodyPart.Torso);
            ClickBody(user);
            Assert.That(Gain(user), Is.EqualTo(6));
            Assert.That(Gain(wearer), Is.EqualTo(6));
            Assert.That(e.System<SharedHandsSystem>().IsHolding(user, handset, out _), Is.True);
            Assert.That(e.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishWearEvent), Is.False);
            ClickBody(user);
            Assert.That(Gain(wearer), Is.EqualTo(6), "A repeated click must respect the handset cooldown.");
        });

        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            var device = e.GetComponent<LustWishPortalDeviceComponent>(handset);
            var studio = e.GetComponent<LustWishStudioComponent>(handset);
            var inventory = e.System<InventorySystem>();
            var uniform = e.SpawnEntity("ClothingUniformJumpsuitColorGrey", map.GridCoords);
            Assert.That(inventory.TryEquip(user, uniform, "jumpsuit"), Is.True);
            var before = studio.NextUse;
            ClickBody(user);
            Assert.That(studio.NextUse, Is.EqualTo(before), "Clothing still blocks direct contact.");
            Assert.That(inventory.TryUnequip(user, "jumpsuit", force: true), Is.True);
            Hold(e, user, handset);
            device.Target = "vagina";
            ClickBody(user);
            Assert.That(studio.NextUse, Is.EqualTo(before), "Other local zones must exist.");
            var remote = Gain(wearer);
            var local = Gain(user);
            Aim(TargetBodyPart.Head);
            ClickBody(user);
            Assert.That(Gain(wearer) - remote, Is.EqualTo(12).Within(.001f));
            Assert.That(Gain(user), Is.EqualTo(local));

            var other = e.SpawnEntity("MobHuman", map.GridCoords);
            e.GetComponent<HumanoidAppearanceComponent>(other).BodyFeatures = [];
            foreach (var aim in new[] { TargetBodyPart.LeftHand, TargetBodyPart.RightArm, TargetBodyPart.LeftLeg, TargetBodyPart.RightFoot })
            {
                studio.NextUse = TimeSpan.Zero;
                Aim(aim);
                remote = Gain(wearer);
                ClickBody(other);
                Assert.That(Gain(wearer) - remote, Is.EqualTo(12).Within(.001f), aim.ToString());
                Assert.That(Gain(other), Is.Zero);
            }

            Aim(TargetBodyPart.Groin);
            device.Target = "anus";
            studio.NextUse = TimeSpan.Zero;
            ClickBody(other);
            Assert.That(Gain(other), Is.EqualTo(6));
            studio.NextUse = TimeSpan.Zero;
            remote = Gain(wearer);
            ClickBody(wearer);
            Assert.That(Gain(wearer) - remote, Is.EqualTo(6).Within(.001f), "One participant cannot receive both gains.");
            var strap = e.SpawnEntity("DLLustWishStrap", map.GridCoords);
            Hold(e, other, strap);
            Assert.That(inventory.TryEquip(other, strap, "belt"), Is.True);
            studio.NextUse = TimeSpan.Zero;
            device.Target = "urethra";
            ClickBody(other);
            Assert.That(studio.NextUse, Is.EqualTo(TimeSpan.Zero), "An incompatible pair must not spend the cooldown.");
            device.Target = "penis";
            remote = Gain(wearer);
            ClickBody(other);
            Assert.That(Gain(wearer) - remote, Is.EqualTo(12).Within(.001f));
            Assert.That(Gain(other), Is.EqualTo(6), "The strap does not add biological sensitivity.");
            device.Target = "anus";
            e.GetComponent<LustWishPortalDeviceComponent>(briefs).Dnd = true;
            studio.NextUse = TimeSpan.Zero;
            ClickBody(other);
            Assert.That(Gain(other), Is.EqualTo(6), "A blocked connection must not transmit.");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PortalPermissionsAndAdaptiveLayers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var sessions = await pair.Server.AddDummySessions(2);
        var e = pair.Server.EntMan;
        EntityUid owner = default, holder = default, briefs = default, handset = default;
        Func<EntityUid, string, string, bool> send = null!;
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            var system = e.System<LustWishEquipmentSystem>();
            owner = e.SpawnEntity("MobHuman", map.GridCoords);
            holder = e.SpawnEntity("MobHuman", map.GridCoords);
            foreach (var session in sessions)
                pair.Server.PlayerMan.SetStatus(session, Robust.Shared.Enums.SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], owner);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[1], holder);
            briefs = e.SpawnEntity("DLLustWishPortalBriefs", map.GridCoords);
            handset = e.SpawnEntity("DLLustWishPortalHandset", map.GridCoords);
            var d = e.GetComponent<LustWishPortalDeviceComponent>(briefs);
            var h = e.GetComponent<LustWishPortalDeviceComponent>(handset);
            var sprite = e.GetComponent<LustWishStudioComponent>(handset);
            var command = typeof(LustWishEquipmentSystem).GetMethod("PortalCommand", Private)!;
            bool Act(EntityUid item, string op, string json = "{}")
            {
                using var args = System.Text.Json.JsonDocument.Parse(json);
                return (bool) command.Invoke(system, [item == briefs ? owner : holder, item, op, args.RootElement])!;
            }
            Hold(e, holder, handset);
            Assert.That(e.System<InventorySystem>().TryEquip(owner, briefs, "underwearbottom"), Is.True);
            Press(e, owner, briefs, "Portal");
            Press(e, holder, handset, "Portal");
            Press(e, holder, handset, "PortalTarget");
            Assert.That(h.Target, Is.EqualTo("vagina"));
            var reference = "{\"ref\":\"" + d.Id + "\"}";
            Assert.That(Act(handset, "connect", reference), Is.False);
            Assert.That(Act(briefs, "set_connection_mode", """{"mode":"public"}"""), Is.True);
            Assert.That(Act(handset, "connect", reference), Is.True);
            Assert.That(sprite.PortalTip, Is.EqualTo("anus"));
            Assert.That(Act(briefs, "set_target", """{"target":"mouth"}"""), Is.False);
            Assert.That(e.System<InventorySystem>().TryUnequip(owner, "underwearbottom", force: true), Is.True);
            Hold(e, owner, briefs);
            Assert.That(Act(briefs, "set_target", """{"target":"mouth"}"""), Is.True);
            Assert.That(e.System<InventorySystem>().TryEquip(owner, briefs, "underwearbottom"), Is.False);
            var wear = new BeforeRangedInteractEvent(owner, briefs, owner, map.GridCoords, true);
            e.EventBus.RaiseLocalEvent(briefs, wear);
            Assert.That(wear.Handled, Is.True);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(briefs).Slot, Is.EqualTo("mask"));
            typeof(LustWishEquipmentSystem).GetMethod("UpdatePortalDevices", Private)!.Invoke(system, null);
            Assert.That(sprite.PortalTip, Is.EqualTo("mouth_lips"));
            Assert.That(Act(handset, "remote_vibrate"), Is.False);
            Assert.That(Act(briefs, "set_intensity_limits", """{"min":2,"max":6}"""), Is.True);
            Assert.That(Act(briefs, "set_control_mode", """{"mode":"partner"}"""), Is.True);
            Assert.That(Act(briefs, "set_intensity_limits", """{"min":1,"max":10}"""), Is.False);
            Assert.That(Act(handset, "set_remote_intensity", """{"intensity":9}"""), Is.True);
            Assert.That(h.Intensity, Is.EqualTo(6));
            Assert.That(Act(handset, "remote_vibrate"), Is.True);
            Assert.That(Act(briefs, "add_blocked", "{\"text\":\"" + h.Alias + "\"}"), Is.True);
            Assert.That(sprite.Peer, Is.Null);
            Assert.That(Act(handset, "connect", reference), Is.False);
            Assert.That(Act(briefs, "remove_blocked", "{\"nickname\":\"" + h.Alias + "\"}"), Is.True);
            Assert.That(Act(briefs, "create_network", """{"text":"Test","password":"Code"}"""), Is.False);
            Assert.That(e.System<InventorySystem>().TryUnequip(owner, "mask", force: true), Is.True);
            Hold(e, owner, briefs);
            Assert.That(Act(briefs, "set_control_mode", """{"mode":"self"}"""), Is.True);
            Assert.That(Act(briefs, "set_disguise", """{"style":"DLLustWishFishnetBriefs"}"""), Is.False);
            Assert.That(Act(briefs, "set_target", """{"target":"anus"}"""), Is.True);
            Assert.That(Act(briefs, "set_disguise", """{"style":"DLLustWishFishnetBriefs"}"""), Is.True);
            Assert.That(e.GetComponent<LustWishStudioComponent>(briefs).Worn, Is.EqualTo("DLLustWishFishnetBriefs"));
            Assert.That(Act(briefs, "toggle_mount"), Is.True);
            Assert.That(e.GetComponent<LustWishStudioComponent>(briefs).Worn, Is.Empty);
            Assert.That(e.System<InventorySystem>().TryEquip(owner, briefs, "underwearbottom"), Is.False);
            Assert.That(Act(briefs, "create_network", """{"text":"Test","password":"Code"}"""), Is.True);
            var group = "{\"ref\":\"" + d.Group!.Id + "\",\"text\":\"Code\"}";
            Assert.That(Act(handset, "join_network", group.Replace("Code", "bad")), Is.False);
            Assert.That(Act(handset, "join_network", group), Is.True);
            Assert.That(Act(briefs, "set_connection_mode", """{"mode":"group"}"""), Is.True);
            var rear = BodyCustomizationCatalog.Default("anus");
            rear.Enabled = true;
            e.GetComponent<HumanoidAppearanceComponent>(owner).BodyFeatures = [rear];
            var mountBriefs = new BeforeRangedInteractEvent(owner, briefs, owner, map.GridCoords, true);
            e.EventBus.RaiseLocalEvent(briefs, mountBriefs);
            Assert.That(mountBriefs.Handled, Is.True);
            var feature = BodyCustomizationCatalog.Default("vagina");
            feature.Enabled = true;
            e.GetComponent<HumanoidAppearanceComponent>(holder).BodyFeatures = [feature];
            var mount = new BeforeRangedInteractEvent(holder, handset, holder, map.GridCoords, true);
            e.EventBus.RaiseLocalEvent(handset, mount);
            Assert.That(mount.Handled, Is.True);
            send = Act;
        });
        await pair.RunSeconds(4.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(handset).Wearer, Is.Null);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(briefs).Wearer, Is.Null);
        });
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            var d = e.GetComponent<LustWishPortalDeviceComponent>(briefs);
            var h = e.GetComponent<LustWishPortalDeviceComponent>(handset);
            var sprite = e.GetComponent<LustWishStudioComponent>(handset);
            var reference = "{\"ref\":\"" + d.Id + "\"}";
            bool Act(EntityUid item, string op, string json = "{}") => send(item, op, json);
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(briefs).Wearer, Is.EqualTo(owner));
            Assert.That(e.GetComponent<LustWishAccessoryComponent>(handset).Wearer, Is.EqualTo(holder));
            Assert.That(Act(handset, "connect", reference), Is.True);
            Assert.That(Act(handset, "set_target", """{"target":"anus"}"""), Is.False);
            Assert.That(Act(briefs, "trigger_safeword"), Is.True);
            Assert.That(d.Group, Is.Null);
            Assert.That(sprite.Peer, Is.Null);
            Assert.That(sprite.PortalTip, Is.Empty);
            Assert.That(h.Vibrating, Is.False);
            Assert.That(Act(handset, "connect", reference), Is.False);
            foreach (var session in sessions) pair.Server.PlayerMan.SetAttachedEntity(session, null);
        });
        await pair.Server.WaitPost(() => pair.Server.EntMan.DeleteEntity(map.MapUid));
        await pair.ReallyBeIdle();
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JacketTimesBothDirectionsAndDisplacementCancelsEscape()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        var sessions = await pair.Server.AddDummySessions(2);
        EntityUid user = default, helper = default, jacket = default;
        const string slot = "outerClothing";
        float walk = 0, sprint = 0;
        EntityUid? Wearer() => e.GetComponent<LustWishAccessoryComponent>(jacket).Wearer;
        void OwnPanel(string operation)
        {
            e.System<InteractionPanelSystem>().OpenPanel(user, user);
            typeof(LustWishEquipmentSystem).GetMethod("OnRequest", Private)!.Invoke(e.System<LustWishEquipmentSystem>(),
                [new LustWishGearRequestEvent(e.GetNetEntity(user), operation, slot), new EntitySessionEventArgs(sessions[0])]);
        }

        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            helper = e.SpawnEntity("MobHuman", map.GridCoords);
            foreach (var session in sessions)
                pair.Server.PlayerMan.SetStatus(session, Robust.Shared.Enums.SessionStatus.InGame);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[0], user);
            pair.Server.PlayerMan.SetAttachedEntity(sessions[1], helper);
            jacket = e.SpawnEntity("DLLustWishLatexJacket", map.GridCoords);
            Hold(e, user, jacket);
            Assert.That(e.System<InventorySystem>().TryEquip(user, jacket, slot), Is.False);
            Assert.That(Wearer(), Is.Null);
        });
        await pair.RunSeconds(1.7f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Wearer(), Is.Null);
            e.System<Content.Shared.Movement.Systems.MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(user);
            var baseline = e.GetComponent<MovementSpeedModifierComponent>(user);
            walk = baseline.WalkSpeedModifier;
            sprint = baseline.SprintSpeedModifier;
        });
        await pair.RunSeconds(.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Wearer(), Is.EqualTo(user));
            Assert.That(e.System<ActionBlockerSystem>().CanInteract(user, helper), Is.False);
            var speed = e.GetComponent<MovementSpeedModifierComponent>(user);
            Assert.That(speed.WalkSpeedModifier, Is.EqualTo(walk * .5f).Within(.001));
            Assert.That(speed.SprintSpeedModifier, Is.EqualTo(sprint * .5f).Within(.001));
            OwnPanel("studio-stop");
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(user).HandsBlocked, Is.True);
            Assert.That(e.System<InventorySystem>().TryUnequip(user, slot), Is.False);
            Assert.That(e.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishRemoveJacketEvent && d.Args.Delay == TimeSpan.FromMinutes(2)), Is.True);
        });
        await pair.RunSeconds(.5f);
        await pair.Server.WaitPost(() => e.System<SharedTransformSystem>().SetCoordinates(user,
            new EntityCoordinates(map.Grid, new Vector2(.8f, .5f))));
        await pair.RunSeconds(.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Wearer(), Is.EqualTo(user));
            Assert.That(e.GetComponent<DoAfterComponent>(user).DoAfters.Values.Any(d =>
                !d.Cancelled && d.Args.Event is LustWishRemoveJacketEvent), Is.False);
            OwnPanel("remove");
        });
        await pair.Server.WaitRunTicks(pair.SecondsToTicks(119));
        await pair.Server.WaitAssertion(() => Assert.That(Wearer(), Is.EqualTo(user)));
        await pair.Server.WaitRunTicks(pair.SecondsToTicks(1.2f));
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Wearer(), Is.Null);
            Assert.That(e.GetComponent<LustWishWornEffectsComponent>(user).HandsBlocked, Is.False);
            e.System<SharedHandsSystem>().TryDrop(user, jacket);
            Hold(e, helper, jacket);
            Click(e, helper, user, jacket);
            Assert.That(Wearer(), Is.Null);
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Wearer(), Is.EqualTo(user));
            Assert.That(e.System<InventorySystem>().TryUnequip(helper, user, slot), Is.False);
            Assert.That(Wearer(), Is.EqualTo(user));
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Wearer(), Is.Null);
            Hold(e, helper, jacket);
            Click(e, helper, user, jacket);
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Wearer(), Is.EqualTo(user));
            OwnPanel("release-all");
            Assert.That(Wearer(), Is.Null);
            foreach (var session in sessions) pair.Server.PlayerMan.SetAttachedEntity(session, null);
        });
        await pair.Server.WaitPost(() => e.DeleteEntity(map.MapUid));
        await pair.ReallyBeIdle();
        await pair.Server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ClickerPairsWithTagCollarBeforeStorage()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, Connected = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid user = default, collar = default, clicker = default;
        NetEntity userNet = default, collarNet = default, clickerNet = default;
        LustWishStudioComponent Studio(EntityUid id) => e.GetComponent<LustWishStudioComponent>(id);
        void Use(EntityUid target) => e.System<SharedInteractionSystem>().UserInteraction(user, map.GridCoords, target);

        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
            collar = e.SpawnEntity("DLLustWishTagCollar", map.GridCoords);
            clicker = e.SpawnEntity("DLLustWishClicker", map.GridCoords);
            Hold(e, user, clicker);
            Use(collar);
            Assert.That(Studio(clicker).Peer, Is.EqualTo(collar));
            Assert.That(Studio(collar).Peer, Is.EqualTo(clicker));
            Assert.That(e.System<SharedHandsSystem>().IsHolding(user, clicker, out _), Is.True);
            Assert.That(e.GetComponent<StorageComponent>(collar).StoredItems, Is.Empty);
            userNet = e.GetNetEntity(user);
            collarNet = e.GetNetEntity(collar);
            clickerNet = e.GetNetEntity(clicker);
        });
        await pair.RunTicksSync(16);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var tag = client.GetEntity(collarNet);
            // Storage also marks failed insertions handled. Disable it to check the client's own prediction.
            var storage = client.GetComponent<StorageComponent>(tag);
            storage.ClickInsert = false;
            var use = new InteractUsingEvent(client.GetEntity(userNet), client.GetEntity(clickerNet), tag,
                client.GetComponent<TransformComponent>(tag).Coordinates);
            client.EventBus.RaiseLocalEvent(tag, use);
            storage.ClickInsert = true;
            Assert.That(use.Handled, Is.True);
        });
        await pair.Server.WaitAssertion(() =>
        {
            for (var i = 0; i < 2; i++)
            {
                Hold(e, user, e.SpawnEntity("Paper", map.GridCoords));
                Use(collar);
            }
            var storage = e.GetComponent<StorageComponent>(collar);
            Assert.That(storage.StoredItems, Has.Count.EqualTo(2));
            var other = e.SpawnEntity("DLLustWishClicker", map.GridCoords);
            Hold(e, user, other);
            var hands = e.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, collar), Is.True);
            Assert.That(hands.IsHolding(user, other, out var active), Is.True);
            hands.SetActiveHand(user, active);
            Use(collar);
            Assert.That(Studio(clicker).Peer, Is.Null);
            Assert.That(Studio(collar).Peer, Is.EqualTo(other));
            Assert.That(storage.StoredItems, Has.Count.EqualTo(2));
            Assert.That(hands.TryDrop(user, collar), Is.True);
            var wearer = e.SpawnEntity("MobHuman", map.GridCoords);
            Hold(e, wearer, collar);
            var inventory = e.System<InventorySystem>();
            Assert.That(inventory.TryEquip(wearer, collar, "neck"), Is.True);
            Press(e, wearer, collar, "Feedback");
            Press(e, user, other, "Click");
            Assert.That(Studio(collar).NextUse, Is.GreaterThan(TimeSpan.Zero));
            Press(e, wearer, collar, "Unlink");
            Assert.That(Studio(other).Peer, Is.Null);
            Assert.That(Studio(collar).Peer, Is.Null);
            Hold(e, user, clicker);
            Use(wearer);
            Assert.That(Studio(clicker).Peer, Is.EqualTo(collar));
            Assert.That(inventory.TryUnequip(wearer, "neck", force: true), Is.True);
            Assert.That(Studio(clicker).Peer, Is.Null);
            Assert.That(Studio(collar).Peer, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DirectWearAndCollarsRespectSlotsAndStorage()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        EntityUid user = default, target = default;
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", map.GridCoords);
            target = e.SpawnEntity("MobHuman", map.GridCoords);
            var prefs = e.EnsureComponent<InteractionPanelPreferencesComponent>(target);
            prefs.Profile = prefs.Profile.WithInteractionPanelConsent(InteractionPanelCategory.Erotic, InteractionPanelConsent.No);
            var chest = BodyCustomizationCatalog.Default("breasts");
            var rear = BodyCustomizationCatalog.Default("anus");
            chest.Enabled = rear.Enabled = true;
            e.GetComponent<HumanoidAppearanceComponent>(target).BodyFeatures = [chest, rear];

            var inventory = e.System<InventorySystem>();
            var storage = e.System<SharedStorageSystem>();
            var gear = e.System<LustWishEquipmentSystem>();
            var collars = new[] { "Collar", "TagCollar", "Choker", "ThinChoker", "BellCollar", "CowCollar",
                "CrossCollar", "SpikeCollar", "KinkCollar", "ShockCollar" };
            for (var i = 0; i < collars.Length; i++)
            {
                var id = e.SpawnEntity("DLLustWish" + collars[i], map.GridCoords);
                var compartment = e.GetComponent<StorageComponent>(id);
                Assert.That(compartment.Grid, Has.Count.EqualTo(2), collars[i]);
                for (var j = 0; j < 3; j++)
                    Assert.That(storage.Insert(id, e.SpawnEntity("Paper", map.GridCoords), out _), Is.EqualTo(j < 2), collars[i]);
                gear.ConfigureStudio(id, 0, "Test " + i);
                Assert.That(e.GetComponent<LustWishStudioComponent>(id).Label, Is.EqualTo("Test " + i));
                if (i < 3)
                {
                    Hold(e, user, id);
                    Assert.That(inventory.TryEquip(user, target, id, i == 0 ? "neck" : "neck" + (i + 1)), Is.True);
                }
            }
            var effects = e.GetComponent<LustWishWornEffectsComponent>(target);
            Assert.That(effects.Engravings, Is.EqualTo(new[] { "Test 0", "Test 1", "Test 2" }));
            Assert.That(inventory.TryUnequip(user, target, "neck2"), Is.False);
            Assert.That(effects.Engravings, Has.Length.EqualTo(3));
        });
        await pair.RunSeconds(2.2f);
        await pair.Server.WaitAssertion(() =>
        {
            var effects = e.GetComponent<LustWishWornEffectsComponent>(target);
            Assert.That(effects.Engravings, Is.EqualTo(new[] { "Test 0", "Test 2" }));
        });

        foreach (var name in new[] { "Clips", "Double", "TailPlug", "Binder" })
        {
            EntityUid item = default;
            await pair.Server.WaitAssertion(() =>
            {
                item = e.SpawnEntity("DLLustWish" + name, map.GridCoords);
                Hold(e, user, item);
                Click(e, user, target, item);
            });
            await pair.RunSeconds(1.7f);
            await pair.Server.WaitAssertion(() => Assert.That(e.GetComponent<LustWishAccessoryComponent>(item).Wearer, Is.Null, name));
            await pair.RunSeconds(.5f);
            await pair.Server.WaitAssertion(() => Assert.That(e.GetComponent<LustWishAccessoryComponent>(item).Wearer, Is.EqualTo(target), name));
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ProjectorSharesLimitAndEnforcesMovementOnContact()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        var coords = new EntityCoordinates(map.Grid, new Vector2(.5f, .5f));
        EntityUid user = default, projector = default;
        LustWishStudioComponent Studio() => e.GetComponent<LustWishStudioComponent>(projector);
        float Charge()
        {
            Assert.That(e.System<PowerCellSystem>().TryGetBatteryFromSlot(projector, out var battery), Is.True);
            return battery!.CurrentCharge;
        }
        void Project()
        {
            var click = new BeforeRangedInteractEvent(user, projector, null, coords, true);
            e.EventBus.RaiseLocalEvent(projector, click);
            Assert.That(click.Handled, Is.True);
        }
        float charge = 0, walk = 0;
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", coords);
            projector = e.SpawnEntity("DLLustWishPrivacy", coords);
            Hold(e, user, projector);
            charge = Charge();
            Project();
        });
        await pair.RunSeconds(2.8f);
        await pair.Server.WaitAssertion(() =>
        {
            e.System<Content.Shared.Movement.Systems.MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(user);
            walk = e.GetComponent<MovementSpeedModifierComponent>(user).WalkSpeedModifier;
            Assert.That(walk, Is.Positive);
            Assert.That(Studio().Signs, Is.Empty);
            Assert.That(Charge(), Is.EqualTo(charge));
        });
        await pair.RunSeconds(.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Studio().Signs, Has.Count.EqualTo(1));
            Assert.That(Charge(), Is.LessThan(charge));
            var speed = e.GetComponent<MovementSpeedModifierComponent>(user);
            Assert.That(speed.WalkSpeedModifier, Is.EqualTo(walk * .2f).Within(.001));
            Assert.That(speed.SprintSpeedModifier, Is.Zero);
            e.System<LustWishEquipmentSystem>().ConfigureStudio(projector, 1, "");
        });
        for (var i = 0; i < 2; i++)
        {
            await pair.Server.WaitAssertion(Project);
            await pair.RunSeconds(3.2f);
        }
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Studio().Signs, Has.Count.EqualTo(3));
            Assert.That(e.GetComponent<MetaDataComponent>(Studio().Signs[2]).EntityPrototype!.ID, Is.EqualTo("DLLustWishAdvisory"));
            charge = Charge();
            Project();
        });
        await pair.RunSeconds(3.2f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Studio().Signs, Has.Count.EqualTo(3));
            Assert.That(Charge(), Is.EqualTo(charge));
            var sign = Studio().Signs[2];
            var erase = new BeforeRangedInteractEvent(user, projector, sign, coords, true);
            e.EventBus.RaiseLocalEvent(projector, erase);
            Assert.That(erase.Handled && e.IsQueuedForDeletion(sign), Is.True);
            Assert.That(Charge(), Is.EqualTo(charge));
            Project();
            Assert.That(Studio().Signs, Has.Count.EqualTo(2));
            Assert.That(e.System<SharedHandsSystem>().TryDrop(user, projector), Is.True);
        });
        await pair.RunSeconds(3.2f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Studio().Signs, Has.Count.EqualTo(2));
            Assert.That(Charge(), Is.EqualTo(charge));
            Hold(e, user, projector);
            Project();
        });
        await pair.RunSeconds(3.2f);
        await pair.Server.WaitAssertion(() => Assert.That(Studio().Signs, Has.Count.EqualTo(3)));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CollectorSupportsDirectCommandsAndCanBeUnanchored()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
            { Destructive = true, Connected = true, PreloadClientResources = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        var coords = new EntityCoordinates(map.Grid, new Vector2(.5f, .5f));
        EntityUid user = default, collector = default;
        await pair.Server.WaitPost(() =>
        {
            e.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetSafeGridAtmosphere(map.Grid);
            user = e.SpawnEntity("MobHuman", coords);
            collector = e.SpawnEntity("DLLustWishCollector", coords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.Sessions.Single(), user);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitAssertion(() =>
        {
            var verbs = e.System<Content.Shared.Verbs.SharedVerbSystem>();
            var timer = verbs.GetLocalVerbs(collector, user, typeof(Content.Shared.Verbs.AlternativeVerb))
                .Single(v => v.Text.Contains("∞"));
            timer.Act!();
            Assert.That(e.GetComponent<LustWishStudioComponent>(collector).Timer, Is.EqualTo(15));
            var wrench = e.SpawnEntity("Wrench", coords);
            Hold(e, user, wrench);
            Assert.That(e.GetComponent<TransformComponent>(collector).Anchored, Is.True);
            var click = new InteractUsingEvent(user, wrench, collector, coords);
            e.EventBus.RaiseLocalEvent(collector, click);
            Assert.That(click.Handled, Is.True);
        });
        await pair.RunSeconds(3f);
        await pair.Server.WaitAssertion(() => Assert.That(e.GetComponent<TransformComponent>(collector).Anchored, Is.False));
        await pair.CleanReturnAsync();
    }
}
