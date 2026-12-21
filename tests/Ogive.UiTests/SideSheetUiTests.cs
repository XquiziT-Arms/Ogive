using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The four side sheets (Brass, Test plans, Stock, Range days) in the real window. Each
/// opens over the open load with a data folder of its own, shows, takes typing in a box, and Escape closes it with what was
/// typed written to its side file.</summary>
public sealed class SideSheetUiTests
{
    /// <summary>Opens the sheet, starts a record, and gives its view, the name of the box to type in, and how to read the
    /// typed value back from the file on disk.</summary>
    static (Func<bool> IsOpen, Type View, string Box, Func<SideStore, string?> Written) Open(string which, ShellViewModel shell, SideStore store)
    {
        switch (which)
        {
            case "brass":
                shell.Brass.Store = () => store;
                shell.OpenBrass();
                shell.Brass.NewLot();
                return (() => shell.Brass.IsOpen, typeof(Ogive.Features.Brass.BrassView), Loc.T("Brass.Name"),
                    s => s.Read(BrassLots.Kind).Data.Lots.SingleOrDefault()?.Name);
            case "plan":
                shell.Plan.Store = () => store;
                shell.OpenPlan();
                shell.Plan.NewPlan();
                return (() => shell.Plan.IsOpen, typeof(Ogive.Features.Plan.PlanView), Loc.T("Plan.Name"),
                    s => s.Read(RangePlans.Kind).Data.Plans.SingleOrDefault()?.Name);
            case "stock":
                shell.Stock.Store = () => store;
                shell.OpenStock();
                shell.Stock.NewPowder();
                return (() => shell.Stock.IsOpen, typeof(Ogive.Features.Stock.StockView), Loc.T("Stock.Name"),
                    s => s.Read(Ogive.Core.Store.Stock.Kind).Data.Items.SingleOrDefault()?.Name);
            case "rifles":
                shell.Rifles.Store = () => store;
                shell.OpenRifles();
                shell.Rifles.NewRifle();
                return (() => shell.Rifles.IsOpen, typeof(Ogive.Features.Rifles.RiflesView), Loc.T("Rifles.Name"),
                    s => s.Read(Ogive.Core.Store.Rifles.Kind).Data.Rifles.SingleOrDefault()?.Name);
            case "bullets":
                shell.Bullets.Store = () => store;
                shell.OpenBullets();
                shell.Bullets.NewLot();
                return (() => shell.Bullets.IsOpen, typeof(Ogive.Features.Bullets.BulletsView), Loc.T("Bullets.Name"),
                    s => s.Read(BulletLots.Kind).Data.Lots.SingleOrDefault()?.Name);
            case "cast":
                shell.Cast.Store = () => store;
                shell.OpenCast();
                shell.Cast.NewCast();
                return (() => shell.Cast.IsOpen, typeof(Ogive.Features.Cast.CastView), Loc.T("Cast.Mix"),
                    s => s.Read(CastLog.Kind).Data.Casts.SingleOrDefault()?.Mix);
            case "checklists":
                shell.Checklists.Store = () => store;
                shell.OpenChecklists();
                shell.Checklists.NewList();
                return (() => shell.Checklists.IsOpen, typeof(Ogive.Features.Checklists.ChecklistsView), Loc.T("Checklists.Name"),
                    s => s.Read(Ogive.Core.Store.Checklists.Kind).Data.Lists.SingleOrDefault()?.Name);
            default:
                shell.Conditions.Store = () => store;
                shell.OpenConditions();
                shell.Conditions.NewDay();
                return (() => shell.Conditions.IsOpen, typeof(Ogive.Features.Conditions.ConditionsView), Loc.T("RangeDay.Place"),
                    s => s.Read(RangeDays.Kind).Data.Days.SingleOrDefault()?.Place);
        }
    }

    [Theory]
    [InlineData("brass")]
    [InlineData("plan")]
    [InlineData("stock")]
    [InlineData("days")]
    [InlineData("rifles")]
    [InlineData("bullets")]
    [InlineData("cast")]
    [InlineData("checklists")]
    public void A_side_sheet_shows_takes_typing_and_Escape_closes_it_with_the_typing_written(string which)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("sheet-ui-" + which));
            var (isOpen, viewType, boxName, written) = Open(which, shell, store);
            Settle();
            Assert.True(isOpen(), which + " did not open");
            var view = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.GetType() == viewType && c.IsEffectivelyVisible);
            Assert.NotNull(view);
            var box = view.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == boxName);
            box.Focus(NavigationMethod.Tab);
            Settle();
            Assert.Same(box, window.FocusManager!.GetFocusedElement());
            box.SelectAll();
            window.KeyTextInput("Typed " + which);
            Settle();
            Assert.Equal("Typed " + which, box.Text);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Settle();
            Assert.False(isOpen(), which + ": Escape did not close the sheet");
            Assert.False(shell.AnyOverlay);
            Assert.Equal("Typed " + which, written(new SideStore(store.Folder)));   // what was typed is on disk
            window.Close();
        });
    }
}
