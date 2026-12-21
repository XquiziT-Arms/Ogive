using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>The sweeps run their engine calls at once and remember repeat runs, and every output
/// number stays the one-core run's, to the bit; the memory is bounded and keyed on everything a run depends on; stale
/// work is cancelled; the number of threads follows the preference.</summary>
public sealed class Round54SpeedTests
{
    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static Settings Bnp1(bool compare = false)
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        return new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true, CompareGrt = compare };
    }

    public static IEnumerable<TheoryDataRow<string, bool>> Cases()
    {
        foreach (var name in GmpLoads.Examples)
        {
            yield return new(name, false);
            yield return new(name, true);
        }
    }

    /// <summary>Every sweep Ogive runs, in a fixed order: each charge, seating and barrel ladder step, every cell of two
    /// two-input ladders, every cell of a sensitivity pair, the sensitivity's runs, two input curves, and a batch's rows.</summary>
    static (List<Simulation?> Runs, List<double> Numbers, List<BatchRow> Rows) Everything(XDocument xml, Settings settings)
    {
        var runs = new List<Simulation?>();
        var numbers = new List<double>();
        var doc = new LoadDocument(new XDocument(xml));
        double mc = LoadEdit.GetBase(doc, Fields.Charge), depth = LoadEdit.GetBase(doc, Fields.SeatingDepth);
        double barrel = LoadEdit.GetBase(doc, Fields.BarrelLength);
        double[] charges = [mc * 0.92, mc * 0.95, mc * 0.98, mc, mc * 1.02, mc * 1.04];

        foreach (bool compare in new[] { false, true })
            runs.AddRange(LadderSweep.Run(xml, settings, charges, Ct, compare).Points.Select(p => p.Sim));
        runs.AddRange(LadderSweep.Run(LadderAxis.SeatingDepth, xml, settings, [depth * 0.8, depth * 0.9, depth, depth * 1.1], Ct, compare: true).Points.Select(p => p.Sim));
        runs.AddRange(LadderSweep.Run(LadderAxis.BarrelLength, xml, settings, [barrel * 0.85, barrel, barrel * 1.1], Ct).Points.Select(p => p.Sim));

        var grid = LadderGrid.Plan(xml, GridAcross.Charge, GridDown.SeatingDepth, [mc * 0.96, mc, mc * 1.03], [depth * 0.9, depth]);
        for (int row = 0; row < grid.Downs.Count; row++) runs.AddRange(grid.RunRow(xml, settings, row, Ct).Select(p => p.Sim));
        var across = LadderGrid.Plan(xml, GridAcross.SeatingDepth, GridDown.Temperature, [depth * 0.9, depth, depth * 1.1], [10, 30]);
        for (int row = 0; row < across.Downs.Count; row++) runs.AddRange(across.RunRow(xml, settings, row, Ct).Select(p => p.Sim));

        var now = Simulation.Run(new XDocument(xml), settings);
        var pair = Sensitivity.Pair(xml, now, settings, Fields.Charge, Fields.SeatingDepth, Ct)!;
        foreach (var cell in pair.Cells) runs.Add(cell);
        var sense = Sensitivity.Of(xml, now, settings, [0, 21, 40], Ct);
        runs.AddRange(sense.Temperature.Select(p => p.Sim));
        foreach (var r in sense.Rows) numbers.AddRange([r.PressureUp, r.PressureDown, r.VelocityUp, r.VelocityDown, r.Pressure, r.Velocity, r.BarrelTime]);
        foreach (var field in new[] { Fields.Charge, Fields.SeatingDepth })
            if (InputCurves.Of(xml, now, settings, field, Ct) is { } curve) runs.AddRange(curve.Points.Select(p => p.Sim));

        var batch = Batch.Simulate(xml, settings, [BatchJob.AsIs("own"), BatchJob.Charge(mc * 0.97), BatchJob.Charge(mc * 1.03), BatchJob.Seating(depth * 1.1)], ct: Ct);
        return (runs, numbers, batch.Rows.ToList());
    }

    static void SameToTheBit(string what, (List<Simulation?> Runs, List<double> Numbers, List<BatchRow> Rows) one,
        (List<Simulation?> Runs, List<double> Numbers, List<BatchRow> Rows) other)
    {
        Assert.Equal(one.Runs.Count, other.Runs.Count);
        for (int i = 0; i < one.Runs.Count; i++)
            Assert.True(RunBits.Same(one.Runs[i], other.Runs[i]), $"{what}, run {i}: {RunBits.Difference(one.Runs[i], other.Runs[i])}");
        Assert.Equal(one.Numbers.Select(BitConverter.DoubleToInt64Bits), other.Numbers.Select(BitConverter.DoubleToInt64Bits));
        Assert.Equal(one.Rows.Count, other.Rows.Count);
        for (int i = 0; i < one.Rows.Count; i++)
            Assert.Equal(Bits(one.Rows[i]), Bits(other.Rows[i]));
    }

    static string Bits(BatchRow r) => string.Join(",", new[] { r.ChargeKg, r.VelocityMs, r.PressureBar, r.LoadRatio, r.Burnt, r.BarrelTimeMs, r.BurnoutM, r.LeadTimeMs }
        .Select(d => BitConverter.DoubleToInt64Bits(d).ToString("x16"))) + $"|{r.Outcome}|{r.BurnoutInBarrel}|{r.ChargeTooHigh}";

    [Theory]
    [MemberData(nameof(Cases))]
    public void Parallel_and_remembered_sweeps_give_the_one_core_numbers_to_the_bit(string name, bool bnp1)
    {
        var xml = Xml(name);
        var settings = bnp1 ? Bnp1(compare: true) : new Settings();
        (List<Simulation?>, List<double>, List<BatchRow>) one;
        using (RunCache.Reference())
        {
            Assert.Equal(1, Batch.DefaultWorkers);
            one = Everything(xml, settings);
        }
        var parallel = Everything(xml, settings);   // on the batch's threads (each run new, or kept from another test's identical run)
        SameToTheBit("parallel", one, parallel);
        SameToTheBit("from memory", one, Everything(xml, settings));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_charge_ladder_is_GMPs_ladder_step_by_step(string name, bool bnp1)
    {
        var xml = Xml(name);
        var settings = bnp1 ? Bnp1() : new Settings();
        double mc = GrtLoad.Parse(xml).P.mc;
        var charges = Enumerable.Range(0, 10).Select(i => mc * (0.9 + 0.015 * i)).ToArray();
        var ladder = LadderSweep.Run(xml, settings, charges, Ct);
        for (int i = 0; i < charges.Length; i++)
        {
            var gmp = Simulation.RunAt(new XDocument(xml), settings, charges[i]);
            Assert.True(RunBits.Same(gmp, ladder.Points[i].Sim), $"step {i}: {RunBits.Difference(gmp, ladder.Points[i].Sim)}");
        }
    }

    [Fact]
    public void A_key_changes_with_the_load_the_settings_the_powder_the_charge_the_data_and_the_kind()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var settings = new Settings();
        var key = RunCache.KeyOf(xml, settings, null, 1, 0.003);
        Assert.Equal(key, RunCache.KeyOf(new XDocument(xml), settings with { Bnp1Powder = _ => null }, null, 1, 0.003));   // the resolver is not the key; its powder is

        var edited = new LoadDocument(new XDocument(xml));
        LoadEdit.SetBase(edited, Fields.SeatingDepth, LoadEdit.GetBase(edited, Fields.SeatingDepth) * 1.01);
        Assert.NotEqual(key, RunCache.KeyOf(edited.Snapshot(), settings, null, 1, 0.003));
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings with { AlphaBa1 = 0.91 }, null, 1, 0.003));
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings with { Model = InteriorModel.Bnp1 }, null, 1, 0.003));
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings with { CompareGrt = true }, null, 1, 0.003));
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings, null, 1, BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(0.003) + 1)));
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings, null, 2, 0.003));
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings, null, 0, 0.003));
        var powder = new Bnp1Powder(default!, 0.5, false);
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings, powder, 1, 0.003));
        Assert.NotEqual(RunCache.KeyOf(xml, settings, powder, 1, 0.003), RunCache.KeyOf(xml, settings, powder with { Ba = 0.51 }, 1, 0.003));
        Assert.NotEqual(RunCache.KeyOf(xml, settings, powder, 1, 0.003), RunCache.KeyOf(xml, settings, powder with { Seeded = true }, 1, 0.003));
        Assert.Equal(RunCache.EngineVersion, key.Engine);
        Assert.NotEqual(Guid.Empty, RunCache.EngineVersion);

        long before = RunCache.DataVersion;
        RunCache.DataChanged();
        Assert.True(RunCache.DataVersion > before);
        Assert.NotEqual(key, RunCache.KeyOf(xml, settings, null, 1, 0.003));
    }

    [Fact]
    public void A_repeat_run_is_the_same_object()
    {
        var xml = Xml(GmpLoads.Examples[1]);
        var cache = new RunCache(64L << 20);
        var first = cache.Run(new XDocument(xml), new Settings());
        Assert.Same(first, cache.Run(new XDocument(xml), new Settings()));
        Assert.Equal(1, cache.Hits);
        Assert.Equal(1, cache.Misses);
        Assert.True(RunBits.Same(Simulation.Run(new XDocument(xml), new Settings()), first));
        // display units are not in the key: they never reach the engine, which takes the load's text (its own units
        // included) and gives base units; a load written in other units is other text, so another key
    }

    [Fact]
    public void The_memory_stays_within_its_budget_and_its_count()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        double mc = GrtLoad.Parse(xml).P.mc;
        var one = Simulation.RunAt(new XDocument(xml), new Settings(), mc);
        long size = RunCache.SizeOf(one);

        var byBytes = new RunCache(size * 2 + size / 2);
        var byCount = new RunCache(1L << 30, maxEntries: 3);
        for (int i = 0; i < 8; i++)
        {
            byBytes.RunAt(new XDocument(xml), new Settings(), mc * (0.9 + 0.02 * i));
            byCount.RunAt(new XDocument(xml), new Settings(), mc * (0.9 + 0.02 * i));
            Assert.True(byBytes.Bytes <= byBytes.BudgetBytes && byBytes.Count <= 2, $"{byBytes.Bytes} bytes in {byBytes.Count}");
            Assert.True(byCount.Count <= 3);
        }
        Assert.Equal(2, byBytes.Count);
        Assert.Equal(3, byCount.Count);
        // the most recently used stays: the last step is still there, the first is gone
        long hits = byCount.Hits;
        byCount.RunAt(new XDocument(xml), new Settings(), mc * (0.9 + 0.02 * 7));
        Assert.Equal(hits + 1, byCount.Hits);
        byCount.RunAt(new XDocument(xml), new Settings(), mc * 0.9);
        Assert.Equal(hits + 1, byCount.Hits);

        var none = new RunCache(0);
        Assert.True(RunBits.Same(one, none.RunAt(new XDocument(xml), new Settings(), mc)));
        Assert.Equal(0, none.Count);
        Assert.True(RunCache.Shared.BudgetBytes <= 64L << 20 && RunCache.Shared.MaxEntries > 0 && RunCache.Rows.MaxEntries > 0);

        using (RunCache.Reference())
        {
            var fresh = new RunCache(1L << 30);
            fresh.RunAt(new XDocument(xml), new Settings(), mc);
            Assert.Equal(0, fresh.Count);   // the one-core reference keeps nothing and takes nothing
        }
    }

    [Fact]
    public void A_sweep_gives_its_outputs_in_order_and_throws_as_a_loop_would()
    {
        var squares = Batch.Sweep(500, i => (long)i * i, Ct, workers: 6);
        Assert.Equal(Enumerable.Range(0, 500).Select(i => (long)i * i), squares);
        Assert.Empty(Batch.Sweep(0, i => i, Ct));

        var e = Assert.Throws<InvalidOperationException>(() => Batch.Sweep(40, i => i is 7 or 31 ? throw new InvalidOperationException($"item {i}") : i, Ct, workers: 6));
        Assert.Equal("item 7", e.Message);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Batch.Sweep(10, i => i, cancelled.Token, workers: 4));

        using var midway = new CancellationTokenSource();
        int ran = 0;
        Assert.ThrowsAny<OperationCanceledException>(() => Batch.Sweep(10_000, i =>
        {
            if (Interlocked.Increment(ref ran) == 20) midway.Cancel();
            midway.Token.ThrowIfCancellationRequested();
            return i;
        }, midway.Token, workers: 4));
        Assert.True(ran < 10_000);
    }

    [Fact]
    public void A_sweep_inside_another_runs_on_its_items_thread()
    {
        var threads = Batch.Sweep(8, _ =>
        {
            Assert.True(Batch.InItem);
            int mine = Environment.CurrentManagedThreadId;
            return Batch.Sweep(6, _ => Environment.CurrentManagedThreadId, Ct, workers: 6).All(t => t == mine);
        }, Ct, workers: 4);
        Assert.All(threads, Assert.True);
        Assert.False(Batch.InItem);
    }

    [Fact]
    public void The_workers_follow_the_preference_and_default_to_half_the_cores()
    {
        int was = Batch.Workers;
        try
        {
            Batch.Workers = 0;
            Assert.Equal(Math.Max(1, Environment.ProcessorCount / 2), Batch.DefaultWorkers);
            Batch.Workers = 1;
            Assert.Equal(1, Batch.DefaultWorkers);
            Batch.Workers = 100_000;
            Assert.Equal(Environment.ProcessorCount, Batch.DefaultWorkers);
            Batch.Workers = -5;
            Assert.Equal(Math.Max(1, Environment.ProcessorCount / 2), Batch.DefaultWorkers);
        }
        finally { Batch.Workers = was; }

        string file = Path.Combine(TestHome.NewFolder("prefs"), "prefs.json");
        foreach (var (set, want) in new[] { (3, 3), (0, 0), (-1, 0), (Prefs.MaxEngineWorkers + 1, 0) })
        {
            new Prefs { EngineWorkers = set }.Save(file);
            Assert.Equal(want, Prefs.Load(file).EngineWorkers);
        }
    }

    [Fact]
    public void A_cancelled_sweep_stops_and_gives_nothing()
    {
        var xml = Xml(GmpLoads.Examples[2]);
        double mc = GrtLoad.Parse(xml).P.mc;
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => LadderSweep.Run(xml, new Settings(), mc * 0.9, mc, 24, cancel.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => LadderSweep.Run(LadderAxis.SeatingDepth, xml, new Settings(), [0.001, 0.002], cancel.Token));
    }
}
