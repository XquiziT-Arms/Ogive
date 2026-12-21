using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Synth;
using Xunit;

namespace Ogive.Tests;

/// <summary>Powder synthesis's discard filters, sorting, results diagram, export and settings files, each as
/// GMP's Powder Synthesis window has them.</summary>
public sealed class SynthSheetTests
{
    internal static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    /// <summary>The load's own powder as a database row, renamed and its burn rate scaled, so each run finds another charge.</summary>
    internal static PowderRow Powder(LoadDocument doc, string name, double brp = 1, bool user = false, string maker = "Maker", string lot = "")
    {
        var values = DbEntry.FromLoad("propellant", doc).ToDictionary(x => x.Column, x => x.Value);
        var row = new PowderRow(PowderSearch.OfLoad(doc), user, c => values.GetValueOrDefault(c, ""));
        double ba = double.Parse(values["Ba"], System.Globalization.CultureInfo.InvariantCulture) * brp;
        values["Ba"] = ba.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        values["pname"] = name;
        values["mname"] = maker;
        values["lotid"] = lot;
        return row with { Info = row.Info with { Name = name, Maker = maker, LotId = lot, Brp = row.Info.Brp * brp } };
    }

    /// <summary>A sheet on the example with three powders and a pressure target 3 % under the load's own, ±8 %.</summary>
    static (LoadSession Session, SynthViewModel Vm, double P0) Sheet()
    {
        var session = LoadSession.Open(Example);
        var vm = new SynthViewModel();
        var rows = new[] { Powder(session.Doc, "Slow", 0.85), Powder(session.Doc, "Own"), Powder(session.Doc, "Quick", 1.15) };
        vm.Open(session, new Settings(), rows, UnitSet.Metric);
        double p0 = Interior.Run(session.Doc.Snapshot(), new Settings()).MaxPressure;
        var bar = UnitSet.Metric.Result(Quantity.Pressure);
        vm.P.Enabled = true;
        vm.P.TargetText = bar.FromBase(p0 * 0.97).ToString("0", Loc.Culture);
        vm.P.MinText = bar.FromBase(p0 * 0.89).ToString("0", Loc.Culture);
        vm.P.MaxText = bar.FromBase(p0 * 1.05).ToString("0", Loc.Culture);
        foreach (var r in rows) vm.AddCommand.Execute(new SynthPowder(r, r.Info.Name, ""));
        return (session, vm, p0);
    }

