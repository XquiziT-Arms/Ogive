using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>A side-file write that keeps failing (here the data folder is gone and a file sits in
/// its place, as a lost USB or network folder or a full disk would do) must not trap the sheet or the quit. The write is
/// refused and said; Close then closes, the edit dropped, and the quit goes on. Before the fix every quit returned false
/// and the sheet stayed open for as long as the write kept failing.</summary>
public sealed class Review120QuitWriteFailTests
{
    /// <summary>The store's folder becomes a file, so no side file can be written in it on any system.</summary>
    static void LoseFolder(string folder)
    {
        Directory.Delete(folder, recursive: true);
        File.WriteAllText(folder, "not a folder");
    }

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
    public async Task Brass_whose_write_keeps_failing_lets_the_app_quit()
    {
        var shell = TestHome.Shell();
        string folder = TestHome.NewFolder("quitw-brass");
        var store = new SideStore(folder);
        shell.Brass.Store = () => store;
        var said = new List<string>();
        shell.OpenBrass();
        shell.Brass.SayProblem = (m, _) => said.Add(m);   // after opening, which wires it to the shell
        shell.Brass.NewLot();
        LoseFolder(folder);
        shell.Brass.Name = "Lot W";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Brass.IsOpen);
        Assert.Contains(Loc.T("Brass.NotWritten"), said);
    }

    [Fact]
    public async Task Range_day_whose_write_keeps_failing_lets_the_app_quit()
    {
        var shell = TestHome.Shell();
        string folder = TestHome.NewFolder("quitw-cond");
        var store = new SideStore(folder);
        shell.Conditions.Store = () => store;
        var said = new List<string>();
        shell.OpenConditions();
        shell.Conditions.SayProblem = (m, _) => said.Add(m);   // after opening, which wires it to the shell
        shell.Conditions.NewDay();
        LoseFolder(folder);
        shell.Conditions.Place = "Range W";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Conditions.IsOpen);
        Assert.Contains(Loc.T("RangeDay.NotWritten"), said);
    }

    [Fact]
    public async Task Stock_whose_write_keeps_failing_lets_the_app_quit()
    {
        var shell = TestHome.Shell();
        string folder = TestHome.NewFolder("quitw-stock");
        var store = new SideStore(folder);
        shell.Stock.Store = () => store;
        var said = new List<string>();
        shell.OpenStock();
        shell.Stock.SayProblem = (m, _) => said.Add(m);   // after opening, which wires it to the shell
        shell.Stock.NewPrimer();
        LoseFolder(folder);
        shell.Stock.OnHandText = "120";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Stock.IsOpen);
        Assert.Contains(Loc.T("Stock.NotWritten"), said);
    }

    [Fact]
    public async Task Test_plan_whose_write_keeps_failing_lets_the_app_quit()
    {
        var shell = TestHome.Shell();
        string folder = TestHome.NewFolder("quitw-plan");
        var store = new SideStore(folder);
        shell.Plan.Store = () => store;
        var said = new List<string>();
        Assert.True(shell.OpenPath(SaveLoad(TestHome.NewFolder("quitw-plan-load")), quiet: true));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Plan.NewPlanAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Plan.NewPlanAction")).Run();
        Assert.True(shell.Plan.IsOpen && shell.Plan.HasSelected);
        shell.Plan.SayProblem = (m, _) => said.Add(m);
        LoseFolder(folder);
        shell.Plan.Name = "Plan W";
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.Plan.IsOpen);
        Assert.Contains(Loc.T("Plan.NotWritten"), said);
    }

    [Fact]
    public void A_box_that_does_not_read_still_keeps_the_sheet_open_when_the_folder_is_lost()
    {
        var shell = TestHome.Shell();
        string folder = TestHome.NewFolder("quitw-stock-bad");
        var store = new SideStore(folder);
        shell.Stock.Store = () => store;
        shell.OpenStock();
        shell.Stock.NewPrimer();
        LoseFolder(folder);
        shell.Stock.OnHandText = "12o";   // does not read: nothing is written, so no write fails, and the sheet stays
        shell.Stock.Close();
        Assert.True(shell.Stock.IsOpen);
        Assert.Equal("12o", shell.Stock.OnHandText);
    }
}
