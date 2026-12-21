using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>Several loads open side by side as tabs.</summary>
public class TabTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    [Fact]
    public void Each_file_opens_in_its_own_tab_and_the_last_is_shown()
    {
        using var shell = TestHome.Shell();
        Assert.Equal(3, shell.OpenPaths(GmpLoads.Examples.Select(GmpLoads.Path_)));
        Assert.Equal(3, shell.Tabs.Count);
        Assert.Same(shell.Tabs[2], shell.ActiveTab);
        Assert.True(shell.Tabs[2].IsActive);
        Assert.False(shell.Tabs[0].IsActive);
        Assert.Equal(Page.Canvas, shell.Page);
        Assert.True(shell.HasTabs && shell.HasLoad);
    }

    [Fact]
    public void Opening_a_file_that_is_open_shows_its_tab()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(Load(0));
        shell.OpenPath(Load(1));
        Assert.True(shell.OpenPath(Load(0)));
        Assert.Equal(2, shell.Tabs.Count);
        Assert.Same(shell.Tabs[0], shell.ActiveTab);
    }

    [Fact]
    public void A_file_that_is_not_a_load_opens_nothing_and_keeps_the_rest()
    {
        using var shell = TestHome.Shell();
        var bad = Path.Combine(TestHome.NewFolder("bad"), "notes.grtload");
        File.WriteAllText(bad, "not a load");
        Assert.Equal(1, shell.OpenPaths([Load(0), bad]));
        Assert.Single(shell.Tabs);
        Assert.True(shell.ConfirmOpen);   // 0.12: the notice, not a message that fades
        Assert.Equal(Loc.F("Shell.CouldntOpen0ItDoesnt", "notes.grtload"), shell.ConfirmTitle);
    }

    [Fact]
    public void Switching_tabs_keeps_each_loads_numbers_edits_page_and_pins()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(Load(0));
        shell.OpenPath(Load(1));
        var (a, b) = (shell.Tabs[0], shell.Tabs[1]);
        double vB = shell.Session!.Latest!.Result.MuzzleVelocity;

        shell.Activate(a);
        double vA = a.Session.Latest!.Result.MuzzleVelocity;
        Assert.NotEqual(vA, vB);
        shell.PinVariant();
        shell.Page = Page.Ladder;
        double charge = a.Session.GetBase(Fields.Charge);
        a.Session.SetBase(Fields.Charge, charge * 0.98);
        a.Session.RunNow();

        shell.Activate(b);
        Assert.Equal(Page.Canvas, shell.Page);
        Assert.Empty(shell.Canvas.Pins);
        Assert.False(b.Changed);
        Assert.Equal(vB, shell.Session!.Latest!.Result.MuzzleVelocity);

        shell.Activate(a);
        Assert.Equal(Page.Ladder, shell.Page);
        Assert.Single(shell.Canvas.Pins);
        Assert.True(a.Session.Changed);
        Assert.Equal(charge * 0.98, a.Session.GetBase(Fields.Charge), 12);
    }

    [Fact]
    public async Task Closing_tabs_shows_the_neighbour_and_the_last_one_returns_to_the_library()
    {
        using var shell = TestHome.Shell();
        shell.OpenPaths(GmpLoads.Examples.Select(GmpLoads.Path_));
        var (a, b, c) = (shell.Tabs[0], shell.Tabs[1], shell.Tabs[2]);
        shell.Activate(b);
        Assert.True(await shell.CloseTabAsync());
        Assert.Equal([a, c], shell.Tabs);
        Assert.Same(c, shell.ActiveTab);
        Assert.True(await shell.CloseTabAsync(a));          // a tab that is not shown
        Assert.Same(c, shell.ActiveTab);
        Assert.True(await shell.CloseTabAsync());
        Assert.Empty(shell.Tabs);
        Assert.Null(shell.Session);
        Assert.False(shell.HasTabs || shell.HasLoad);
        Assert.Equal(Page.Library, shell.Page);
    }

    [Fact]
    public async Task Closing_a_changed_tab_asks_first()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(Load(0));
        shell.OpenPath(Load(1));
        var a = shell.Tabs[0];
        a.Session.SetBase(Fields.Charge, a.Session.GetBase(Fields.Charge) * 0.98);

        var closing = shell.CloseTabAsync(a);
        Assert.True(shell.ConfirmOpen);
        Assert.Same(a, shell.ActiveTab);                     // the load being asked about is the one shown
        shell.Answer("cancel");
        Assert.False(await closing);
        Assert.Equal(2, shell.Tabs.Count);

        closing = shell.CloseTabAsync(a);
        shell.Answer("secondary");                           // discard
        Assert.True(await closing);
        Assert.Single(shell.Tabs);
        Assert.False(shell.AnyChanged);
    }

    [Fact]
    public void Tabs_step_round_the_ends_and_can_be_moved()
    {
        using var shell = TestHome.Shell();
        shell.OpenPaths(GmpLoads.Examples.Select(GmpLoads.Path_));
        var (a, b, c) = (shell.Tabs[0], shell.Tabs[1], shell.Tabs[2]);
        shell.StepTab(1);
        Assert.Same(a, shell.ActiveTab);
        shell.StepTab(-1);
        Assert.Same(c, shell.ActiveTab);
        shell.MoveTab(c, 0);
        Assert.Equal([c, a, b], shell.Tabs);
        Assert.Same(c, shell.ActiveTab);
        shell.MoveTab(c, 99);
        Assert.Equal([a, b, c], shell.Tabs);
    }

    [Fact]
    public void The_palette_offers_the_other_open_loads()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(Load(0));
        shell.OpenPath(Load(1));
        shell.ShowPalette();
        var item = shell.Palette.Items.First(i => i.Title == "Switch to " + shell.Tabs[0].Title);
        shell.Palette.Run(item);
        Assert.Same(shell.Tabs[0], shell.ActiveTab);
    }

    [Fact]
    public async Task A_sheet_that_holds_the_load_is_modal()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(Load(0));
        shell.OpenPath(Load(1));
        var active = shell.ActiveTab!;
        var doc = active.Session.Doc;
        Measurements.NewSheet(doc, "undo me");
        string before = doc.Snapshot().ToString();
        shell.OpenAssist(Fields.BulkDensity);
        Assert.True(shell.SheetHoldsLoad);

        // nothing behind the sheet: no tab switch or close, no new or open, no undo, no palette
        shell.StepTab(1);
        shell.Activate(shell.Tabs[0]);
        Assert.False(await shell.CloseTabAsync());
        await shell.NewLoadAsync();
        Assert.Equal(0, shell.OpenPaths([Load(2)]));
        shell.Undo();
        shell.ShowPalette();
        Assert.Same(active, shell.ActiveTab);
        Assert.Equal(2, shell.Tabs.Count);
        Assert.Equal(before, doc.Snapshot().ToString());
        Assert.False(shell.Palette.IsOpen);

        // quitting closes the sheet first, then the changed load is asked about as before
        Assert.True(shell.MustAskToQuit);
        shell.CloseSheets();
        Assert.False(shell.SheetHoldsLoad);
        shell.StepTab(1);
        Assert.NotSame(active, shell.ActiveTab);
    }
}
