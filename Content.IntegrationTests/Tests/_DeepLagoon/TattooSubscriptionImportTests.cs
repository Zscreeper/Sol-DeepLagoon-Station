using System.Linq;
using System.Reflection;
using Content.Client._DeepLagoon.Tattoos;
using Content.Server.Administration.Managers;
using Content.Server._DeepLagoon.Currency;
using Content.Server._DeepLagoon.DiscordLink;
using Content.Server.Database;
using Content.Server.Preferences.Managers;
using Content.Shared._DeepLagoon.DiscordLink;
using Content.Shared._DeepLagoon.Tattoos;
using Content.Shared.Administration;
using Content.Shared.Database;
using Content.Shared.Preferences;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class TattooSubscriptionImportTests
{
    [Test]
    public async Task SupernovaImportsExternalPngAuthorizesAndSavesItWithoutHostAccess()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Server.WaitAssertion(() =>
        {
            var session = pair.Server.PlayerMan.Sessions.Single();
            var admins = pair.Server.ResolveDependency<IAdminManager>();
            if (admins.GetAdminData(session, true) is { } admin)
                admin.Flags &= ~AdminFlags.Host;
            admins.GetType().GetMethod("UpdateAdminStatus", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(admins, [session]);
            var supporters = pair.Server.System<SharedDiscordBoostSystem>();
            Assert.That(supporters.HasHostAccess(session), Is.False);
            pair.Server.System<LagoonEconomySystem>().Remember(session,
                new LagoonEconomySnapshot(0, new LagoonEconomyState
                {
                    Revision = long.MaxValue, PassTier = 4, PassTicks = TimeSpan.FromHours(1).Ticks,
                }));
            typeof(DiscordLinkSystem).GetMethod("PublishBoosts", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(pair.Server.System<DiscordLinkSystem>(), null);
            Assert.That(supporters.GetProductTier(session), Is.EqualTo(4));
            Assert.That(supporters.GetSupporterTier(session), Is.EqualTo(3));
        });
        await pair.RunTicksSync(10);

        Tattoo imported = null;
        Task<Tattoo> authorization = null;
        await pair.Client.WaitAssertion(() =>
        {
            var supporters = pair.Client.System<SharedDiscordBoostSystem>();
            var session = pair.Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalSession;
            Assert.That(supporters.HasHostAccess(session), Is.False);
            Assert.That(supporters.GetProductTier(session), Is.EqualTo(4));
            Assert.That(TattooFileDialogs.CanImportExternalPng, Is.True);
            using var image = new Image<Rgba32>(32, 16, new Rgba32(255, 0, 0, 255));
            var file = Convert.FromBase64String(TattooSpriteFrames.Png(image).Split(',')[1]);
            imported = TattooPng.Import(file, new Tattoo(), TattooFileDialogs.CanImportExternalPng);
            Assert.That(imported.ArtworkProof, Is.Empty);
            authorization = pair.Client.System<Content.Client._DeepLagoon.Tattoos.TattooArtworkSystem>().Authorize(imported);
        });
        for (var i = 0; i < 120 && !authorization.IsCompleted; i++)
            await pair.RunTicksSync(5);
        Assert.That(authorization.IsCompletedSuccessfully, Is.True,
            authorization.Exception?.GetBaseException().Message ?? "Server did not authorize the imported PNG");
        var authorized = await authorization;
        Assert.That(authorized.NormalBitmap, Is.Not.Empty);
        Assert.That(authorized.ArtworkProof, Is.Not.Empty);
        Assert.That(authorized.Id, Is.EqualTo(imported.Id));

        Task save = null;
        var slot = 0;
        await pair.Server.WaitAssertion(() =>
        {
            var session = pair.Server.PlayerMan.Sessions.Single();
            var prefs = pair.Server.ResolveDependency<IServerPreferencesManager>();
            slot = prefs.GetPreferences(session.UserId).SelectedCharacterIndex;
            var profile = (HumanoidCharacterProfile)prefs.GetPreferences(session.UserId).GetProfile(slot);
            var appearance = profile.Appearance.Clone();
            appearance.Tattoos = [authorized];
            save = prefs.SetProfile(session.UserId, slot, profile.WithCharacterAppearance(appearance), persist: false);
        });
        await save;
        await pair.Server.WaitAssertion(() =>
        {
            var session = pair.Server.PlayerMan.Sessions.Single();
            var profile = (HumanoidCharacterProfile)pair.Server.ResolveDependency<IServerPreferencesManager>()
                .GetPreferences(session.UserId).GetProfile(slot);
            Assert.That(profile.Appearance.Tattoos.Single().ContentEquals(authorized), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
