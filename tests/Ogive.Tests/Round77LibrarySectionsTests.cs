using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Library;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>"Your database" in six collapsible sections. Every tile is in exactly one section, in the order
/// the section list gives; the sections start closed, open and close, and are remembered in the profile's prefs; a tile
/// reached from code opens its section; the words are in all 27 languages.</summary>
[Collection("Language")]
public class Round77LibrarySectionsTests
{
    static readonly (string Id, string[] Commands)[] Expected =
    [
        ("setup", ["OpenMoveInCommand", "OpenTransferCommand", "OpenProfilesCommand", "OpenPrivacyCommand", "ShowAccessCommand", "ShowLessonsCommand"]),
        ("records", ["OpenEntriesCommand", "OpenFindCommand", "OpenYourDataCommand", "OpenInsightsCommand", "OpenSeasonCommand", "OpenDbChangeCommand"]),
        ("components", ["OpenBrassCommand", "OpenAllCasesCommand", "OpenBulletsCommand", "OpenLotsCommand", "OpenStockCommand", "OpenCastCommand"]),
        ("gear", ["OpenRiflesCommand", "OpenHandgunsCommand", "OpenOpticsCommand", "OpenSuppressorCommand", "OpenEquipmentCommand"]),
        ("range", ["OpenConditionsCommand", "OpenWeatherCommand", "OpenRangeHandsCommand", "OpenWorkupCommand", "OpenMatchesCommand", "OpenChecklistsCommand", "OpenPaperSheetCommand"]),
        ("model", ["OpenBarrelTileCommand", "OpenSecondOpinionTileCommand", "OpenManualCommand", "OpenWildcatCommand", "OpenBulletDragCommand"]),
    ];

    static readonly string[] NewKeys =
    [
        "Library.Sect.Records.Name", "Library.Sect.Records.Inside", "Library.Sect.Components.Name", "Library.Sect.Components.Inside",
        "Library.Sect.Gear.Name", "Library.Sect.Gear.Inside", "Library.Sect.Range.Name", "Library.Sect.Range.Inside",
        "Library.Sect.Model.Name", "Library.Sect.Model.Inside", "Library.Sect.Setup.Name", "Library.Sect.Setup.Inside",
        "Library.OpenAll", "Library.CloseAll",
    ];

    /// <summary>A tile button's command (a tile may name itself before its command, as Manual check does).</summary>
    const string TileButton = @"<Button\b[^>]*?Classes=""o tile""[^>]*?Command=""\{Binding (\w+)\}""";

    static string Xaml => File.ReadAllText(Path.Combine(Round76PrivacyTests.Root(), "src", "Ogive", "Features", "Library", "LibraryView.axaml"));

    /// <summary>The tile commands of the XAML's section blocks, per block, in the order they stand.</summary>
    static List<(string Name, List<string> Tiles)> XamlSections()
    {
        var xaml = Xaml;
        var starts = Regex.Matches(xaml, @"<StackPanel x:Name=""Section(\w+)""").Cast<Match>().ToList();
        var result = new List<(string, List<string>)>();
        for (int i = 0; i < starts.Count; i++)
        {
            int end = i + 1 < starts.Count ? starts[i + 1].Index : xaml.IndexOf("<!-- footer", starts[i].Index, StringComparison.Ordinal);
            result.Add((starts[i].Groups[1].Value, Regex.Matches(xaml[starts[i].Index..end], TileButton)
                .Select(m => m.Groups[1].Value).ToList()));
        }
        return result;
    }

    [Fact]
    public void The_sections_are_six_in_this_order_with_these_tiles_in_this_order()
    {
        var vm = new LibraryViewModel();
        Assert.Equal(Expected.Select(e => e.Id), vm.Sections.Select(s => s.Id));
        for (int i = 0; i < Expected.Length; i++) Assert.Equal(Expected[i].Commands, vm.Sections[i].Commands);
        var xaml = XamlSections();
        Assert.Equal(["Setup", "Records", "Components", "Gear", "Range", "Model"], xaml.Select(x => x.Name));
        for (int i = 0; i < Expected.Length; i++) Assert.Equal(Expected[i].Commands, xaml[i].Tiles);
    }

