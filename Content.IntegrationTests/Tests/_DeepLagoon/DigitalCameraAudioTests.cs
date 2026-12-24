using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.IoC;
using Content.Client.Parallax.Managers;
using Content.Client.UserInterface.Systems.Chat;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Systems;
using Content.Server.Power.Components;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._EinsteinEngines.Language;
using Content.Shared.Atmos;
using Content.Shared.Audio.Jukebox;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Robust.Client.UserInterface;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Reflection;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class DigitalCameraAudioTests : RobustIntegrationTest
{
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task RecordingForwardsOnlyPublicLocalEventsWithinFiveMeters(bool mounted, bool disconnect)
    {
        const string operatorName = "CameraOperator";
        const string observerName = "CameraObserver";
        const string firstTrack = "/Audio/Jukebox/flip-flap.ogg";
        const string secondTrack = "/Audio/Jukebox/title3.ogg";
        var serverOptions = new ServerIntegrationOptions
        {
            ContentStart = true,
            LoadTestAssembly = false,
            ContentAssemblies = PoolManager.Instance.ServerAssemblies,
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (name, value) in PoolManager.Instance.DefaultCvars)
            serverOptions.CVarOverrides[name] = value;

        serverOptions.CVarOverrides[CVars.TransferHttp.Name] = "true";
        serverOptions.CVarOverrides[CVars.StatusEnabled.Name] = "false";
        serverOptions.CVarOverrides[CCVars.GameDummyTicker.Name] = "true";
        var server = StartServer(serverOptions);
        var recorder = StartClient(MakeClientOptions());
        var observer = StartClient(MakeClientOptions());
        await ConnectClient(server, recorder, operatorName);
        await Advance(12);
        await ConnectClient(server, observer, observerName);
        await Advance(16);

        EntityUid camera = default;
        EntityUid tripod = default;
        NetEntity expectedCamera = default;
        EntityUid speaker = default;
        EntityUid actor = default;
        EntityUid portableJukebox = default;
        ICommonSession listener = default!;
        ICommonSession talker = default!;
        EntityCoordinates center = default;
        var entities = server.EntMan;
        var transform = server.System<SharedTransformSystem>();
        var chat = server.System<ChatSystem>();
        var audio = server.System<SharedAudioSystem>();

        await server.WaitAssertion(() =>
        {
            Assert.That(server.PlayerMan.TryGetSessionByUsername(operatorName, out listener), Is.True);
            Assert.That(server.PlayerMan.TryGetSessionByUsername(observerName, out talker), Is.True);

            var maps = server.System<SharedMapSystem>();
            var map = maps.CreateMap(out var mapId);
            var air = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            air.SetMoles(Gas.Oxygen, 22f);
            air.SetMoles(Gas.Nitrogen, 82f);
            server.System<AtmosphereSystem>().SetMapAtmosphere(map, false, air);
            var grid = maps.CreateGridEntity(mapId);
            var plating = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x <= 24; x++)
                maps.SetTile(grid, new Vector2i(x, 0), plating);

            center = new EntityCoordinates(grid, new Vector2(0.5f, 0.5f));
            actor = entities.SpawnEntity("MobHuman", center);
            speaker = entities.SpawnEntity("MobHuman", center.Offset(new Vector2(1.5f, 0)));
            camera = entities.SpawnEntity("DLDigitalCamera", center);
            expectedCamera = entities.GetNetEntity(camera);
            server.PlayerMan.SetAttachedEntity(listener, actor);
            var minds = server.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(talker.UserId), speaker);

            var hands = server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickup(actor, camera, checkActionBlocker: false, animate: false), Is.True);
            if (!disconnect)
            {
                portableJukebox = entities.SpawnEntity("DLPortableJukebox", center.Offset(new Vector2(4, 0)));
                PlayTrack(portableJukebox, "FlipFlap");
                Seek(portableJukebox, 20);
            }

            var ui = server.System<SharedUserInterfaceSystem>();
            if (mounted)
            {
                tripod = entities.SpawnEntity("DLDigitalCameraTripod", center);
                var activate = new ActivateInWorldEvent(actor, tripod, true);
                entities.EventBus.RaiseLocalEvent(tripod, activate);
                Assert.That(activate.Handled, Is.True);
                var insert = new InteractUsingEvent(actor, camera, tripod, center);
                entities.EventBus.RaiseLocalEvent(tripod, insert);
                Assert.That(insert.Handled, Is.True);
                // This headless client has no GPU or CEF. A real tripod UI must
                // cancel a capture it didn't request and cannot encode. Keep
                // the normal server BUI and transport, substituting only its display.
                Assert.That(ui.TryGetInterfaceData(tripod, DigitalCameraUiKey.Tripod, out var panel), Is.True);
                ui.SetUi(tripod, DigitalCameraUiKey.Tripod,
                    new InterfaceData(nameof(CameraAudioTestInterface), panel!.InteractionRange, panel.RequireInputValidation));
                Assert.That(ui.TryOpenUi(tripod, DigitalCameraUiKey.Tripod, actor), Is.True);
                ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod, new TripodCommandMessage(TripodAction.Record) { Actor = actor });
                transform.SetCoordinates(actor, center.Offset(new Vector2(24, 0)));
            }
            else
            {
                Assert.That(ui.TryOpenUi(camera, DigitalCameraUiKey.Key, actor), Is.True);
                ui.RaiseUiMessage(camera, DigitalCameraUiKey.Key, new CameraCommandMessage(CameraAction.Record) { Actor = actor });
            }
            Assert.That(server.System<DigitalCameraSystem>().TryGetRecording(actor, out var recording), Is.True);
            Assert.That(recording, Is.EqualTo(camera));
            Assert.That(entities.EntityQuery<AudioComponent>().Count(a =>
                a.FileName == "/Audio/_DeepLagoon/Camera/record.ogg"), Is.EqualTo(mounted ? 1 : 0));
        });
        await Advance(20);
        if (!disconnect)
        {
            var start = await ReadMusic(firstTrack, "Already playing when recording starts");
            Assert.That(start.PositionSeconds, Is.InRange(20f, 21f));
        }

        await Send(() => Say("camera audible", InGameICChatType.Speak), "camera audible", ChatChannel.Local, !mounted, true);
        await Send(() => Say("camera wave", InGameICChatType.Emote), "camera wave", ChatChannel.Emotes, !mounted, true);
        await Send(() => Say("camera whisper", InGameICChatType.Whisper), "camera whisper", ChatChannel.Whisper, !mounted, false);
        await Send(() => Say("camera hidden", InGameICChatType.Speak, ChatTransmitRange.HideChat),
            "camera hidden", ChatChannel.Local, false, false);
        await Send(() => chat.TrySendInGameOOCMessage(speaker, "camera looc", InGameOOCChatType.Looc, false, player: talker),
            "camera looc", ChatChannel.LOOC, !mounted, false);
        await Send(() =>
        {
            transform.SetCoordinates(speaker, center.Offset(new Vector2(5, 0)));
            Assert.That(server.System<DigitalCameraSystem>().TryGetRecording(actor, out var active), Is.True);
            Assert.That(active, Is.EqualTo(camera));
            var distance = Vector2.Distance(transform.GetMapCoordinates(camera).Position,
                transform.GetMapCoordinates(speaker).Position);
            Assert.That(distance, Is.EqualTo(5f).Within(0.0001f), "Distance from the physical camera");
            if (mounted)
                Assert.That(server.System<CameraCaptureSystem>().GetTripodChatTargets(speaker)
                    .Any(target => target.Camera == camera), Is.True, $"Tripod boundary, distance {distance:R}");
            Say("camera boundary", InGameICChatType.Emote);
        }, "camera boundary", ChatChannel.Emotes, !mounted, true);
        await Send(() =>
        {
            transform.SetCoordinates(speaker, center.Offset(new Vector2(5.01f, 0)));
            Say("camera too far", InGameICChatType.Emote);
        }, "camera too far", ChatChannel.Emotes, !mounted, false);

        EntityUid wall = default;
        await server.WaitAssertion(() =>
        {
            transform.SetCoordinates(speaker, center.Offset(new Vector2(2, 0)));
            wall = entities.SpawnEntity("WallSolid", center.Offset(new Vector2(1, 0)));
        });
        await Advance(6);
        await Send(() => Say("camera behind wall", InGameICChatType.Emote), "camera behind wall", ChatChannel.Emotes,
            !mounted, false);
        await server.WaitAssertion(() => entities.DeleteEntity(wall));
        const string asset = "/Audio/Machines/machine_switch.ogg";
        await Send(() =>
        {
            transform.SetCoordinates(speaker, center.Offset(new Vector2(2, 0)));
            Assert.That(audio.PlayPvs(new SoundPathSpecifier(asset), speaker), Is.Not.Null);
        }, null, null, false, true, asset);
        await Send(() => Assert.That(audio.PlayEntity(new SoundPathSpecifier(asset), listener, speaker), Is.Not.Null),
            null, null, false, false);

        if (disconnect)
        {
            await server.WaitAssertion(() =>
            {
                Assert.That(listener.ViewSubscriptions, Does.Contain(tripod));
                Assert.That(server.System<DigitalCameraSystem>().TryGetRecording(actor, out _), Is.True);
            });
            await recorder.WaitPost(() => recorder.ResolveDependency<IClientNetManager>()
                .ClientDisconnect("Disconnect during autonomous camera recording"));
            await Advance(32);
            await server.WaitAssertion(() =>
            {
                Assert.That(server.System<DigitalCameraSystem>().TryGetRecording(actor, out _), Is.False);
                Assert.That(server.System<SharedUserInterfaceSystem>().IsUiOpen(tripod, DigitalCameraUiKey.Tripod, actor), Is.False);
                Assert.That(listener.ViewSubscriptions, Does.Not.Contain(tripod));
                Assert.That(server.System<SharedAppearanceSystem>().TryGetData<TripodVisualState>(tripod,
                    DigitalCameraTripodVisuals.State, out var state), Is.True);
                Assert.That(state, Is.EqualTo(TripodVisualState.Mounted));
            });
            return;
        }

        EntityUid wallJukebox = default;
        await NoMusicChange(() =>
        {
            wallJukebox = entities.SpawnEntity("JukeboxWallmountShip", center.Offset(new Vector2(2, 0)));
            var power = entities.GetComponent<ApcPowerReceiverComponent>(wallJukebox);
            power.NeedsPower = false;
            power.Powered = true;
            SetGain(wallJukebox, 0.2f);
            PlayTrack(wallJukebox, "Tintin");
        }, "Starting a closer but quieter jukebox sends neither a music change nor a one-shot duplicate");

        var louder = await ChangeMusic(() => SetGain(wallJukebox, 0.95f),
            "Raising the other jukebox's volume switches the recording to it", secondTrack);
        Assert.That(louder.PositionSeconds, Is.GreaterThan(0.25f));
        await NoMusicChange(() => { }, "Stable playback sends no periodic updates");

        await ChangeMusic(() => Seek(wallJukebox, 14), "Seeking resynchronizes the selected track", secondTrack,
            music => Assert.That(music.PositionSeconds, Is.InRange(14f, 15f)));
        await ChangeMusic(() => entities.EventBus.RaiseLocalEvent(wallJukebox, new JukeboxPauseMessage()),
            "Pausing the loudest jukebox falls back to the portable one", firstTrack);
        await ChangeMusic(() => entities.EventBus.RaiseLocalEvent(wallJukebox, new JukeboxPlayingMessage()),
            "Resuming uses the paused position", secondTrack,
            music => Assert.That(music.PositionSeconds, Is.InRange(14f, 16f)));
        await ChangeMusic(() => entities.GetComponent<ApcPowerReceiverComponent>(wallJukebox).PowerDisabled = true,
            "Losing power falls back to the portable source", firstTrack, ticks: 32);

        await ChangeMusic(() => transform.SetCoordinates(portableJukebox, center.Offset(new Vector2(5, 0))),
            "The microphone includes exactly five metres", firstTrack);
        await ChangeMusic(() => transform.SetCoordinates(portableJukebox, center.Offset(new Vector2(5.01f, 0))),
            "The microphone goes silent outside five metres", null);
        await ChangeMusic(() => transform.SetCoordinates(portableJukebox, center.Offset(new Vector2(5, 0))),
            "Re-entering the radius continues the track", firstTrack,
            music => Assert.That(music.PositionSeconds, Is.GreaterThan(20f)));

        await ChangeMusic(() => wall = entities.SpawnEntity("WallSolid", center.Offset(new Vector2(1, 0))),
            "A wall blocks the selected track", null);
        await ChangeMusic(() => entities.DeleteEntity(wall), "Removing the wall restores the track", firstTrack);
        await ChangeMusic(() => entities.EventBus.RaiseLocalEvent(portableJukebox, new JukeboxPauseMessage()),
            "Pausing the only source silences the microphone", null);
        await NoMusicChange(() => { }, "A stable pause sends no duplicate notifications");
        await ChangeMusic(() => entities.EventBus.RaiseLocalEvent(portableJukebox, new JukeboxPlayingMessage()),
            "Resuming the only source restores music", firstTrack);
        await ChangeMusic(() => PlayTrack(portableJukebox, "Tintin"), "Changing tracks resets playback position", secondTrack,
            music => Assert.That(music.PositionSeconds, Is.InRange(0f, 0.3f)));
        await ChangeMusic(() => entities.EventBus.RaiseLocalEvent(portableJukebox, new JukeboxStopMessage()),
            "Stopping the only source silences the microphone", null);

        await server.WaitAssertion(() =>
        {
            var ui = server.System<SharedUserInterfaceSystem>();
            var devices = server.System<DigitalCameraSystem>();
            Stop(0);
            Assert.That(devices.TryGetRecording(actor, out _), Is.True, "A stale stop request must be ignored.");
            // This isolated server has issued just one capture grant.
            Stop(1);

            void Stop(int id)
            {
                if (mounted)
                    ui.RaiseUiMessage(tripod, DigitalCameraUiKey.Tripod,
                        new TripodCommandMessage(TripodAction.Stop, id: id) { Actor = actor });
                else
                    ui.RaiseUiMessage(camera, DigitalCameraUiKey.Key,
                        new CameraCommandMessage(CameraAction.Stop, id) { Actor = actor });
            }
            Assert.That(devices.TryGetRecording(actor, out _), Is.False);
            if (mounted)
                return;

            void CameraCommand(CameraAction action, int id = 0) =>
                ui.RaiseUiMessage(camera, DigitalCameraUiKey.Key,
                    new CameraCommandMessage(action, id) { Actor = actor });

            void CheckShutter(int id, float distance, bool audible)
            {
                transform.SetCoordinates(speaker, center.Offset(new Vector2(distance, 0)));
                var previous = entities.EntityQuery<AudioComponent>().ToHashSet();
                CameraCommand(CameraAction.Photo);
                var sound = entities.EntityQuery<AudioComponent>().Single(a =>
                    !previous.Contains(a) && a.FileName == "/Audio/_DeepLagoon/Camera/shutter.ogg");
                var recipients = sound.IncludedEntities;
                Assert.That(recipients, Does.Contain(actor));
                Assert.That(recipients!.Contains(speaker), Is.EqualTo(audible), $"Shutter at {distance} m");
                CameraCommand(CameraAction.Cancel, id);
            }

            CameraCommand(CameraAction.Cancel, 1);
            CheckShutter(2, 5f, true);
            CheckShutter(3, 5.01f, false);
            var barrier = entities.SpawnEntity("WallSolid", center.Offset(new Vector2(1, 0)));
            CheckShutter(4, 2f, false);
            entities.DeleteEntity(barrier);
        });

        void Say(string text, InGameICChatType type, ChatTransmitRange range = ChatTransmitRange.Normal)
        {
            var language = server.ResolveDependency<IPrototypeManager>().Index<LanguagePrototype>("TauCetiBasic");
            chat.TrySendInGameICMessage(speaker, text, type, range, checkRadioPrefix: false, languageOverride: language);
        }

        void SetGain(EntityUid jukebox, float gain) => entities.EventBus.RaiseLocalEvent(jukebox, new JukeboxSetGainMessage(gain));

        void Seek(EntityUid jukebox, float seconds) => entities.EventBus.RaiseLocalEvent(jukebox, new JukeboxSetTimeMessage(seconds));

        void PlayTrack(EntityUid jukebox, string track)
        {
            entities.EventBus.RaiseLocalEvent(jukebox, new JukeboxQueueMessage(JukeboxAction.PlayTrack, track));
            Assert.That(entities.GetComponent<JukeboxComponent>(jukebox).AudioStream, Is.Not.Null);
        }

        async Task<CameraMusicEvent> ChangeMusic(Action change, string description, string? asset,
            Action<CameraMusicEvent>? check = null, int ticks = 20)
        {
            await ClearMusic();
            await server.WaitAssertion(change);
            await Advance(ticks);
            var music = await ReadMusic(asset, description);
            check?.Invoke(music);
            return music;
        }

        async Task NoMusicChange(Action change, string description)
        {
            await ClearMusic();
            await server.WaitAssertion(change);
            await Advance(20);
            await recorder.WaitAssertion(() =>
            {
                var receiver = recorder.System<CameraEventReceiver>();
                Assert.That(receiver.Music, Is.Empty, description);
                Assert.That(receiver.Received.Any(ev => ev.Asset is firstTrack or secondTrack), Is.False, description);
            });
            await observer.WaitAssertion(() => Assert.That(observer.System<CameraEventReceiver>().Music, Is.Empty));
        }

        Task ClearMusic() => Task.WhenAll(
            recorder.WaitPost(() =>
            {
                var receiver = recorder.System<CameraEventReceiver>();
                receiver.Music.Clear();
                receiver.Received.Clear();
            }),
            observer.WaitPost(() => observer.System<CameraEventReceiver>().Music.Clear()));

        async Task<CameraMusicEvent> ReadMusic(string? expected, string description)
        {
            CameraMusicEvent result = default!;
            await recorder.WaitAssertion(() =>
            {
                var receiver = recorder.System<CameraEventReceiver>();
                Assert.That(receiver.Music, Has.Count.EqualTo(1), description);
                result = receiver.Music[0];
                Assert.That(result.Camera, Is.EqualTo(expectedCamera), description);
                Assert.That(result.Asset, Is.EqualTo(expected), description);
                if (expected == null)
                {
                    Assert.That(result.Gain, Is.Zero, description);
                    Assert.That(result.PositionSeconds, Is.Zero, description);
                }
                else
                    Assert.That(result.Gain, Is.GreaterThan(0f), description);
                Assert.That(receiver.Received.Any(ev => ev.Asset is firstTrack or secondTrack), Is.False, description);
            });
            await observer.WaitAssertion(() => Assert.That(observer.System<CameraEventReceiver>().Music, Is.Empty));
            return result;
        }

        async Task Advance(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                await server.WaitRunTicks(1);
                await Task.WhenAll(recorder.WaitRunTicks(1), observer.WaitRunTicks(1));
            }
        }

        async Task Send(Action send, string? text, ChatChannel? channel, bool visibleChat, bool recorded, string? sound = null)
        {
            await recorder.WaitPost(() => recorder.System<CameraEventReceiver>().Received.Clear());
            await observer.WaitPost(() => observer.System<CameraEventReceiver>().Received.Clear());
            await server.WaitAssertion(send);
            await Advance(8);
            await recorder.WaitAssertion(() =>
            {
                var received = recorder.System<CameraEventReceiver>().Received;
                Assert.That(received.All(message => message.Camera == expectedCamera), Is.True);
                if (!recorded)
                {
                    Assert.That(received, Is.Empty, text ?? "Private positional sound");
                }
                else if (text != null)
                {
                    Assert.That(received.Count(message => message.Text?.Contains(text, StringComparison.OrdinalIgnoreCase) == true &&
                        message.Emote == (channel == ChatChannel.Emotes)), Is.EqualTo(1), text);
                }
                else
                {
                    Assert.That(received.Count(message => message.Asset == sound), Is.EqualTo(1), sound);
                }

                if (text == null)
                    return;
                var history = recorder.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History;
                Assert.That(history.Any(item => item.Msg.Channel == channel &&
                    item.Msg.Message.Contains(text, StringComparison.OrdinalIgnoreCase)), Is.EqualTo(visibleChat), text);
            });
            await observer.WaitAssertion(() => Assert.That(observer.System<CameraEventReceiver>().Received, Is.Empty, text));
        }
    }

    private static ClientIntegrationOptions MakeClientOptions()
    {
        var options = new ClientIntegrationOptions
        {
            ContentStart = true,
            LoadTestAssembly = false,
            ContentAssemblies = PoolManager.Instance.ClientAssemblies,
            FailureLogLevel = LogLevel.Error,
            Options = new() { LoadConfigAndUserData = false },
            BeforeStart = () =>
            {
                IoCManager.Resolve<IEntitySystemManager>().LoadExtraSystemType<CameraEventReceiver>();
                IoCManager.Resolve<IModLoader>().SetModuleBaseCallbacks(new ClientModuleTestingCallbacks
                {
                    ClientBeforeIoC = () => IoCManager.Register<IParallaxManager, DummyParallaxManager>(true),
                });
            },
        };
        foreach (var (name, value) in PoolManager.Instance.DefaultCvars)
            options.CVarOverrides[name] = value;
        options.CVarOverrides[CVars.ResTexturePreloadingEnabled.Name] = "false";
        return options;
    }

    [Reflect(false)]
    private sealed class CameraEventReceiver : EntitySystem
    {
        public readonly List<CameraCaptureEvent> Received = [];
        public readonly List<CameraMusicEvent> Music = [];

        public override void Initialize()
        {
            SubscribeNetworkEvent<CameraCaptureEvent>(Received.Add);
            SubscribeNetworkEvent<CameraMusicEvent>(Music.Add);
        }
    }
}

public sealed class CameraAudioTestInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey);
