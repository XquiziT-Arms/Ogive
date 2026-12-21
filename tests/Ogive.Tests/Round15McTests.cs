using System.Diagnostics;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests;

/// <summary>Step A: the Monte Carlo core. Each sample is one plain run of GMP's engine on a changed copy of the
/// load; with every spread at zero it gives GMP's own numbers to the last digit.</summary>
public sealed class Round15McTests
{
    internal static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();

    internal static Settings Bnp1()
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("mc-bnp1"), "bnp1-powders.json"));
        return new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true, CompareGrt = true };
    }

    internal static McResult Mc(XDocument load, Settings s, McSpreads spreads, McOptions options, Action<int>? progress = null) =>
        MonteCarlo.Run(load, s, spreads, options, progress, TestContext.Current.CancellationToken);

    static long Bits(double d) => BitConverter.DoubleToInt64Bits(d);

    static void SameBits(double[] a, double[] b)
    {
        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++) Assert.Equal(Bits(a[i]), Bits(b[i]));
    }

    internal static readonly McSpreads All = new(new(true, 0.05 * UnitCatalog.Grain.Factor), new(true, 0.15e-6), new(true, 0.1 * UnitCatalog.Grain.Factor),
        new(true, 0.05e-3), new(true, 3));

    // ── parity with GMP ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every spread at zero (off, or on with an SD of 0): each sample is the load as it is, and gives GMP's own
    /// result (its Interior.Run, as the canvas runs the load) to the last digit, in both models.</summary>
    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Every_spread_at_zero_gives_GMPs_own_result_to_the_last_digit(string name)
    {
        var load = Xml(name);
        foreach (var settings in new[] { new Settings(), Bnp1() })
        {
            var gmp = Interior.Run(load, settings);
            var canvas = Simulation.Run(load, settings).Result;
            Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(canvas.MuzzleVelocity));
            foreach (var spreads in new[] { McSpreads.None, new McSpreads(new(true, 0), new(true, 0), new(true, 0), new(true, 0), new(true, 0)) })
            {
                var r = Mc(load, settings, spreads, new McOptions(100, 4242, Workers: 2));
                Assert.Equal(100, r.Ran);
                Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(r.OwnVelocity));
                Assert.Equal(Bits(gmp.MaxPressure), Bits(r.OwnPressure));
                Assert.All(r.Velocity, v => Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(v)));
                Assert.All(r.Pressure, p => Assert.Equal(Bits(gmp.MaxPressure), Bits(p)));
                // the mean and SD are GMP's ChargeStats, which sums the shots: the mean of 100 identical runs may be off
                // the run in the last bit or two, never in what is shown
                Assert.Equal(gmp.MuzzleVelocity, r.VelocityStats!.Mean, gmp.MuzzleVelocity * 1e-14);
                Assert.Equal(Format.Velocity(gmp.MuzzleVelocity, UnitSet.Metric), Format.Velocity(r.VelocityStats.Mean, UnitSet.Metric));
                Assert.Equal(Format.Pressure(gmp.MaxPressure, UnitSet.Imperial), Format.Pressure(r.PressureStats!.Mean, UnitSet.Imperial));
                Assert.InRange(r.VelocityStats.Sd!.Value, 0, 1e-9);
                Assert.Equal(0, r.VelocityStats.Es);
                Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(r.VelocityStats.P5));
                Assert.Equal(Bits(gmp.MaxPressure), Bits(r.PressureStats.P95));
                Assert.Equal(0, r.Refused + r.OutOfRange);
            }
        }
    }

    /// <summary>Centred on a range day's powder temperature with every spread at zero: GMP's own result at that
    /// temperature (its calculator's write of "pt", the <see cref="RangeRun.AtTemperature"/>).</summary>
    [Fact]
    public void At_a_range_days_temperature_every_spread_at_zero_is_GMPs_run_at_that_temperature()
    {
        var load = Xml(GmpLoads.Examples[0]);
        var gmp = Interior.Run(RangeRun.AtTemperature(load, 4.5), new Settings());
        var r = Mc(load, new Settings(), McSpreads.None, new McOptions(100, 7, CentreTempC: 4.5));
        Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(r.OwnVelocity));
        Assert.All(r.Velocity, v => Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(v)));
        Assert.All(r.Inputs[(int)McInput.Temperature], t => Assert.Equal(4.5, t, 9));
    }

    /// <summary>A varied sample is the load with only the varied inputs written, as the canvas writes them: GMP's
    /// Interior.Run of that copy gives the sample's numbers bit for bit. With the BNP1 model, every sample runs with the
    /// powder resolved once from the load as it is (<see cref="LadderSweep.Pinned"/>, as every ladder step does), not
    /// one seeded again for each sample.</summary>
    [Fact]
    public void A_varied_sample_is_GMPs_run_of_the_load_with_those_inputs()
    {
        var load = Xml(GmpLoads.Examples[1]);
        foreach (var settings in new[] { new Settings(), Bnp1() })
        {
            var run = LadderSweep.Pinned(load, settings);
            if (settings.Model == InteriorModel.Bnp1) Assert.NotNull(run.Bnp1Powder!(load));   // a seeded powder, not GMP's fallback
            var r = Mc(load, settings, All, new McOptions(100, 99, Workers: 3));
            int ran = 0;
            for (int i = 0; i < 8; i++)
            {
                if (r.Outcome[i] != McOutcome.Ran) continue;
                ran++;
                var doc = new LoadDocument(new XDocument(load));
                foreach (var input in McSpreads.Inputs) LoadEdit.SetBase(doc, MonteCarlo.Field(input), r.Inputs[(int)input][i]);
                var gmp = Interior.Run(doc.Snapshot(), run);
                Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(r.Velocity[i]));
                Assert.Equal(Bits(gmp.MaxPressure), Bits(r.Pressure[i]));
            }
            Assert.True(ran >= 3, $"{settings.Model}: {ran} of 8 ran");
        }
    }

    // ── seed ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The same seed gives the same result bit for bit, however many threads ran it; another seed another one;
    /// a one-at-a-time run draws exactly what the full run drew for that input.</summary>
    [Fact]
    public void The_same_seed_gives_the_same_result_bit_for_bit()
    {
        var load = Xml(GmpLoads.Examples[0]);
        var a = Mc(load, new Settings(), All, new McOptions(200, 31337, Workers: 1));
        var b = Mc(load, new Settings(), All, new McOptions(200, 31337));
        SameBits(a.Velocity, b.Velocity);
        SameBits(a.Pressure, b.Pressure);
        for (int k = 0; k < 5; k++) SameBits(a.Inputs[k], b.Inputs[k]);
        Assert.Equal(a.Outcome, b.Outcome);
        Assert.Equal(Bits(a.VelocityStats!.Sd!.Value), Bits(b.VelocityStats!.Sd!.Value));
        Assert.Equal(Bits(a.PressureStats!.P95), Bits(b.PressureStats!.P95));
        Assert.Equal(31337, a.Seed);

        var c = Mc(load, new Settings(), All, new McOptions(200, 31338));
        Assert.NotEqual(Bits(a.VelocityStats.Mean), Bits(c.VelocityStats!.Mean));

        var only = Mc(load, new Settings(), All.Only(McInput.Charge), new McOptions(200, 31337, Workers: 2));
        SameBits(a.Inputs[(int)McInput.Charge], only.Inputs[(int)McInput.Charge]);
        double own = MonteCarlo.OwnValue(load, McInput.CaseVolume);
        Assert.All(only.Inputs[(int)McInput.CaseVolume], v => Assert.Equal(Bits(own), Bits(v)));
    }

    /// <summary>The draws: a normal distribution cut at ±4 SD, mean 0 and SD 1 within their sampling error.</summary>
    [Fact]
    public void Draws_are_normal_and_cut_at_four_SD()
    {
        const int n = 200_000;
        double sum = 0, sum2 = 0, max = 0;
        for (int i = 0; i < n; i++)
        {
            double z = MonteCarlo.Draw(5, i, 0);
            sum += z; sum2 += z * z; max = Math.Max(max, Math.Abs(z));
        }
        double mean = sum / n, sd = Math.Sqrt(sum2 / n - mean * mean);
        Assert.True(max <= MonteCarlo.Cut);
        Assert.InRange(mean, -4 / Math.Sqrt(n), 4 / Math.Sqrt(n));
        // the SD of a normal cut at ±4 SD is 0.9994645 (worked out here by integration, and the same as the budget's
        // constant); its sampling error at n is about 1/√(2n) = 0.0016, and the test allows 4 of them
        double cutSd = CutNormalSd(MonteCarlo.Cut);
        Assert.Equal(0.9994645, cutSd, 7);
        Assert.Equal(ToleranceBudget.CutSd, cutSd, 12);
        Assert.InRange(sd, cutSd - 0.0064, cutSd + 0.0064);
        Assert.Equal(Bits(MonteCarlo.Draw(5, 17, 3)), Bits(MonteCarlo.Draw(5, 17, 3)));
        Assert.NotEqual(Bits(MonteCarlo.Draw(5, 17, 3)), Bits(MonteCarlo.Draw(5, 17, 2)));
    }

    /// <summary>The SD of a standard normal cut at ±c SD, by Simpson's rule over [−c, c] (8,000 steps): √(∫z²φ / ∫φ).
    /// Worked out here rather than typed in, so the draws test and the slope test do not lean on a remembered number.</summary>
    static double CutNormalSd(double c)
    {
        const int steps = 8000;
        double h = 2 * c / steps, s0 = 0, s2 = 0;
        for (int i = 0; i <= steps; i++)
        {
            double z = -c + i * h, w = i == 0 || i == steps ? 1 : i % 2 == 1 ? 4 : 2, f = Math.Exp(-z * z / 2);
            s0 += w * f; s2 += w * f * z * z;
        }
        return Math.Sqrt(s2 / s0);
    }

    // ── one input against GMP's own slope ────────────────────────────────────────────────────────────────────────

    /// <summary>The charge spread alone against a hand calculation from GMP's own slope: GMP's runs at the charge ±h
    /// (a central finite difference) times the charge SD (times 0.9994645, the SD of a normal cut at ±4 SD). The sampling
    /// error of an SD from n samples is about SD/√(2(n−1)): with n = 2000 that is 1.6 %; the test allows 4 of them
    /// (6.4 %) plus 1 % for the curve of the response over ±4 SD.</summary>
    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_charge_spread_alone_matches_GMPs_slope_within_the_sampling_error(string name)
    {
        var load = Xml(name);
        double sd = 0.1 * UnitCatalog.Grain.Factor, h = 0.05 * UnitCatalog.Grain.Factor;
        double own = MonteCarlo.OwnValue(load, McInput.Charge);
        var up = Interior.Run(LadderSweep.At(load, LadderAxis.Charge, own + h), new Settings());
        var down = Interior.Run(LadderSweep.At(load, LadderAxis.Charge, own - h), new Settings());
        double slopeV = (up.MuzzleVelocity - down.MuzzleVelocity) / (2 * h);
        double slopeP = (up.MaxPressure - down.MaxPressure) / (2 * h);
        const int n = 2000;
        var r = Mc(load, new Settings(), McSpreads.None with { Charge = new(true, sd) }, new McOptions(n, 2026));
        Assert.Equal(n, r.Ran);
        double tol = 4 / Math.Sqrt(2.0 * (n - 1)) + 0.01;
        double cutSd = CutNormalSd(MonteCarlo.Cut);
        double handV = Math.Abs(slopeV) * sd * cutSd, handP = Math.Abs(slopeP) * sd * cutSd;
        Assert.InRange(r.VelocityStats!.Sd!.Value, handV * (1 - tol), handV * (1 + tol));
        Assert.InRange(r.PressureStats!.Sd!.Value, handP * (1 - tol), handP * (1 + tol));
        // the mean sits at the load's own value within its sampling error (SD/√n, four of them) plus the curve's share
        Assert.InRange(r.VelocityStats.Mean - r.OwnVelocity, -4 * handV / Math.Sqrt(n) - 0.01 * handV, 4 * handV / Math.Sqrt(n) + 0.01 * handV);
    }

    // ── statistics ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The statistics are GMP's ChargeStats of the samples taken as shots (the code Ogive uses for a measured
    /// string): the same mean, SD and ES bit for bit. The percentiles are linear between the two nearest (type 7).</summary>
    [Fact]
    public void The_statistics_are_GMPs_ChargeStats_of_the_samples()
    {
        var load = Xml(GmpLoads.Examples[2]);
        var r = Mc(load, new Settings(), All, new McOptions(300, 11));
        var shots = Enumerable.Range(0, r.Samples).Where(i => r.Outcome[i] == McOutcome.Ran)
            .Select(i => new Shot("", r.Velocity[i], r.Pressure[i], "")).ToList();
        var st = ChargeStats.For(new Charge("", 0, "", false, shots), null)!;
        Assert.Equal(Bits(st.Velocity.Avg), Bits(r.VelocityStats!.Mean));
        Assert.Equal(Bits(st.Velocity.Sd!.Value), Bits(r.VelocityStats.Sd!.Value));
        Assert.Equal(Bits(st.Velocity.Es), Bits(r.VelocityStats.Es));
        Assert.Equal(Bits(st.Pressure.Sd!.Value), Bits(r.PressureStats!.Sd!.Value));
        Assert.Equal(r.Ran, r.VelocityStats.Count);

        Assert.Equal(1.0, MonteCarlo.Percentile([1.0], 50));
        Assert.Equal(2.5, MonteCarlo.Percentile([1.0, 2, 3, 4], 50));
        Assert.Equal(1.15, MonteCarlo.Percentile([1.0, 2, 3, 4], 5), 12);
        Assert.Equal(3.85, MonteCarlo.Percentile([1.0, 2, 3, 4], 95), 12);
        Assert.True(double.IsNaN(MonteCarlo.Percentile([], 50)));
    }

    // ── refused and out of range ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>A sample whose drawn input is past what GMP's engine accepts is not run and is counted; so is one GMP's
    /// engine gives no numbers for. Neither is in the statistics, and none is dropped quietly: the counts add up.</summary>
    [Fact]
    public void Samples_past_GMPs_limits_and_refused_ones_are_counted()
    {
        var load = Xml(GmpLoads.Examples[0]);
        // centred at 78 °C with an SD of 3 °C: about a quarter of the draws are past GMP's 80 °C
        var hot = Mc(load, new Settings(), McSpreads.None with { Temperature = new(true, 3) }, new McOptions(400, 3, CentreTempC: 78));
        Assert.InRange(hot.OutOfRange, 40, 200);
        Assert.Equal(hot.Samples, hot.Ran + hot.Refused + hot.OutOfRange);
        Assert.Equal(hot.Ran, hot.VelocityStats!.Count);
        for (int i = 0; i < hot.Samples; i++)
            if (hot.Outcome[i] == McOutcome.OutOfRange)
            {
                Assert.False(RangeDays.PowderOk(hot.Inputs[(int)McInput.Temperature][i]));
                Assert.True(double.IsNaN(hot.Velocity[i]));
            }

        // a charge SD as big as the charge: every draw at or below nothing is out of range, and GMP's engine refuses the
        // charges that do not fit
        double own = MonteCarlo.OwnValue(load, McInput.Charge);
        var wild = Mc(load, new Settings(), McSpreads.None with { Charge = new(true, own) }, new McOptions(400, 5));
        Assert.True(wild.OutOfRange > 0);
        Assert.True(wild.Refused + wild.ChargeTooHigh > 0);
        Assert.Equal(wild.Samples, wild.Ran + wild.Refused + wild.OutOfRange);
        for (int i = 0; i < wild.Samples; i++)
            Assert.Equal(wild.Outcome[i] == McOutcome.Ran, !double.IsNaN(wild.Velocity[i]));
    }

    /// <summary>A load GMP's engine gives no numbers for: every sample refused, counted, and no statistics made up.</summary>
    [Fact]
    public void A_load_GMP_refuses_gives_no_statistics_and_says_how_many()
    {
        var doc = new LoadDocument(new XDocument(Xml(GmpLoads.Examples[0])));
        doc.Set("propellant", "Ba", "0", "", "decimal");
        doc.Set("propellant", "k", "0", "", "decimal");
        var load = doc.Snapshot();
        Assert.False(RangeRun.Valid(Simulation.Run(load, new Settings())));
        var r = Mc(load, new Settings(), McSpreads.None with { Charge = new(true, 1e-5) }, new McOptions(100, 1));
        Assert.Equal(100, r.Refused);
        Assert.Equal(0, r.Ran);
        Assert.Null(r.VelocityStats);
        Assert.Null(r.PressureStats);
        Assert.Null(r.Own);
        Assert.True(double.IsNaN(r.OwnVelocity));
    }

    // ── progress, cancel, memory ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Progress_counts_up_to_every_sample_and_a_cancel_stops_the_run()
    {
        var load = Xml(GmpLoads.Examples[0]);
        var seen = new System.Collections.Concurrent.ConcurrentBag<int>();
        var r = Mc(load, new Settings(), All, new McOptions(300, 8), seen.Add);
        Assert.Contains(300, seen);
        Assert.True(seen.Count >= 50);

        using var cts = new CancellationTokenSource();
        int last = 0;
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => MonteCarlo.Run(load, new Settings(), All, new McOptions(10_000, 8), d =>
        {
            last = d;
            if (d >= 200) cts.Cancel();
        }, cts.Token));
        Assert.True(last < 10_000);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60));

        using var before = new CancellationTokenSource();
        before.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => MonteCarlo.Run(load, new Settings(), All, new McOptions(100, 8), null, before.Token));
    }

    [Fact]
    public void The_sample_count_and_the_seed_are_held_in_range()
    {
        var load = Xml(GmpLoads.Examples[0]);
        var r = Mc(load, new Settings(), McSpreads.None, new McOptions(5, 0, Workers: 1));
        Assert.Equal(MonteCarlo.MinSamples, r.Samples);
        Assert.InRange(r.Seed, RangePlans.MinSeed, RangePlans.MaxSeed);
        Assert.Equal(10_000, MonteCarlo.ClampSamples(50_000));
        Assert.True(MonteCarlo.Accepts(McInput.Seating, 0));
        Assert.False(MonteCarlo.Accepts(McInput.Charge, 0));
        Assert.False(MonteCarlo.Accepts(McInput.Temperature, 80.5));
        Assert.False(MonteCarlo.Accepts(McInput.CaseVolume, double.NaN));
    }

    // ── spreads.json ─────────────────────────────────────────────────────────────────────────────────────────────

    static LoadLink Link(string path, string file = "load") => LoadLinks.Of(path, new LoadIdentity("6.5 Test", "B", "P", file));

    [Fact]
    public void Spreads_are_kept_per_load_and_found_again_by_fingerprint()
    {
        var store = new SideStore(TestHome.NewFolder("spreads-store"));
        var book = Spreads.Open(store);
        var a = Link("/loads/a/load.grtload");
        Assert.True(book.Change(f => { var s = Spreads.For(f, a); s.Charge.On = true; s.Charge.Sd = 1e-5; s.Samples = 2500; s.Seed = 12; }));
        var back = Spreads.Open(store).Data;
        var got = Spreads.LoadOf(back, a)!;
        Assert.True(got.Charge.On);
        Assert.Equal(1e-5, got.Charge.Sd);
        Assert.Equal(2500, got.Samples);
        Assert.Equal(new McSpreads(new(true, 1e-5), McSpread.Off, McSpread.Off, McSpread.Off, McSpread.Off), Spreads.ToCore(got));

        // moved: found by its fingerprint and pointed at where it is now
        var moved = Link("/loads/b/load.grtload");
        Assert.Same(Spreads.LoadOf(back, a), Spreads.LoadOf(back, moved));
        var f2 = Spreads.Open(store).Data;
        Spreads.For(f2, moved, _ => false);
        Assert.Single(f2.Loads);
        Assert.Equal(moved.Path, f2.Loads[0].Load.Path);

        // copied: the copy gets its own record that starts with the same spreads
        var f3 = Spreads.Open(store).Data;
        var copy = Spreads.For(f3, moved, _ => true);
        copy.Charge.Sd = 2e-5;
        Assert.Equal(2, f3.Loads.Count);
        Assert.Equal(1e-5, Spreads.LoadOf(f3, a)!.Charge.Sd);
        Assert.Equal(12, copy.Seed);
    }

    [Fact]
    public void Tidy_holds_every_number_in_range()
    {
        var f = new SpreadsFile { Loads = [null!, new LoadSpreads { Load = Link("/x.grtload"), Charge = null!, Samples = 3, Seed = -5,
            Temperature = new() { On = true, Sd = double.PositiveInfinity }, Seating = new() { Sd = -1 }, CaseVolume = new() { Sd = 5 }, Day = null! },
            new LoadSpreads { Load = new() { Path = "" } }] };
        Spreads.Tidy(f);
        var l = Assert.Single(f.Loads);
        Assert.NotNull(l.Charge);
        Assert.Equal(MonteCarlo.MinSamples, l.Samples);
        Assert.InRange(l.Seed, RangePlans.MinSeed, RangePlans.MaxSeed);
        Assert.Equal(0, l.Temperature.Sd);
        Assert.Equal(0, l.Seating.Sd);
        Assert.Equal(Spreads.MaxSd(McInput.CaseVolume), l.CaseVolume.Sd);
        Assert.Equal("", l.Day);
    }
}

