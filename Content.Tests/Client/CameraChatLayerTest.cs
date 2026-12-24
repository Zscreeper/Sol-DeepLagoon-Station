using System.Numerics;
using Content.Client._DeepLagoon.DigitalCamera;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting;

namespace Content.Tests.Client;

[TestFixture]
public sealed class CameraChatLayerTest : RobustUnitTest
{
    public override UnitTestProject Project => UnitTestProject.Client;

    [OneTimeSetUp]
    public void InitializeUi() => IoCManager.Resolve<IUserInterfaceManager>().InitializeTesting();

    [TestCase(-883, -549, 199, 86)]
    [TestCase(1400, 40, 199, 86)]
    [TestCase(100, 800, 199, 86)]
    [TestCase(55, 40, 55, 40)]
    [TestCase(-20, 50, -20, 50)]
    public void CameraReopensWithReachableTitleBar(int x, int y, int expectedX, int expectedY)
    {
        using var root = new LayoutContainer();
        using var window = new Control { SetSize = new Vector2(882, 548) };
        root.AddChild(window);
        var size = new Vector2(1280, 720);
        root.Measure(size);
        root.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
        LayoutContainer.SetPosition(window, new Vector2(x, y));
        DigitalCameraBoundUserInterface.RestoreCameraWindow(window);
        Assert.That(window.Position, Is.EqualTo(new Vector2(expectedX, expectedY)));
    }

    [Test]
    public void TripodSaveProgressDoesNotBlockInputAndHidesOnCompletion()
    {
        var ui = IoCManager.Resolve<IUserInterfaceManager>();
        using var input = new Control { MouseFilter = Control.MouseFilterMode.Stop };
        LayoutContainer.SetAnchorPreset(input, LayoutContainer.LayoutPreset.Wide);
        ui.StateRoot.AddChild(input);
        using var progress = new TripodSaveProgress();
        progress.ShowProgress(47);
        var root = ui.RootControl;
        var size = new Vector2(800, 600);
        root.InvalidateMeasure();
        root.Measure(size);
        root.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
        var bar = (ProgressBar) progress.GetChild(0).GetChild(1);
        var point = new ScreenCoordinates((bar.GlobalPosition + bar.Size / 2) * root.UIScale, root.Window.Id);
        Assert.That(progress.Visible, Is.True);
        Assert.That(bar.Value, Is.EqualTo(47));
        Assert.That(bar.Width, Is.Positive);
        Assert.That(bar.Height, Is.Positive);
        Assert.That(ui.MouseGetControl(point), Is.SameAs(input));
        progress.ShowProgress(99);
        Assert.That(progress.Visible, Is.True);
        progress.ShowProgress(100);
        Assert.That(progress.Visible, Is.False);
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void ChatReceivesMouseAndRetainsKeyboardFocusOverFinder(bool floating, bool chatFirst)
    {
        var ui = IoCManager.Resolve<IUserInterfaceManager>();
        var root = ui.RootControl;
        var host = floating ? ui.WindowRoot : ui.StateRoot;
        var input = new Control
        {
            SetSize = new Vector2(150, 60),
            CanKeyboardFocus = true,
            MouseFilter = Control.MouseFilterMode.Stop
        };
        var finder = new Control { MouseFilter = Control.MouseFilterMode.Stop };
        LayoutContainer.SetAnchorPreset(finder, LayoutContainer.LayoutPreset.Wide);
        var screenSize = new Vector2(800, 600);
        var overInput = new ScreenCoordinates(new Vector2(20, 20) * root.UIScale, root.Window.Id);
        var outsideInput = new ScreenCoordinates(new Vector2(300, 300) * root.UIScale, root.Window.Id);

        try
        {
            if (!chatFirst)
                CameraCaptureSystem.PlaceFinder(finder, ui.PopupRoot, null);

            host.AddChild(input);
            input.GrabKeyboardFocus();
            if (floating)
                CameraCaptureSystem.PlaceFinder(finder, host, input);
            else
                CameraCaptureSystem.PlaceFinder(finder, root, ui.StateRoot);

            // This headless test has no UI frame loop to drain the layout
            // queue. Recompute the root even when the screen size is unchanged.
            root.InvalidateMeasure();
            root.Measure(screenSize);
            root.Arrange(UIBox2.FromDimensions(Vector2.Zero, screenSize));

            Assert.Multiple(() =>
            {
                Assert.That(ui.MouseGetControl(overInput), Is.SameAs(input));
                Assert.That(ui.MouseGetControl(outsideInput), Is.SameAs(finder));
                Assert.That(ui.KeyboardFocused, Is.SameAs(input));
            });

            input.Orphan();
            CameraCaptureSystem.PlaceFinder(finder, ui.PopupRoot, null);
            root.InvalidateMeasure();
            root.Measure(screenSize);
            root.Arrange(UIBox2.FromDimensions(Vector2.Zero, screenSize));

            Assert.Multiple(() =>
            {
                Assert.That(ui.MouseGetControl(overInput), Is.SameAs(finder));
                Assert.That(ui.KeyboardFocused, Is.Null);
            });
        }
        finally
        {
            input.Orphan();
            finder.Orphan();
        }
    }
}