    [Fact]
    public void Every_Library_tile_is_in_exactly_one_section_and_none_is_left_over()
    {
        var all = XamlSections().SelectMany(x => x.Tiles).ToList();
        Assert.Equal(35, all.Count);   // + the bullet drag tile
        Assert.Equal(all.Count, all.Distinct().Count());
        // every tile of the page below the welcome (the ones the sections hold) is inside a section block: the only
        // other tiles of the file are the first-run three and the help tile above them
        var outside = Regex.Matches(Xaml, TileButton).Select(m => m.Groups[1].Value)
            .Except(all).OrderBy(c => c).ToList();
        Assert.Equal(["NewLoadCommand", "OpenCommand", "OpenPaletteCommand", "ShowHelpCommand"], outside);
        // each command is on the shell
        foreach (var c in all) Assert.NotNull(typeof(ShellViewModel).GetProperty(c));
        // the database help sits once, in the footer beside the line that says there is no database, never in a section
        // that starts closed
        var xaml = Xaml;
        Assert.Single(Regex.Matches(xaml, @"x:Name=""DatabaseHelpLink"""));
        Assert.True(xaml.IndexOf("DatabaseHelpLink", StringComparison.Ordinal) > xaml.IndexOf("<!-- footer", StringComparison.Ordinal));
        Assert.True(xaml.IndexOf("DatabaseHelpLink", StringComparison.Ordinal) > xaml.IndexOf("Library.DatabaseText", StringComparison.Ordinal));
    }

    [Fact]
    public void The_sections_start_closed_and_a_header_opens_and_closes_its_section()
    {
        var vm = new LibraryViewModel();
        Assert.All(vm.Sections, s => Assert.False(s.IsOpen));
        vm.Show(new Prefs(), UnitSet.Metric, TestHome.NewFolder("loads"), true);
        Assert.All(vm.Sections, s => Assert.False(s.IsOpen));
        vm.Components.ToggleCommand.Execute(null);
        Assert.True(vm.Components.IsOpen);
        Assert.False(vm.Records.IsOpen);
        vm.Components.ToggleCommand.Execute(null);
        Assert.False(vm.Components.IsOpen);
    }

    [Fact]
    public void Open_all_and_Close_all_do_what_they_say()
    {
        var vm = new LibraryViewModel();
        vm.Show(new Prefs(), UnitSet.Metric, TestHome.NewFolder("loads"), true);
        vm.OpenAllSectionsCommand.Execute(null);
        Assert.All(vm.Sections, s => Assert.True(s.IsOpen));
        vm.CloseAllSectionsCommand.Execute(null);
        Assert.All(vm.Sections, s => Assert.False(s.IsOpen));
    }

