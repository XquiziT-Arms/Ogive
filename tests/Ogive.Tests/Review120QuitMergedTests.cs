using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Both halves together: a side sheet with a box that does not read stays open when the app
/// is asked to quit (its own Close refuses), the quit stops with what was typed still in the box, and once the box reads
/// the quit goes on and the value is in the side file. Fails if either the sheet's Close or the shell's check is undone.</summary>
public sealed class Review120QuitMergedTests
{
    static string SaveLoad(string folder)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("projectile", "mname", "Maker");
        s.Doc.Set("projectile", "pname", "B 140");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        string path = Path.Combine(folder, "Quit.grtload");
        s.Save(path);
        return path;
    }

    [Fact]
    public async Task Brass_with_a_bad_date_stops_the_quit_and_keeps_the_text()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("quitm-brass"));
        shell.Brass.Store = () => store;
        shell.OpenBrass();
        shell.Brass.NewLot();
        shell.Brass.Name = "Lot Q";
        shell.Brass.BoughtText = "not a date";
        Assert.False(await shell.CanQuitAsync());
        Assert.True(shell.Brass.IsOpen);
        Assert.Equal("not a date", shell.Brass.BoughtText);
        shell.Brass.BoughtText = "";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Brass.IsOpen);
        Assert.Equal("Lot Q", BrassLots.Open(store).Data.Lots.Single().Name);
    }

    [Fact]
    public async Task Range_day_with_a_bad_date_stops_the_quit_and_keeps_the_text()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("quitm-cond"));
        shell.Conditions.Store = () => store;
        shell.OpenConditions();
        shell.Conditions.NewDay();
        shell.Conditions.Place = "Range Q";
        shell.Conditions.DateText = "not a date";
        Assert.False(await shell.CanQuitAsync());
        Assert.True(shell.Conditions.IsOpen);
        Assert.Equal("not a date", shell.Conditions.DateText);
        shell.Conditions.DateText = "";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Conditions.IsOpen);
        Assert.Equal("Range Q", RangeDays.Open(store).Data.Days.Single().Place);
    }

    [Fact]
    public async Task Stock_with_a_bad_count_stops_the_quit_and_keeps_the_text()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("quitm-stock"));
        shell.Stock.Store = () => store;
        shell.OpenStock();
        shell.Stock.NewPrimer();
        shell.Stock.OnHandText = "12o";
        Assert.False(await shell.CanQuitAsync());
        Assert.True(shell.Stock.IsOpen);
        Assert.Equal("12o", shell.Stock.OnHandText);
        shell.Stock.OnHandText = "120";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Stock.IsOpen);
        Assert.Equal(120, Stock.Open(store).Data.Items.Single().OnHand);
    }

    [Fact]
    public async Task Test_plan_with_a_bad_shot_count_stops_the_quit_and_keeps_the_text()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("quitm-plan"));
        shell.Plan.Store = () => store;
        Assert.True(shell.OpenPath(SaveLoad(TestHome.NewFolder("quitm-plan-load")), quiet: true));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Plan.NewPlanAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Plan.NewPlanAction")).Run();
        Assert.True(shell.Plan.IsOpen && shell.Plan.HasSelected);
        shell.Plan.Name = "Plan Q";
        shell.Plan.ShotsText = "0";
        Assert.False(await shell.CanQuitAsync());
        Assert.True(shell.Plan.IsOpen);
        Assert.Equal("0", shell.Plan.ShotsText);
        shell.Plan.ShotsText = "4";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Plan.IsOpen);
        Assert.Equal("Plan Q", RangePlans.Open(store).Data.Plans.Single().Name);
    }
}
