using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Spreads;
using Xunit;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests;

/// <summary>The Spreads sheet's Distribution region. Histogram bins, the count past the pressure
/// ceiling, the one-page summary PDF on A4 and Letter, the samples CSV, and the region's ceiling box (one undo step).</summary>
[Collection("Language")]
public class Round15DistTests
{
    // ── the bins ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Bins_of_a_hand_made_set_count_each_value_once_in_the_bin_it_falls_in()
    {
        var h = McHistogram.Of([1.0, 1.2, 1.4, 2.0, 2.1, 3.9], 1);
        Assert.Equal(1, h.Start);
        Assert.Equal(1, h.Width);
        Assert.Equal([3, 2, 1], h.Counts);
        Assert.Equal(6, h.Total);
        Assert.Equal(3, h.Tallest);
        Assert.Equal(4, h.End);
        // a value on a bin's lower edge belongs to that bin, even after rounding (0.1 + 0.2 is 0.30000000000000004)
        var edge = McHistogram.Of([0.0, 0.1 + 0.2, 0.3, 0.59], 0.1);
        Assert.Equal(0, edge.Start);
        Assert.Equal([1, 0, 0, 2, 0, 1], edge.Counts);
    }

    [Fact]
    public void Bins_get_a_round_width_on_their_own_and_skip_what_is_not_a_number()
    {
        var h = McHistogram.Of(Enumerable.Range(0, 100).Select(i => (double)i));
        Assert.Equal(10, h.Width);
        Assert.Equal(0, h.Start);
        Assert.Equal(Enumerable.Repeat(10, 10), h.Counts);
        var odd = McHistogram.Of([5.0, double.NaN, 6.0, double.PositiveInfinity, double.NegativeInfinity, 7.0]);
        Assert.Equal(3, odd.Total);
        Assert.True(McHistogram.Of([]).IsEmpty);
        Assert.True(McHistogram.Of([double.NaN]).IsEmpty);
        // every sample the same: one bin with all of them
        var same = McHistogram.Of(Enumerable.Repeat(2850.0, 40));
        Assert.Equal(40, Assert.Single(same.Counts));
        Assert.True(same.Start <= 2850 && 2850 < same.End);
        // a wild spread never makes more bins than the most
        var wide = McHistogram.Of([0, 1e9, 3], 1);
        Assert.True(wide.Counts.Length <= McHistogram.MostBins);
        Assert.Equal(3, wide.Total);
        foreach (double step in new[] { 0.013, 0.7, 3, 47, 1234 })
            Assert.Contains(McHistogram.NiceStep(step * 10, 10) / Math.Pow(10, Math.Floor(Math.Log10(McHistogram.NiceStep(step * 10, 10)))),
                new[] { 1, 2, 2.5, 5, 10 }.Select(v => (double)v));
    }

