using System.Linq;
using Content.Client.Gameplay;
using Content.Shared.Input;
using Robust.Client.Input;
using Robust.Client.State;
using Robust.Client.UserInterface.CustomControls;
using System.Reflection;
using Content.Client._DeepLagoon.Apartments;
using Content.Client._DeepLagoon.Currency;
using Content.Shared._DeepLagoon.Currency;
using Content.Client._DeepLagoon.WebUI;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LagoonEconomyWindowTests
{
    [Test]
    public async Task InviteFromEscapeOpensReferralTabDuringRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
            var states = pair.Client.ResolveDependency<IStateManager>();
            states.RequestStateChange<GameplayState>();
            foreach (var existing in ui.WindowRoot.Children.OfType<BaseWindow>().ToArray())
                existing.Close();
            var command = pair.Client.ResolveDependency<IInputManager>().GetInputCommand(ContentKeyFunctions.EscapeContext)!;
            command.Enabled(null);
            command.Disabled(null);
            var escape = ui.WindowRoot.Children.OfType<Content.Client.Options.UI.EscapeMenu>().Single();
            var button = escape.InviteFriendButton;
            Assert.That(button.Visible, Is.True);
            var click = (System.Action<BaseButton.ButtonEventArgs>)typeof(BaseButton).GetField("OnPressed", flags)!.GetValue(button)!;
            click(new BaseButton.ButtonEventArgs(button, null!));
            Assert.That(escape.IsOpen, Is.False);
            var window = ui.WindowRoot.Children.OfType<ApartmentTravelWindow>().Single();
            var system = pair.Client.EntMan.System<LagoonEconomySystem>();
            var request = (Guid)typeof(LagoonEconomySystem).GetField("_request",flags)!.GetValue(system)!;
            const string data = """{"referralCode":"ABCDEF12345678901234","balance":20}""";
            typeof(LagoonEconomySystem).GetMethod("OnState",flags)!.Invoke(system,
                new object[] { new LagoonEconomyStateEvent(Guid.NewGuid(),data,request) });
            string State() => (string)typeof(TguiPanel).GetField("_data",flags)!.GetValue(window.Panel)!;
            Assert.That(State(),Does.Contain("invitationVisit"));
            using var native=new NativeInterfacePanel((_,_)=>{},()=>{});
            native.UpdateState("LagoonEconomy", State());
            Assert.That(Descendants(native).OfType<RichTextLabel>().Any(l=>l.Text?.Contains("ABCDEF12345678901234")==true),Is.True);
            Assert.That(Descendants(native).OfType<Button>().Single(b=>b.Text=="Копировать код").Disabled,Is.False);
            system.OpenInvitations();
            Assert.That(ui.WindowRoot.Children.OfType<ApartmentTravelWindow>().Count(),Is.EqualTo(1));
            window.Close();
            Assert.That(states.CurrentState,Is.TypeOf<GameplayState>());
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MenuOpensBeforeServerReplyAndIgnoresRepliesToClosedWindows()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var system = pair.Client.EntMan.System<LagoonEconomySystem>();
            var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            Guid Request() => (Guid) typeof(LagoonEconomySystem).GetField("_request", flags)!.GetValue(system)!;
            void Reply(Guid request) => typeof(LagoonEconomySystem).GetMethod("OnState", flags)!.Invoke(system,
                new object[] { new LagoonEconomyStateEvent(Guid.Empty, "{\"error\":\"Test unavailable\"}", request) });

            system.Open();
            var first = ui.WindowRoot.Children.OfType<ApartmentTravelWindow>().Single();
            Assert.That(first.IsOpen, Is.True, "Clicking the menu must open a window before the server has replied");
            var panelType = typeof(Content.Client._DeepLagoon.WebUI.TguiPanel);
            Assert.That(panelType.GetField("_forceTgui", flags)!.GetValue(first.Panel), Is.True);
            Assert.That(panelType.GetField("_showWindowControls", flags)!.GetValue(first.Panel), Is.False);
            var oldRequest = Request();
            system.Open();
            Assert.That(ui.WindowRoot.Children.OfType<ApartmentTravelWindow>().Count(), Is.EqualTo(1));
            first.Close();
            Reply(oldRequest);
            Assert.That(ui.WindowRoot.Children.OfType<ApartmentTravelWindow>().Any(), Is.False,
                "A delayed reply must not reopen a closed menu");

            system.Open();
            var second = ui.WindowRoot.Children.OfType<ApartmentTravelWindow>().Single();
            var currentRequest = Request();
            Assert.That(currentRequest, Is.Not.EqualTo(oldRequest));
            var before = typeof(Content.Client._DeepLagoon.WebUI.TguiPanel).GetField("_data", flags)!.GetValue(second.Panel);
            Reply(oldRequest);
            Assert.That(typeof(Content.Client._DeepLagoon.WebUI.TguiPanel).GetField("_data", flags)!.GetValue(second.Panel), Is.EqualTo(before),
                "An old reply must not overwrite a newly opened menu");
            Reply(currentRequest);
            Assert.That(typeof(Content.Client._DeepLagoon.WebUI.TguiPanel).GetField("_data", flags)!.GetValue(second.Panel), Does.Contain("Test unavailable"));
            second.Close();
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NativeStoreUsesEffectiveTierAndSeparateLcQuote()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            using var panel = new NativeInterfacePanel((_, _) => { }, () => { });
            const string state = """
                {
                  "balance": 500, "tier": 3, "passTier": 2, "passDays": 15, "paused": true,
                  "subscriptions": [
                    {"id": 1, "name": "Искра", "price": 25, "rate": 2},
                    {"id": 2, "name": "Импульс", "price": 600, "rate": 4},
                    {"id": 3, "name": "Сияние", "price": 1500, "rate": 5, "quote": 451},
                    {"id": 4, "name": "Сверхновая", "price": 6000, "rate": 6}
                  ]
                }
                """;

            panel.UpdateState("LagoonEconomy", state);
            var modern = Descendants(panel).ToArray();
            Assert.That(modern.OfType<Label>().Any(label => label.Text == "Действующий уровень · Сияние"), Is.True);
            Assert.That(modern.OfType<GridContainer>().Select(grid => grid.Columns), Is.EquivalentTo(new[] { 6, 2 }));
            Assert.That(modern.OfType<Label>().Any(label => label.Text == "Рабочий стол Lagoon OS"), Is.True);
            Assert.That(modern.OfType<OptionButton>().Count(), Is.GreaterThanOrEqualTo(4));
            Assert.That(modern.OfType<Button>().Single(button => button.Text == "Активен старший LC-уровень").Disabled, Is.True);
            Assert.That(modern.OfType<Button>().Count(button => button.Text == "Повысить" && !button.Disabled), Is.EqualTo(1));
            Assert.That(modern.OfType<Button>().Any(button => button.Text == "Открыть Boosty"), Is.True);

            panel.UpdateState("LagoonEconomy", state.Replace("500, \"tier\"", "450, \"tier\""));
            Assert.That(Descendants(panel).OfType<Button>().Any(button => button.Text == "Повысить" && !button.Disabled), Is.False);
            panel.UpdateState("LagoonEconomy", state.Replace("500, \"tier\"", "450, \"tier\"").Replace(", \"quote\": 451", ""));
            Assert.That(Descendants(panel).OfType<Button>().Count(button => button.Text == "Повысить" && !button.Disabled), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    private static System.Collections.Generic.IEnumerable<Control> Descendants(Control root) =>
        root.Children.SelectMany(child => new[] { child }.Concat(Descendants(child)));
}
