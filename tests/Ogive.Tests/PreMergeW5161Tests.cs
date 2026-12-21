using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The sheets of (shot conditions), 52 (lessons), 57 (optics &amp; zero), 62 (second
/// opinion) and 63 (wildcats) are found by the search box and, where they need no load, have a Library tile like their
/// neighbours.</summary>
public class PreMergeW5161Tests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "console_exe.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/console_exe.py");
    }

    [Theory]
    [InlineData("Weather.Title")]
    [InlineData("Lessons.Title")]
    [InlineData("Optics.Title")]
    [InlineData("Second.Title")]
    [InlineData("Wildcat.Title")]
    public void The_search_box_finds_each_new_sheet_with_a_load_open(string title)
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T(title);
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T(title));
        shell.Palette.Close();
    }

    [Theory]
    [InlineData("Weather")]
    [InlineData("Lessons")]
    [InlineData("Optics")]
    [InlineData("Wildcat")]
    public void Each_new_sheet_that_needs_no_load_has_a_Library_tile_in_every_language(string sheet)
    {
        string library = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Features", "Library", "LibraryView.axaml"));
        foreach (var part in new[] { "Title", "TileText", "TileAction" })
            Assert.Contains("{l:T " + sheet + "." + part + "}", library);
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json"))
        {
            var keys = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
            foreach (var part in new[] { "Title", "TileText", "TileAction" })
                Assert.True(keys.Contains(sheet + "." + part), Path.GetFileName(file) + " has no " + sheet + "." + part);
        }
    }
}