    [Fact]
    public async Task The_discard_filters_drop_what_GMPs_IsValid_drops_and_start_unticked()
    {
        var (session, vm, _) = Sheet();
        using var _s = session;
        // GMP's defaults: every box unticked, a box usable only while its row is ticked
        Assert.All(vm.Filters, f => Assert.False(f.Min || f.Max));
        Assert.True(vm.Filters[0].Enabled);
        Assert.False(vm.Filters[1].Enabled);
        Assert.False(vm.ZFilter.Enabled);
        Assert.False(vm.ZFilter.HasMax);

        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Results.Count);
        // a burnt-powder minimum between the results' own values: shown with a cross while its box is unticked
        var z = vm.Results.Select(l => l.Hit.Result.z).OrderBy(v => v).ToList();
        TestContext.Current.TestOutputHelper?.WriteLine("z: " + string.Join(", ", z));
        Assert.True(z[0] < z[2], "the three powders burn alike");
        double min = (z[0] + z[2]) / 2 * 100;
        vm.ZEnabled = true;
        vm.ZMinText = min.ToString("0.00", Loc.Culture);
        Assert.True(vm.ZFilter.Enabled);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Results.Count);
        Assert.Contains(vm.Results, l => l.Hit.Marks.Z.Out);

        vm.ZFilter.Min = true;
        var all = vm.Results.Select(l => l.Hit).ToList();
        await vm.StartCommand.ExecuteAsync(null);
        var targets = vm.Targets().Normalized();
        double ps = GrtLoad.Parse(session.Doc.Snapshot()).W.ps;
        var kept = all.Where(h => PowderSynthesis.IsValid(PowderSynthesis.Rounded(h.Result, ps), targets, vm.CurrentFilters())).ToList();
        Assert.InRange(kept.Count, 1, 2);
        Assert.Equal(kept.Select(h => h.Powder), vm.Results.Select(l => l.Hit.Powder));
        Assert.All(vm.Results, l => Assert.False(l.Hit.Marks.Z.Out));
        Assert.Equal(Loc.F("Synth.Finished", kept.Count, 3 - kept.Count), vm.ProgressText);

        // the ticks go into GMP's filter set as GMP's CurrentFilters builds it
        Assert.Equal(new SynthFilters(ZMin: true), vm.CurrentFilters());
    }

    [Fact]
    public async Task Results_sort_by_each_column_and_keep_the_order_for_new_results()
    {
        var (session, vm, _) = Sheet();
        using var _s = session;
        await vm.StartCommand.ExecuteAsync(null);
        var runOrder = vm.Results.Select(l => l.Name).ToList();
        Assert.Equal(["Maker Slow", "Maker Own", "Maker Quick"], runOrder);

        double V(SynthLine l) => l.Hit.Result.MuzzleVelocity;
        vm.SortCommand.Execute(vm.SortChoices.Single(c => c.Sort == SynthSort.VDown));
        Assert.Equal(vm.Results.Select(V).OrderByDescending(v => v), vm.Results.Select(V));
        Assert.Equal(Loc.T("Synth.SortBy") + ": " + Loc.T("Synth.SortVDown"), vm.SortText);
        Assert.Equal(Loc.T("Synth.SortVDown"), vm.SortLabel);
        Assert.Single(vm.SortChoices, c => c.Chosen);
        Assert.Equal("v_down", vm.ToConfig().SortBy);

        vm.SortBy = SynthSort.BtUp;
        Assert.Equal(vm.Results.Select(l => l.Hit.Result.MuzzleTime).Order(), vm.Results.Select(l => l.Hit.Result.MuzzleTime));

        // a new run inserts each result in the chosen order as it comes
        vm.SortBy = SynthSort.VUp;
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(vm.Results.Select(V).Order(), vm.Results.Select(V));
        Assert.Equal(3, vm.Results.Count);
    }

    [Fact]
    public async Task The_diagram_draws_the_selected_results_curves_with_the_cartridge_limit()
    {
        var (session, vm, _) = Sheet();
        using var _s = session;
        await vm.StartCommand.ExecuteAsync(null);
        Assert.False(vm.ShowDiagram);
        var line = vm.Results[2];
        vm.ShowCommand.Execute(line);
        Assert.True(vm.ShowDiagram);
        Assert.Same(line, vm.Selected);
        Assert.NotEmpty(vm.PressureChart.X);
        Assert.Equal(vm.PressureChart.X.Length, vm.PressureChart.Y.Length);
        Assert.Equal(line.Hit.Result.MaxPressure, vm.PressureChart.Y.Max(), 6);
        Assert.Equal(GrtLoad.Parse(session.Doc.Snapshot()).W.pMaxZul, vm.PressureChart.Limit);
        Assert.NotEmpty(vm.VelocityChart.X);
        Assert.Contains(vm.DiagramValues, v => v.Label == Loc.T("Synth.DiagCharge"));
        vm.UseListCommand.Execute(null);
        Assert.True(vm.ShowList);
    }

    [Fact]
    public async Task Export_writes_GMPs_text_and_HTML_lists_with_a_diagram_per_result()
    {
        var (session, vm, _) = Sheet();
        using var _s = session;
        await vm.StartCommand.ExecuteAsync(null);
        var sizes = new List<(int, int)>();
        vm.DrawCharts = (p, v, w, h) => { Assert.NotEmpty(p.X); Assert.NotEmpty(v.X); sizes.Add((w, h)); return [1, 2, 3]; };
        string folder = TestHome.NewFolder("synth-export");
        string? said = null;
        vm.Wrote = s => said = s;
        (string, bool)? asked = null;
        vm.PickSaveResults = (name, html) => { asked = (name, html); return Task.FromResult<string?>(Path.Combine(folder, html ? "r.html" : "r.txt")); };

        await vm.ExportTextCommand.ExecuteAsync(null);
        Assert.Equal((Path.GetFileNameWithoutExtension(Example) + " - " + Loc.T("Synth.ResultsName"), false), asked);
        var text = File.ReadAllText(Path.Combine(folder, "r.txt"));
        Assert.Equal(Loc.F("Synth.Saved", "r.txt"), said);
        var lines = text.Split('\n');
        Assert.Equal(Loc.T("Synth.RepHeading"), lines[0]);
        Assert.StartsWith("Ogive ", lines[1]);
        Assert.Contains(lines, l => l.StartsWith(" " + Loc.T("Synth.RepFile")) && l.EndsWith("| " + Path.GetFileName(Example)));
        Assert.Single(lines, l => Regex.IsMatch(l, @"^ \S.* +\|  " + Regex.Escape(Loc.T("Synth.RepTarget")) + " +"));
        int t = Array.FindIndex(lines, l => l.StartsWith(Loc.T("Synth.RepTextTitles").Split(';')[0]));
        Assert.True(t > 0);
        Assert.StartsWith("Maker Slow ", lines[t + 2]);
        Assert.StartsWith("Maker Own ", lines[t + 3]);
        Assert.StartsWith("Maker Quick", lines[t + 4]);
        Assert.Contains("✔", lines[t + 2]);
        Assert.DoesNotContain("{", text);
        Assert.DoesNotContain("GMP", text);
        Assert.Empty(sizes);

        await vm.ExportHtmlCommand.ExecuteAsync(null);
        var html = File.ReadAllText(Path.Combine(folder, "r.html"));
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.DoesNotMatch(new Regex(@"\{[A-Za-z_][A-Za-z0-9_]*\}"), html);
        Assert.Equal(Enumerable.Repeat<(int, int)[]>([(140, 100), (700, 500)], 3).SelectMany(x => x), sizes);
        Assert.Contains("src=\"data:image/png;base64,AQID\"", html);
        Assert.EndsWith("</html>\n", html);
        Assert.Equal(vm.Report().ToHtml(), html);
    }

    [Fact]
    public async Task A_late_result_never_reaches_a_closed_or_reopened_sheet()
    {
        var (session, vm, _) = Sheet();
        using var _s = session;
        var run = vm.StartCommand.ExecuteAsync(null);
        vm.Close();
        await run;
        Assert.Empty(vm.Results);
        Assert.False(vm.Busy);

        var again = vm.StartCommand.ExecuteAsync(null);
        Assert.True(vm.Busy);
        vm.Close();
        vm.Open(session, new Settings(), vm.Powders.Select(p => p.Row).ToList(), UnitSet.Metric);
        await again;
        Assert.Empty(vm.Results);
        Assert.Equal(Loc.T("Synth.Cancelled"), vm.ProgressText);

        // a settings file picked after the sheet was closed is not read into it
        string path = Path.Combine(TestHome.NewFolder("synth-late"), "late.xml");
        File.WriteAllText(path, PowderSearchConfig.Default with { Tolerance = 12 } is var c ? c.ToXml() : "");
        var pick = new TaskCompletionSource<string?>();
        vm.PickOpenConfig = () => pick.Task;
        var open = vm.OpenConfigCommand.ExecuteAsync(null);
        vm.Close();
        pick.SetResult(path);
        await open;
        Assert.Equal("50", vm.ToleranceText);
    }
}

