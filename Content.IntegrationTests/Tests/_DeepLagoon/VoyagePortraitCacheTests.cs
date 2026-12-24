using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._DeepLagoon.Voyages;
using Content.Shared._DeepLagoon.Voyages;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class VoyagePortraitCacheTests
{
    [Test]
    public async Task RecipesUseOnlyPartsAndTheRoundCacheIsBoundedPinnedDeduplicatedAndResettable()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client;
            var cache = client.EntMan.System<VoyagePortraitCacheSystem>();
            var resources = client.ResolveDependency<IResourceManager>();
            var catalog = cache.Catalog;
            Assert.That(catalog.Groups.Length, Is.EqualTo(20));
            Assert.That(catalog.FileCount, Is.GreaterThan(200));
            Assert.That(resources.ContentFindFiles("/Textures/_DeepLagoon/Voyages/Customers/").ToArray(), Is.Empty,
                "Completed combinations must not be shipped or preloaded by the engine.");
            var recipes = Enumerable.Range(0, 2048).Select(i => catalog.Appearance("cache-test-" + i).Portrait).Distinct().ToArray();
            Assert.That(recipes, Has.Length.EqualTo(40), "Every species, gender, palette and supported hair variant remains reachable.");
            foreach (var recipe in recipes)
                foreach (var emotion in new[] { "calm", "bored", "irritated" })
                {
                    var paths = catalog.Resolve(VoyageCustomers.WithEmotion(recipe, emotion));
                    Assert.That(paths.Length, Is.GreaterThanOrEqualTo(5));
                    foreach (var path in paths)
                    {
                        Assert.That(path.StartsWith("/Textures/", StringComparison.Ordinal), Is.False);
                        Assert.That(resources.ContentFileExists(new ResPath(path)), Is.True);
                    }
                }
            client.CfgMan.SetCVar(VoyagePortraitCVars.Count, 2);
            client.CfgMan.SetCVar(VoyagePortraitCVars.TextureMiB, 1);
            client.CfgMan.SetCVar(VoyagePortraitCVars.PartsMiB, 1);
            client.CfgMan.SetCVar(VoyagePortraitCVars.LayersPerFrame, 1);

            VoyagePortraitCacheSystem.Lease Acquire(string recipe, string emotion = "calm")
            {
                for (var i = 0; i < 80; i++)
                {
                    if (cache.TryAcquire(recipe, emotion, out var found)) return found!;
                    cache.ProcessQueue();
                }
                throw new AssertionException("Portrait was not assembled from its component PNGs.");
            }
            var seed = recipes[0];
            cache.TryAcquire(seed, "calm", out _);
            for (var i = 0; i < 100; i++) cache.TryAcquire(seed, "calm", out _);
            Assert.That(cache.PendingCount, Is.EqualTo(1), "Identical consumers share a single queued build.");
            cache.ProcessQueue();
            Assert.That(cache.ReadyCount, Is.Zero, "One frame cannot synchronously decode an entire portrait.");
            using var first = Acquire(seed);
            using var duplicate = Acquire(seed);
            Assert.That(duplicate.Texture, Is.SameAs(first.Texture));
            using var second = Acquire(recipes[1]);
            var before = cache.BuildCount;
            for (var i = 0; i < 20; i++) { cache.TryAcquire(recipes[2], "calm", out _); cache.ProcessQueue(); }
            Assert.That(cache.ReadyCount, Is.EqualTo(2));
            Assert.That(cache.BuildCount, Is.EqualTo(before), "Pinned textures are never evicted to satisfy another request.");
            first.Dispose(); duplicate.Dispose();
            using var third = Acquire(recipes[2]);
            Assert.That(cache.ReadyCount, Is.EqualTo(2));
            Assert.That(cache.TextureBytes, Is.LessThanOrEqualTo(2 * VoyagePortraitCacheSystem.PixelBytes));
            Assert.That(cache.PartBytes, Is.LessThanOrEqualTo(1024 * 1024));
            var generation = cache.Generation;
            var stableRecipe = catalog.Appearance("stable-customer").Portrait;
            cache.Clear(true);
            Assert.That(cache.Generation, Is.GreaterThan(generation));
            Assert.That(cache.ReadyCount + cache.PartCount + cache.PendingCount, Is.Zero);
            Assert.That(cache.Catalog.Appearance("stable-customer").Portrait, Is.EqualTo(stableRecipe));
            using var rebuilt = Acquire(seed);
            Assert.That(rebuilt.Generation, Is.EqualTo(cache.Generation));
            cache.Clear(true);
        });
        await pair.CleanReturnAsync();
    }
}
