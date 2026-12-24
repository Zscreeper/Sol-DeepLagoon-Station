using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.Client._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class LagoonSitesFormTests
{
    [Test]
    public async Task DesktopGripOwnsTheCornerAndDragsBeyondTheWebView()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
            using var window = new DigitalCameraWindow();
            window.OpenCentered();
            var root = window.Parent!.Size;
            Assert.That(window.SetSize, Is.EqualTo(new Vector2(882, 548)), "Handheld camera retains its old size");
            var enable = typeof(DigitalCameraWindow).GetMethod("EnableDesktop",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            enable.Invoke(window, null);
            var expected = Vector2.Max(window.MinSize, root * 0.85f);
            Assert.That(Vector2.Distance(window.SetSize, expected), Is.LessThan(1.5f));
            var original = window.SetSize;
            window.Measure(root);
            window.Arrange(Robust.Shared.Maths.UIBox2.FromDimensions((root - original) / 2, original));

            // Well beyond the original 7-unit hit area. Test picking and event
            // bubbling in the real UI manager, including dragging off the grip.
            var start = new ScreenCoordinates(window.GlobalPixelPosition + window.PixelSize -
                new Vector2(23, 23) * window.UIScale, window.Window!.Id);
            var grip = ui.MouseGetControl(start);
            Assert.That(grip?.DefaultCursorShape, Is.EqualTo(Control.CursorShape.NWSEResize));
            Assert.That(grip?.Parent, Is.SameAs(window));
            var delta = new Vector2(41, 28);
            var end = new ScreenCoordinates(start.Position + delta * window.UIScale, start.Window);
            void Input(string name, params object?[] args) => ui.GetType().GetMethod(name)!.Invoke(ui, args);
            Input("HandleCanFocusDown", start, null);
            Input("KeyBindDown", new BoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Down, start, true));
            Input("MouseMove", new Robust.Client.Input.MouseMoveEventArgs(delta, end));
            Input("KeyBindUp", new BoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Up, end, true));
            Input("HandleCanFocusUp");
            Assert.That(Vector2.Distance(window.SetSize, original + delta), Is.LessThan(1.5f));
            enable.Invoke(window, null);
            Assert.That(Vector2.Distance(window.SetSize, original + delta), Is.LessThan(1.5f), "Refresh must preserve manual sizing");
            window.Close();
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeepTradePromptsNeverOfferToRememberAndPreservePasswordsExactly()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            foreach (var action in new[] { "login", "first", "create", "change" })
            {
                const string password = " длинный пароль ";
                const string old = " old secret ";
                var wire = "";
                var dialog = new LagoonLoginWindow(17, action, "AB3DE6")
                    { Submit = bytes => wire = Encoding.UTF8.GetString(bytes) };
                dialog.OpenCentered();
                dialog.FocusLogin();
                var box = dialog.ContentsContainer.Children.OfType<BoxContainer>().Single();
                var fields = box.Children.OfType<LineEdit>().ToArray();
                var toggle = box.Children.OfType<CheckBox>().Single();
                Assert.That(fields.Length, Is.EqualTo(action == "login" ? 1 : action == "change" ? 3 : 2));
                for (var i = 0; i < fields.Length; i++)
                {
                    var value = i == 0 && action == "change" ? old : password;
                    fields[i].InsertAtCursor(value);
                    Assert.That(fields[i].Text, Is.EqualTo(new string('•', value.Length)));
                }
                toggle.Pressed = true;
                fields[^1].ForceSubmitText();
                Assert.That(wire.Split((char) 0), Is.EqualTo(new[] { "0", "", password, action == "change" ? old : "" }));
                Assert.That(fields.All(field => field.Text.Length == 0), Is.True);
                Assert.That(dialog.IsOpen, Is.False);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NativeFormsMaskAndSubmitIndependentOfTheWebDocument()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        using var store = new LagoonSitesStore(":memory:");
        var player = new SiteActor(Guid.NewGuid().ToString(), "fixture", "Оператор");
        var code = "";
        var password = "Тестовый пароль 🐟";
        long accountId = 0;
        foreach (var action in new[] { "register", "login", "reset", "login" })
        {
            if (action == "reset")
            {
                password = "Другой пароль для теста 🌊";
                code = await store.Run(() => store.IssueReset(accountId, "control"));
            }
            byte[]? body = null;
            LagoonLoginWindow window = null!;
            CheckBox show = null!;
            CheckBox remember = null!;
            LineEdit[] fields = null!;
            var passwordIndex = action == "reset" ? 2 : 1;
            var masked = new string('•', password.EnumerateRunes().Count());
            await pair.Client.WaitAssertion(() =>
            {
                window = new LagoonLoginWindow(12, action) { Submit = bytes => body = bytes };
                window.OpenCentered();
                window.FocusLogin();
                var box = window.ContentsContainer.Children.OfType<BoxContainer>().Single();
                fields = box.Children.OfType<LineEdit>().ToArray();
                var index = 0;
                fields[index++].InsertAtCursor("Tester");
                if (action == "reset")
                {
                    fields[index++].InsertAtCursor(code);
                    Assert.That(fields[index - 1].Text, Is.EqualTo(new string('•', code.Length)));
                }

                fields[index].InsertAtCursor(password[..5]);
                fields[index].InsertAtCursor(password[5..]);
                Assert.That(fields[index++].Text, Is.EqualTo(new string('•', password.EnumerateRunes().Count())));
                if (action != "login")
                    fields[index].InsertAtCursor(password);
                var toggles = box.Children.OfType<CheckBox>().ToArray();
                Assert.That(toggles, Has.Length.EqualTo(2));
                (show, remember) = (toggles[0], toggles[1]);
                Assert.That(show.Pressed, Is.False);
            });

            async Task ToggleVisibility()
            {
                var point = new ScreenCoordinates(show.GlobalPixelPosition + show.PixelSize / 2, show.Window!.Id);
                foreach (var key in new[] { BoundKeyState.Down, BoundKeyState.Up })
                    await pair.Client.DoGuiEvent(show, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                        key, point, false, Vector2.Zero, Vector2.Zero));
            }

            await ToggleVisibility();
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(show.Pressed, Is.True);
                Assert.That(remember.Pressed, Is.False);
                Assert.That(fields.Skip(passwordIndex).All(field => field.Text == password), Is.True);
                if (action == "reset")
                    Assert.That(fields[1].Text, Is.EqualTo(new string('•', code.Length)));
                var input = fields[passwordIndex];
                input.CursorPosition = input.Text.Length;
                input.SelectionStart = input.Text.Length - 2;
                input.InsertAtCursor(password[^2..]);
                Assert.That(input.Text == password, Is.True);
            });
            await ToggleVisibility();
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(fields.Skip(passwordIndex).All(field => field.Text == masked), Is.True);
                Assert.That(fields[passwordIndex].CursorPosition, Is.EqualTo(masked.Length));
            });
            await ToggleVisibility();
            await pair.Client.WaitAssertion(() =>
            {
                remember.Pressed = true;
                fields[^1].ForceSubmitText();
                Assert.That(fields.Skip(1).All(field => field.Text == ""), Is.True);
                Assert.That(show.Pressed, Is.False);
                Assert.That(window.IsOpen, Is.False);
                Assert.That(window.Submit, Is.Null);
            });

            // Use an in-memory stream for the transfer framing. The test does
            // not configure a network endpoint or change the secure-mode gate.
            Assert.That(body, Is.Not.Null);
            using var stream = new MemoryStream();
            await CameraMediaProtocol.WriteBlock(stream, 1, 7, body!, default);
            stream.Position = 0;
            var block = await DigitalCameraSystem.ReadCredentialBlock(stream);
            var values = Encoding.UTF8.GetString(block!.Value.Data.Span).Split('\0');
            Assert.That(values.Length, Is.EqualTo(4));
            Assert.That(values[0], Is.EqualTo("1"));
            Assert.That(values[1], Is.EqualTo("Tester"));
            Assert.That(values[2] == password, Is.True);
            Assert.That(values[3] == (action == "reset" ? code : ""), Is.True);
            var identity = await store.Authenticate(12, action, values[1], values[2], values[3], player);
            if (accountId == 0)
                accountId = identity.Id;
            Assert.That(identity.Id, Is.EqualTo(accountId));
        }
        await pair.CleanReturnAsync();
    }
}
