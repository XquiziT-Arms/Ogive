using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Batch;
using Ogive.Features.Manual;
using Xunit;

namespace Ogive.Tests;

/// <summary>joins: a batch command line never takes the window's path (the single instance), the barrels in Batch and
/// Manual check, and the count form for the 3.4 sheets. All numbers here are MADE-UP TEST NUMBERS.</summary>
[Collection("Language")]
public sealed class Wave26IntegTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── --run and the single instance ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(new[] { "--run", "a.grtload" }, "Batch")]
    [InlineData(new[] { "--run", "--help" }, "Batch")]
    [InlineData(new[] { "--help" }, "Batch")]   // (7): the help without --run, no window
    [InlineData(new[] { "-h" }, "Batch")]
    [InlineData(new[] { "--HELP" }, "Batch")]
    [InlineData(new[] { "/?" }, "Batch")]
    [InlineData(new[] { "--", "--help" }, "Window")]
    [InlineData(new[] { "a.grtload", "--run" }, "Batch")]
    [InlineData(new[] { "--", "--run" }, "Window")]
    [InlineData(new[] { "--", "C:\\loads\\a.grtload" }, "Window")]
    [InlineData(new[] { "a.grtload" }, "Window")]
    [InlineData(new string[0], "Window")]
    [InlineData(new[] { "--selftest" }, "SelfTest")]
    public void A_batch_run_is_routed_before_the_single_instance_and_a_file_after_dashes_never_is(string[] args, string route) =>
        Assert.Equal(route, Program.Route(args).ToString());

    [Fact]
    public void Main_decides_the_batch_route_before_the_single_instance_and_the_window()
    {
        string main = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ogive", "Program.cs"));
        int route = main.IndexOf("switch (Route(args))", StringComparison.Ordinal);
        Assert.True(route > 0);
        Assert.True(route < main.IndexOf("instance.Begin(files", StringComparison.Ordinal));
        Assert.True(route < main.IndexOf("BuildAvaloniaApp", StringComparison.Ordinal));
    }

    static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    // ── the barrels in Batch and Manual check ─────────────────────────────────────────────────────────────

    static XDocument Load() => XDocument.Load(GmpLoads.Path_(GmpLoads.Examples[0]));

    [Fact]
    public void A_barrel_sets_its_length_and_twist_on_the_copy_only_where_it_has_them()
    {
        var load = Load();
        string before = load.ToString();
        var doc = new LoadDocument(new XDocument(load));
        double length = LoadEdit.GetBase(doc, Fields.BarrelLength), twist = LoadEdit.GetBase(doc, Fields.Twist);
        // MADE-UP TEST NUMBERS
        var both = new LoadDocument(BatchTable.OnBarrel(load, new BarrelSetup("b1", "Test · A", 0.6, 0.2)));
        Assert.Equal(0.6, LoadEdit.GetBase(both, Fields.BarrelLength), 9);
        Assert.Equal(0.2, LoadEdit.GetBase(both, Fields.Twist), 9);
        var lengthOnly = new LoadDocument(BatchTable.OnBarrel(load, new BarrelSetup("b2", "Test · B", 0.55, null)));
        Assert.Equal(0.55, LoadEdit.GetBase(lengthOnly, Fields.BarrelLength), 9);
        Assert.Equal(twist, LoadEdit.GetBase(lengthOnly, Fields.Twist), 9);
        // the load's own barrel, none, and a length GMP's engine does not take leave the copy as the load is
        foreach (var b in new BarrelSetup?[] { null, new("", "own", 0.6, 0.2), new("b3", "Test · C", -0.1, null) })
        {
            var same = new LoadDocument(BatchTable.OnBarrel(load, b));
            Assert.Equal(length, LoadEdit.GetBase(same, Fields.BarrelLength), 12);
            Assert.Equal(twist, LoadEdit.GetBase(same, Fields.Twist), 12);
        }
        Assert.Equal(before, load.ToString());
    }

    [Fact]
    public void A_batch_in_a_barrel_runs_the_copy_in_it_and_a_variation_of_the_barrel_still_wins()
    {
        var load = Load();
        // MADE-UP TEST NUMBERS
        var barrel = new BarrelSetup("b1", "Test · A", 0.5, null);
        var variations = BatchVariations.Parse("name,barrel [mm]\nas picked,\nlonger,700\n", UnitSet.Metric);
        Assert.True(variations.Ok, string.Join("; ", variations.Problems.Select(p => p.Text)));
        var inBarrel = BatchTable.Run([new BatchLoad("load", BatchTable.OnBarrel(load, barrel))], variations, [], new Settings(), UnitSet.Metric, ct: Ct, workers: 1);
        var plain = BatchTable.Run([new BatchLoad("load", load)], BatchVariations.Parse("name,barrel [mm]\nshort,500\nlonger,700\n", UnitSet.Metric),
            [], new Settings(), UnitSet.Metric, ct: Ct, workers: 1);
        Assert.True(inBarrel.AllRan && plain.AllRan);
        Assert.Equal(plain.Rows[0].Row.VelocityMs, inBarrel.Rows[0].Row.VelocityMs);
        Assert.Equal(plain.Rows[1].Row.VelocityMs, inBarrel.Rows[1].Row.VelocityMs);
    }

    [Fact]
    public void The_batch_sheet_offers_the_loads_own_barrel_first_and_none_without_rifles()
    {
        var vm = new BatchViewModel { Store = () => new SideStore(TestHome.NewFolder("batch-barrels")) };
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasBarrelChoices);
        Assert.Empty(vm.BarrelChoices);
        vm.Close();
        vm.Barrels = () => [new BarrelSetup("b1", "Test · A", 0.6, null), new BarrelSetup("b2", "Test · B", null, 0.25)];
        vm.Open(UnitSet.Metric);
        Assert.True(vm.HasBarrelChoices);
        Assert.Equal(["", "b1", "b2"], vm.BarrelChoices.Select(b => b.Id));
        Assert.Equal(Loc.T("Batch.BarrelOwn"), vm.BarrelChoice!.Title);
        vm.BarrelChoice = vm.BarrelChoices[2];
        vm.Close();
        vm.Open(UnitSet.Metric);
        Assert.Equal("b2", vm.BarrelChoice!.Id);
    }

    [Fact]
    public void Picking_a_barrel_in_manual_check_types_its_length_in_the_users_unit()
    {
        var vm = new ManualViewModel { Store = () => new SideStore(TestHome.NewFolder("manual-barrels")) };
        // MADE-UP TEST NUMBERS
        vm.Barrels = () => [new BarrelSetup("b1", "Test · A", 0.6604, null), new BarrelSetup("b2", "Test · B", null, 0.25)];
        vm.Open(UnitSet.Imperial);
        Assert.Equal("", vm.BarrelText);
        vm.BarrelChoice = vm.BarrelChoices[1];
        var inch = Format.UnitOf(Fields.BarrelLength, UnitSet.Imperial);
        Assert.Equal(26.0, double.Parse(vm.BarrelText, Loc.Culture), 6);
        Assert.Equal(Format.Editable(Format.Number(inch.FromBase(0.6604), inch.Decimals)), vm.BarrelText);
        vm.BarrelChoice = vm.BarrelChoices[2];   // no length in its log: what is typed stays
        Assert.Equal(26.0, double.Parse(vm.BarrelText, Loc.Culture), 6);
        vm.Close();
        Assert.Equal("", vm.BarrelText);
        vm.Open(UnitSet.Imperial);
        Assert.Equal("", vm.BarrelChoice!.Id);
    }

    // ── the count form in the 3.4 sheets ──────────────────────────────────────────────────────────────────

    /// <summary>The placeholders that are counts: in en they follow a label and a colon ("Runs: {0} of {1}" counts
    /// {0} and {1}). Names, files, columns and places in a line are not counts, and a word may follow them.</summary>
    static HashSet<char> CountPlaceholders(string en)
    {
        var at = new HashSet<char>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(en, @"\p{L}: \{(\d)\}(?: of \{(\d)\})?"))
            for (int g = 1; g < m.Groups.Count; g++)
                if (m.Groups[g].Success) at.Add(m.Groups[g].Value[0]);
        return at;
    }

    /// <summary>A name after the colon, not a count: the load's name.</summary>
    static readonly HashSet<string> Names = ["Manual.LoadMoved", "Manual.LoadChanged"];

    [Fact]
    public void Counts_in_Batch_Cases_and_Manual_check_are_in_the_colon_form_in_every_language()
    {
        var all = Review170WordsTests.Languages();
        var counts = all["en"].Where(e => e.Key.StartsWith("Batch.", StringComparison.Ordinal) || e.Key.StartsWith("Cases.", StringComparison.Ordinal)
                         || e.Key.StartsWith("Manual.", StringComparison.Ordinal))
            .Select(e => (e.Key, At: CountPlaceholders(e.Value))).Where(e => e.At.Count > 0 && !Names.Contains(e.Key)).ToList();
        Assert.True(counts.Count >= 20, $"count keys found: {counts.Count}");
        var bad = new List<string>();
        foreach (var (lang, s) in all)
            foreach (var (k, at) in counts)
                foreach (var hit in Review170WordsTests.CountNouns(k, s[k]))
                    if (at.Contains(hit[1]))
                        bad.Add($"{lang} {k}: {hit}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
        var en = Review170WordsTests.Languages()["en"];
        Assert.Equal("Runs: {0} of {1}", en["Batch.Progress"]);
        Assert.Equal("Run: {0} of {1}", en["Manual.GroupCount"]);
    }

    // ── the keys a sheet keeps for itself, in the shortcut editor ────────────────────────────────────────────────

    [Fact]
    public void Every_key_range_mode_handles_on_its_own_is_listed_in_the_shortcut_editor()
    {
        string view = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ogive", "Features", "RangeMode", "RangeModeView.axaml.cs"));
        var listed = Ogive.Features.Shell.KeyMap.Fixed.Where(k => k.Sheet == "RangeMode.Title").Select(k => k.Label).ToHashSet();
        // the key the view handles → the line the editor shows for it
        (string Key, string Label)[] handled =
        [
            ("Key.D0", "Yours.FixedDigits"), ("Key.NumPad0", "Yours.FixedDigits"), ("Key.Decimal", "RangeMode.DecimalKey"),
            ("Key.Back", "RangeMode.BackKey"), ("Key.Delete", "Yours.FixedClear"), ("Key.Enter", "RangeMode.Enter"),
            ("Key.PageDown", "RangeMode.Next"), ("Key.PageUp", "RangeMode.Prev"),
        ];
        foreach (var (key, label) in handled)
        {
            Assert.Contains(key, view);
            Assert.Contains(label, listed);
        }
        // and no key the view handles is left out of the table above
        var keys = System.Text.RegularExpressions.Regex.Matches(view, @"Key\.(\w+)").Select(m => m.Groups[1].Value).ToHashSet();
        keys.ExceptWith(["D0", "D9", "NumPad0", "NumPad9", "OemPeriod", "OemComma", "Decimal", "Back", "Delete", "Enter", "PageDown", "PageUp"]);
        Assert.Empty(keys);
    }

    [Theory]
    [InlineData("Rifles", "RiflesView.axaml", "Rifles.Title")]
    [InlineData("Brass", "BrassView.axaml", "Brass.Title")]
    [InlineData("Cases", "CasesView.axaml", "Cases.Title")]
    [InlineData("Manual", "ManualView.axaml.cs", "Manual.Title")]
    [InlineData("BarrelPlanner", "BarrelView.axaml.cs", "BarrelPlan.Title")]
    [InlineData("Bullets", "BulletsView.axaml", "Bullets.Title")]
    public void Enter_has_a_binding_in_its_view_and_is_listed_for_its_sheet(string folder, string file, string sheet)
    {
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ogive", "Features", folder, file));
        Assert.True(src.Contains("Gesture=\"Enter\"") || src.Contains("Key.Enter"));
        Assert.Contains(Ogive.Features.Shell.KeyMap.Fixed, k => k.Sheet == sheet && k.Label == "Yours.FixedAddRow");
    }

    [Fact]
    public void The_fixed_keys_have_words_and_keys_in_every_language()
    {
        var all = Review170WordsTests.Languages();
        Assert.Equal(27, all.Count);
        string[] own = ["Yours.FixedTitle", "Yours.FixedNote", "Yours.FixedDigits", "Yours.FixedClear", "Yours.FixedAddRow"];
        foreach (var (lang, words) in all)
            foreach (var k in Ogive.Features.Shell.KeyMap.Fixed.SelectMany(f => new[] { f.Sheet, f.Label }).Concat(own).Distinct())
            {
                Assert.True(words.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{lang}: {k}");
                if (lang != "en" && own.Contains(k)) Assert.NotEqual(all["en"][k], v);
            }
        foreach (var f in Ogive.Features.Shell.KeyMap.Fixed)
        {
            Assert.False(string.IsNullOrWhiteSpace(f.Keys(true)));
            Assert.False(string.IsNullOrWhiteSpace(f.Keys(false)));
        }
    }
}