    [Fact]
    public void Which_sections_are_open_survives_a_save_and_load_of_the_prefs()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs"), "prefs.json");
        var prefs = new Prefs();
        var vm = new LibraryViewModel();
        vm.Show(prefs, UnitSet.Metric, TestHome.NewFolder("loads"), true);
        vm.Gear.ToggleCommand.Execute(null);
        vm.Setup.ToggleCommand.Execute(null);
        Assert.Equal(["setup", "gear"], prefs.LibraryOpen);
        prefs.Save(file);
        var again = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, again.Problem);
        var vm2 = new LibraryViewModel();
        vm2.Show(again, UnitSet.Metric, TestHome.NewFolder("loads"), true);
        Assert.Equal(["setup", "gear"], vm2.Sections.Where(s => s.IsOpen).Select(s => s.Id));
        // a profile with its own prefs has its own sections
        vm2.Show(new Prefs(), UnitSet.Metric, TestHome.NewFolder("loads"), true);
        Assert.All(vm2.Sections, s => Assert.False(s.IsOpen));
        // an id of a newer Ogive is kept in the file and does no harm; a damaged list costs only the list
        File.WriteAllText(file, "{ \"LibraryOpen\": [\"records\", \"records\", \"later\", \"\"] }");
        Assert.Equal(["records", "later"], Prefs.Load(file).LibraryOpen);
    }

    [Fact]
    public void A_tile_reached_from_code_opens_its_section()
    {
        var vm = new LibraryViewModel();
        foreach (var (id, commands) in Expected)
            foreach (var c in commands)
            {
                vm.CloseAllSectionsCommand.Execute(null);
                Assert.True(vm.Reveal(c), c);
                Assert.Equal([id], vm.Sections.Where(s => s.IsOpen).Select(s => s.Id));
            }
        Assert.False(vm.Reveal("NoSuchCommand"));
    }

    [Fact]
    public void The_tile_count_follows_the_database_help_of_Setup_and_learning()
    {
        var vm = new LibraryViewModel();
        vm.ShowDatabase(false);
        Assert.Equal(7, vm.Setup.Count);
        vm.ShowDatabase(true);
        Assert.Equal(6, vm.Setup.Count);
        Assert.Equal(["6", "6", "6", "5", "7", "5"], vm.Sections.Select(s => s.CountText));
    }

    [Fact]
    public void The_sections_are_in_the_search_box_sheets_still_and_every_command_runs()
    {
        using var shell = TestHome.Shell();
        Loc.Use("en");
        foreach (var (_, commands) in Expected)
            foreach (var c in commands)
                Assert.NotNull(typeof(ShellViewModel).GetProperty(c)!.GetValue(shell));
        shell.OpenFindCommand.Execute(null);
        Assert.True(shell.Find.IsOpen);
        shell.Find.Close();
    }

    [Fact]
    public void Every_section_word_is_in_all_27_languages_as_one_block_in_the_same_order_and_the_widest_fits()
    {
        var langs = Directory.GetFiles(Path.Combine(Round76PrivacyTests.Root(), "src", "Ogive", "Lang"), "*.json").ToDictionary(
            f => Path.GetFileNameWithoutExtension(f), f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!);
        Assert.Equal(27, langs.Count);
        var en = langs["en"];
        foreach (var (code, texts) in langs)
        {
            var keys = JsonDocument.Parse(File.ReadAllText(Path.Combine(Round76PrivacyTests.Root(), "src", "Ogive", "Lang", code + ".json")))
                .RootElement.EnumerateObject().Select(p => p.Name).ToList();
            int at = keys.IndexOf(NewKeys[0]);
            Assert.True(at >= 0, code);
            Assert.Equal(NewKeys, keys.Skip(at).Take(NewKeys.Length));
            foreach (var k in NewKeys)
            {
                Assert.False(string.IsNullOrWhiteSpace(texts[k]), $"{code} {k}");
                Assert.DoesNotMatch(@"\bGRT\b", texts[k]);
                if (code != "en") Assert.NotEqual(en[k], texts[k]);
                // the header wraps its words, and these lengths keep it to a few lines in the narrowest column
                Assert.True(texts[k].Length <= (k.EndsWith(".Inside") ? 170 : 40), $"{code} {k}: {texts[k].Length} letters");
            }
        }
    }

    [Fact]
    public void The_header_is_one_button_with_the_chevron_name_count_and_inside_line()
    {
        var xaml = Xaml;
        // one shared header for the six sections; the Loads folder heading (opens and closes its list) is the other one
        Assert.Single(Regex.Matches(xaml, @"<c:SectionButton (?!x:Name=""LoadsFolderHeader"")"));
        Assert.Single(Regex.Matches(xaml, @"<c:SectionButton x:Name=""LoadsFolderHeader"""));
        Assert.Contains("AutomationProperties.Name=\"{Binding Name}\"", xaml);
        Assert.Contains("IsOpen=\"{Binding IsOpen}\"", xaml);
        Assert.Contains("Kind=\"chevron\"", xaml);
        Assert.Contains("{Binding Inside}", xaml);
        Assert.Contains("{Binding CountText}", xaml);
        Assert.Contains("OpenAllSectionsCommand", xaml);
        Assert.Contains("CloseAllSectionsCommand", xaml);
    }
}
