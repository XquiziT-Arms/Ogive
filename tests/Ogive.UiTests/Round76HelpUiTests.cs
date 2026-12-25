using System.Reflection;
using System.Windows.Input;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Library;
using Ogive.Features.Shell;
using Ogive.Tests.Journeys;
using Xunit;

namespace Ogive.Tests;

/// <summary>Help in the window: F1 inside every sheet opens a help page that covers it, and the
/// Library's six new tiles (WN2). The 1.0 sheets too, and the Second opinion and Cases tiles.</summary>
public sealed class Round76HelpUiTests
{
    /// <summary>Each sheet of the shell (the property that has <c>IsOpen</c>) and how <see cref="FocusTests.OpenSheet"/>
    /// opens it. A sheet added later is in neither list, and the first test fails until it is mapped here and in
    /// <see cref="ShellViewModel.OpenSheetHelpPage"/>.</summary>
    static readonly Dictionary<string, string> Opens = new()
    {
        ["Access"] = "access", ["Barrel"] = "barrel", ["Batch"] = "batch", ["Brass"] = "brass", ["Bullets"] = "bullets",
        ["Cases"] = "cases", ["Cast"] = "cast", ["Checklists"] = "checklists", ["Conditions"] = "days", ["DbChange"] = "db-change",
        ["Downrange"] = "downrange", ["EditHistory"] = "edithistory", ["Equipment"] = "equipment", ["Explorer"] = "explorer",
        ["Find"] = "find", ["FlatSpots"] = "flat-spots", ["GroupStats"] = "group-stats", ["Handguns"] = "handguns",
        ["Imports"] = "import", ["Insights"] = "insights", ["Lessons"] = "lessons", ["Lots"] = "lots", ["Manual"] = "manual",
        ["Match"] = "match", ["MoveIn"] = "movein", ["Notes"] = "notes", ["Optics"] = "optics", ["PaperSheet"] = "paper",
        ["Plan"] = "plan", ["Privacy"] = "privacy", ["Profiles"] = "profiles", ["RangeHands"] = "range-hands", ["Rifles"] = "rifles",
        ["Season"] = "season", ["SecondOpinion"] = "second-opinion", ["Spreads"] = "spreads", ["Stock"] = "stock",
        ["Suppressor"] = "suppressor", ["Traces"] = "traces", ["Transfer"] = "transfer", ["Trust"] = "trust", ["Typo"] = "typo", ["Weather"] = "weather",
        ["Wildcat"] = "wildcat", ["BulletDrag"] = "bulletdrag", ["Workup"] = "workup", ["YourData"] = "yourdata",
        // The 1.0 sheets and Make it yours land on a page that names them
        ["Entry"] = "entry", ["Entries"] = "entries", ["Jump"] = "jump", ["Bore"] = "bore", ["Synth"] = "synth", ["Group"] = "groups",
        ["CardExtra"] = "card", ["BurnRate"] = "burnrate", ["Bnp1List"] = "bnp1list", ["Calib"] = "calib", ["AutoFit"] = "autofit",
        ["Yours"] = "yours", ["AssistPcd"] = "assist", ["AssistCharge"] = "assist-charge", ["AssistStartPressure"] = "assist-start",
        ["AssistTempCoeff"] = "assist-temp", ["AssistTail"] = "assist-tail",
    };

    /// <summary>The ones F1 leaves alone, and why.</summary>
    static readonly HashSet<string> Exempt =
    [
        "RangeMode",                       // at the bench F1 never closes range mode: the Workup page covers it
        "Learn",                           // the help itself
        "Palette", "Canvas", "Ladder", "Library",   // not sheets
        "Measure",                         // the Measured place, not a sheet: its Calibration and OBT Auto Fit are mapped
    ];

    static IEnumerable<string> ShellSheets() =>
        typeof(ShellViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType.GetProperty("IsOpen", BindingFlags.Public | BindingFlags.Instance)?.PropertyType == typeof(bool))
            .Select(p => p.Name);

    [Fact]
    public void Every_sheet_of_the_shell_is_mapped_to_a_help_page_or_exempt_with_a_reason()
    {
        var sheets = ShellSheets().ToList();
        Assert.Contains("Lots", sheets);   // the walk finds the sheets at all
        foreach (var name in sheets)
            Assert.True(Opens.ContainsKey(name) || Exempt.Contains(name), $"{name} has no help page: map it in OpenSheetHelpPage and here");
        foreach (var name in Opens.Keys) Assert.Contains(name, sheets);
    }

