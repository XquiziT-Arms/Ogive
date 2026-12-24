using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>The fixes of the outside review that need the real window.</summary>
public sealed class Review1322UiTests
{
    /// <summary>Item 5: Enter in a string's charge box commits the charge at once (the table and Chrono − Sim follow),
    /// as the Canvas's Charge box does; before, only leaving the box did.</summary>
    [Fact]
    public void Enter_in_a_strings_charge_box_commits_the_charge()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = FocusTests.Start();
            using var _shell = shell;
            shell.Page = Ogive.Features.Shell.Page.Measured;
            shell.Measure.AddChargeCommand.Execute(null);
            FocusTests.Settle();
            var box = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "ChargeMassBox" && b.IsEffectivelyVisible);
            box.Focus(NavigationMethod.Tab);
            FocusTests.Settle();
            box.Text = "41.5";
            FocusTests.Settle();
            Assert.NotEqual("41.5", shell.Measure.ChargeMass);   // typing alone waits, as before
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            FocusTests.Settle();
            Assert.Equal("41.5", shell.Measure.ChargeMass);
            Assert.Contains("41.5", shell.Measure.Charges[shell.Measure.Selected].Charge);
            Assert.Same(box, window.FocusManager!.GetFocusedElement());   // the box keeps the keyboard
            window.Close();
        });
    }
}
