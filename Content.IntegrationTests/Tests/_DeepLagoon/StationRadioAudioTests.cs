using Content.Goobstation.Shared.StationRadio.Components;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class StationRadioAudioTests
{
    // Reconstruct saved references, including deliberately invalid ones, without loosening production Access rules.
    private static void SetSound(object component, EntityUid sound)
        => component.GetType().GetField("SoundEntity")!.SetValue(component, (EntityUid?) sound);

    [TestCase(false)]
    [TestCase(true)]
    public async Task AudioDeletionClearsPlayerAndReceiverReferencesIncludingPausedMaps(bool paused)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var sound = em.SpawnEntity(null, map.GridCoords);
            em.AddComponent<AudioComponent>(sound);
            var otherSound = em.SpawnEntity(null, map.GridCoords);
            em.AddComponent<AudioComponent>(otherSound);
            var player = em.AddComponent<VinylPlayerComponent>(em.SpawnEntity(null, map.GridCoords));
            var receiver = em.AddComponent<StationRadioReceiverComponent>(em.SpawnEntity(null, map.GridCoords));
            var unaffected = em.AddComponent<VinylPlayerComponent>(em.SpawnEntity(null, map.GridCoords));
            SetSound(player, sound);
            SetSound(receiver, sound);
            SetSound(unaffected, otherSound);
            em.System<SharedMapSystem>().SetPaused(map.MapId, paused);
            em.DeleteEntity(sound);
            Assert.That(player.SoundEntity, Is.Null);
            Assert.That(receiver.SoundEntity, Is.Null);
            Assert.That(unaffected.SoundEntity, Is.EqualTo(otherSound));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RemovingAudioComponentAlsoClearsReferencesWhileEntityStillExists()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var sound = em.SpawnEntity(null, map.GridCoords);
            em.AddComponent<AudioComponent>(sound);
            var player = em.AddComponent<VinylPlayerComponent>(em.SpawnEntity(null, map.GridCoords));
            var receiver = em.AddComponent<StationRadioReceiverComponent>(em.SpawnEntity(null, map.GridCoords));
            SetSound(player, sound);
            SetSound(receiver, sound);
            em.RemoveComponent<AudioComponent>(sound);
            Assert.That(em.EntityExists(sound), Is.True);
            Assert.That(player.SoundEntity, Is.Null);
            Assert.That(receiver.SoundEntity, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RestoredDevicesDiscardMissingSoundButKeepLivePlayback()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var missing = em.SpawnEntity(null, map.GridCoords);
            em.DeleteEntity(missing);
            var live = em.SpawnEntity(null, map.GridCoords);
            em.AddComponent<AudioComponent>(live);
            var player = new VinylPlayerComponent();
            var receiver = new StationRadioReceiverComponent();
            var validPlayer = new VinylPlayerComponent();
            var validReceiver = new StationRadioReceiverComponent();
            SetSound(player, missing);
            SetSound(receiver, missing);
            SetSound(validPlayer, live);
            SetSound(validReceiver, live);
            em.AddComponent(em.SpawnEntity(null, map.GridCoords), player);
            em.AddComponent(em.SpawnEntity(null, map.GridCoords), receiver);
            em.AddComponent(em.SpawnEntity(null, map.GridCoords), validPlayer);
            em.AddComponent(em.SpawnEntity(null, map.GridCoords), validReceiver);
            Assert.That(player.SoundEntity, Is.Null);
            Assert.That(receiver.SoundEntity, Is.Null);
            Assert.That(validPlayer.SoundEntity, Is.EqualTo(live));
            Assert.That(validReceiver.SoundEntity, Is.EqualTo(live));
        });
        await pair.CleanReturnAsync();
    }
}