/// <summary>the memory limits, kept apart from <see cref="Round15McTests"/>. The old check
/// read the whole process's heap before and after (GC.GetTotalMemory), so whatever else the process held at the time was
/// counted; even run alone ("Timed") it once read 64 MB against 16 MB. Now it counts only this run's own work, on the
/// threads that did it (<see cref="Batch.Meter"/>), and what the result holds, so nothing else in the process can move it.</summary>
[Collection("Timed")]
public sealed class Round15McMemoryTests
{
    /// <summary>What one sample may allocate while it runs: 2 MB. Measured on GMP's 6.5 CM example with every
    /// spread on: about 0.81 MB a sample (0.85 MB at most; 0.48 MB for the load as it is, with no copy written). A sample
    /// drops all of it when it ends, so while a run goes on it holds at most one sample's memory per worker (all cores but
    /// one): with this limit, under 2 MB × workers on top of the result. The limit is about 2.4 × what a sample uses now, so
    /// a sample that starts keeping much more (a copy of the curves, a second engine run) fails it.</summary>
    const long SampleLimit = 2_000_000;

    /// <summary>What a run may keep beyond its result, from 1,000 samples to 10,000: 16 MB. Ten times the samples must not
    /// keep ten times the memory: a sample that kept its run (about 0.5 MB) would add about 4.5 GB, one that kept a few kB
    /// would still pass it. The two heaps are read in this test alone ("Timed": no other test runs meanwhile), each after a
    /// full collection, with the same caches warm, so nothing else the process does moves the difference.</summary>
    const long RetainLimit = 16_000_000;