    // ── the ceiling ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_count_past_the_ceiling_takes_only_samples_that_ran_and_counts_one_at_the_ceiling()
    {
        double[] p = [3000, 4100, 4200, 4300, double.NaN, 5000, 4200];
        McOutcome[] o = [McOutcome.Ran, McOutcome.Ran, McOutcome.Ran, McOutcome.Ran, McOutcome.Ran, McOutcome.Refused, McOutcome.OutOfRange];
        Assert.Equal((2, 4), McCeiling.Count(p, o, 4200));   // 4200 and 4300 of four: the NaN gave nothing, so it is not counted
        Assert.Equal((0, 4), McCeiling.Count(p, o, 9999));
        Assert.Equal((4, 4), McCeiling.Count(p, o, 1));
        Assert.Equal((0, 4), McCeiling.Count(p, o, 0));       // no ceiling, nothing past it
        Assert.Equal((0, 4), McCeiling.Count(p, o, double.NaN));
        Assert.Equal((0, 0), McCeiling.Count([], [], 4000));
        Loc.Use("en");
        Assert.Equal("40.0", McCeiling.Percent(2, 5));
        Assert.Equal("0.10", McCeiling.Percent(1, 1000));
        Assert.Equal("0.0", McCeiling.Percent(0, 1000));
        Assert.Equal("100.0", McCeiling.Percent(7, 7));
        Assert.Equal("", McCeiling.Percent(0, 0));
        Loc.Use("de");
        Assert.Equal("40,0", McCeiling.Percent(2, 5));
        Loc.Use("en");
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────────

    static int _copies;

    sealed class Sheet : IDisposable
    {
        public readonly SpreadsViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("dist-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public readonly LoadSession Load;
        public Sheet(UnitSet? units = null)
        {
            string path = Path.Combine(TestHome.NewFolder("dist-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            Load = LoadSession.Open(path);
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.NewSeed = () => 4242;
            Vm.Open(units ?? UnitSet.Metric);
        }
        public LoadSpreads? Stored => SideStore.ReadOne(SpreadStore.Kind, Store.PathOf(SpreadStore.Name)) is { } f && LoadLinks.For(Load) is { } link
            ? SpreadStore.LoadOf(f, link) : null;
        public async Task Run(int samples = 300)
        {
            var row = Vm.Rows.Single(r => r.Input == McInput.Charge);
            row.On = true;
            row.SdText = "0.05";
            Vm.Rows.Single(r => r.Input == McInput.Temperature).On = true;
            Vm.SamplesText = samples.ToString(CultureInfo.InvariantCulture);
            Assert.True(Vm.Commit());
            await Vm.Run();
            Assert.NotNull(Vm.Result);
        }
        public void Dispose() => Load.Dispose();
    }

    [Fact]
    public async Task The_region_draws_both_histograms_with_their_lines_and_the_cartridges_ceiling_and_its_count()
    {
        Loc.Use("en");
        using var sheet = new Sheet();
        var d = sheet.Vm.Distribution;
        Assert.True(sheet.Vm.HasDistribution && sheet.Vm.HasTabs);
        Assert.False(d.HasResult);
        Assert.Null(d.Sheet());
        Assert.Null(d.Csv());
        await sheet.Run();
        var r = sheet.Vm.Result!;
        Assert.True(d.HasResult && d.HasStats);
        Assert.Equal(r.Ran, d.VelocityChart.Bins.Total);
        Assert.Equal(r.Ran, d.PressureChart.Bins.Total);
        Assert.True(d.PressureChart.Pressure && !d.VelocityChart.Pressure);
        var kinds = d.VelocityChart.Marks.Select(m => m.Kind).ToList();
        Assert.Equal([HistMarkKind.Own, HistMarkKind.Mean, HistMarkKind.P5, HistMarkKind.P95], kinds);
        var bar = UnitSet.Metric.Result(Quantity.Pressure);
        Assert.Equal(bar.FromBase(r.PressureStats!.Mean), d.PressureChart.Marks.Single(m => m.Kind == HistMarkKind.Mean).Value, 9);
        Assert.Equal(bar.FromBase(r.OwnPressure), d.PressureChart.Marks.Single(m => m.Kind == HistMarkKind.Own).Value, 9);
        // the example load carries the cartridge's maximum allowed pressure (pMaxZul): it is the ceiling until one is typed
        Assert.True(r.LimitBar > 0);
        Assert.Equal(bar.FromBase(r.LimitBar), d.PressureChart.Marks.Single(m => m.Kind == HistMarkKind.Ceiling).Value, 9);
        Assert.DoesNotContain(d.VelocityChart.Marks, m => m.Kind == HistMarkKind.Ceiling);
        string limitText = $"{Format.In(r.LimitBar, bar, 0)} {Format.Label(bar)}";
        Assert.Equal(Loc.F("Spreads.Dist.FromCartridge", limitText), d.CeilingSource);
        Assert.Equal("", d.CeilingText);
        Assert.Equal(Loc.T("Spreads.Dist.CeilingCartridge"), d.PressureLegend.Single(l => l.Kind == HistMarkKind.Ceiling).Label);
        var (past, ran) = McCeiling.Count(r, r.LimitBar);
        Assert.Equal(Loc.F("Spreads.Dist.Past", Format.Number(past, 0), Format.Number(ran, 0), McCeiling.Percent(past, ran)), d.PastText);
        Assert.Contains("Model estimate", d.PastText);
        Assert.Contains(Format.Number(r.Ran, 0), d.VelocityChartName);
        // nothing here changes the load
        Assert.False(sheet.Load.Changed);
    }

    [Fact]
    public async Task A_typed_ceiling_is_one_undo_step_in_the_spreads_file_and_its_count_follows_it()
    {
        Loc.Use("en");
        using var sheet = new Sheet();
        var d = sheet.Vm.Distribution;
        await sheet.Run();
        var r = sheet.Vm.Result!;
        double p50 = r.PressureStats!.P50;
        d.CeilingText = p50.ToString("0.##", Loc.Culture);
        Assert.True(d.HasDraft && sheet.Vm.HasDraft);
        Assert.False(d.CeilingBad);
        Assert.True(sheet.Vm.Commit());
        Assert.False(d.HasDraft);
        Assert.Equal(Math.Round(p50, 2), sheet.Stored!.Ceiling, 9);
        Assert.True(sheet.Vm.HasResult);   // the ceiling does not throw the run away
        var (past, ran) = McCeiling.Count(r, Math.Round(p50, 2));
        Assert.InRange(past, ran / 4, ran * 3 / 4);
        Assert.Equal(Loc.F("Spreads.Dist.Past", Format.Number(past, 0), Format.Number(ran, 0), McCeiling.Percent(past, ran)), d.PastText);
        Assert.StartsWith(Loc.T("Spreads.Dist.FromYou").Split('{')[0], d.CeilingSource);
        Assert.Equal(Loc.T("Spreads.Dist.CeilingYours"), d.PressureLegend.Single(l => l.Kind == HistMarkKind.Ceiling).Label);
        // undo puts the cartridge's back, redo yours again
        sheet.Vm.Undo();
        Assert.Equal(0, sheet.Stored!.Ceiling);
        Assert.Equal("", d.CeilingText);
        Assert.Equal(bar(r.LimitBar), d.PressureChart.Marks.Single(m => m.Kind == HistMarkKind.Ceiling).Value, 9);
        sheet.Vm.Redo();
        Assert.Equal(Math.Round(p50, 2), sheet.Stored!.Ceiling, 9);
        Assert.Equal(p50.ToString("0.##", Loc.Culture), d.CeilingText);
        // a box that does not read keeps the sheet open, is marked and is not written
        foreach (string bad in new[] { "-5", "abc", "0", "1e9" })
        {
            d.CeilingText = bad;
            Assert.True(d.CeilingBad, bad);
            Assert.False(sheet.Vm.Commit(), bad);
            Assert.Equal(Math.Round(p50, 2), sheet.Stored!.Ceiling, 9);
        }
        // emptied: the cartridge's limit again
        d.CeilingText = "";
        Assert.True(sheet.Vm.Commit());
        Assert.Equal(0, sheet.Stored!.Ceiling);
        Assert.False(sheet.Load.Changed);

        static double bar(double v) => UnitSet.Metric.Result(Quantity.Pressure).FromBase(v);
    }

    [Fact]
    public async Task A_ceiling_typed_in_psi_is_kept_in_bar_and_the_sheet_shows_it_in_either_unit()
    {
        Loc.Use("en");
        using var sheet = new Sheet(UnitSet.Imperial);
        var d = sheet.Vm.Distribution;
        var psi = UnitSet.Imperial.Result(Quantity.Pressure);
        Assert.Equal(Format.Label(psi), d.PressureUnit);
        d.CeilingText = "60000";
        Assert.True(sheet.Vm.Commit());
        Assert.Equal(psi.ToBase(60000), sheet.Stored!.Ceiling, 6);
        sheet.Vm.SetUnits(UnitSet.Metric);
        var bar = UnitSet.Metric.Result(Quantity.Pressure);
        Assert.Equal(bar.FromBase(psi.ToBase(60000)).ToString("0.##", Loc.Culture), d.CeilingText);
        Assert.False(d.HasDraft);
    }

    // ── the PDF ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fi")]
    [InlineData("ru")]
    [InlineData("ja")]
    public async Task The_summary_is_one_page_on_A4_and_Letter_with_nothing_in_the_footer(string code)
    {
        Loc.Use(code);
        try
        {
            using var sheet = new Sheet();
            await sheet.Run(200);
            var s = sheet.Vm.Distribution.Sheet()!;
            foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            {
                var (bottom, height, chart) = SpreadsPdf.PageFit(s, paper);
                Assert.True(bottom <= height - SpreadsPdf.FooterRoom + 1e-6, $"{code} {paper}: {bottom} of {height}");
                Assert.InRange(chart, SpreadsPdf.ChartFloor, SpreadsPdf.ChartMost);
                string raw = Encoding.Latin1.GetString(SpreadsPdf.ToBytes(s, paper));
                Assert.StartsWith("%PDF", raw);
                Assert.Single(Regex.Matches(raw, @"/Type\s*/Page\b"));
                var texts = SpreadsPdf.PageTexts(s, paper);
                Assert.Contains(texts, t => t.Contains(Loc.T("Spreads.Dist.Pdf.Heading"), StringComparison.OrdinalIgnoreCase));   // drawn in capitals
                Assert.Contains(texts, t => t.Length > 0 && s.CeilingSource.StartsWith(t));   // paper does not ask the reader to type a value
                Assert.NotEqual(sheet.Vm.Distribution.CeilingSource, s.CeilingSource);
                Assert.Contains(texts, t => t.Contains(Loc.T("Spreads.ModelEstimate"), StringComparison.OrdinalIgnoreCase)
                    || t.Contains(Loc.T("Spreads.NotAdvice").Split(' ')[0], StringComparison.Ordinal));
                Assert.DoesNotContain(texts, t => Regex.IsMatch(t, @"\bCUP\b|\bGRT\b"));
            }
            // Letter is shorter for its width than A4, so its histograms are never taller
            Assert.True(SpreadsPdf.PageFit(s, CardPaper.Letter).Chart <= SpreadsPdf.PageFit(s, CardPaper.A4).Chart + 1e-9);
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public async Task A_long_load_title_and_many_notes_still_fit_one_page()
    {
        Loc.Use("en");
        using var sheet = new Sheet();
        await sheet.Run(100);
        var s = sheet.Vm.Distribution.Sheet()!;
        var big = s with
        {
            LoadTitle = string.Concat(Enumerable.Repeat("Very long load title ", 30)),
            Notes = Enumerable.Repeat(string.Concat(Enumerable.Repeat("A note that goes on and on. ", 12)), 8).ToList(),
            PastNote = string.Concat(Enumerable.Repeat("left out ", 60)),
        };
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            var (bottom, height, chart) = SpreadsPdf.PageFit(big, paper);
            Assert.True(bottom <= height - SpreadsPdf.FooterRoom + 1e-6, $"{paper}: {bottom} of {height}");
            Assert.True(chart >= SpreadsPdf.ChartFloor);
            Assert.Single(Regex.Matches(Encoding.Latin1.GetString(SpreadsPdf.ToBytes(big, paper)), @"/Type\s*/Page\b"));
        }
        // and an empty run (nothing drawn in the histograms) still writes a page
        var empty = s with { VelocityChart = HistogramModel.Empty, PressureChart = HistogramModel.Empty, VelocityLegend = [], PressureLegend = [] };
        Assert.Single(Regex.Matches(Encoding.Latin1.GetString(SpreadsPdf.ToBytes(empty, CardPaper.A4)), @"/Type\s*/Page\b"));
    }

    [Fact]
    public async Task Save_writes_the_pdf_and_the_csv_where_the_user_picks_and_cancel_writes_nothing()
    {
        Loc.Use("en");
        using var sheet = new Sheet();
        var d = sheet.Vm.Distribution;
        string folder = TestHome.NewFolder("dist-save");
        var asked = new List<(string Title, string Name, string Ext)>();
        d.PickSave = (title, name, ext) => { asked.Add((title, name, ext)); return Task.FromResult<string?>(Path.Combine(folder, name)); };
        await d.SavePdf();
        Assert.Empty(asked);
        Assert.Contains(Loc.T("Spreads.Dist.NothingToSave"), sheet.Said);
        await sheet.Run(100);
        d.UseLetterCommand.Execute(null);
        Assert.Equal(CardPaper.Letter, d.Paper);
        await d.SavePdf();
        await d.ExportCsv();
        Assert.Equal(["pdf", "csv"], asked.Select(a => a.Ext));
        Assert.All(asked, a => Assert.DoesNotContain(Path.GetInvalidFileNameChars(), a.Name.Contains));
        string pdf = Path.Combine(folder, asked[0].Name), csv = Path.Combine(folder, asked[1].Name);
        Assert.StartsWith("%PDF", Encoding.Latin1.GetString(File.ReadAllBytes(pdf)));
        var bytes = File.ReadAllBytes(csv);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal(d.Csv(), Encoding.UTF8.GetString(bytes[3..]));
        Assert.Empty(sheet.Problems);
        // cancelled: nothing more
        d.PickSave = (_, _, _) => Task.FromResult<string?>(null);
        int files = Directory.GetFiles(folder).Length;
        await d.SavePdf();
        await d.ExportCsv();
        Assert.Equal(files, Directory.GetFiles(folder).Length);
        Assert.False(sheet.Load.Changed);
    }

    // ── the CSV ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("en-US", false)]
    [InlineData("de-DE", false)]
    [InlineData("fr-FR", true)]
    public async Task The_samples_csv_reads_back_as_the_run_in_the_shown_units(string cultureName, bool imperial)
    {
        Loc.Use("en");
        using var sheet = new Sheet(imperial ? UnitSet.Imperial : UnitSet.Metric);
        await sheet.Run(150);
        var r = sheet.Vm.Result!;
        var units = imperial ? UnitSet.Imperial : UnitSet.Metric;
        var culture = CultureInfo.GetCultureInfo(cultureName);
        string text = McSamplesCsv.Csv(r, units, "Load; \"one\", =two", culture);
        char sep = culture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var lines = text.Split('\n');
        Assert.Equal("", lines[^1]);   // ends in a line break
        Assert.Equal(r.Samples + 2, lines.Length - 1);
        Assert.Contains("Model estimate", lines[0]);
        Assert.Contains("not load data", lines[0]);
        Assert.Contains("4242", lines[0]);
        Assert.StartsWith("\"", lines[0]);   // the title has the separator and quotes in it, so it is quoted
        var head = lines[1].Split(sep);
        Assert.Equal(McSpreads.Inputs.Count + 4, head.Length);
        Assert.DoesNotContain(head, h => h.Contains("CUP"));
        var vu = units.Result(Quantity.Velocity);
        var pu = units.Result(Quantity.Pressure);
        var number = new NumberFormatInfo { NumberDecimalSeparator = culture.NumberFormat.NumberDecimalSeparator == "," ? "," : "." };
        for (int i = 0; i < r.Samples; i++)
        {
            var cells = lines[i + 2].Split(sep);
            Assert.Equal(head.Length, cells.Length);
            Assert.Equal((i + 1).ToString(CultureInfo.InvariantCulture), cells[0]);
            for (int k = 0; k < McSpreads.Inputs.Count; k++)
            {
                var u = McSamplesCsv.InputUnit(McSpreads.Inputs[k], units);
                Assert.Equal(Math.Round(u.FromBase(r.Inputs[k][i]), McSamplesCsv.InputDecimals(u)), double.Parse(cells[1 + k], number), 12);
            }
            int v = 1 + McSpreads.Inputs.Count;
            if (r.Outcome[i] == McOutcome.Ran)
            {
                Assert.Equal(Math.Round(vu.FromBase(r.Velocity[i]), McSamplesCsv.VelocityDecimals), double.Parse(cells[v], number), 9);
                Assert.Equal(Math.Round(pu.FromBase(r.Pressure[i]), McSamplesCsv.PressureDecimals), double.Parse(cells[v + 1], number), 9);
            }
            else
            {
                Assert.Equal("", cells[v]);
                Assert.Equal("", cells[v + 1]);
            }
            Assert.Equal(McSamplesCsv.OutcomeText(r.Outcome[i]), cells[v + 2]);
            Assert.DoesNotMatch(@"\d[   ]\d", lines[i + 2]);   // no thousands separators
        }
    }

    [Fact]
    public void Each_outcome_has_its_words_in_every_language_and_the_csv_title_says_it_is_not_load_data()
    {
        foreach (var lang in Loc.Languages)
        {
            var texts = Loc.Texts(lang.Code);
            foreach (var o in Enum.GetValues<McOutcome>()) Assert.True(texts.ContainsKey("Spreads.Dist.Outcome." + o), $"{lang.Code} {o}");
            Assert.Contains("Ogive", texts["Spreads.Dist.CsvHeader"]);
            if (lang.Code != "en") Assert.NotEqual(Loc.Texts("en")["Spreads.Dist.CsvHeader"], texts["Spreads.Dist.CsvHeader"]);
        }
    }
}
