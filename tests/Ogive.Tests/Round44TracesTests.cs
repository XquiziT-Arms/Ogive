using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Controls;
using Ogive.Core.Store;
using Ogive.Features.Traces;
using Xunit;

namespace Ogive.Tests;

/// <summary>strain-gauge pressure traces. A CSV export is read within limits and mapped by the user,
/// the trace is drawn over GMP's own pressure–time curve (its <c>Interior.Run</c> / <c>LadderDriver.RunAt</c>, to the last
/// digit) aligned at shot start, peak timing and shape are compared, and traces are kept per load in pressure-traces.json.
/// A trace is never shown as a pressure. Every trace here is MADE UP for the test: no real or private trace data.</summary>
[Collection("Language")]
public class Round44TracesTests
{
    // ── made-up traces ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A MADE-UP strain-gauge trace: a flat zero, then a smooth pulse peaking about <paramref name="peakUs"/> after
    /// it starts, with a little seeded noise; time in µs at 1 MHz.</summary>
    static (double[] TimeUs, double[] Reading) MadeUp(double height = 1.0, double peakUs = 450, int rows = 3000, double zero = 0.02, int seed = 7)
    {
        var rnd = new Random(seed);
        var t = new double[rows];
        var r = new double[rows];
        const double startUs = 300;
        for (int i = 0; i < rows; i++)
        {
            t[i] = i;
            double x = (i - startUs) / peakUs;
            double pulse = x <= 0 ? 0 : Math.Pow(x, 3) * Math.Exp(3 * (1 - x));   // peaks at 1 when x = 1
            r[i] = zero + height * pulse + (rnd.NextDouble() - 0.5) * 0.002;
        }
        return (t, r);
    }