    /// <summary>The live heap, read after compacting collections. A plain full collection need not
    /// compact, and <c>GC.GetTotalMemory(true)</c> then counts the gaps left in the old generation. In full runs the two
    /// readings differed by 6 to 13 MB from that alone (run alone, the difference came out 6.8 MB read plainly and 1.8 MB
    /// compacted), and on the branches it failed at 18.5 and 162.7 MB while passing alone. Compacted, a full run
    /// keeps 0.9 MB more after 10,000 samples than after 1,000.</summary>
    static long CollectedHeap()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return GC.GetTotalMemory(false);
    }

    /// <summary>What a 10,000-sample result keeps: per sample only the drawn inputs, the velocity, the pressure and what
    /// became of it (5 × 8 + 8 + 8 + 1 = 57 bytes; 570 kB in all), no curve: its arrays hold under 1 MB, and nothing else in
    /// it is per sample (only value arrays, the load's own result and fixed-size statistics). What the process holds after
    /// the run, with the result kept, is within <see cref="RetainLimit"/> of what it holds after 1,000 samples (nothing kept
    /// per sample outside the result, in a cache or a static list). Each sample's working memory is counted on the thread
    /// that ran it and held under <see cref="SampleLimit"/>.</summary>
    [Fact]
    public void Ten_thousand_samples_keep_a_result_under_1_MB_retain_no_more_than_1000_do_and_allocate_under_2_MB_each()
    {
        var load = Round15McTests.Xml(GmpLoads.Examples[0]);
        // warm every cache first, then the heap with 1,000 samples' result kept
        Round15McTests.Mc(load, new Settings(), Round15McTests.All, new McOptions(1_000, 76));
        var small = Round15McTests.Mc(load, new Settings(), Round15McTests.All, new McOptions(1_000, 77));
        long afterSmall = CollectedHeap();
        GC.KeepAlive(small);
        small = null;
        var meter = new BatchMeter();
        McResult r;
        Batch.Meter.Value = meter;
        try { r = Round15McTests.Mc(load, new Settings(), Round15McTests.All, new McOptions(10_000, 77)); }
        finally { Batch.Meter.Value = null; }
        long afterLarge = CollectedHeap();
        GC.KeepAlive(r);
        Assert.True(afterLarge - afterSmall < RetainLimit, $"{(afterLarge - afterSmall) / 1e6:0.0} MB more kept after 10,000 samples than after 1,000");
        Assert.Equal(10_000, r.Samples);
        long held = r.Inputs.Sum(a => (long)a.Length * 8) + r.Velocity.Length * 8L + r.Pressure.Length * 8L + r.Outcome.Length;
        Assert.True(held < 1_000_000, $"{held} bytes");
        // nothing per sample beyond those arrays: every other property is a value, the own result or a statistic
        foreach (var p in typeof(McResult).GetProperties())
        {
            var t = p.PropertyType;
            bool perSample = t.IsArray || t == typeof(IReadOnlyList<double[]>);
            Assert.True(!perSample || p.Name is nameof(McResult.Inputs) or nameof(McResult.Velocity) or nameof(McResult.Pressure)
                or nameof(McResult.Outcome), p.Name);
            Assert.True(perSample || t.IsValueType || Nullable.GetUnderlyingType(t) != null
                || t == typeof(Result) || t == typeof(McStat) || t == typeof(McSpreads), $"{p.Name}: {t}");
        }
        // every sample was counted, each on its own thread, and none went over the limit
        Assert.Equal(10_000, meter.Items);
        Assert.True(meter.Most < SampleLimit, $"{meter.Most / 1e6:0.00} MB in one sample");
        Assert.True(meter.Bytes / meter.Items > 100_000, "the meter counted the engine's runs");
    }

    /// <summary>The meter counts only the batch it is set for: a batch run without it (as every run in the app is) leaves
    /// it untouched, its own count does not move while another thread allocates, and a batch inside an item counts once.</summary>
    [Fact]
    public async Task The_meter_counts_only_its_own_batch()
    {
        var ct = TestContext.Current.CancellationToken;
        var meter = new BatchMeter();
        var other = Task.Run(() => Batch.For(200, 2, _ => GC.KeepAlive(new byte[100_000]), ct: ct), ct);
        Batch.Meter.Value = meter;
        try { Batch.For(100, 2, _ => GC.KeepAlive(new byte[10_000]), ct: ct); }
        finally { Batch.Meter.Value = null; }
        await other;
        Assert.Equal(100, meter.Items);
        Assert.InRange(meter.Most, 10_000, 50_000);
        Batch.For(10, 2, _ => GC.KeepAlive(new byte[10_000]), ct: ct);
        Assert.Equal(100, meter.Items);
        // a batch run inside an item (the finder's spread runs a Monte Carlo) counts once, in that item, not as items
        var nested = new BatchMeter();
        Batch.Meter.Value = nested;
        try { Batch.For(10, 2, _ => Batch.For(5, 1, _ => GC.KeepAlive(new byte[10_000]), ct: ct), ct: ct); }
        finally { Batch.Meter.Value = null; }
        Assert.Equal(10, nested.Items);
        Assert.True(nested.Most >= 50_000, $"{nested.Most}");
        Assert.Null(Batch.Meter.Value);
    }
}