    public static IEnumerable<object[]> Mapped() => Opens.Values.Concat(["brass-life", "costs"]).Select(n => new object[] { n });

    /// <summary>F1 inside the sheet opens an existing help page, not the key list.</summary>
    [Theory]
    [MemberData(nameof(Mapped))]
    public void F1_inside_a_sheet_opens_its_help_page(string which) => HeadlessUi.Run(() =>
    {
        var (window, shell, _) = FocusTests.Start();
        using var _shell = shell;
        OverMeasuredLoad(which, shell);
        var (open, _, _) = FocusTests.OpenSheet(which, window, shell);
        FocusTests.Settle();
        Assert.True(open(), which + " did not open");
        string? page = shell.OpenSheetHelpPage;
        Assert.True(page != null && HelpPages.All.Any(p => p.Id == page), $"{which}: no help page ({page ?? "none"})");
        window.KeyPressQwerty(PhysicalKey.F1, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.F1, RawInputModifiers.None);
        FocusTests.Settle();
        Assert.False(shell.ShortcutsOpen, which + ": F1 opened the key list");
        Assert.True(shell.Learn.IsOpen && shell.Learn.IsHelpTab, which + ": F1 did not open the help");
        Assert.Equal(page, shell.Learn.PageId);
        window.Close();
    });

    /// <summary>Calibration is the sheet itself only over a load with measured charges (else a question opens).</summary>
    static void OverMeasuredLoad(string which, ShellViewModel shell)
    {
        if (which != "calib") return;
        Assert.True(shell.OpenPath(GmpLoads.Path_("000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload")));
        FocusTests.Settle();
    }

    /// <summary>The sheets to 75 land on their own new pages, where their words are explained.</summary>
    [Fact]
    public void The_new_sheets_land_on_the_pages_that_explain_them() => HeadlessUi.Run(() =>
    {
        var expect = new Dictionary<string, string>
        {
            ["bullets"] = "bench", ["lots"] = "bench", ["cast"] = "bench",
            ["equipment"] = "gear", ["brass-life"] = "gear", ["costs"] = "gear", ["checklists"] = "gear", ["handguns"] = "gear", ["suppressor"] = "gear",
            ["range-hands"] = "atrange", ["group-stats"] = "atrange", ["optics"] = "atrange", ["weather"] = "atrange", ["match"] = "atrange",
            ["insights"] = "model", ["typo"] = "model", ["trust"] = "model", ["barrel"] = "model", ["traces"] = "model",
            ["flat-spots"] = "model", ["lessons"] = "model", ["second-opinion"] = "model", ["wildcat"] = "model", ["bulletdrag"] = "model",
            ["paper"] = "yourfiles", ["find"] = "yourfiles", ["privacy"] = "yourfiles", ["profiles"] = "yourfiles", ["movein"] = "yourfiles",
            ["edithistory"] = "yourfiles", ["access"] = "yourfiles", ["season"] = "yourfiles", ["db-change"] = "yourfiles",
            ["transfer"] = "yourfiles",   // portable mode
            // The 1.0 sheets and Make it yours
            ["entry"] = "database", ["entries"] = "database", ["burnrate"] = "database", ["bnp1list"] = "database",
            ["jump"] = "inputs", ["bore"] = "inputs", ["assist"] = "inputs", ["assist-charge"] = "inputs", ["assist-start"] = "inputs",
            ["assist-temp"] = "inputs", ["assist-tail"] = "inputs", ["synth"] = "model", ["groups"] = "atrange", ["card"] = "files",
            ["yours"] = "start", ["calib"] = "tools", ["autofit"] = "tools",
        };
        foreach (var (which, page) in expect)
        {
            var (window, shell, _) = FocusTests.Start();
            using var _shell = shell;
            OverMeasuredLoad(which, shell);
            var (open, close, _) = FocusTests.OpenSheet(which, window, shell);
            FocusTests.Settle();
            Assert.True(open(), which + " did not open");
            Assert.Equal((which, page), (which, shell.OpenSheetHelpPage));
            close();
            window.Close();
        }
    });

