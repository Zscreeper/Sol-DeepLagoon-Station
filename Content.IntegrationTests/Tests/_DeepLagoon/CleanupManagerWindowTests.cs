using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client._DeepLagoon.Diagnostics;
using Content.Shared._DeepLagoon.Performance;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class CleanupManagerWindowTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Field<T>(CleanupManagerEui view, string key) =>
        (T)typeof(CleanupManagerEui).GetField(key, Private)!.GetValue(view)!;

    private static IEnumerable<Control> Children(Control parent)
    {
        foreach (var child in parent.Children)
        {
            yield return child;
            foreach (var nested in Children(child)) yield return nested;
        }
    }

    [Test]
    public async Task ResizesKeepsWarningsVisibleAndInvalidatesConfirmationOnSelectionOrRoleChange()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var view = new CleanupManagerEui();
            var window = Field<DefaultWindow>(view, "_window");
            var list = new CleanupSummary("own", "Парковка", "Админ", "Список готов", "Подходит 87 из 500",
                "", "", 0, 0, 0, true);
            var done = new CleanupSummary("other", "Космос", "Коллега", "Завершено", "Обработано 20/20",
                "Удалено 20", "TPS 28 → 30", 1200, 1250, 1270, true);
            var state = new CleanupManagerState
            {
                Round = 10, Now = 1300, TickBudgetMs = 33.33, CanManage = true, CanApply = true,
                Categories = [new("space-cargo", "Космос", false), new("park-ships", "Парковка", true)],
                Mode = "park-ships", Selected = list, RequiresConfirmation = true,
                EvacuateEnabled = true, OrphansEnabled = true, Orphans = 2, Passengers = 7,
                Count = 87, Contents = 231, Containers = 16, ValidSeconds = 175,
                Risks = ["Грид 567 · 7 пассажиров → Центральный аванпост"],
                Pages = 3, Rows = [new string('x', 240)], Queues = [new string('y', 240)],
                History = [list, done], HistoryPages = 1, Routes = ["civilian"],
                Samples = [new(1299, 1, 30, 0, 0, 0, 0, 20, 15, 5, 3, 10, 1)],
            };
            view.Opened();
            var userChanges = 0;
            Field<OptionButton>(view, "_category").OnItemSelected += _ => userChanges++;
            Field<CheckBox>(view, "_evacuate").OnToggled += _ => userChanges++;
            Field<CheckBox>(view, "_orphans").OnToggled += _ => userChanges++;
            view.HandleState(new CleanupManagerState { Round = 10, Categories = state.Categories, CanManage = true });
            Assert.That(Field<Button>(view, "_preview").Disabled, Is.False);
            Assert.That(Field<RichTextLabel>(view, "_rows").Text, Does.Contain("не запускался"));
            view.HandleState(state);
            Assert.That(userChanges, Is.Zero, "Initial state and server-side selections must not start another scan.");
            var apply = Field<Button>(view, "_apply");
            var warning = Field<RichTextLabel>(view, "_warning");
            var monitor = Field<BoxContainer>(view, "_monitor");
            var toggle = Field<Button>(view, "_showRows");
            Assert.That(Field<int>(view, "_seconds"), Is.EqualTo(600));
            Assert.That(apply.Disabled, Is.False);
            Assert.That(toggle.Pressed, Is.False);
            foreach (var width in new[] { 1170, 680 })
            {
                toggle.Pressed = width == 680;
                view.HandleState(state);
                var size = new Vector2(width, 600);
                window.SetSize = size;
                window.Measure(size);
                window.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                Assert.That(monitor.Orientation, Is.EqualTo(width == 680
                    ? BoxContainer.LayoutOrientation.Vertical : BoxContainer.LayoutOrientation.Horizontal));
                Assert.That(Field<BoxContainer>(view, "_drawer").Visible, Is.EqualTo(toggle.Pressed));
                Assert.That(warning.Visible, Is.True);
                Assert.That(warning.Text, Does.Contain("231"));
                Assert.That(apply.Text, Does.Contain("87"));
                Assert.That(apply.Width, Is.GreaterThan(0));
                Assert.That(apply.GlobalPosition.X + apply.Width, Is.LessThanOrEqualTo(window.GlobalPosition.X + width + 1));
                Assert.That(apply.GlobalPosition.Y + apply.Height, Is.LessThanOrEqualTo(window.GlobalPosition.Y + size.Y + 1));
            }
            Assert.That(Field<List<PerformanceMonitorSample>>(view, "_samples"), Has.Count.EqualTo(1));
            void Confirm()
            {
                typeof(CleanupManagerEui).GetMethod("ApplyOrConfirm", Private)!.Invoke(view, null);
                var dialog = Field<DefaultWindow>(view, "_confirmation");
                Assert.That(dialog.IsOpen, Is.True);
                Assert.That(Children(dialog).OfType<RichTextLabel>().Any(label =>
                    label.Text?.Contains("Центральный аванпост") == true), Is.True);
                Assert.That(Children(dialog).OfType<CheckBox>().Count(), Is.EqualTo(2));
                Assert.That(Children(dialog).OfType<Button>().Single(b => b.Text == "Подтвердить").Disabled, Is.True);
            }
            Confirm();
            view.HandleState(new CleanupManagerState
            {
                Round = 10, Selected = done, Mode = "space-cargo", CanManage = true,
                Categories = state.Categories, Now = 1301,
            });
            Assert.That(Field<DefaultWindow>(view, "_confirmation"), Is.Null);
            Assert.That(Field<Button>(view, "_resume").Visible, Is.True);
            Assert.That(Field<Label>(view, "_submitMark").Visible, Is.True);
            view.HandleState(new CleanupManagerState
            {
                Round = 10, Selected = done with { Submitted = done.Finished }, Mode = "space-cargo",
                Categories = state.Categories, Now = 1301, Reasons = "Защищено 10",
            });
            Assert.That(Field<Label>(view, "_submitMark").Visible, Is.False);
            Assert.That(Field<RichTextLabel>(view, "_rows").Text, Does.Contain("защищены"));
            view.HandleState(new CleanupManagerState
            {
                Round = 10, Selected = done, Mode = "space-cargo", Categories = state.Categories,
                Now = 1301, Search = "запрос", Reasons = "Защищено 10",
            });
            Assert.That(Field<RichTextLabel>(view, "_rows").Text, Does.Contain("нет совпадений"));
            view.HandleState(state);
            Confirm();
            view.HandleState(new CleanupManagerState
            {
                Round = 10, Selected = list, Mode = "park-ships", CanManage = false, CanApply = true,
                Categories = state.Categories, Now = 1302, Count = 87, CanStop = true, Active = list,
            });
            Assert.That(Field<DefaultWindow>(view, "_confirmation"), Is.Null);
            foreach (var key in new[] { "_preview", "_apply", "_stop", "_keep", "_destination" })
                Assert.That(Field<Button>(view, key).Disabled, Is.True, key);
            Assert.That(Field<Button>(view, "_showRows").Disabled, Is.False);
            view.HandleState(new CleanupManagerState
            {
                Round = 10, Categories = [new("station-floor", "Пол станций", false)], Mode = "station-floor",
                Selected = list, ValidSeconds = 120, Services = "Уборщик · собрано 3\nГидропоника · на полу 198",
            });
            Assert.That(warning.Text, Does.Contain("минуя бюро находок"));
            var services = Field<RichTextLabel>(view, "_services");
            Assert.That(services.Visible, Is.False);
            var expand = Children(window).OfType<Button>().Single(b => b.Text?.Contains("Уборщик и гидропоника") == true);
            expand.Pressed = true;
            typeof(CleanupManagerEui).GetMethod("DisplayServices", Private)!.Invoke(view, [expand]);
            Assert.That(services.Visible, Is.True);
            Assert.That(services.Text, Does.Contain("на полу 198"));
            view.HandleState(new CleanupManagerState { Round = 11, Now = 1450 });
            Assert.That(Field<List<PerformanceMonitorSample>>(view, "_samples"), Is.Empty);
            view.Closed();
        });
        await pair.CleanReturnAsync();
    }
}