    static string MadeUpCsv(double height = 1.0, double peakUs = 450, int rows = 3000, int seed = 7)
    {
        var (t, r) = MadeUp(height, peakUs, rows, seed: seed);
        var sb = new StringBuilder("# MADE-UP test trace, not a measurement\n# Sample rate: 1 MHz\n\nTime (us),CH1 (mV)\n");
        for (int i = 0; i < t.Length; i++) sb.Append(t[i].ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(r[i].ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        return sb.ToString();
    }

    static string WriteCsv(string text, string name = "made-up trace.csv")
    {
        string path = Path.Combine(TestHome.NewFolder("traces-csv"), name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>A GMP example that holds no measured trace of its own (the validation loads 000, 001 and 098 do; they are
    /// only run here, never used as trace data).</summary>
    static string Example => GmpLoads.Examples[2];

    static int _copies;
    static LoadSession OpenCopy()
    {
        string path = Path.Combine(TestHome.NewFolder("traces-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(Example), path);
        return LoadSession.Open(path);
    }

    // ── CSV import ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_comma_export_with_a_preamble_is_read_and_the_guess_picks_time_in_microseconds_and_the_channel()
    {
        var t = TraceCsv.Parse(MadeUpCsv(), "made-up.csv");
        Assert.Equal(',', t.Delimiter);
        Assert.False(t.DecimalComma);
        Assert.Equal(["Time (us)", "CH1 (mV)"], t.Headers);
        Assert.Equal(3000, t.Rows);
        Assert.False(t.Truncated);
        var g = TraceCsv.Guess(t);
        Assert.Equal((0, TraceTimeUnit.Microseconds, 1), (g.TimeColumn, g.TimeUnit, g.ReadingColumn));
        var s = TraceCsv.Apply(t, g);
        Assert.True(s.Thinned);
        Assert.Equal(3000, s.RawCount);
        Assert.True(s.TimeMs.Length <= TraceCsv.MaxPoints);
        Assert.Equal(0, s.TimeMs[0]);
        Assert.InRange(s.TimeMs[^1], 2.99, 2.999);
        Assert.Equal(t.Columns[1].Max(), s.Reading.Max(), 5);   // the peak is kept through thinning
    }

    [Fact]
    public void Semicolons_with_a_decimal_comma_tabs_spaces_quotes_and_a_byte_order_mark_all_read()
    {
        var semi = TraceCsv.Parse("Zeit [ms];Dehnung\n0,000;0,10\n0,001;0,20\n0,002;0,35\n0,003;0,30\n", "x");
        Assert.Equal((';', true, 4), (semi.Delimiter, semi.DecimalComma, semi.Rows));
        Assert.Equal(0.35, semi.Columns[1][2]);
        Assert.Equal(TraceTimeUnit.Milliseconds, TraceCsv.Guess(semi).TimeUnit);

        var tab = TraceCsv.Parse("made-up\tpreamble line\nt\tv\n0\t1\n1\t2\n2\t3\n", "x");
        Assert.Equal(('\t', 3), (tab.Delimiter, tab.Rows));
        Assert.Equal(["t", "v"], tab.Headers);

        var spaces = TraceCsv.Parse("  0.0   1.5\n  1e-6  1.6\n  2e-6  1.9\n", "x");
        Assert.Equal((' ', 3), (spaces.Delimiter, spaces.Rows));
        Assert.Equal(TraceTimeUnit.Seconds, TraceCsv.Guess(spaces).TimeUnit);

        var quoted = TraceCsv.Parse("\"Time, s\",\"Signal \"\"A\"\"\"\n\"0\",\"0.1\"\n\"0.001\",\"0.2\"\n\"0.002\",\"0.3\"\n", "x");
        Assert.Equal(["Time, s", "Signal \"A\""], quoted.Headers);
        Assert.Equal(3, quoted.Rows);

        string path = Path.Combine(TestHome.NewFolder("traces-bom"), "bom.csv");
        File.WriteAllBytes(path, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(MadeUpCsv(rows: 50))]);
        var bom = TraceCsv.Read(path);
        Assert.Equal("Time (us)", bom.Headers[0]);   // no BOM left on the first name
        Assert.Equal("bom.csv", bom.FileName);
    }

    [Fact]
    public void A_single_column_needs_a_sample_interval()
    {
        var sb = new StringBuilder("reading\n");
        for (int i = 0; i < 40; i++) sb.Append(Math.Sin(i / 10.0).ToString(CultureInfo.InvariantCulture)).Append('\n');
        var t = TraceCsv.Parse(sb.ToString(), "x");
        Assert.Single(t.Columns);
        var g = TraceCsv.Guess(t);
        Assert.Equal((-1, 0), (g.TimeColumn, g.ReadingColumn));
        var ex = Assert.Throws<TraceFileException>(() => TraceCsv.Apply(t, g with { SampleIntervalUs = double.NaN }));
        Assert.Equal("Traces.Csv.Interval", ex.Key);
        var s = TraceCsv.Apply(t, g with { SampleIntervalUs = 2 });
        Assert.Equal(40, s.TimeMs.Length);
        Assert.Equal(0.078, s.TimeMs[^1], 12);
    }

    [Fact]
    public void Files_that_cannot_be_a_trace_say_why()
    {
        Assert.Equal("Traces.Csv.NoNumbers", Assert.Throws<TraceFileException>(() => TraceCsv.Parse("just words\nno numbers here\n", "x")).Key);
        Assert.Equal("Traces.Csv.NoNumbers", Assert.Throws<TraceFileException>(() => TraceCsv.Parse("", "x")).Key);
        string wide = string.Join("\n", Enumerable.Range(0, 5).Select(r => string.Join(",", Enumerable.Range(0, 40).Select(c => r + c))));
        Assert.Equal("Traces.Csv.TooManyColumns", Assert.Throws<TraceFileException>(() => TraceCsv.Parse(wide, "x")).Key);
        var few = TraceCsv.Parse("t,v\n0,1\n1,2\n2,3\n3,4\n", "x");
        Assert.Equal("Traces.Csv.TooFew", Assert.Throws<TraceFileException>(() => TraceCsv.Apply(few, TraceCsv.Guess(few))).Key);
        var t = TraceCsv.Parse(MadeUpCsv(rows: 30), "x");
        Assert.Equal("Traces.Csv.PickColumns", Assert.Throws<TraceFileException>(() => TraceCsv.Apply(t, new(0, TraceTimeUnit.Microseconds, 1, 0))).Key);
        Assert.Equal("Traces.Csv.PickColumns", Assert.Throws<TraceFileException>(() => TraceCsv.Apply(t, new(0, TraceTimeUnit.Microseconds, 1, 7))).Key);
    }

    [Fact]
    public void Rows_with_no_number_or_a_time_going_back_are_dropped_and_counted()
    {
        var sb = new StringBuilder("t,v\n");
        for (int i = 0; i < 20; i++) sb.Append(i).Append(',').Append(i % 7).Append('\n');
        sb.Append("5,9\n");          // time going back
        sb.Append("21,abc\n");       // not a number: a skipped line
        sb.Append("22,NaN\n");
        var t = TraceCsv.Parse(sb.ToString(), "x");
        Assert.Equal(2, t.SkippedLines);
        var s = TraceCsv.Apply(t, new(0, TraceTimeUnit.Microseconds, 1, 1));
        Assert.Equal(1, s.Dropped);
        Assert.Equal(20, s.TimeMs.Length);
    }

    [Fact]
    public void A_file_over_the_size_limit_is_refused_before_it_is_read_and_a_long_one_is_cut_at_the_row_limit()
    {
        string big = Path.Combine(TestHome.NewFolder("traces-big"), "big.csv");
        using (var fs = File.Create(big)) fs.SetLength(TraceCsv.MaxBytes + 1);
        var e = Assert.ThrowsAny<IOException>(() => TraceCsv.Read(big));
        Assert.IsNotType<TraceFileException>(e);

        var sb = new StringBuilder(TraceCsv.MaxRows * 9);
        for (int i = 0; i <= TraceCsv.MaxRows + 10; i++) sb.Append(i).Append(",1\n");
        var t = TraceCsv.Parse(sb.ToString(), "x");
        Assert.True(t.Truncated);
        Assert.Equal(TraceCsv.MaxRows, t.Rows);

        string line = new string('1', TraceCsv.MaxLine + 5);
        var odd = TraceCsv.Parse($"{line}\n0,1\n1,2\n2,3\n", "x");   // the long line is never split
        Assert.Equal(3, odd.Rows);
    }

    [Fact]
    public void Thinning_keeps_the_highest_reading_and_at_most_the_limit()
    {
        foreach (int n in new[] { 1501, 1600, 5000, 77777 })
        {
            var t = Enumerable.Range(0, n).Select(i => (double)i).ToArray();
            var r = Enumerable.Range(0, n).Select(i => i == n / 3 + 1 ? 10.0 : 1.0).ToArray();
            var (tt, rr) = TraceCsv.Thin(t, r, TraceCsv.MaxPoints);
            Assert.True(tt.Length <= TraceCsv.MaxPoints, $"{n}: {tt.Length}");
            Assert.Equal(10.0, rr.Max());
            Assert.Contains(n / 3 + 1.0, tt);
            Assert.True(tt.Zip(tt.Skip(1)).All(p => p.Second > p.First));
        }
        Assert.Equal(123.457, TraceCsv.Round6(123.4567));
        Assert.Equal(1.23457e-7, TraceCsv.Round6(1.234567e-7));
    }

    [Fact]
    public void Time_units_come_from_the_name_or_else_the_span()
    {
        Assert.Equal(TraceTimeUnit.Microseconds, TraceCsv.UnitOf("Time [µs]", [0, 1]));
        Assert.Equal(TraceTimeUnit.Microseconds, TraceCsv.UnitOf("t (us)", [0, 1]));
        Assert.Equal(TraceTimeUnit.Milliseconds, TraceCsv.UnitOf("Zeit ms", [0, 1000]));
        Assert.Equal(TraceTimeUnit.Seconds, TraceCsv.UnitOf("Time (s)", [0, 1000]));
        Assert.Equal(TraceTimeUnit.Seconds, TraceCsv.UnitOf("x", [0, 0.003]));
        Assert.Equal(TraceTimeUnit.Milliseconds, TraceCsv.UnitOf("x", [0, 3]));
        Assert.Equal(TraceTimeUnit.Microseconds, TraceCsv.UnitOf("x", [0, 3000]));
    }

    // ── aligning and comparing ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_trace_is_placed_where_it_last_rises_through_the_start_share_and_read_relative_to_its_own_zero()
    {
        // MADE-UP: zero 0.5 to t = 1 ms, a straight rise to 1.5 at t = 2 ms, a straight fall to 0.5 at t = 4 ms
        var t = Enumerable.Range(0, 501).Select(i => i * 0.01).ToArray();
        var r = t.Select(x => x < 1 ? 0.5 : x <= 2 ? 0.5 + (x - 1) : Math.Max(0.5, 1.5 - (x - 2) / 2)).ToArray();
        var rel = PressureTrace.Relative(r)!.Value;
        Assert.Equal(0.5, rel.Zero);
        Assert.Equal(200, rel.Peak);
        Assert.Equal(1.0, PressureTrace.Amplitude(r)!.Value, 12);
        var (line, risen) = PressureTrace.Align(t, r, 0.05)!.Value;
        Assert.False(risen);
        Assert.Equal(2 - 1.05, line.TimeMs[200], 9);
        Assert.Equal(100, line.Percent[200], 9);
        Assert.Equal(0, line.Percent[0], 9);
        var shape = PressureTrace.Shape(line);
        Assert.Equal(0.95, shape.PeakTimeMs, 9);
        Assert.Equal(0.8, shape.RiseMs, 9);    // 10 % to 90 %
        Assert.Equal(1.5, shape.HalfWidthMs, 9);   // 1.5 ms to 3.0 ms

        Assert.Null(PressureTrace.Relative(Enumerable.Repeat(2.0, 50).ToArray()));          // flat
        Assert.Null(PressureTrace.Relative([5, 4, 3, 2, 1, 0, -1, -2, -3]));               // peak at the first sample
        // MADE-UP: an export that starts with the rise under way: shot start is its first sample, and it says so
        var rt = Enumerable.Range(0, 101).Select(i => 2 + i * 0.01).ToArray();
        var rr = rt.Select(x => x <= 2.5 ? 0.3 + (x - 2) : 0.8 - (x - 2.5)).ToArray();
        var already = PressureTrace.Align(rt, rr, 0.05)!.Value;
        Assert.True(already.StartedRisen);
        Assert.Equal(0, already.Line.TimeMs[0]);
    }

    [Fact]
    public void GMPs_own_curve_laid_over_itself_differs_by_nothing()
    {
        using var s = OpenCopy();
        var sim = Simulation.Run(s.Doc.Snapshot(), new Settings());
        Assert.True(sim.HasNumbers);
        // MADE-UP "trace": GMP's own curve with a flat zero in front of it
        int lead = sim.Result.PointIdxPmax + 60;   // more flat zero than the baseline share of the samples before the peak
        var time = Enumerable.Range(0, lead).Select(i => -1 + i * (0.99 / lead)).Concat(sim.TimeMs).ToArray();
        var reading = Enumerable.Repeat(0.0, lead).Concat(sim.PressureBar).ToArray();
        var c = PressureTrace.Compare(time, reading, sim)!;
        // GMP's run repeats a time (its first two points both sit at shot start, the pressure stepping up between them), which
        // a line between samples cannot follow exactly: a hair of difference is left, nothing more
        Assert.Equal(sim.TimeMs[0], sim.TimeMs[1]);
        Assert.True(c.ShapeDifferencePct < 0.1, $"{c.ShapeDifferencePct}");
        Assert.True(Math.Abs(c.PeakTimeDifferenceMs) < 1e-9, $"{c.PeakTimeDifferenceMs}");
        Assert.False(c.StartedRisen);
        Assert.Equal(sim.Result.MaxPressure, c.ModelPeakBar);
        Assert.True(c.Coverage > 0.99);

        // a made-up trace a third slower reads as different, and its peak comes late
        var slow = PressureTrace.Compare(time.Select(x => x * 1.3).ToArray(), reading, sim)!;
        Assert.True(slow.ShapeDifferencePct > 3, $"{slow.ShapeDifferencePct}");
        Assert.True(slow.PeakTimeDifferenceMs > 0);
        // twice as fast it ends before half the run: the timing is compared, the shape is not given a number
        var fast = PressureTrace.Compare(time.Select(x => x / 2).ToArray(), reading, sim)!;
        Assert.True(fast.Coverage < 0.5 && double.IsNaN(fast.ShapeDifferencePct), $"{fast.Coverage}");
        Assert.True(fast.PeakTimeDifferenceMs < 0);

        // a trace too short to cover half the run: timing yes, no shape number
        int cut = lead + sim.Result.PointIdxPmax + 2;
        var shortOne = PressureTrace.Compare(time.Take(cut).ToArray(), reading.Take(cut).ToArray(), sim);
        Assert.NotNull(shortOne);
        Assert.True(shortOne!.Coverage < 0.5 ? double.IsNaN(shortOne.ShapeDifferencePct) : double.IsFinite(shortOne.ShapeDifferencePct));
    }

    // ── GMP first: the model curve is GMP's own run, to the last digit ──────────────────────────────────────────────

    [Fact]
    public void The_model_curve_is_GMPs_Interior_Run_to_the_last_digit()
    {
        using var s = OpenCopy();
        var doc = s.Doc.Snapshot();
        var gmp = Interior.Run(doc, new Settings());
        var line = PressureTrace.ModelLine(Simulation.Run(doc, new Settings()))!;
        Assert.Equal(gmp.Points.Count, line.TimeMs.Length);
        for (int i = 0; i < gmp.Points.Count; i++)
        {
            Assert.Equal(gmp.Points[i].time, line.TimeMs[i]);
            Assert.Equal(gmp.Points[i].pressure / gmp.MaxPressure * 100, line.Percent[i]);
        }
        Assert.Equal(gmp.PointIdxPmax, line.PeakIndex);
        Assert.Equal(100, line.Percent[line.PeakIndex], 9);
    }

    [Fact]
    public void A_trace_with_a_charge_is_set_against_GMPs_ladder_step_at_that_charge_to_the_last_digit()
    {
        using var s = OpenCopy();
        var doc = s.Doc.Snapshot();
        double kg = Simulation.Run(doc, new Settings()).ChargeKg * 0.97;
        var gmp = LadderDriver.RunAt(doc, new Settings(), kg);
        var (t, r) = MadeUp();
        var timeMs = t.Select(x => x / 1000).ToArray();
        var run = TracesRun.Of(doc, new Settings(), timeMs, r, kg, []);
        Assert.Equal(kg, run.Simulation.ChargeKg);
        var line = run.Comparison!.Model;
        Assert.Equal(gmp.Points.Count, line.TimeMs.Length);
        for (int i = 0; i < gmp.Points.Count; i++)
        {
            Assert.Equal(gmp.Points[i].time, line.TimeMs[i]);
            Assert.Equal(gmp.Points[i].pressure / gmp.MaxPressure * 100, line.Percent[i]);
        }
        Assert.Equal(gmp.MaxPressure, run.Comparison.ModelPeakBar);
        Assert.Equal(gmp.PointIdxPmax, line.PeakIndex);
        // with no charge: the load as it is, through Interior.Run
        var asIs = TracesRun.Of(doc, new Settings(), timeMs, r, 0, []);
        Assert.Equal(Interior.Run(doc, new Settings()).MaxPressure, asIs.Comparison!.ModelPeakBar);
    }

    [Fact]
    public void The_trend_sets_each_traces_change_beside_GMPs_change_from_the_lowest_charge()
    {
        using var s = OpenCopy();
        var doc = s.Doc.Snapshot();
        double kg = Simulation.Run(doc, new Settings()).ChargeKg;
        double ToMs(double us) => us / 1000;
        var a = MadeUp(1.0, seed: 1);
        var b = MadeUp(1.2, peakUs: 420, seed: 2);
        var c = (TimeUs: a.TimeUs, Reading: Enumerable.Repeat(0.02, a.TimeUs.Length).ToArray());   // flat: left out
        var traces = new[]
        {
            ("b", "B made up", kg, b.TimeUs.Select(ToMs).ToArray(), b.Reading),
            ("a", "A made up", kg * 0.96, a.TimeUs.Select(ToMs).ToArray(), a.Reading),
            ("c", "C flat", kg * 0.9, c.TimeUs.Select(ToMs).ToArray(), c.Reading),
            ("d", "D no charge", 0.0, a.TimeUs.Select(ToMs).ToArray(), a.Reading),
        };
        var runs = 0;
        var rows = PressureTrace.Trend(traces, x => { runs++; return Simulation.RunAt(doc, new Settings(), x); });
        Assert.Equal(["a", "b"], rows.Select(r => r.Id));
        Assert.True(rows[0].Reference);
        Assert.Equal(0, rows[0].MeasuredChange, 12);
        Assert.Equal(0, rows[0].ModelChange, 12);
        Assert.InRange(rows[1].MeasuredChange, 0.19, 0.21);
        double gLo = LadderDriver.RunAt(doc, new Settings(), kg * 0.96).MaxPressure, gHi = LadderDriver.RunAt(doc, new Settings(), kg).MaxPressure;
        Assert.Equal(gHi / gLo - 1, rows[1].ModelChange);
        Assert.Equal(gHi, rows[1].ModelPeakBar);
        Assert.True(rows[1].MeasuredPeakTimeMs < rows[0].MeasuredPeakTimeMs);
        Assert.Equal(2, runs);   // one run a charge
        Assert.Empty(PressureTrace.Trend(traces.Take(1), x => Simulation.RunAt(doc, new Settings(), x)));
    }

    // ── the side file ───────────────────────────────────────────────────────────────────────────────────────────────

    static TraceRecord Rec(string id, int n = 20, double kg = 0.003) => new()
    {
        Id = id, Name = "made up " + id, Source = "made-up.csv", Imported = "2026-12-06", ChargeKg = kg,
        TimeMs = [.. Enumerable.Range(0, n).Select(i => i * 0.01)], Reading = [.. Enumerable.Range(0, n).Select(i => (double)(i % 9))],
    };

    [Fact]
    public void Tidy_keeps_only_usable_traces_within_the_limits_with_unique_ids()
    {
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("C", "B", "P", "a"));
        var f = new PressureTraceFile
        {
            Loads =
            [
                new() { Load = link, Traces = [Rec("x"), Rec("x"), Rec("short", n: 5), null!, new TraceRecord { Id = "back", TimeMs = [0, 1, 1, 2, 3, 4, 5, 6], Reading = [1, 2, 3, 4, 5, 6, 7, 8] }] },
                new() { Load = new LoadLink { Path = "" }, Traces = [Rec("nopath")] },
                null!,
            ],
        };
        f.Loads[0].Traces[0].Name = new string('n', 300);
        f.Loads[0].Traces[0].ChargeKg = 5;
        f.Loads[0].Traces[0].Imported = "yesterday";
        f.Loads[0].Traces[0].Source = "/private/folder/made-up.csv";
        PressureTraces.Tidy(f);
        var l = Assert.Single(f.Loads);
        Assert.Equal(2, l.Traces.Count);
        Assert.Equal(2, l.Traces.Select(t => t.Id).Distinct().Count());
        Assert.Equal(PressureTraces.MaxName, l.Traces[0].Name.Length);
        Assert.Equal(0, l.Traces[0].ChargeKg);
        Assert.Equal("", l.Traces[0].Imported);
        Assert.Equal("made-up.csv", l.Traces[0].Source);   // the file's name only, never its folder

        var many = new PressureTraceFile { Loads = [new() { Load = link, Traces = [.. Enumerable.Range(0, 40).Select(i => Rec("t" + i))] }] };
        PressureTraces.Tidy(many);
        Assert.Equal(PressureTraces.MaxPerLoad, many.Loads[0].Traces.Count);
    }

    [Fact]
    public void A_moved_load_keeps_its_traces_and_a_copy_gets_its_own()
    {
        var id = new LoadIdentity("6.5 Made Up", "B", "P", "load");
        var old = LoadLinks.Of("/old/load.grtload", id);
        var f = new PressureTraceFile { Loads = [new() { Load = old, Traces = [Rec("one")] }] };
        var moved = LoadLinks.Of("/new/load.grtload", id);
        Assert.Same(f.Loads[0], PressureTraces.LoadOf(f, moved));   // by identity

        var r = PressureTraces.For(f, moved, _ => false);   // the old file is gone: moved
        Assert.Single(f.Loads);
        Assert.Equal("/new/load.grtload", r.Load.Path);

        var copyLink = LoadLinks.Of("/copy/load.grtload", id);
        var c = PressureTraces.For(f, copyLink, _ => true);   // the old file is still there: a copy
        Assert.Equal(2, f.Loads.Count);
        Assert.Equal("/copy/load.grtload", c.Load.Path);
        Assert.NotEqual(r.Traces[0].Id, c.Traces[0].Id);
        Assert.Equal(r.Traces[0].Reading, c.Traces[0].Reading);
        Assert.NotSame(r.Traces[0].Reading, c.Traces[0].Reading);

        var other = LoadLinks.Of("/x/other.grtload", new LoadIdentity("Other", "B", "P", "other"));
        Assert.Null(PressureTraces.LoadOf(f, other));
        PressureTraces.For(f, other);
        Assert.Equal(3, f.Loads.Count);
        Assert.Equal(2, PressureTraces.Count(f));
    }

    // ── the sheet ───────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly TracesViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(LoadSession? load, SideStore? store = null, bool open = true)
        {
            Loc.Use("en");
            Load = load;
            Store = store ?? new SideStore(TestHome.NewFolder("traces-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.RunWork = work => Task.FromResult(work());
            Vm.ReadWork = work => Task.FromResult(work());
            if (open) Vm.Open(UnitSet.Metric);
        }
        public LoadTraces? Stored => SideStore.ReadOne(PressureTraces.Kind, Store.PathOf(PressureTraces.Name)) is { } f && Load != null && LoadLinks.For(Load) is { } link
            ? PressureTraces.LoadOf(f, link) : null;
        public string Charge(double kg) => Format.Editable(Format.Charge(kg, UnitSet.Metric));
        public async Task Import(string csv, string name, double kg)
        {
            await Vm.ImportFrom(WriteCsv(csv, name));
            Assert.True(Vm.IsImporting, string.Join(" | ", Problems));
            Vm.ImportCharge = kg > 0 ? Charge(kg) : "";
            Assert.True(Vm.CanAdd);
            Vm.AddTrace();
        }
        public void Dispose() { Vm.Close(); Load?.Dispose(); }
    }

    [Fact]
    public async Task A_trace_is_brought_in_mapped_kept_with_the_load_and_drawn_over_GMPs_curve()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.True(vm.HasLoad);
        Assert.True(vm.HasNoTraces);
        Assert.Equal("", vm.LoadNote);

        await vm.ImportFrom(WriteCsv(MadeUpCsv(), "made-up shot 1.csv"));
        Assert.True(vm.IsImporting);
        Assert.True(vm.HasDraft);
        Assert.Equal("made-up shot 1", vm.ImportName);
        Assert.Equal(1, vm.ReadingPick!.Index);
        Assert.Equal(0, vm.TimePick!.Index);
        Assert.True(vm.UnitChoices.Single(u => u.On).Unit == TraceTimeUnit.Microseconds);
        Assert.StartsWith(Loc.F("Traces.ImportInfo", Format.Number(3000, 0), Format.Number(2, 0)), vm.ImportInfo);
        Assert.NotNull(vm.Preview.Measured);
        Assert.Null(vm.Preview.Model);
        Assert.Contains("thinned", vm.ImportNote);

        // a wrong mapping says so and cannot be added; the right one can
        vm.Map(1, TraceTimeUnit.Microseconds, 1);
        Assert.True(vm.HasImportProblem);
        Assert.False(vm.CanAdd);
        vm.Map(0, TraceTimeUnit.Milliseconds, 1);
        Assert.Contains("ms", vm.ImportNote);   // 3 s of shot: the span is pointed out
        vm.Map(0, TraceTimeUnit.Microseconds, 1);
        Assert.False(vm.HasImportProblem);

        double kg = Simulation.Run(sheet.Load!.Doc.Snapshot(), new Settings()).ChargeKg;
        vm.ImportCharge = "lots";
        Assert.True(vm.ImportChargeBad);
        Assert.False(vm.CanAdd);
        vm.ImportCharge = sheet.Charge(kg);
        vm.AddTrace();
        Assert.False(vm.IsImporting);
        Assert.Contains(sheet.Said, s => s.Contains("made-up shot 1"));
        var stored = Assert.Single(sheet.Stored!.Traces);
        Assert.Equal("made-up shot 1", stored.Name);
        Assert.Equal("made-up shot 1.csv", stored.Source);
        Assert.Equal("CH1 (mV)", stored.ReadingLabel);
        Assert.True(stored.TimeMs.Count <= TraceCsv.MaxPoints);
        Assert.Equal(stored.Id, vm.Selected);

        // the overlay: GMP's run at the trace's charge, the trace never shown as a pressure
        Assert.True(vm.HasCompare, vm.CompareNote);
        Assert.NotNull(vm.Chart.Measured);
        Assert.NotNull(vm.Chart.Model);
        var peak = vm.CompareLines[0];
        Assert.Equal("relative reading only", peak.Measured);
        Assert.Contains("(model estimate)", peak.Model);
        Assert.Contains(Format.Label(UnitSet.Metric.Result(Quantity.Pressure)), peak.Model);
        Assert.Equal(LadderDriver.RunAt(sheet.Load.Doc.Snapshot(), new Settings(), stored.ChargeKg).MaxPressure, vm.Comparison!.ModelPeakBar);
        Assert.Contains(Format.Charge(stored.ChargeKg, UnitSet.Metric), vm.RunText);
        Assert.False(vm.HasTrend);
        Assert.Equal(Loc.T("Traces.TrendNeedsTwo"), vm.TrendNote);

        // a second trace at a lower charge: the trend
        await sheet.Import(MadeUpCsv(0.9, 470, seed: 11), "made-up shot 2.csv", kg * 0.97);
        Assert.Equal(2, vm.Items.Count);
        Assert.True(vm.HasTrend, vm.TrendNote);
        Assert.Equal(2, vm.TrendLines.Count);
        Assert.True(vm.TrendLines[0].Reference);
        Assert.Equal("made-up shot 2", vm.TrendLines[0].Name);

        // undo takes the second trace away, redo brings it back
        Assert.True(vm.CanUndo);
        vm.Undo();
        Assert.Single(vm.Items);
        Assert.Single(sheet.Stored!.Traces);
        vm.Redo();
        Assert.Equal(2, vm.Items.Count);

        // the boxes: one undo step, a charge that does not read stays as typed and keeps the sheet open
        vm.Items[0].SelectCommand.Execute(null);
        Assert.Equal(sheet.Stored!.Traces[0].Id, vm.Selected);
        vm.NameText = "made-up renamed";
        vm.NoteText = "made-up note";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.Equal(("made-up renamed", "made-up note"), (sheet.Stored!.Traces[0].Name, sheet.Stored.Traces[0].Note));
        vm.ChargeText = "−3";
        Assert.True(vm.ChargeBad);
        vm.Close();
        Assert.True(vm.IsOpen);
        vm.ChargeText = "";
        Assert.True(vm.Commit());
        Assert.Equal(0, sheet.Stored!.Traces[0].ChargeKg);
        Assert.Equal(Loc.T("Traces.RunAsIs"), vm.RunText);

        // delete
        vm.Items[0].DeleteCommand.Execute(null);
        Assert.Single(vm.Items);
        Assert.Single(sheet.Stored!.Traces);
        Assert.Contains(sheet.Said, s => s.Contains("made-up renamed"));
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public async Task A_late_run_never_writes_into_a_closed_sheet()
    {
        using var load = OpenCopy();
        var store = new SideStore(TestHome.NewFolder("traces-late"));
        using (var first = new Sheet(load, store))
        {
            await first.Import(MadeUpCsv(), "made-up late.csv", 0);
            first.Vm.Close();
            first.Load = null;   // kept open for the second sheet
        }
        var sheet = new Sheet(load, store, open: false);
        var pending = new List<(Func<TracesRun> Work, TaskCompletionSource<TracesRun> Done)>();
        sheet.Vm.RunWork = work => { var t = new TaskCompletionSource<TracesRun>(); pending.Add((work, t)); return t.Task; };
        sheet.Vm.Open(UnitSet.Metric);
        Assert.True(sheet.Vm.Running);
        sheet.Vm.Close();
        Assert.False(sheet.Vm.IsOpen);
        foreach (var (work, done) in pending) done.SetResult(work());
        await sheet.Vm.Computing;
        Assert.Null(sheet.Vm.Comparison);
        Assert.False(sheet.Vm.HasCompare);
        Assert.Same(TraceChartModel.Empty, sheet.Vm.Chart);
    }

    [Fact]
    public async Task An_unsaved_load_keeps_its_traces_loose_and_no_load_brings_nothing_in()
    {
        using (var sheet = new Sheet(LoadSession.New()))
        {
            Assert.Equal(Loc.T("Traces.NotSaved"), sheet.Vm.LoadNote);
            await sheet.Import(MadeUpCsv(), "made-up loose.csv", 0);
            Assert.Single(sheet.Vm.Items);
            Assert.False(sheet.Vm.CanUndo);
            Assert.False(File.Exists(sheet.Store.PathOf(PressureTraces.Name)) && SideStore.ReadOne(PressureTraces.Kind, sheet.Store.PathOf(PressureTraces.Name)) is { } f && PressureTraces.Count(f) > 0);
        }
        using (var none = new Sheet(null))
        {
            Assert.False(none.Vm.HasLoad);
            Assert.Equal(Loc.T("Traces.NoLoad"), none.Vm.LoadNote);
            await none.Vm.ImportFrom(WriteCsv(MadeUpCsv()));
            Assert.False(none.Vm.IsImporting);
            Assert.False(none.Vm.HasDraft);
        }
    }

    [Fact]
    public async Task A_file_that_is_not_a_trace_is_named_with_the_reason_and_nothing_changes()
    {
        using var sheet = new Sheet(OpenCopy());
        await sheet.Vm.ImportFrom(WriteCsv("made-up words only\nno numbers\n", "words.csv"));
        Assert.False(sheet.Vm.IsImporting);
        Assert.Equal(Loc.F("Traces.NotUsable", "words.csv", Loc.T("Traces.Csv.NoNumbers")), Assert.Single(sheet.Problems));
        await sheet.Vm.ImportFrom(Path.Combine(TestHome.NewFolder("traces-missing"), "gone.csv"));
        Assert.Equal(2, sheet.Problems.Count);
        Assert.Null(sheet.Stored);
    }

    // ── the words ───────────────────────────────────────────────────────────────────────────────────────────────────

    static string LangDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    static Dictionary<string, string> Lang(string file) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;

    [Fact]
    public void The_words_never_present_a_trace_as_a_pressure_never_advise_and_never_say_GRT_or_CUP()
    {
        var en = Lang(Path.Combine(LangDir(), "en.json")).Where(p => p.Key.StartsWith("Traces.", StringComparison.Ordinal)).ToList();
        Assert.True(en.Count > 90);
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        var unit = new Regex(@"\b(psi|kpsi|bar|MPa)\b", RegexOptions.IgnoreCase);
        foreach (var (k, v) in en)
        {
            Assert.False(banned.IsMatch(v), $"{k}: {v}");
            Assert.False(unit.IsMatch(v), $"{k}: {v}");
        }
        Assert.Contains("relative", Loc.T("Traces.RelativeNote"));
        var files = Directory.GetFiles(LangDir(), "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var d = Lang(file);
            Assert.True(d.ContainsKey("Store.Kind.pressure-traces"), file);
            foreach (var (k, v) in d.Where(p => p.Key.StartsWith("Traces.", StringComparison.Ordinal)))
            {
                Assert.DoesNotMatch(@"\bGRT\b", v);
                Assert.DoesNotMatch(@"\bCUP\b", v);
            }
        }
    }

    [Fact]
    public void Counts_take_the_colon_form_in_every_language()
    {
        string[] counts = ["Traces.Points", "Traces.ImportInfo", "Traces.SkippedLines", "Traces.Truncated", "Traces.Dropped", "Traces.LibraryFull"];
        foreach (var file in Directory.GetFiles(LangDir(), "*.json"))
        {
            var d = Lang(file);
            foreach (var k in counts)
                Assert.Matches(@"[:：]\s*\{0\}", d[k]);
        }
    }
}