/// <summary>The settings file in another language and unit: run in the language collection, which changes the culture.</summary>
[Collection("Language")]
public sealed class SynthConfigFileTests
{
    [Fact]
    public async Task A_settings_file_opened_and_saved_again_comes_out_byte_for_byte()
    {
        using var session = LoadSession.Open(SynthSheetTests.Example);
        var doc = session.Doc;
        var rows = new[]
        {
            SynthSheetTests.Powder(doc, "N 160", 0.9, maker: "Vihtavuori", lot: "Lot 7"),
            SynthSheetTests.Powder(doc, "A & B <x>", 1.1, maker: "\"Quoted\" & Co"),
            SynthSheetTests.Powder(doc, "Twin", 1.0),
            SynthSheetTests.Powder(doc, "Twin", 1.05, user: true),
        };
        var config = new PowderSearchConfig(PowderSource.Db, PowderRange.Above, PowderFactor.Brisance, 37.125,
            new(true, 3456.789012345, 3300.5, 3600.25), new(true, 812.3456789, 800.1, 830.9), new(false, 1.23456, 1.1, 1.4),
            new(true, 0.987654321, 0, 1.2), true, 85.55, 101.125, true, 97.5,
            new SynthFilters(true, false, false, true, true, true, false, true, true, false, true), "v_down",
            [new("\"Quoted\" & Co", "A & B <x>", ""), new("Vihtavuori", "N 160", "Lot 7"), new("Maker", "Twin", "")]);
        string text = config.ToXml();
        string folder = TestHome.NewFolder("synth-config");
        string from = Path.Combine(folder, "settings.xml"), to = Path.Combine(folder, "again.xml");
        File.WriteAllText(from, text, new UTF8Encoding(false));
        try
        {
            Loc.Use("de");
            var vm = new SynthViewModel { PickOpenConfig = () => Task.FromResult<string?>(from), PickSaveConfig = _ => Task.FromResult<string?>(to) };
            vm.Open(session, new Settings(), rows, UnitSet.Imperial);
            await vm.OpenConfigCommand.ExecuteAsync(null);
            Assert.Equal("", vm.Problem);

            // shown in the sheet's unit and language
            Assert.Equal("37,125", vm.ToleranceText);
            Assert.Equal(UnitSet.Imperial.Result(Quantity.Pressure).FromBase(3456.789012345).ToString("#,##0.###", Loc.Culture), vm.P.TargetText);
            Assert.Contains(",", vm.P.TargetText);
            Assert.True(vm.Bt.Config() is { Enabled: false });
            Assert.True(vm.Filters[0].Min && !vm.Filters[0].Max && vm.Filters[1].Max && vm.ZFilter.Min && vm.LvFilter.Min && !vm.LvFilter.Max);
            Assert.Equal(SynthSort.VDown, vm.SortBy);
            Assert.True(vm.DbOnly && vm.Above && vm.Br);
            Assert.Equal(["A & B <x>", "N 160", "Twin"], vm.Powders.Select(p => p.Row.Info.Name));
            Assert.False(vm.Powders[2].Row.User);   // the database's powder wins over the user's of the same name

            await vm.SaveConfigCommand.ExecuteAsync(null);
            Assert.Equal(File.ReadAllBytes(from), File.ReadAllBytes(to));

            // GMP's reader takes the saved file back to the same settings
            var back = PowderSearchConfig.Parse(File.ReadAllText(to), PowderSearchConfig.Default);
            Assert.Equal(config with { Powders = [] }, back with { Powders = [] });
            Assert.Equal(config.Powders, back.Powders);

            // a box typed over is read as typed
            vm.Bt.TargetText = "1,5";
            Assert.Equal(1.5, vm.ToConfig().Bt.Target);
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public async Task A_file_that_is_not_a_settings_file_is_refused_with_GMPs_message()
    {
        using var session = LoadSession.Open(SynthSheetTests.Example);
        string path = Path.Combine(TestHome.NewFolder("synth-bad"), "bad.xml");
        File.WriteAllText(path, "<GordonsReloadingTool><other/></GordonsReloadingTool>");
        var vm = new SynthViewModel { PickOpenConfig = () => Task.FromResult<string?>(path) };
        vm.Open(session, new Settings(), [SynthSheetTests.Powder(session.Doc, "Own")], UnitSet.Metric);
        await vm.OpenConfigCommand.ExecuteAsync(null);
        Assert.Equal(Loc.F("Synth.ConfigError", path, "can't find node <ParametricPropellantSearchConfig>"), vm.Problem);
        Assert.Equal("50", vm.ToleranceText);
    }
}
