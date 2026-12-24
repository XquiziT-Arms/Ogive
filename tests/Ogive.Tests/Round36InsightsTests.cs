using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Insights;
using Xunit;
using RifleStore = Ogive.Core.Store.Rifles;

namespace Ogive.Tests;

/// <summary>Patterns across the user's own measured data. Measured against the model is GMP's own
/// Chrono vs Sim mean offset to the last digit; the model's temperature shift is GMP's Chrono vs Sim on GMP's own load at
/// each range day's powder temperature; every pattern says how many strings and shots back it and says "too few to tell"
/// when the data is thin; it links to the loads behind it; reading never changes a load or writes a side file; a late
/// result after the sheet closed is dropped; the words are in all 27 languages.</summary>
[Collection("Language")]
public class Round36InsightsTests
{
    const double Gr = 0.00006479891;
    static int _copies;

    /// <summary>GMP's example loads that carry a usable measured charge, by name (as FitTests finds them).</summary>
    static readonly Lazy<IReadOnlyList<string>> Measured = new(() => Directory.GetFiles(GmpLoads.Folder, "*.grtload")
        .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
        .Where(n => ChronoSim.Usable(Measurements.Sheets(GrtLoadFile.Open(GmpLoads.Path_(n!))).SelectMany(s => s.Charges).ToList()))
        .Select(n => n!).ToList());

