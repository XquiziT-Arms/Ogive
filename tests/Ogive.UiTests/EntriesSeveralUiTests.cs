using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;
using Xunit;

namespace Ogive.Tests;

/// <summary>Several entries selected with the mouse and the keys on a headless window.</summary>
public sealed class EntriesSeveralUiTests
{
    static readonly RawInputModifiers Command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    static string Fresh(string name) => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ogive-r88-ui", Guid.NewGuid().ToString("N"), name)).FullName;

    [Fact]
    public void Clicks_and_arrows_with_the_keys_held_select_several_and_show_their_panel()
    {
        HeadlessUi.Run(() =>
        {
            var user = new UserDb(Fresh("userdb"));
            foreach (string n in new[] { "One", "Three", "Two", "Zero" }) user.Add("caliber", DbEntry.Blank("caliber").With("cipname", n).With("standard", "CIP"));
            var vm = new EntriesViewModel();
            vm.Open(user, UnitSet.Metric, "caliber", ReloadingDb.Open(Path.Combine(Fresh("nolib"), "no-database.db")));
            var view = new EntriesView { DataContext = vm };
            var window = new Window { Content = view, Width = 1000, Height = 800 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var list = view.FindControl<ItemsControl>("RowList")!;
            var panel = view.FindControl<Control>("SeveralPanel")!;
            Button Row(int i) => list.ContainerFromIndex(i)!.FindDescendantOfType<Button>(true)!;
            void Click(int i, RawInputModifiers held)
            {
                var b = Row(i);
                var at = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), window)!.Value;
                window.MouseDown(at, MouseButton.Left, held);
                window.MouseUp(at, MouseButton.Left, held);
                Dispatcher.UIThread.RunJobs();
            }
            string Marked() => string.Join(" ", vm.Rows.Where(r => r.IsSelected).Select(r => r.Title));

            Assert.Equal("One", Marked());
            Assert.False(panel.IsVisible);
            Click(2, Command);
            Assert.Equal("One Two", Marked());
            Assert.True(panel.IsVisible);
            Click(1, RawInputModifiers.None);
            Assert.Equal("Three", Marked());
            Assert.False(panel.IsVisible);
            Click(3, RawInputModifiers.Shift);
            Assert.Equal("Three Two Zero", Marked());

            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Three Two", Marked());
            Assert.True(Row(2).IsFocused);
            window.KeyPressQwerty(PhysicalKey.A, Command);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(4, vm.Rows.Count(r => r.IsSelected));
            Assert.Equal(Loc.F("Entries.Several.Selected", "4"), vm.SeveralText);
            window.Close();
        });
    }
}
