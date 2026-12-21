using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests;

/// <summary>Words and layout. A CSV file never carries a soft
/// hyphen (U+00AD) or a word joiner (U+2060) in any of the 27 languages; the headers that now hold a soft hyphen are
/// drawn by <c>HyphenText</c> (so the break shows its "-"); the language-changing tests stay in a collection that runs
/// alone (the flake: two classes walked every language while the parallel tests ran).</summary>
[Collection("Language")]
public sealed class Round77CloseTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static Dictionary<string, Dictionary<string, string>> All => Review170WordsTests.Languages();

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    // ── F2/F3: no soft hyphen or word joiner in a CSV file ─────────────────────────────────────────────────────

    [Fact]
    public void No_csv_file_carries_a_soft_hyphen_or_a_word_joiner_in_any_language()
    {
        const double Grain = 64.79891e-6;
        using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var xml = session.Doc.Snapshot();
        double kg = GrtLoad.Parse(xml).P.mc;
        double p0 = Interior.Run(xml, new Settings()).MaxPressure;
        PowderRow[] powders = [SynthSheetTests.Powder(session.Doc, "Slow", 0.9, maker: "Beta"), SynthSheetTests.Powder(session.Doc, "Own", maker: "Alpha")];
        var bad = new List<string>();
        int files = 0;
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                // each run again in the language, in case a run keeps a word of its own
                var sweep = LadderSweep.Run(LadderAxis.Charge, xml, new Settings(), kg * 0.98, kg, 3, Ct);
                var grid = LadderGrid.Run(xml, new Settings(), GridDown.Temperature, [kg], [-10.0, 21.0], ct: Ct);
                var trade = Tradeoff.Run(xml, new Settings(), [TradeLine.OfLoad(xml), TradeLine.Of(powders[0])], Tradeoff.Range(kg * 0.97, kg, 3)!, 0, ct: Ct);
                var finder = PowderFinder.Run(xml, new Settings(), powders, new FinderOptions(p0), ct: Ct);
                var batch = BatchTable.Run([new BatchLoad("@load", xml)], BatchVariations.None, [], new Settings(), UnitSet.Metric, ct: Ct);
                var mc = MonteCarlo.Run(xml, new Settings(), McSpreads.None with { Charge = new McSpread(true, 0.1 * Grain) }, new McOptions(100, 7), null, Ct);
                foreach (var units in new[] { UnitSet.Metric, UnitSet.Imperial })
                {
                    (string Name, string Text)[] csvs =
                    [
                        ("ladder", LadderExport.Csv(sweep, units, "Load")),
                        ("grid", LadderExport.GridCsv(grid, units, "Load")),
                        ("tradeoff", TradeoffCsv.Csv(trade, units, "Load", "GMP")),
                        ("finder", FinderCsv.Csv(finder, finder.Rows, units, "Load", "GMP")),
                        ("samples", McSamplesCsv.Csv(mc, units, "Load")),
                        ("batch", BatchCsv.Write(batch)),
                    ];
                    foreach (var (name, text) in csvs)
                    {
                        files++;
                        Assert.False(string.IsNullOrEmpty(text), $"{code} {name}: empty");
                        if (text.Contains('­')) bad.Add($"{code} {name}: soft hyphen");
                        if (text.Contains('⁠')) bad.Add($"{code} {name}: word joiner");
                    }
                }
            }
        }
        finally { Loc.Use("en"); }
        Assert.Equal(27 * 2 * 6, files);
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_file_text_drops_only_the_soft_hyphen_and_the_word_joiner()
    {
        Assert.Equal("Vzdialenosť ft/s", Format.FileText("Vzdia­lenosť ft/⁠s"));
        Assert.Equal("a-b c", Format.FileText("a-b c"));
    }

    // ── F2 sk/sv, F3 hr, manual headings: headers that break show their hyphen ─────────────────────────────────

    /// <summary>The keys that hold a soft hyphen now, so a narrow column breaks them between syllables, with a "-".</summary>
    public static readonly TheoryData<string, string> SoftHyphenKeys = new()
    {
        { "sk", "Downrange.ColRange" }, { "sv", "Batch.Col.LoadRatio" },
        { "cs", "Manual.ColPublished" }, { "cs", "Manual.ColPublishedP" },
        { "da", "Manual.ColCharge" }, { "da", "Manual.ColModelP" }, { "da", "Manual.ColDiffP" },
        { "de", "Manual.ColCharge" }, { "de", "Manual.ColDiffP" },
        { "nb", "Manual.ColCharge" }, { "nb", "Manual.ColModelP" }, { "nb", "Manual.ColDiffP" },
        { "sv", "Manual.ColCharge" }, { "sv", "Manual.ColModelP" }, { "sv", "Manual.ColDiffP" },
        // the 27-language fit with Access on, at 960x540
        { "de", "BarrelPlan.Col.Pressure" }, { "de", "BarrelPlan.Col.Burnt" }, { "fi", "BarrelPlan.Col.Pressure" },
        { "fi", "BarrelPlan.Col.Burnout" }, { "it", "BarrelPlan.Col.Burnout" }, { "pl", "BarrelPlan.Col.Pressure" },
        { "ru", "BarrelPlan.Col.VsLoad" }, { "sv", "BarrelPlan.Col.VsLoad" },
        { "cs", "Downrange.ColRange" }, { "sk", "Downrange.ColElevMil" }, { "sk", "Downrange.ColElevMoa" },
        { "pt", "Downrange.ColVelocity" }, { "pt-br", "Downrange.ColVelocity" },
        { "fi", "Explorer.Col.Burnout" }, { "it", "Explorer.Col.Burnout" },
        { "ru", "Bullets.OwnStep" }, { "sv", "Bullets.OwnStep" }, { "sl", "Bullets.Col.Reading" },
        { "de", "Workup.ShotVelocityCaps" },
    };

    [Theory]
    [MemberData(nameof(SoftHyphenKeys))]
    public void A_long_header_word_has_a_soft_hyphen(string lang, string key) =>
        Assert.Contains('­', All[lang][key]);

    [Theory]
    [InlineData("Features/Batch/BatchView.axaml", "Headings", 1)]
    [InlineData("Features/Downrange/DownrangeView.axaml", "Headers", 1)]
    [InlineData("Features/Downrange/DownrangeView.axaml", "ClickHeaders", 1)]
    [InlineData("Features/Downrange/DownrangeView.axaml", "SpreadHeaders", 1)]
    [InlineData("Features/Manual/ManualView.axaml", "Headers[", 9)]
    public void The_headers_with_a_soft_hyphen_are_drawn_by_HyphenText(string view, string binding, int count)
    {
        var doc = XDocument.Parse(Read(["src", "Ogive", .. view.Split('/')]));
        // a header bound to the list itself (an ItemTemplate's text) or to one of its items
        var texts = doc.Descendants().Where(e => e.Name.LocalName is "TextBlock" or "HyphenText").ToList();
        var shown = binding.EndsWith('[')
            ? texts.Where(e => ((string?)e.Attribute("Text") ?? "").StartsWith("{Binding " + binding, StringComparison.Ordinal)).ToList()
            : texts.Where(e => e.Ancestors().Any(a => ((string?)a.Attribute("ItemsSource") ?? "") == "{Binding " + binding + "}")
                               && (string?)e.Attribute("Text") == "{Binding}").ToList();
        Assert.Equal(count, shown.Count);
        Assert.All(shown, e => Assert.Equal("HyphenText", e.Name.LocalName));
    }

    [Fact]
    public void The_explorer_headers_wrap_at_a_space_inside_their_column()
    {
        // hr "Kraj izgaranja" was 7 px wider than the burnout column, whose title trimmed with no tooltip of its own: that
        // title wraps now, and is drawn by HyphenText (fi "Loppuunpalo", it "Combustione" break at their soft hyphen with
        // Access on). The others keep their one trimmed line: wrapping them broke af/da/de "Ladeverhältnis" inside the
        // word at 960x540, where its trimmed line has its tooltip.
        var doc = XDocument.Parse(Read("src", "Ogive", "Features", "Explorer", "ExplorerView.axaml"));
        var titles = doc.Descendants().Where(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Classes") == "o soft head"
                                                  && e.Attribute("Grid.Column") != null)
            .ToDictionary(b => (string)b.Attribute("Grid.Column")!,
                          b => b.Descendants().First(e => e.Name.LocalName is "TextBlock" or "HyphenText"));
        Assert.Equal("HyphenText", titles["6"].Name.LocalName);
        Assert.Equal("Wrap", (string?)titles["6"].Attribute("TextWrapping"));
        Assert.Null(titles["5"].Attribute("TextWrapping"));
        Assert.Equal("{Binding Title}", (string?)titles["5"].Attribute("ToolTip.Tip"));
    }

    [Theory]
    [InlineData("Features/Bullets/BulletsView.axaml", "{Binding OwnText}")]
    [InlineData("Features/Workup/WorkupView.axaml", "{l:T Workup.ShotVelocityCaps}")]
    public void The_fit_words_with_a_soft_hyphen_are_drawn_by_HyphenText(string view, string text)
    {
        var doc = XDocument.Parse(Read(["src", "Ogive", .. view.Split('/')]));
        var shown = doc.Descendants().Single(e => (string?)e.Attribute("Text") == text);
        Assert.Equal("HyphenText", shown.Name.LocalName);
        Assert.Equal("Wrap", (string?)shown.Attribute("TextWrapping"));
    }

    [Fact]
    public void The_bullets_bearing_header_keeps_its_word_in_a_tooltip()
    {
        // ru "Ведущая поверхность" trimmed by 2 px in the pieces table, with no tooltip of its own
        var doc = XDocument.Parse(Read("src", "Ogive", "Features", "Bullets", "BulletsView.axaml"));
        var head = doc.Descendants().Single(e => e.Name.LocalName == "TextBlock" && (string?)e.Attribute("Classes") == "micro"
                                                 && (string?)e.Attribute("Text") == "{l:T Bullets.Measure.Bearing}");
        Assert.Equal("{l:T Bullets.Measure.Bearing}", (string?)head.Attribute("ToolTip.Tip"));
    }

    [Fact]
    public void A_screen_reader_name_has_no_soft_hyphen()
    {
        Assert.Contains("Format.Plain(h.Title)", Read("src", "Ogive", "Features", "Explorer", "ExplorerViewModel.Powders.cs"), StringComparison.Ordinal);
        Assert.Contains("Format.Plain(Loc.T(\"Bullets.OwnStep\"))", Read("src", "Ogive", "Features", "Bullets", "BulletsViewModel.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_synth_body_leaves_the_diagram_its_least_height_in_japanese()
    {
        // ja synth-diagram (Access on, 960x540): the diagram panel ran 3 below its row with the body at 600
        Assert.Contains("BodyLeast = 610;", Read("src", "Ogive", "Features", "Synth", "SynthView.axaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_chart_table_words_are_drawn_by_HyphenText()
    {
        // hu barrel-plan / barrel-plan-table (Access on): the words under a chart's table broke at a soft hyphen with no "-"
        string code = Read("src", "Ogive", "Controls", "DrawnChart.cs");
        Assert.Contains("new HyphenText { Text = t.Description", code, StringComparison.Ordinal);
    }

    // ── single words ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_russian_bulk_density_label_fits_its_one_line()
    {
        // the inputs label is one trimmed line; "Насыпная плотность" was 5 px too wide in every scene
        Assert.Equal("Насыпная плотн.", All["ru"]["Fields.BulkDensity"]);
    }

    // ── the flake: language changes stay in a collection that runs alone ─────────────────────────────

    [Fact]
    public void Every_test_class_that_changes_the_language_runs_alone()
    {
        string dir = Path.Combine(Root(), "tests", "Ogive.Tests");
        var files = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")).ToList();
        var alone = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\[CollectionDefinition\(""([^""]+)"",\s*DisableParallelization\s*=\s*true\)\]"))
            .Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Contains("Language", alone);
        var bad = new List<string>();
        foreach (var f in files)
        {
            string text = File.ReadAllText(f);
            // any Loc.Use but Loc.Use("en") (which only puts English back, a no-op when nothing changed it)
            if (!Regex.IsMatch(text, @"Loc\.Use\((?!""en""\))")) continue;
            var collection = Regex.Match(text, @"\[Collection\(""([^""]+)""\)\]");
            if (!collection.Success || !alone.Contains(collection.Groups[1].Value)) bad.Add(Path.GetFileName(f));
        }
        Assert.True(bad.Count == 0, "changes Loc outside a collection that runs alone: " + string.Join(", ", bad));
    }
}
