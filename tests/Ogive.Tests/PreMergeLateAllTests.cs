using System.Text.RegularExpressions;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Store;
using Ogive.Features.Find;
using Xunit;

namespace Ogive.Tests;

/// <summary>Every sheet the seven branches added is
/// found by the search box, has its Library tile (the trust sheet needs an open load, so it has none) and is opened by the
/// self-test walk and FocusTests; Find reads every side file there is and opens each on its sheet; the side files a bundle
/// may carry, the package's must-not list and the one list of kinds agree; every file seam is on the privacy page.</summary>
[Collection("Language")]   // it switches the language, which is shared
public class PreMergeLateAllTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "console_exe.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/console_exe.py");
    }

    [Fact]
    public void The_search_box_finds_every_sheet_the_seven_branches_added()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        foreach (var title in new[] { "Find.Title", "Trust.Title", "Privacy.Title", "Season.Title", "DbChange.Title", "YourData.Action.Open", "Profiles.Title", "Access.Title" })
        {
            shell.ShowPalette();
            shell.Palette.Query = Loc.T(title);
            Assert.True(shell.Palette.Items.Any(i => i.Title == Loc.T(title)), title);
            shell.Palette.Close();
        }
    }

    [Fact]
    public void The_Library_has_a_tile_for_each_new_sheet_that_needs_no_load_and_none_twice()
    {
        string library = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Features", "Library", "LibraryView.axaml"));
        var tiles = Regex.Matches(library, @"<Button Classes=""o tile"" Command=""\{Binding (\w+)\}""")
            .Select(m => m.Groups[1].Value).Where(c => c is not "OpenCommand" and not "NewLoadCommand" and not "OpenPaletteCommand").ToList();
        Assert.Equal(tiles.Count, tiles.Distinct().Count());
        foreach (var c in new[] { "OpenFindCommand", "OpenPrivacyCommand", "OpenSeasonCommand", "OpenDbChangeCommand", "OpenProfilesCommand", "ShowAccessCommand" })
            Assert.Contains(c, tiles);
        Assert.DoesNotContain("OpenTrustCommand", tiles);   // the trust sheet is about the open load's result
    }

    [Fact]
    public void The_self_test_walk_and_the_focus_list_open_every_new_sheet_once()
    {
        string walk = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "SelfTest", "ScreenChecks.cs"));
        string focus = File.ReadAllText(Path.Combine(Root(), "tests", "Ogive.UiTests", "FocusTests.cs"));
        foreach (var scene in new[] { "find", "trust", "privacy", "season", "db-change", "profiles", "access" })
        {
            Assert.Single(Regex.Matches(walk, $@"\(""{scene}"", "));
            Assert.Contains($"case \"{scene}\":", focus);
        }
    }

    [Fact]
    public void Find_reads_every_side_file_and_names_and_opens_each_on_its_sheet()
    {
        var kinds = SideKinds.All.Select(k => k.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(FindMarks.Name, kinds);
        Assert.Contains(DbChanges.Name, kinds);
        Assert.Equal(kinds.Where(k => k != FindMarks.Name).Order(StringComparer.Ordinal), Core.Find.SideNames);
        foreach (var name in Core.Find.SideNames) Assert.True(FindViewModel.TitleKeys.ContainsKey(name), name);
        // the shell's opener names every file Find reads
        string opener = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Features", "Shell", "ShellViewModel.Find.cs"));
        foreach (var name in Core.Find.SideNames) Assert.Contains($"\"{name}\"", opener);
    }

    [Fact]
    public void Bundles_carry_only_known_kinds_and_never_the_marks_the_choices_or_the_manual_loads()
    {
        var kinds = SideKinds.All.Select(k => k.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var part in Bundles.Parts) Assert.Contains(part, kinds);
        foreach (var stay in new[] { FindMarks.Name, DbChanges.Name, ManualLoads.Name }) Assert.DoesNotContain(stay, Bundles.Parts);
        string package = File.ReadAllText(Path.Combine(Root(), "packaging", "package.sh"));
        foreach (var name in kinds) Assert.Contains(name, package);
    }

    [Fact]
    public void The_privacy_page_lists_the_season_pdf_open_data_and_the_database_change_files()
    {
        var ids = PrivacyInventory.Items.Select(i => i.Id).ToHashSet();
        foreach (var id in new[] { "season", "open-out", "open-in", "dbchange-in", "profiles" }) Assert.Contains(id, ids);
        var en = Loc.T("YourData.Bundle.Intro");
        Assert.DoesNotContain("byte for byte", en);   // a bundle's load loses its photos' details, and more when made for sharing
        Assert.Contains("GPS", en);
    }

    [Fact]
    public void A_profile_is_switched_to_from_the_search_box_by_its_name_or_by_switch_profile_under_one_id()
    {
        Loc.Use("en");
        var (root, _) = Round67ProfilesTests.ExistingUser("late-all-palette");
        var svc = new Ogive.Core.Profiles.ProfileService(root);
        svc.Create("Ann", new Prefs(), new DateTime(2026, 12, 7));
        using var shell = TestHome.Shell();
        shell.Profiles.Service = () => svc;
        shell.Profiles.InUse = () => "";
        foreach (var query in new[] { "switch profile", "Ann" })
        {
            shell.ShowPalette();
            shell.Palette.Query = query;
            Assert.Contains(shell.Palette.Items, i => i.Id == "profile:Ann");
            shell.Palette.Close();
        }
    }

    [Fact]
    public void The_sensitivity_chart_and_table_pop_out_as_screen_tiles_and_find_profiles_and_speed_have_none()
    {
        Assert.NotNull(Ogive.Features.Screens.ScreenTiles.Find("sense.temperature"));
        Assert.NotNull(Ogive.Features.Screens.ScreenTiles.Find("sense.inputs"));
        // find and profiles are action sheets and speed shows no chart or table: none is a tile (a known gap)
        foreach (var id in Ogive.Features.Screens.ScreenTiles.All.Select(t => t.Id))
            Assert.False(id.StartsWith("find") || id.StartsWith("profile") || id.StartsWith("speed"), id);
    }

    [Fact]
    public void The_package_never_takes_the_profiles_registry_or_a_profiles_folder()
    {
        string package = File.ReadAllText(Path.Combine(Root(), "packaging", "package.sh"));
        Assert.Contains(@"(^|/)profiles(\.json(\.bak)?$|/)", package);   // late merge: the registry's .bak too
    }

    [Fact]
    public void Each_accessibility_switch_keeps_one_id_on_or_off_and_in_every_language()
    {
        using var shell = TestHome.Shell();
        var ids = new[] { "key:Access.Title", "access:easyread", "access:widespacing", "access:bigtargets", "access:charttables" };
        try
        {
            foreach (var code in new[] { "en", "de", "ru" })
            {
                Loc.Use(code);
                foreach (bool on in new[] { false, true })
                {
                    shell.Access.Load(new Prefs { EasyRead = on, WideSpacing = on, BigTargets = on, ChartTables = on }, true);
                    var lines = shell.Commands.Lines().Select(l => l.Item.Id).ToHashSet();
                    foreach (var id in ids) Assert.Contains(id, lines);
                }
            }
        }
        finally { Loc.Use("en"); }
    }

    /// <summary>The database-change picker may cut a copy's name (its date and time make it long); the fit run once
    /// caught "older database …, 07.12.2026 20:06" one pixel too wide, with only the path in the tooltip.</summary>
    [Fact]
    public void A_database_copy_shows_its_whole_name_in_the_tooltip()
    {
        var row = new Ogive.Features.DbChange.DbSourceRow(new OldDatabase("/x/older database", 1, new DateTime(2026, 12, 7, 20, 6, 0), false), "older database", "07.12.2026 20:06");
        Assert.Equal(new[] { row.Spoken, "/x/older database" }, row.Tip.Split('\n'));
    }

    /// <summary>A test's shell lays its canvas out again for its own language switch only: another test switching
    /// beside it once had it rebuild the canvas's inputs on that test's thread while it was building them itself.</summary>
    [Fact]
    public async Task A_test_shell_hears_only_its_own_language_switch()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        int laidOut = 0;
        shell.Canvas.PropertyChanged += (_, e) => { if (string.IsNullOrEmpty(e.PropertyName)) laidOut++; };
        try
        {
            await Task.Run(() => { Ogive.Features.Shell.ShellViewModel.LanguageScope.Value = new object(); Loc.Use("de"); }, TestContext.Current.CancellationToken);
            Assert.Equal(0, laidOut);
            Loc.Use("en");
            Assert.True(laidOut > 0);
        }
        finally { Loc.Use("en"); }
    }
}