    /// <summary>WN2: Lots, Paper, the barrel planner, hands-free range, Insights and Move in each have a tile on the Library,
    /// with a name, that opens its sheet; Tab still reaches every tile.</summary>
    [Fact]
    public void The_six_new_Library_tiles_have_names_open_their_sheets_and_Tab_reaches_every_tile() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Settle();
        var shell = run.Shell;
        shell.PaperSheet.RunWork = work => Task.FromResult(work());
        shell.Barrel.RunWork = work => Task.FromResult(work());
        var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        shell.Library.OpenAllSectionsCommand.Execute(null);   // The tiles sit in sections, closed until opened
        run.Settle();
        List<Button> Tiles() => library.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible).ToList();

        var six = new (ICommand Command, string Title, Func<bool> IsOpen, Action Close)[]
        {
            (shell.OpenLotsCommand, Loc.T("Lots.Title"), () => shell.Lots.IsOpen, shell.Lots.Close),
            (shell.OpenPaperSheetCommand, Loc.T("Paper.Title"), () => shell.PaperSheet.IsOpen, shell.PaperSheet.Close),
            (shell.OpenBarrelTileCommand, Loc.T("BarrelPlan.Title"), () => shell.Barrel.IsOpen, shell.Barrel.Close),
            (shell.OpenRangeHandsCommand, Loc.T("RangeHands.Title"), () => shell.RangeHands.IsOpen, shell.RangeHands.Close),
            (shell.OpenInsightsCommand, Loc.T("Insights.Title"), () => shell.Insights.IsOpen, shell.Insights.Close),
            (shell.OpenMoveInCommand, Loc.T("MoveIn.Title"), () => shell.MoveIn.IsOpen, shell.MoveIn.Close),
            // portable mode's tile beside Move in
            (shell.OpenTransferCommand, Loc.T("Transfer.Title"), () => shell.Transfer.IsOpen, shell.Transfer.Close),
            // Second opinion, which says what it needs with no load open
            (shell.OpenSecondOpinionTileCommand, Loc.T("Second.Title"), () => shell.SecondOpinion.IsOpen, shell.SecondOpinion.Close),
            // The one Cases tile
            (shell.OpenAllCasesCommand, Loc.T("Cases.Title"), () => shell.Cases.IsOpen, shell.Cases.Close),
        };
        foreach (var (command, title, isOpen, close) in six)
        {
            var tile = Assert.Single(Tiles(), b => ReferenceEquals(b.Command, command));
            Assert.Equal(title, AutomationProperties.GetName(tile));
            Assert.False(string.IsNullOrWhiteSpace(title));
            if (ReferenceEquals(command, shell.OpenBarrelTileCommand) || ReferenceEquals(command, shell.OpenSecondOpinionTileCommand))
            {
                // with no load open the tile says what it needs instead of doing nothing
                tile.Command!.Execute(null);
                run.Settle();
                Assert.False(isOpen());
                continue;
            }
            tile.Command!.Execute(null);
            run.Settle();
            for (int w = 0; w < 10_000 && !isOpen(); w += 20) { Thread.Sleep(20); run.Settle(); }
            Assert.True(isOpen(), title + " did not open from its tile");
            close();
            run.Settle();
        }
        var fixedTiles = Tiles().Where(t => !ReferenceEquals(t.Command, shell.OpenRecentCommand)).ToList();
        Assert.Equal(fixedTiles.Count, fixedTiles.Select(t => t.Command).Distinct().Count());   // no tile twice

        // Tab from the first tile reaches every tile, the new ones among them
        var tiles = Tiles();
        tiles[0].Focus(NavigationMethod.Tab);
        run.Settle();
        var reached = new HashSet<Button> { tiles[0] };
        for (int i = 0; i < 200 && reached.Count < tiles.Count; i++)
        {
            run.Tab();
            if (run.Focused is Button b && tiles.Contains(b)) reached.Add(b);
        }
        foreach (var t in tiles) Assert.True(reached.Contains(t), AutomationProperties.GetName(t) + " is not reached by Tab");

        // the barrel tile with a load open opens the planner
        Assert.True(shell.OpenPath(home.CopyExample(GmpLoads.Examples[0])));
        await run.Computed();
        shell.GoLibraryCommand.Execute(null);
        run.Settle();
        var barrel = Assert.Single(Tiles(), b => ReferenceEquals(b.Command, shell.OpenBarrelTileCommand));
        barrel.Command!.Execute(null);
        run.Settle();
        Assert.True(shell.Barrel.IsOpen, "the barrel planner did not open from its tile over a load");
        shell.Barrel.Close();
        run.Settle();
        // And the Second opinion tile opens Second opinion
        shell.SecondOpinion.RunWork = work => Task.FromResult(work());
        Assert.Single(Tiles(), b => ReferenceEquals(b.Command, shell.OpenSecondOpinionTileCommand)).Command!.Execute(null);
        run.Settle();
        Assert.True(shell.SecondOpinion.IsOpen, "Second opinion did not open from its tile over a load");
        shell.SecondOpinion.Close();
    });
}
