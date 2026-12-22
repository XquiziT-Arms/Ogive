using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>The unit beside a value is a button; a click switches that field alone.</summary>
public sealed class FieldUnitsUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    static string Name(Control c) => ControlAutomationPeer.CreatePeerForElement(c).GetName();

    static List<ScrubField> Rows(Window w) => w.GetVisualDescendants().OfType<ScrubField>().Where(s => s.IsEffectivelyVisible).ToList();
    static ScrubField Row(Window w, FieldDef d) => Rows(w).First(s => s.Field is FieldViewModel f && f.Def == d);
    static string Unit(ScrubField s) => s.Field!.UnitLabel;

    [Fact]
    public void Clicking_the_charge_unit_switches_only_the_charge()
    {
        HeadlessUi.Run(() =>
        {
            var shell = TestHome.Shell();
            using var _ = shell;
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            shell.UseMetricCommand.Execute(null);
            Settle();

            var charge = Row(window, Fields.Charge);
            var before = Rows(window).Where(s => s != charge).ToDictionary(s => s, Unit);
            double stored = shell.Session!.GetBase(Fields.Charge);
            Assert.Equal("g", Unit(charge));

            var button = charge.UnitButton;
            Assert.True(button.IsEffectivelyVisible);
            Assert.True(button.IsTabStop);
            Assert.NotNull(button.Cursor);   // Button.o's hand, not the scrub's sideways arrows
            Assert.NotSame(charge.Cursor, button.Cursor);
            Assert.Equal(Loc.F("Units.FieldTip", "gr"), ToolTip.GetTip(button));
            Assert.Equal(Loc.F("Units.FieldSpoken", charge.Field!.Label, "g"), Name(button));
            Assert.Equal(AutomationControlType.Button, ControlAutomationPeer.CreatePeerForElement(button).GetAutomationControlType());

            // a mouse click on the unit: the charge goes to grains, nothing else moves, no typing box opens
            var at = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            var hit = window.InputHitTest(at) as Visual;
            Assert.True(hit != null && (ReferenceEquals(hit, button) || button.IsVisualAncestorOf(hit)), "the click lands on the unit");
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Settle();

            charge = Row(window, Fields.Charge);
            Assert.Equal("gr", Unit(charge));
            Assert.False(charge.Box.IsVisible);
            foreach (var (row, unit) in before) Assert.Equal(unit, Unit(row));
            Assert.Equal("g", Unit(Row(window, Fields.BulletWeight)));
            Assert.Equal(stored, shell.Session.GetBase(Fields.Charge));
            Assert.Equal("grain", shell.Prefs.UnitFields["mc"]);
            Assert.True(shell.AllMetric);

            // from the keyboard: the unit is its own Tab stop; Enter switches it back
            charge.UnitButton.Focus(NavigationMethod.Tab);
            Settle();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Settle();
            Assert.Equal("g", Unit(Row(window, Fields.Charge)));
            Assert.Empty(shell.Prefs.UnitFields);
            Assert.Same(UnitSet.Metric, shell.Units);
        });
    }

    [Fact]
    public void A_value_without_a_unit_to_switch_shows_plain_text()
    {
        HeadlessUi.Run(() =>
        {
            var shell = TestHome.Shell();
            using var _ = shell;
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            shell.Canvas.ShowAll = true;
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            var rows = Rows(window);
            Assert.NotEmpty(rows);
            foreach (var s in rows)
            {
                var f = (FieldViewModel)s.Field!;
                bool plain = f.Def.Quantity is null || f.Def.Choices != null || f.UnitLabel == Loc.T("Fields.Default") || f.UnitLabel.Length == 0;
                Assert.Equal(!plain, s.UnitButton.IsVisible);
            }
            Assert.Contains(rows, s => s.UnitButton.IsVisible);
        });
    }
}
