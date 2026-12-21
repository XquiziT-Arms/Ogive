using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Access;
using Xunit;

namespace Ogive.Tests;

/// <summary>The chart colours stay apart for every colour vision (Machado 2009, CIEDE2000) and
/// never carry a meaning alone, every chart's table and words come from its own data, the page's options round-trip in
/// the preferences and reach the shell, and the new words say no advice in any of the 27 languages.</summary>
[Collection("Language")]   // It switches the language, which is shared; a parallel test once saw "X." in Japanese
public sealed class W56AccessTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "console_exe.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/console_exe.py");
    }

    // ── colour vision ────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(Vision.Protanopia, 109, 95, 0)]
    [InlineData(Vision.Deuteranopia, 163, 144, 0)]
    [InlineData(Vision.Tritanopia, 255, 0, 15)]
    [InlineData(Vision.Normal, 255, 0, 0)]
    public void Pure_red_is_seen_as_Machados_matrices_at_full_severity_say(Vision v, int r, int g, int b)
    {
        var (sr, sg, sb) = ColourVision.Simulate(255, 0, 0, v);
        Assert.InRange(sr, r - 1, r + 1);
        Assert.InRange(sg, g - 1, g + 1);
        Assert.InRange(sb, b - 1, b + 1);
    }

    [Theory]
    // Sharma, Wu & Dalal (2005), the CIEDE2000 test pairs 1, 7 and 17
    [InlineData(50, 2.6772, -79.7751, 50, 0, -82.7485, 2.0425)]
    [InlineData(50, 0, 0, 50, -1, 2, 2.3669)]
    [InlineData(50, 2.5, 0, 73, 25, -18, 27.1492)]
    public void The_colour_difference_is_CIEDE2000(double l1, double a1, double b1, double l2, double a2, double b2, double expected) =>
        Assert.Equal(expected, ColourVision.DeltaE((l1, a1, b1), (l2, a2, b2)), 3);

    public static TheoryData<string> Palettes => new("dark", "light", "sunlight");

    static Palette Of(string name) => name switch { "dark" => Palette.Dark, "light" => Palette.Light, _ => Palette.Sunlight };

    static (byte, byte, byte) Rgb(Color c) => (c.R, c.G, c.B);

    [Theory]
    [MemberData(nameof(Palettes))]
    public void The_six_chart_colours_read_on_the_card_and_stay_apart_for_every_colour_vision(string name)
    {
        var p = Of(name);
        for (int i = 0; i < ChartInk.Count; i++)
            Assert.True(Palette.Contrast(ChartInk.Color(p, i), p.Surface) >= 3, $"{name}: line {i + 1} is {Palette.Contrast(ChartInk.Color(p, i), p.Surface):0.00}:1 on the card");
        foreach (var v in ColourVision.All)
            for (int i = 0; i < ChartInk.Count; i++)
                for (int j = i + 1; j < ChartInk.Count; j++)
                {
                    double d = ColourVision.Apart(Rgb(ChartInk.Color(p, i)), Rgb(ChartInk.Color(p, j)), v);
                    Assert.True(d >= ChartInk.MinApart, $"{name}, {v}: lines {i + 1} and {j + 1} are {d:0.0} apart (under {ChartInk.MinApart})");
                }
    }

    [Fact]
    public void No_line_relies_on_colour_alone_each_has_its_own_dash_and_marker()
    {
        Assert.Null(ChartInk.Dashes(0));   // the first line is solid
        var dashes = Enumerable.Range(0, ChartInk.Count).Select(i => string.Join(",", ChartInk.Dashes(i) ?? [])).ToList();
        Assert.Equal(ChartInk.Count, dashes.Distinct().Count());
        Assert.Equal(ChartInk.Count, Enumerable.Range(0, ChartInk.Count).Select(ChartInk.Marker).Distinct().Count());
        Assert.Equal(ChartInk.Color(Palette.Dark, 0), ChartInk.Color(Palette.Dark, ChartInk.Count));   // a seventh line wraps
        Assert.Equal(ChartInk.Dashes(1), ChartInk.Dashes(1 - ChartInk.Count));
    }

    [Fact]
    public void The_charts_draw_their_series_through_the_checked_inks()
    {
        string controls = Path.Combine(Root(), "src", "Ogive", "Controls");
        foreach (var chart in new[] { "LadderChart.cs", "TraceChart.cs", "TradeoffChart.cs", "RoundsChart.cs", "LotHistoryChart.cs" })
            Assert.Contains("ChartInk.", File.ReadAllText(Path.Combine(controls, chart)));
    }

    // ── tables and words ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_long_line_is_thinned_to_the_table_limit_and_keeps_its_ends_its_lowest_and_its_highest()
    {
        Loc.Use("en");
        var pts = Enumerable.Range(0, 500).Select(i => ((double)i, i == 313 ? 99.0 : i == 77 ? -5.0 : Math.Sin(i / 40.0))).ToList();
        var t = ChartWords.Lines([new ChartLine("Pressure", pts)], new ChartAxis("Time", "ms", 0), new ChartAxis("Pressure", "bar", 1));
        Assert.True(t.Thinned);
        Assert.Equal(500, t.Total);
        Assert.InRange(t.Rows.Count, 2, ChartTable.MaxRows + 4);
        var at = t.Rows.Select(r => r[^2]).ToList();
        foreach (var x in new[] { "0 ms", "499 ms", "313 ms", "77 ms" }) Assert.Contains(x, at);
        Assert.Contains(t.Words, w => w.Contains("points: 500") && w.Contains("from 0 ms to 499 ms"));
        Assert.Contains(t.Words, w => w.Contains("highest: 99.0 bar at 313 ms") && w.Contains("lowest: -5.0 bar at 77 ms"));
        Assert.Contains(t.Words, w => w.StartsWith("Rows shown: ", StringComparison.Ordinal) && w.EndsWith(" of 500.", StringComparison.Ordinal));
        Assert.All(t.Words, w => Assert.EndsWith(".", w));
    }

    [Fact]
    public void A_row_is_spoken_as_label_value_pairs_and_empty_cells_are_left_out()
    {
        Loc.Use("en");
        var t = ChartWords.Table(["Charge", "Velocity", "Note"], [["40.0 gr", "2,800 ft/s", ""]], ["Two loads"]);
        Assert.Equal("Charge: 40.0 gr, Velocity: 2,800 ft/s", t.Spoken(0));
        Assert.Equal(["Two loads."], t.Words);
        Assert.False(t.IsEmpty);
        Assert.True(ChartTable.Empty.IsEmpty);
        Assert.Equal(Loc.T("Access.Words.Empty"), ChartTable.Empty.Description);
    }

    [Fact]
    public void The_decimals_resolve_about_a_twentieth_of_the_range()
    {
        Assert.Equal(0, ChartWords.Places([2800, 2900, 3000]));
        Assert.Equal(1, ChartWords.Places([40.0, 42.0, 44.0]));
        Assert.Equal(3, ChartWords.Places([1.0001, 1.0002]));
        Assert.Equal(0, ChartWords.Places([]));
    }

    [Fact]
    public void Japanese_and_Chinese_sentences_end_with_their_own_full_stop()
    {
        try
        {
            Loc.Use("ja");
            Assert.EndsWith("。", ChartWords.Only(["x"]).Words[0]);
            Loc.Use("zh");
            Assert.EndsWith("。", ChartWords.Only(["x"]).Words[0]);
            Loc.Use("de");
            Assert.EndsWith(".", ChartWords.Only(["x"]).Words[0]);
        }
        finally { Loc.Use("en"); }
    }

    // ── the page and its options ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_options_round_trip_in_the_preferences()
    {
        string file = Path.Combine(TestHome.NewFolder("access-prefs"), "prefs.json");
        new Prefs { EasyRead = true, WideSpacing = false, BigTargets = true, ChartTables = true }.Save(file);
        var back = Prefs.Load(file);
        Assert.True(back.EasyRead);
        Assert.False(back.WideSpacing);
        Assert.True(back.BigTargets);
        Assert.True(back.ChartTables);
        Assert.False(new Prefs().EasyRead || new Prefs().WideSpacing || new Prefs().BigTargets || new Prefs().ChartTables);   // all off at first
    }

    [Fact]
    public void Loading_the_options_tells_no_one_and_switching_one_does()
    {
        var vm = new AccessViewModel();
        int changed = 0;
        bool? motion = null;
        vm.Changed = _ => changed++;
        vm.MotionChanged = m => motion = m;
        vm.Load(new Prefs { EasyRead = true, ChartTables = true }, reduceMotion: true);
        vm.ShowMotion(false);
        Assert.Equal(0, changed);
        Assert.Null(motion);
        Assert.Equal(new AccessLook(true, false, false), vm.Look);
        vm.ToggleBigTargetsCommand.Execute(null);
        Assert.Equal(1, changed);
        Assert.Equal(new AccessLook(true, false, true), vm.Look);
        vm.ToggleReduceMotionCommand.Execute(null);
        Assert.True(motion);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Preview_as_marks_one_colour_vision_and_the_page_opens_in_full_colour()
    {
        Loc.Use("en");
        var vm = new AccessViewModel();
        vm.ChoosePreview(vm.Visions.First(v => v.Vision == Vision.Tritanopia));
        Assert.Equal(Vision.Tritanopia, vm.Preview);
        Assert.Single(vm.Visions, v => v.On);
        vm.Open();
        Assert.True(vm.IsOpen);
        Assert.Equal(Vision.Normal, vm.Preview);
        Assert.Equal(ChartInk.Count, vm.Inks.Count);
        Assert.Equal(ChartInk.Count, vm.Inks.Select(i => i.Name).Distinct().Count());
        Assert.Equal("Preview the chart colours as: Tritanopia", vm.Visions[3].Spoken);
    }

    [Fact]
    public void The_shell_opens_the_page_from_search_saves_each_option_and_shows_every_chart_as_a_table()
    {
        Loc.Use("en");
        bool was = DrawnChart.TablesAlways;
        using var shell = TestHome.Shell();
        try
        {
            Assert.False(DrawnChart.TablesAlways);
            shell.ShowPalette();
            shell.Palette.Query = "Accessibility";
            var item = shell.Palette.Items.First(i => i.Title == Loc.T("Access.Title"));
            item.Run();
            Assert.True(shell.Access.IsOpen);
            Assert.True(shell.AnyOverlay);
            Assert.True(shell.Escape());
            Assert.False(shell.Access.IsOpen);

            shell.Access.ChartTables = true;
            Assert.True(DrawnChart.TablesAlways);
            Assert.True(shell.Prefs.ChartTables);
            shell.Access.EasyRead = true;
            Assert.True(shell.Prefs.EasyRead);
            shell.Access.ReduceMotion = !shell.ReduceMotion;
            Assert.Equal(shell.Access.ReduceMotion, shell.ReduceMotion);
            shell.ToggleReduceMotionCommand.Execute(null);   // switched elsewhere: the page follows
            Assert.Equal(shell.ReduceMotion, shell.Access.ReduceMotion);
        }
        finally
        {
            shell.Access.ChartTables = false;
            shell.Access.EasyRead = false;
            DrawnChart.TablesAlways = was;
        }
    }

    // ── words ────────────────────────────────────────────────────────────────────────────────────────────────────

    static IReadOnlyDictionary<string, string> English() => Loc.Texts("en");

    [Fact]
    public void The_new_English_never_says_safe_best_recommended_or_optimal_nor_CUP_or_GRT_and_counts_use_the_colon()
    {
        var bad = new Regex(@"\b(safe\w*|best|recommend\w*|optimal\w*|optimum)\b", RegexOptions.IgnoreCase);
        var units = new Regex(@"\b(CUP|GRT)\b");
        var access = English().Where(p => p.Key.StartsWith("Access.", StringComparison.Ordinal)).ToList();
        Assert.True(access.Count >= 80);
        foreach (var (key, text) in access)
        {
            Assert.False(bad.IsMatch(text), key);
            Assert.False(units.IsMatch(text), key);
            if (text.EndsWith("{0}", StringComparison.Ordinal) && !text.Contains("{1}") && key != "Access.Vision.Spoken")
                Assert.EndsWith(": {0}", text);
        }
    }

    [Fact]
    public void Every_language_has_the_new_words_as_one_block_at_its_end()
    {
        var en = English().Keys.Where(k => k.StartsWith("Access.", StringComparison.Ordinal)).ToHashSet();
        var files = Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var keys = JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateObject().Select(p => p.Name).ToList();
            var tail = keys.Skip(keys.FindIndex(en.Contains)).Take(en.Count).ToList();   // later rounds' blocks may follow it
            Assert.True(tail.All(en.Contains), Path.GetFileName(file) + ": the Access block is not one unbroken block");
            Assert.Equal(en.Count, keys.Count(k => k.StartsWith("Access.", StringComparison.Ordinal)));
        }
    }
}
