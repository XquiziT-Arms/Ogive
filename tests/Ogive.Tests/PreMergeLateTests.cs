using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>Every sheet of both branches is found by the search box, the Library has
/// one tile for each sheet that needs no load (none twice), and the self-test walk and FocusTests open them all.</summary>
public class PreMergeLateTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "console_exe.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/console_exe.py");
    }

    [Fact]
    public void The_search_box_finds_every_sheet_of_both_branches_with_a_load_open()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        foreach (var title in new[] { "Weather.Title", "Lessons.Title", "Optics.Title", "Second.Title", "Wildcat.Title",
                     "Checklists.Title", "Cases.Title", "Batch.Title", "Manual.Title", "Brass.Life.Action", "FlatSpots.Title",
                     "Suppressor.Title", "Match.Title", "Season.Title" })
        {
            shell.ShowPalette();
            shell.Palette.Query = Loc.T(title);
            Assert.True(shell.Palette.Items.Any(i => i.Title == Loc.T(title)), title);
            shell.Palette.Close();
        }
    }

    [Fact]
    public void The_Library_has_one_tile_per_sheet_and_none_twice()
    {
        string library = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Features", "Library", "LibraryView.axaml"));
        var tiles = System.Text.RegularExpressions.Regex.Matches(library, @"<Button Classes=""o tile"" Command=""\{Binding (\w+)\}""")
            .Select(m => m.Groups[1].Value).Where(c => c is not "OpenCommand" and not "NewLoadCommand" and not "OpenPaletteCommand").ToList();
        Assert.Equal(tiles.Count, tiles.Distinct().Count());
        foreach (var c in new[] { "OpenWeatherCommand", "ShowLessonsCommand", "OpenOpticsCommand", "OpenWildcatCommand",
                     "OpenAllCasesCommand", "OpenChecklistsCommand", "OpenMatchesCommand", "OpenSuppressorCommand", "OpenSeasonCommand" })
            Assert.Contains(c, tiles);
    }

    [Fact]
    public void The_self_test_walk_and_the_focus_list_open_every_sheet_of_both_branches_once()
    {
        string walk = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "SelfTest", "ScreenChecks.cs"));
        string focus = File.ReadAllText(Path.Combine(Root(), "tests", "Ogive.UiTests", "FocusTests.cs"));
        foreach (var scene in new[] { "weather", "lessons", "optics", "second-opinion", "wildcat", "checklists", "cases", "batch",
                     "manual", "brass-life", "costs", "flat-spots", "suppressor", "match", "season" })
        {
            // late merge: master's walk opens 3.4's sheets (batch, cases, manual) with At(win, …) of its own
            int walks = System.Text.RegularExpressions.Regex.Matches(walk, $@"\(""{scene}"", ").Count
                + System.Text.RegularExpressions.Regex.Matches(walk, $@"At\(win, ""{scene}(-check)?""\)").Count;
            Assert.True(walks == 1, $"{scene}: {walks}");
            Assert.Contains($"case \"{scene}\":", focus);
        }
    }
}