    static string CopyOf(string example)
    {
        string path = Path.Combine(TestHome.NewFolder("insights-load"), $"insight load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return path;
    }

    static InsightSource SourceOf(string path)
    {
        var doc = GrtLoadFile.Open(path);
        return new(LoadLinks.Of(path, LoadLinks.IdentityOf(doc, path)), doc);
    }

    static long AddStrings(LoadDocument doc, params (double MassKg, double[] Ms)[] strings)
    {
        long id = Measurements.NewSheet(doc, "Insights");
        foreach (var (mass, ms) in strings)
        {
            int c = Measurements.AddCharge(doc, id);
            Assert.True(Measurements.SetChargeMass(doc, id, c, mass));
            Assert.True(Measurements.AddShots(doc, id, c, ms.Select(v => (v, (double?)null)).ToList()));
        }
        return id;
    }

    /// <summary>The mass of a load's first string GMP's model gives a velocity for (so a string there is matched).</summary>
    static double MatchedMass(InsightSource src, Settings settings)
    {
        var snap = src.Doc.Snapshot();
        foreach (var s in MeasuredSpread.Strings(src.Doc).Where(s => s.MassKg > 0))
            if (ChronoSim.Compute(snap, settings, LotOffsets.ChargesOf(src.Doc, [s])).Rows.FirstOrDefault() is { SimMs: not null })
                return s.MassKg;
        Assert.Fail("no matched string");
        return 0;
    }

    static RangeDay Day(LoadLink link, string date, double tempC) => new()
    {
        Id = RangeDays.NewId(), Date = date, AirTempC = tempC, HumidityPct = 40, Load = link,
    };

    static double[] Shots(double mean, int n) => Enumerable.Range(0, n).Select(i => mean + (i % 2 == 0 ? 1.5 : -1.5) + i * 0.1).ToArray();

    // ── GMP's numbers ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Measured_against_the_model_is_GMPs_own_Chrono_vs_Sim_mean_offset_to_the_last_digit()
    {
        var settings = new Settings();
        foreach (var name in Measured.Value.Take(3))
        {
            var src = SourceOf(GmpLoads.Path_(name));
            var result = Insights.Compute([src], settings, InsightFiles.None, TestContext.Current.CancellationToken);
            var gmp = ChronoVsSim.Compute(src.Doc.Snapshot(), settings,
                LoadAppendix.Read(src.Doc).OfType<MeasurementTab>().SelectMany(t => t.Charges), TestContext.Current.CancellationToken);
            var powder = result.Items.Single(i => i.Kind == InsightKind.Powder);
            Assert.Equal(Insights.PowderOf(src.Link), powder.Group);
            Assert.Equal(gmp.MeanOffsetMs, powder.Value);
            Assert.Equal(gmp.Matched, powder.Strings);
            Assert.Equal(gmp.Rows.Where(r => r.SimMs is not null).Sum(r => r.Shots), powder.Shots);
            Assert.Equal(gmp.Matched, result.Strings);
            Assert.Equal(1, result.Loads);
            Assert.Equal([src.Link.Path], powder.Loads.Select(l => l.Path));
        }
    }

    [Fact]
    public void The_model_temperature_shift_is_GMPs_Chrono_vs_Sim_on_the_load_at_each_range_days_powder_temperature()
    {
        var settings = new Settings();
        string path = CopyOf(Measured.Value[0]);
        var src = SourceOf(path);
        double mass = MatchedMass(src, settings);
        AddStrings(src.Doc, (mass, Shots(800, 5)), (mass, Shots(812, 5)), (mass, Shots(826, 5)));
        double[] temps = [0, 10, 20];
        var days = new RangeDayFile { Days = temps.Select((t, i) => Day(src.Link, $"2026-0{i + 3}-01", t)).ToList() };
        var picks = new StringDaysFile();
        var mine = MeasuredSpread.Strings(src.Doc).Where(s => s.Sheet == "Insights").ToList();
        Assert.Equal(3, mine.Count);
        for (int i = 0; i < 3; i++)
            StringDays.Pick(picks, src.Link, mine[i].Sheet, mine[i].TitleIndex, mine[i].Charge, mine[i].MassKg, days.Days[i].Id);
        var files = new InsightFiles(days, picks, null, null, null);

        var strings = Insights.StringsOf([src], settings, files, TestContext.Current.CancellationToken).Where(o => o.String.Sheet == "Insights").ToList();
        Assert.Equal(temps.Select(t => (double?)t), strings.Select(o => o.TempC));
        for (int i = 0; i < 3; i++)
        {
            var gmp = ChronoVsSim.Compute(RangeRun.AtTemperature(src.Doc.Snapshot(), temps[i]), settings,
                LoadAppendix.Read(src.Doc).OfType<MeasurementTab>().Single(t => t.Title == "Insights").Charges.Skip(i).Take(1), TestContext.Current.CancellationToken);
            Assert.Equal(gmp.Rows.Single().SimMs, strings[i].ModelAtTempMs);
        }
        Assert.NotEqual(strings[0].ModelAtTempMs, strings[2].ModelAtTempMs);

        var item = Insights.Compute([src], settings, files, TestContext.Current.CancellationToken).Items.Single(i => i.Kind == InsightKind.Temperature);
        // three points in one cell: the slope over the points about their own means, by hand
        double Fit(Func<InsightString, double> y)
        {
            double mx = temps.Average(), my = strings.Average(y);
            return strings.Select((o, i) => (temps[i] - mx) * (y(o) - my)).Sum() / temps.Sum(t => (t - mx) * (t - mx));
        }
        Assert.Equal(Fit(o => o.MeasuredMs), item.Observed!.Value, 9);
        Assert.Equal(Fit(o => o.ModelAtTempMs!.Value), item.Predicted!.Value, 9);
        Assert.Equal(item.Observed!.Value - item.Predicted!.Value, item.Value!.Value, 9);
        Assert.Equal((3, 15, 20.0), (item.Strings, item.Shots, item.Span));
        Assert.NotEqual(InsightVerdict.TooFew, item.Verdict);
        Assert.Equal([path], item.Loads.Select(l => l.Path));
    }

    [Fact]
    public void A_load_behind_a_pattern_goes_by_its_file_name_with_only_the_load_extension_taken_off()
    {
        Assert.Equal("6.5 CM 144 H4350", Insights.NameOf(LoadLinks.Of("/loads/6.5 CM 144 H4350.grtload", new LoadIdentity("c", "b", "p", "6.5 CM 144 H4350"))));
        Assert.Equal("30-06 168", Insights.NameOf(LoadLinks.Of("/loads/30-06 168.gmpload", new LoadIdentity("c", "b", "p", "30-06 168"))));
    }

    // ── the statistics, by hand ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_mean_and_its_interval_and_the_pooled_slope_are_the_textbook_numbers()
    {
        // 1, 2, 3, 6: mean 3, s² = 14/3, t(0.95; 3) = 2.353363
        var (mean, low, high) = Insights.MeanInterval([1, 2, 3, 6]);
        double half = 2.353363434801823 * Math.Sqrt(14.0 / 3) / 2;
        Assert.Equal(3, mean!.Value, 12);
        Assert.Equal(3 - half, low!.Value, 6);
        Assert.Equal(3 + half, high!.Value, 6);
        Assert.Equal((5.0, (double?)null, (double?)null), (Insights.MeanInterval([5]).Mean!.Value, Insights.MeanInterval([5]).Low, Insights.MeanInterval([5]).High));
        Assert.Null(Insights.MeanInterval([]).Mean);

        // two cells with their own levels and the same slope 2 (plus noise): the levels drop out
        IReadOnlyList<(double X, double Y)> a = [(0, 10.1), (1, 11.9), (2, 14.0)], b = [(5, 100.0), (7, 104.2), (9, 107.8)];
        var s = Insights.Slope([a, b], p => p.X, p => p.Y);
        // by hand: Sxy = 3.9 + 15.6 = 19.5, Sxx = 2 + 8 = 10, b = 1.95; residuals over df = 6 − 2 − 1 = 3
        Assert.Equal(1.95, s.Value!.Value, 12);
        double ss = new[] { (-1.0, 10.1 - 12.0), (0.0, 11.9 - 12.0), (1.0, 14.0 - 12.0), (-2.0, 100.0 - 104.0), (0.0, 104.2 - 104.0), (2.0, 107.8 - 104.0) }
            .Sum(p => Math.Pow(p.Item2 - 1.95 * p.Item1, 2));
        double h = 2.353363434801823 * Math.Sqrt(ss / 3) / Math.Sqrt(10);
        Assert.Equal((6, 2, 3, 4.0), (s.Points, s.Cells, s.Df, s.Span));
        Assert.Equal(1.95 - h, s.Low!.Value, 6);
        Assert.Equal(1.95 + h, s.High!.Value, 6);
        // a cell with one x says nothing about a slope and is left out
        var one = Insights.Slope<(double X, double Y)>([[(3, 1), (3, 2)]], p => p.X, p => p.Y);
        Assert.Equal((0, (double?)null), (one.Points, one.Value));
        // one cell of two points: a slope but no interval (no degree of freedom)
        var two = Insights.Slope<(double X, double Y)>([[(0, 1), (10, 3)]], p => p.X, p => p.Y);
        Assert.Equal((0.2, (double?)null, 0), (two.Value!.Value, two.Low, two.Df));

        Assert.Equal(InsightVerdict.Above, Insights.Judge(true, 0.1, 2));
        Assert.Equal(InsightVerdict.Below, Insights.Judge(true, -2, -0.1));
        Assert.Equal(InsightVerdict.CannotTell, Insights.Judge(true, -1, 1));
        Assert.Equal(InsightVerdict.TooFew, Insights.Judge(false, 1, 2));
        Assert.Equal(InsightVerdict.TooFew, Insights.Judge(true, null, null));
    }

    // ── too few to tell ────────────────────────────────────────────────────────────────────────────────────────

    static InsightString Str(InsightSource src, double mass, int shots, double measured, double? diff, double? temp = null, double? model = null) =>
        new(src, new MeasuredString(0, "s", 0, "c", mass, new ChargeSpread(shots, measured, null, null, null, null, null)), shots, measured,
            diff is null ? null : measured - diff, diff, "Powder X", "", "", temp, model);

    static InsightSource Fake(string name) =>
        new(LoadLinks.Of($"/insights/{name}.grtload", new LoadIdentity("c", "b", "Powder X", name)), AnyDoc.Value);

    static readonly Lazy<LoadDocument> AnyDoc = new(() => GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])));

    [Fact]
    public void A_pattern_backed_by_too_few_strings_shots_or_spread_says_too_few_to_tell_whatever_its_interval()
    {
        var a = Fake("a");
        // big, clear offsets, but two strings
        var two = Insights.Offset(InsightKind.Powder, "Powder X", [Str(a, 1, 10, 900, 30), Str(a, 2, 10, 900, 31)])!;
        Assert.Equal(InsightVerdict.TooFew, two.Verdict);
        Assert.Equal((2, 20), (two.Strings, two.Shots));
        // three strings, nine shots
        var nine = Insights.Offset(InsightKind.Powder, "Powder X", [Str(a, 1, 3, 900, 30), Str(a, 2, 3, 900, 31), Str(a, 3, 3, 900, 32)])!;
        Assert.Equal(InsightVerdict.TooFew, nine.Verdict);
        // enough: three strings, ten shots
        var ten = Insights.Offset(InsightKind.Powder, "Powder X", [Str(a, 1, 4, 900, 30), Str(a, 2, 3, 900, 31), Str(a, 3, 3, 900, 32)])!;
        Assert.Equal(InsightVerdict.Above, ten.Verdict);
        // strings the model gave no velocity for do not count
        Assert.Null(Insights.Offset(InsightKind.Powder, "Powder X", [Str(a, 1, 10, 900, null)]));

        // temperature: one charge, a clear slope, but only 4 °C apart
        var narrow = Insights.Temperature("Powder X", [Str(a, 1, 5, 800, 0, 20, 790), Str(a, 1, 5, 810, 0, 22, 791), Str(a, 1, 5, 820, 0, 24, 792)])!;
        Assert.Equal(InsightVerdict.TooFew, narrow.Verdict);
        Assert.Equal(4, narrow.Span);
        var wide = Insights.Temperature("Powder X", [Str(a, 1, 5, 800, 0, 0, 790), Str(a, 1, 5, 811, 0, 10, 791), Str(a, 1, 5, 820, 0, 20, 792)])!;
        Assert.Equal(InsightVerdict.Above, wide.Verdict);
        // two points: a slope but no interval, too few
        var pair = Insights.Temperature("Powder X", [Str(a, 1, 10, 800, 0, 0, 790), Str(a, 1, 10, 820, 0, 20, 792)])!;
        Assert.Equal(InsightVerdict.TooFew, pair.Verdict);
        // different charges never make a temperature pair
        Assert.Null(Insights.Temperature("Powder X", [Str(a, 1, 10, 800, 0, 0, 790), Str(a, 2, 10, 820, 0, 20, 792)]));
        // without a range day temperature nothing is there to tell
        Assert.Null(Insights.Temperature("Powder X", [Str(a, 1, 10, 800, 0), Str(a, 1, 10, 820, 0)]));
    }

    [Fact]
    public void Wear_is_the_drift_of_one_load_and_charge_on_the_barrels_round_count_and_too_few_under_its_round_span()
    {
        string path = CopyOf(GmpLoads.Examples[0]);
        var src = SourceOf(path);
        double a = 41 * Gr;
        AddStrings(src.Doc, (a, Shots(830, 4)), (a, Shots(826, 4)), (a, Shots(821, 4)));
        var strings = MeasuredSpread.Strings(src.Doc).Where(s => s.Sheet == "Insights").ToList();
        var rifle = new Rifle { Id = RifleStore.NewId(), Name = "Long range" };
        var barrel = new Barrel { Id = RifleStore.NewId(), Name = "Krieger", Fitted = "2026-01-01" };
        rifle.Barrels.Add(barrel);
        var rifles = new RifleFile { Rifles = [rifle] };
        RifleStore.Use(rifles, barrel.Id, src.Link);
        InsightFiles Files(params int[] rounds)
        {
            barrel.Events.Clear();
            var days = new RangeDayFile();
            var picks = new StringDaysFile();
            for (int i = 0; i < 3; i++)
            {
                string date = $"2026-0{i + 2}-01";
                days.Days.Add(Day(src.Link, date, 20));
                barrel.Events.Add(new BarrelEvent { Id = RifleStore.NewId(), Kind = BarrelEvent.Fired, Date = date, Rounds = rounds[i] });
                StringDays.Pick(picks, src.Link, strings[i].Sheet, strings[i].TitleIndex, strings[i].Charge, strings[i].MassKg, days.Days[i].Id);
            }
            return new(days, picks, null, rifles, null);
        }

        var wide = Insights.Wear([src], Files(20, 60, 60), TestContext.Current.CancellationToken).Single();
        Assert.Equal((InsightKind.Wear, barrel.Id, 3, 12), (wide.Kind, wide.Group, wide.Strings, wide.Shots));
        Assert.Equal(120, wide.Span);
        double Mean(int i) => MeasuredSpread.Strings(src.Doc).Single(s => s.Sheet == "Insights" && s.Charge == strings[i].Charge).Spread.MeanMs!.Value;
        double[] x = [20, 80, 140], y = [Mean(0), Mean(1), Mean(2)];
        double b = x.Zip(y, (p, q) => (p - x.Average()) * (q - y.Average())).Sum() / x.Sum(p => Math.Pow(p - x.Average(), 2));
        Assert.Equal(b, wide.Value!.Value, 9);
        Assert.Equal([path], wide.Loads.Select(l => l.Path));

        var narrow = Insights.Wear([src], Files(10, 10, 10), TestContext.Current.CancellationToken).Single();
        Assert.Equal(20, narrow.Span);
        Assert.Equal(InsightVerdict.TooFew, narrow.Verdict);
        // the same from the whole computation, beside the strings' offsets
        Assert.Contains(Insights.Compute([src], new Settings(), Files(20, 60, 60), TestContext.Current.CancellationToken).Items, i => i.Kind == InsightKind.Wear && i.Group == barrel.Id);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly InsightsViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("insights-store"));
        public readonly List<string> Said = [], Opened = [];
        public List<string> Paths = [];
        public Sheet()
        {
            Vm.Store = () => Store;
            Vm.LoadPaths = () => Paths;
            Vm.Say = Said.Add;
            Vm.OpenLoad = Opened.Add;
            Vm.RunWork = work => Task.FromResult(work());
        }
    }

    static (string Path, string Lots) SavedWithLot(Sheet sheet, int strings)
    {
        string path = CopyOf(GmpLoads.Examples[0]);
        var src = SourceOf(path);
        var mass = Enumerable.Range(0, strings).Select(i => (40.5 * Gr + i * 0.2 * Gr, Shots(820 + i * 3, 4))).ToArray();
        AddStrings(src.Doc, mass);
        GrtLoadFile.Save(src.Doc, path);
        var lots = new LotsFile();
        var lot = new Lot { Id = LotsData.NewId(), Kind = Lot.Powder, Product = "Powder X", Number = "L-1" };
        lots.Lots.Add(lot);
        foreach (var s in MeasuredSpread.Strings(src.Doc).Where(s => s.Sheet == "Insights"))
            LotsData.Tag(lots, src.Link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg, Lot.Powder, lot.Id);
        sheet.Store.Write(LotsData.Kind, lots);
        return (path, lot.Id);
    }

    [Fact]
    public void Reading_the_patterns_changes_no_load_and_writes_no_side_file_and_each_pattern_links_its_loads()
    {
        var sheet = new Sheet();
        var (path, lotId) = SavedWithLot(sheet, 4);
        sheet.Paths = [path, Path.Combine(TestHome.NewFolder("insights-gone"), "gone.grtload")];
        byte[] load = File.ReadAllBytes(path);
        var before = Directory.GetFiles(sheet.Store.Folder).Select(f => (f, File.ReadAllBytes(f))).ToList();
        var vm = sheet.Vm;
        vm.Open(UnitSet.Metric);
        Assert.False(vm.Running);
        Assert.NotNull(vm.Result);
        Assert.Equal(load, File.ReadAllBytes(path));
        Assert.Equal(before.Select(b => b.f), Directory.GetFiles(sheet.Store.Folder));
        Assert.All(before, b => Assert.Equal(b.Item2, File.ReadAllBytes(b.f)));

        var lotItem = vm.Result!.Items.Single(i => i.Kind == InsightKind.Lot);
        Assert.Equal(lotId, lotItem.Group);
        Assert.Equal(4, lotItem.Strings);
        var card = vm.Offsets.Single(c => c.Kind == Loc.T("Insights.KindLot"));
        Assert.Equal(LotsData.Title(LotsData.Find(SideStore.ReadOne(LotsData.Kind, sheet.Store.PathOf(LotsData.Name))!, lotId)!, ""), card.Title);
        Assert.Contains(Loc.F("Insights.StringsCount", 4), card.Backing);
        Assert.Contains(Loc.F("Insights.ShotsCount", 16), card.Backing);
        Assert.Contains(Loc.F("Insights.UnreadCount", 1), vm.Summary);
        // the loads behind it open in a tab; the sheet closes first
        Assert.Equal(path, card.Loads.Single().Path);
        card.Loads.Single().OpenCommand.Execute(null);
        Assert.False(vm.IsOpen);
        Assert.Equal([path], sheet.Opened);
        Assert.Equal(load, File.ReadAllBytes(path));
        Assert.Contains(vm.Summary, sheet.Said);
    }

    [Fact]
    public void Too_few_to_tell_is_shown_on_every_card_whose_data_is_thin()
    {
        var sheet = new Sheet();
        var (path, _) = SavedWithLot(sheet, 2);
        sheet.Paths = [path];
        sheet.Vm.Open(UnitSet.Imperial);
        var cards = sheet.Vm.Offsets.Concat(sheet.Vm.Temperature).Concat(sheet.Vm.Wear).ToList();
        Assert.NotEmpty(cards);
        foreach (var (card, item) in cards.Zip(sheet.Vm.Result!.Items))
        {
            Assert.Equal(item.Verdict == InsightVerdict.TooFew, card.TooFew);
            if (card.TooFew) Assert.Equal(Loc.T("Insights.TooFew"), card.Verdict);
            Assert.Contains(card.Verdict, card.Spoken);
        }
        Assert.Contains(cards, c => c.TooFew);
        Assert.Equal(Loc.F("Insights.ThinRule", Insights.MinStrings, Insights.MinShots, Format.Number(9, 0), Format.Label(RangeDays.TemperatureUnit(UnitSet.Imperial)),
            Format.Number(Insights.MinRoundSpan, 0)), sheet.Vm.ThinRule);
        // imperial: the offset in the user's velocity unit
        Assert.Contains(Format.Label(UnitSet.Imperial.Result(Quantity.Velocity)), cards[0].Value);
    }

    [Fact]
    public async Task A_late_result_after_the_sheet_closed_is_dropped_and_a_cancel_says_nothing_was_changed()
    {
        var sheet = new Sheet();
        var (path, _) = SavedWithLot(sheet, 3);
        sheet.Paths = [path];
        var vm = sheet.Vm;
        var tcs = new TaskCompletionSource<InsightsResult>();
        Func<InsightsResult>? held = null;
        vm.RunWork = work => { held = work; return tcs.Task; };
        vm.IsOpen = true;
        var reading = vm.Read();
        Assert.True(vm.Running);
        var late = held!();     // the work finished just as the sheet was closed
        Assert.NotEmpty(late.Items);
        vm.Close();
        tcs.SetResult(late);
        await reading;
        Assert.Null(vm.Result);
        Assert.Empty(vm.Offsets);
        Assert.False(vm.IsOpen);
        Assert.False(vm.Running);

        tcs = new TaskCompletionSource<InsightsResult>();
        vm.IsOpen = true;
        reading = vm.Read();
        vm.Cancel();
        tcs.SetCanceled(TestContext.Current.CancellationToken);
        await reading;
        Assert.Null(vm.Result);
        Assert.Equal(Loc.T("Insights.Cancelled"), vm.Note);
        Assert.False(vm.Running);
    }

    [Fact]
    public void The_search_box_opens_the_patterns_and_escape_closes_them()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-insights"));
        shell.Insights.Store = () => store;
        shell.Insights.RunWork = work => Task.FromResult(work());
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Insights.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("Insights.Title")).Run();
        Assert.True(shell.Insights.IsOpen);
        Assert.True(shell.AnyOverlay);
        Assert.Equal(Loc.T("Insights.NoData"), shell.Insights.Summary);
        Assert.False(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Insights.IsOpen);
        Assert.Empty(Directory.GetFiles(store.Folder));
    }

    // ── the words ──────────────────────────────────────────────────────────────────────────────────────────────

    static string LangDir()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        Assert.NotNull(d);
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    [Fact]
    public void Every_language_has_the_insights_words_in_one_run_with_the_same_placeholders_and_no_CUP_or_GRT_and_en_has_no_advice_words()
    {
        string dir = LangDir();
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, "en.json")))!;
        var keys = en.Keys.Where(k => k.StartsWith("Insights.", StringComparison.Ordinal)).ToList();
        Assert.Equal(56, keys.Count);
        Assert.DoesNotContain(keys, k => Regex.IsMatch(en[k], @"\b(safe|best|recommend\w*|optimal|ideal|should)\b", RegexOptions.IgnoreCase));
        Assert.Contains("not load advice", en["Insights.NotAdvice"], StringComparison.Ordinal);
        Assert.Contains("never changes a load", en["Insights.NotAdvice"], StringComparison.Ordinal);
        Assert.Equal("Too few to tell.", en["Insights.TooFew"]);
        foreach (var k in keys.Where(k => k.EndsWith("Count", StringComparison.Ordinal) || k == "Insights.LoadsRead"))
            Assert.EndsWith(": {0}", en[k], StringComparison.Ordinal);
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            var order = lang.Keys.ToList();
            int at = order.IndexOf(keys[0]);
            Assert.True(at >= 0, Path.GetFileName(file));
            Assert.Equal(keys, order.Skip(at).Take(keys.Count));
            foreach (var k in keys)
            {
                Assert.True(lang.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.Equal(Regex.Matches(en[k], @"\{\d+\}").Select(m => m.Value).Order(), Regex.Matches(v!, @"\{\d+\}").Select(m => m.Value).Order());
                Assert.DoesNotMatch(@"\bCUP\b|\bGRT\b", v!);
            }
            if (!file.EndsWith("en.json", StringComparison.Ordinal))
            {
                Assert.NotEqual(en["Insights.Intro"], lang["Insights.Intro"]);
                Assert.NotEqual(en["Insights.TooFew"], lang["Insights.TooFew"]);
            }
        }
    }
}
