using System.Globalization;
using System.Reflection;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Spreads;
using Xunit;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests;

/// <summary>The Distribution findings: the samples CSV in the system's formats (S1) with the outcome
/// quoted once (S2), quitting waits for a PDF or CSV being written (S3), the stored ceiling typed again in another form
/// leaves no draft (S6), never "100 %" when not every sample is past (S7), Save PDF and Print stop at a ceiling box that
/// does not read (N14), and the histogram and CSV edge cases (N15).</summary>
[Collection("Language")]
public class Round15DistFixTests
{
    static int _copies;

    sealed class Sheet : IDisposable
    {
        public readonly SpreadsViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("dist-fix-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public readonly LoadSession Load;
        public Sheet()
        {
            string path = Path.Combine(TestHome.NewFolder("dist-fix-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            Load = LoadSession.Open(path);
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.NewSeed = () => 4242;
            Vm.Open(UnitSet.Metric);
        }
        public LoadSpreads? Stored => SideStore.ReadOne(SpreadStore.Kind, Store.PathOf(SpreadStore.Name)) is { } f && LoadLinks.For(Load) is { } link
            ? SpreadStore.LoadOf(f, link) : null;
        public async Task Run(int samples = 100)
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

    /// <summary>Runs <paramref name="body"/> with the system's formats set to <paramref name="system"/> and Ogive in
    /// <paramref name="language"/>; both put back after.</summary>
    static async Task With(string system, string language, Func<Task> body)
    {
        var (culture, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(system);
            Loc.Use(language);
            await body();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, ui);
            Loc.Use("en");
        }
    }

    // ── S1, S2, N15: the samples CSV ───────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("en-US", "de", ',', ".")]
    [InlineData("de-DE", "en", ';', ",")]
    public async Task The_samples_csv_takes_the_systems_separator_and_decimal_sign_not_the_languages(string system, string language, char sep, string dec)
    {
        await With(system, language, async () =>
        {
            using var sheet = new Sheet();
            await sheet.Run();
            var lines = sheet.Vm.Distribution.Csv()!.Split('\n');
            Assert.Equal(McSpreads.Inputs.Count + 4, lines[1].Split(sep).Length);   // the heading's cells, in Ogive's words
            Assert.Contains(Loc.T("Spreads.Dist.CsvSample"), lines[1]);
            var number = new NumberFormatInfo { NumberDecimalSeparator = dec };
            var charge = lines[2].Split(sep)[1 + McSpreads.Inputs.ToList().IndexOf(McInput.Charge)];
            Assert.Contains(dec, charge);
            Assert.True(double.TryParse(charge, NumberStyles.Float, number, out _), charge);
        });
    }

    [Fact]
    public async Task An_outcome_with_the_separator_in_it_is_quoted_once()
    {
        await With("en-US", "de", async () =>
        {
            using var sheet = new Sheet();
            await sheet.Run();
            var r = sheet.Vm.Result!;
            r.Outcome[0] = McOutcome.OutOfRange;   // "über dem, was der Rechenkern annimmt": a comma in German
            string words = McSamplesCsv.OutcomeText(McOutcome.OutOfRange);
            Assert.Contains(',', words);
            string row = McSamplesCsv.Csv(r, UnitSet.Metric, "load").Split('\n')[2];
            Assert.EndsWith(",\"" + words + "\"", row);
            Assert.DoesNotContain("\"\"", row);
        });
    }

    [Fact]
    public async Task A_value_a_hair_under_zero_is_written_as_0_not_minus_0()
    {
        Loc.Use("en");
        using var sheet = new Sheet();
        await sheet.Run();
        var r = sheet.Vm.Result!;
        int k = McSpreads.Inputs.ToList().IndexOf(McInput.Temperature);
        var u = McSamplesCsv.InputUnit(McInput.Temperature, UnitSet.Metric);
        r.Inputs[k][0] = u.ToBase(-1e-12);
        var cells = McSamplesCsv.Csv(r, UnitSet.Metric, "load", CultureInfo.InvariantCulture).Split('\n')[2].Split(',');
        Assert.Equal("0", cells[1 + k]);
    }

    // ── S3: quitting waits for a PDF or CSV being written ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Quitting_waits_for_a_distribution_pdf_or_csv_being_written()
    {
        using var shell = TestHome.Shell();
        Assert.False(shell.MustAskToQuit);
        var writing = new TaskCompletionSource();
        typeof(DistributionViewModel).GetField("<Writing>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(shell.Spreads.Distribution, writing.Task);
        Assert.True(shell.MustAskToQuit);
        var quitting = shell.CanQuitAsync();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(quitting.IsCompleted);   // still writing: not quit yet
        writing.SetResult();
        Assert.True(await quitting);
        Assert.False(shell.MustAskToQuit);
    }

    // ── S6: the stored ceiling typed again in another form ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("4300.0")]
    [InlineData(" 4300")]
    [InlineData("4300.001")]
    public async Task The_stored_ceiling_typed_again_in_another_form_leaves_no_draft(string again)
    {
        Loc.Use("en");
        using var sheet = new Sheet();
        var d = sheet.Vm.Distribution;
        await sheet.Run();
        d.CeilingText = "4300";
        Assert.True(sheet.Vm.Commit());
        Assert.False(d.HasDraft);
        d.CeilingText = again;
        Assert.True(d.HasDraft);
        Assert.True(d.CommitCeiling());
        Assert.False(d.HasDraft);
        Assert.False(sheet.Vm.HasDraft);   // so quitting does not ask about it
        Assert.Equal("4300", d.CeilingText);
        Assert.Equal(double.Parse(again, CultureInfo.InvariantCulture), sheet.Stored!.Ceiling, 9);
    }

    // ── S7: never 100 % when not every sample is past ──────────────────────────────────────────────────────────────

    [Fact]
    public void The_share_never_shows_100_when_a_sample_is_under_the_ceiling()
    {
        Loc.Use("en");
        Assert.Equal("99.95", McCeiling.Percent(1999, 2000));
        Assert.Equal("99.95", McCeiling.Percent(9995, 10000));
        Assert.Equal("99.99", McCeiling.Percent(9999, 10000));
        Assert.Equal("99.99", McCeiling.Percent(99999, 100000));   // held: two decimals would round it up to 100
        Assert.Equal("99.50", McCeiling.Percent(199, 200));
        Assert.Equal("98.0", McCeiling.Percent(49, 50));
        Assert.Equal("100.0", McCeiling.Percent(7, 7));
        Assert.Equal("0.10", McCeiling.Percent(1, 1000));
        for (int ran = 1; ran <= 3000; ran += 7)
            Assert.False(McCeiling.Percent(ran - 1, ran).StartsWith("100", StringComparison.Ordinal), $"{ran - 1} of {ran}");
    }

    // ── N14: Save PDF and Print stop at a ceiling box that does not read ───────────────────────────────────────────

    static readonly AsyncLocal<bool> Mine = new();

    [Fact]
    public async Task Save_pdf_and_print_stop_when_the_ceiling_box_does_not_read()
    {
        Loc.Use("en");
        using var sheet = new Sheet();
        var d = sheet.Vm.Distribution;
        await sheet.Run();
        int asked = 0, printed = 0;
        d.PickSave = (_, name, _) => { asked++; return Task.FromResult<string?>(Path.Combine(TestHome.NewFolder("dist-fix-save"), name)); };
        // only this test's print is caught (other tests may set the hook at the same time); it is never reached once fixed
        var before = CardPrinter.Start;
        Func<System.Diagnostics.ProcessStartInfo, bool> catcher = info => Mine.Value ? Interlocked.Increment(ref printed) > 0 : before(info);
        Mine.Value = true;
        CardPrinter.Start = catcher;
        try
        {
            d.CeilingText = "abc";
            Assert.True(d.CeilingBad);
            await d.SavePdf();
            await d.Print();
            Assert.Equal(0, asked);
            Assert.Equal(0, printed);
            Assert.Same(Task.CompletedTask, d.Writing);
            Assert.Equal("abc", d.CeilingText);   // left as typed and marked
            // a box that reads: Save goes ahead (Print is not tried here, so nothing can reach a real viewer)
            d.CeilingText = "4300";
            await d.SavePdf();
            Assert.Equal(1, asked);
        }
        finally
        {
            if (CardPrinter.Start == catcher) CardPrinter.Start = before;
        }
    }

    // ── N15: histogram edge cases ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_fractional_width_does_not_start_with_an_empty_bin()
    {
        var h = McHistogram.Of([0.3, 0.35, 0.5], 0.1);   // 0.3 / 0.1 is 2.9999…
        Assert.Equal(0.3, h.Start, 9);
        Assert.Equal([2, 0, 1], h.Counts);
        var v = McHistogram.Of([2.3, 2.31, 2.5], 0.1);
        Assert.NotEqual(0, v.Counts[0]);
        Assert.Equal(3, v.Total);
    }

    [Fact]
    public void Huge_values_and_a_subnormal_width_still_give_bins()
    {
        var huge = McHistogram.Of([1e308, -1e308, 0]);
        Assert.Equal(3, huge.Total);
        Assert.InRange(huge.Counts.Length, 1, McHistogram.MostBins);
        Assert.True(double.IsFinite(huge.Start) && double.IsFinite(huge.Width));
        var given = McHistogram.Of([1e308, -1e308, 0], 1);
        Assert.Equal(3, given.Total);
        Assert.Equal(McHistogram.MostBins, given.Counts.Length);
        var fine = McHistogram.Of([0, 0.5, 1], double.Epsilon);
        Assert.Equal(3, fine.Total);
        Assert.Equal(McHistogram.MostBins, fine.Counts.Length);
        Assert.Equal(1, fine.Counts[0]);
        Assert.Equal(1, fine.Counts[^1]);
        Assert.Equal(1, Assert.Single(McHistogram.Of([5.0], double.Epsilon).Counts));
    }
}
