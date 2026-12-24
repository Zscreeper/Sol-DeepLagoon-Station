using Content.Client._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class LagoonBrowserProtocolTests
{
    [TestCase("web-open", LagoonBrowserAction.Open, LagoonBrowserPage.Search)]
    [TestCase("web-sync", LagoonBrowserAction.Sync, LagoonBrowserPage.Search)]
    [TestCase("web-page.0", LagoonBrowserAction.Page, LagoonBrowserPage.Search)]
    [TestCase("web-page.2", LagoonBrowserAction.Page, LagoonBrowserPage.Computer)]
    [TestCase("web-page.12", LagoonBrowserAction.Page, LagoonBrowserPage.Twinker)]
    [TestCase("web-page.17", LagoonBrowserAction.Page, LagoonBrowserPage.DeepTrade)]
    [TestCase("web-page.18", LagoonBrowserAction.Page, LagoonBrowserPage.Arcade)]
    [TestCase("web-page.19", LagoonBrowserAction.Page, LagoonBrowserPage.GuestSites)]
    [TestCase("web-page.20", LagoonBrowserAction.Page, LagoonBrowserPage.Network)]
    [TestCase("web-page.21", LagoonBrowserAction.Page, LagoonBrowserPage.Equipment)]
    [TestCase("web-page.22", LagoonBrowserAction.Page, LagoonBrowserPage.Workshop)]
    [TestCase("web-close", LagoonBrowserAction.Close, LagoonBrowserPage.Search)]
    [TestCase("web-activity", LagoonBrowserAction.TradeActivity, LagoonBrowserPage.Search)]
    [TestCase("web-net-enable", LagoonBrowserAction.NetworkEnable, LagoonBrowserPage.Search)]
    [TestCase("web-net-disable", LagoonBrowserAction.NetworkDisable, LagoonBrowserPage.Search)]
    [TestCase("web-net-check", LagoonBrowserAction.NetworkCheck, LagoonBrowserPage.Search)]
    [TestCase("web-page.16", LagoonBrowserAction.Page, LagoonBrowserPage.News)]
    [TestCase("web-page.15", LagoonBrowserAction.Page, LagoonBrowserPage.DLChat)]
    [TestCase("web-page.11", LagoonBrowserAction.Page, LagoonBrowserPage.Browser)]
    [TestCase("web-add.10", LagoonBrowserAction.Add, LagoonBrowserPage.System)]
    [TestCase("web-remove.0", LagoonBrowserAction.Remove, LagoonBrowserPage.Search)]
    [TestCase("web-remove.11", LagoonBrowserAction.Remove, LagoonBrowserPage.Browser)]
    public void ReadsOnlyTypedBrowserCommands(string payload, LagoonBrowserAction action, LagoonBrowserPage page)
    {
        Assert.That(LagoonBrowserCommands.TryRead(payload, out var command), Is.True);
        Assert.That(command.IsValid, Is.True);
        Assert.That(command.Action, Is.EqualTo(action));
        Assert.That(command.Page, Is.EqualTo(page));
        Assert.That(new CameraBridge().Enqueue(payload), Is.True);
    }

    [TestCase("web-open.0")]
    [TestCase("web-sync.1")]
    [TestCase("web-sync?search=secret")]
    [TestCase("web-page.")]
    [TestCase("web-page.01")]
    [TestCase("web-page.23")]
    [TestCase("web-net-check.0")]
    [TestCase("web-net-disable.1")]
    [TestCase("web-close.0")]
    [TestCase("web-activity.1")]
    [TestCase("web-page.255")]
    [TestCase("web-page.+1")]
    [TestCase("web-page.-1")]
    [TestCase("web-page.1 ")]
    [TestCase("web-page.１")]
    [TestCase("web-page.1.2")]
    [TestCase("web-page.0?q=secret")]
    [TestCase("web-page.https://example.net")]
    [TestCase("web-search.secret")]
    public void RejectsUnknownIdsAddressesAndSearchText(string payload)
    {
        Assert.That(LagoonBrowserCommands.TryRead(payload, out _), Is.False);
        Assert.That(new CameraBridge().Enqueue(payload), Is.False);
    }

    [Test]
    public void ValidatesDecodedNetworkValues()
    {
        Assert.That(new LagoonBrowserCommand((LagoonBrowserAction) byte.MaxValue).IsValid, Is.False);
        Assert.That(new LagoonBrowserCommand(LagoonBrowserAction.Open, LagoonBrowserPage.Help).IsValid, Is.False);
        Assert.That(new LagoonBrowserCommand(LagoonBrowserAction.Sync, LagoonBrowserPage.Help).IsValid, Is.False);
        Assert.That(new LagoonBrowserCommand(LagoonBrowserAction.NetworkEnable, LagoonBrowserPage.Network).IsValid, Is.False);
        Assert.That(new LagoonBrowserCommand(LagoonBrowserAction.Add, (LagoonBrowserPage) byte.MaxValue).IsValid,
            Is.False);
    }

    [TestCase("browser.js")]
    [TestCase("browser.css")]
    [TestCase("help.js")]
    [TestCase("sites.js")]
    [TestCase("sites.css")]
    [TestCase("breddit.js")]
    [TestCase("breddit.css")]
    [TestCase("breddit-admin.js")]
    [TestCase("breddit-admin.css")]
    [TestCase("arcade.js")]
    [TestCase("arcade.css")]
    [TestCase("deeptrade.js")]
    [TestCase("deeptrade.css")]
    [TestCase("dlchat.js")]
    [TestCase("dlchat.css")]
    [TestCase("dlchat-admin.js")]
    [TestCase("dlchat-admin.css")]
    public void AllowsBundledBrowserResourcesOnlyAtTheExistingOrigin(string resource)
    {
        var url = CameraBridge.Root + resource;
        Assert.That(CameraBridge.IsStatic(url), Is.True);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, url), Is.True);
        Assert.That(CameraBridge.IsLocalRequest("GET", true, false, CameraBridge.Origin, url), Is.False);
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, "https://example.net", url), Is.False);
        Assert.That(CameraBridge.IsStatic("https://example.net/Camera/" + resource), Is.False);
    }
}
