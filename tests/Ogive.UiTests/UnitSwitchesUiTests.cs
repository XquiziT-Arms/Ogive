using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Each unit its own switch: the ruler button beside the top bar's Imperial | Metric opens the Units panel,
/// one named radio group per row; a row changes only its own units, and the top bar lights only when every row but
/// the case capacity agrees.</summary>
public sealed class UnitSwitchesUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    static string Name(Control c) => ControlAutomationPeer.CreatePeerForElement(c).GetName();

    static bool Selected(SegButton b) => ((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(b)).IsSelected;

    [Fact]
    public void The_ruler_opens_a_named_row_per_unit_and_a_row_switches_only_itself()
    {
        HeadlessUi.Run(() =>
        {
            var shell = TestHome.Shell();
            using var _ = shell;
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            shell.UseImperialCommand.Execute(null);
            Settle();

            var ruler = window.FindControl<Button>("UnitsButton")!;
            Assert.True(ruler.IsEffectivelyVisible);
            Assert.Equal(Loc.T("Units.Button"), Name(ruler));
            Assert.True(ruler.IsTabStop);
            Assert.NotNull(ruler.Flyout);

            // opened from the keyboard: focus the ruler, Enter
            ruler.Focus(NavigationMethod.Tab);
            Settle();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Settle();
            var flyout = Assert.IsType<Flyout>(ruler.Flyout);
            Assert.True(flyout.IsOpen);
            var panel = Assert.IsAssignableFrom<Control>(flyout.Content);
            Assert.NotNull(TopLevel.GetTopLevel(panel));
            var groups = panel.GetVisualDescendants().OfType<SegGroup>().ToList();
            Assert.Equal(UnitRows.All.Count, groups.Count);
            Assert.Equal(UnitRows.All.Select(r => Loc.T(r.NameKey)), groups.Select(Name));
            foreach (var g in groups)
            {
                Assert.Equal(AutomationControlType.Group, ControlAutomationPeer.CreatePeerForElement(g).GetAutomationControlType());
                var segs = g.Segments();
                Assert.Equal(2, segs.Count);
                Assert.Single(segs, s => s.IsTabStop);               // one Tab stop per row, the one that is on
                Assert.All(segs, s => Assert.StartsWith(Name(g) + ": ", Name(s)));
            }

            // every row imperial, but the capacity's grains of water lit too
            foreach (var g in groups) Assert.True(Selected(g.Segments()[0]));

            // a screen reader's Select on Pressure's bar: only pressure moves, the top bar goes unlit
            var pressure = groups[UnitRows.All.ToList().FindIndex(r => r.Id == UnitRows.Pressure)];
            ((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(pressure.Segments()[1])).Select();
            Settle();
            Assert.Equal(UnitCatalog.Bar, shell.Units[Quantity.Pressure]);
            Assert.Equal(UnitCatalog.Inch, shell.Units[Quantity.Length]);
            Assert.Equal(UnitCatalog.FootPerSecond, shell.Units[Quantity.Velocity]);
            Assert.False(shell.AllImperial);
            Assert.False(shell.AllMetric);
            Assert.True(Selected(pressure.Segments()[1]));
            var imperialTop = window.GetVisualDescendants().OfType<SegButton>().Single(b => b.IsEffectivelyVisible && Name(b) == Loc.T("Shell.Imperial"));
            var metricTop = window.GetVisualDescendants().OfType<SegButton>().Single(b => b.IsEffectivelyVisible && Name(b) == Loc.T("Shell.Metric"));
            Assert.False(Selected(imperialTop));
            Assert.False(Selected(metricTop));

            // the arrows move within a row: velocity's segment, Right, chooses m/s
            var velocity = groups[UnitRows.All.ToList().FindIndex(r => r.Id == UnitRows.Velocity)];
            velocity.Segments()[0].Focus(NavigationMethod.Tab);
            Settle();
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Settle();
            Assert.Equal(UnitCatalog.MetrePerSecond, shell.Units[Quantity.Velocity]);
            Assert.Equal(UnitCatalog.Inch, shell.Units[Quantity.Length]);

            // the top bar's Metric sets every row; the capacity stays grains of water
            ((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(metricTop)).Select();
            Settle();
            Assert.True(shell.AllMetric);
            Assert.True(Selected(metricTop));
            Assert.Same(UnitSet.Metric, shell.Units);
            var capacity = groups[UnitRows.All.ToList().FindIndex(r => r.Id == UnitRows.Capacity)];
            Assert.True(Selected(capacity.Segments()[0]));
            Assert.True(Selected(pressure.Segments()[1]));

            shell.UseImperialCommand.Execute(null);
            window.Close();
        });
    }

    /// <summary>The least windows in the longest languages have no room for the ruler beside the search box: it goes,
    /// after the places went to icons, and comes back with the room; the search box's "Choose each unit" opens the
    /// panel either way, under the units switch when the ruler is gone.</summary>
    [Fact]
    public void A_bar_without_room_drops_the_ruler_and_the_search_box_still_opens_the_panel()
    {
        HeadlessUi.Run(() =>
        {
            var shell = TestHome.Shell();
            using var _ = shell;
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            Assert.True(window.RulerShown);
            var flyout = Assert.IsType<Flyout>(window.FindControl<Button>("UnitsButton")!.Flyout);

            // a width where even the bare search box is short of room with the ruler there
            double width = 1440;
            for (; width > 300 && window.RulerShown; width -= 20) { window.Width = width; Settle(6); }
            Assert.False(window.RulerShown);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "UnitsButton" && c.IsEffectivelyVisible);
            Assert.DoesNotContain(Ogive.SelfTest.FitAudit.Check(window, "narrow"), l => l.Contains("search box runs"));

            Assert.True(shell.Commands.Has("unitsEach"));
            shell.OpenUnitsPanel();
            Settle();
            Assert.True(flyout.IsOpen);
            Assert.Equal(UnitRows.All.Count, Assert.IsAssignableFrom<Control>(flyout.Content).GetVisualDescendants().OfType<SegGroup>().Count());
            flyout.Hide();
            Settle();

            window.Width = 1440;
            Settle(6);
            Settle(6);
            Assert.True(window.RulerShown);
            shell.OpenUnitsPanel();
            Settle();
            Assert.True(flyout.IsOpen);
            flyout.Hide();
            window.Close();
        });
    }

    static void Settle(int rounds) { for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs(); }
}
