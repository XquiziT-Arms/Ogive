using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What became of one run of a batch.</summary>
public enum BatchOutcome : byte
{
    /// <summary>GMP's engine gave numbers and the bullet left the barrel.</summary>
    Ran,
    /// <summary>GMP's engine refused the run (no numbers, or the bullet did not leave the barrel), or it threw.</summary>
    Refused,
    /// <summary>The change asked for a value GMP's engine does not take (a mass of 0, a seating depth below 0, ...): not run.</summary>
    OutOfRange,
}

/// <summary>The summary numbers one run keeps (never its curves), in GMP's base units: m/s, bar, the load ratio
/// as a fraction (1 = the case full), the burnt share as a fraction, ms, and metres of bullet travel. A refused run has NaN
/// numbers, never a number made up.
/// Two barrel times, as GMP has them: <see cref="BarrelTimeMs"/> is GMP's "Barrel time, total (BT)" (<c>MuzzleTime</c>,
/// from shot start, the canvas's figure); <see cref="LeadTimeMs"/> is GMP's "Bullet lead time from 10% Pmax (BLT)"
/// (<c>BulletLeadTime10Pmax</c>), the time GMP's OBT node table is compared against (Grt.App ObtViewModel.FillNodes,
/// Grt.Engine Solver.compute_OBT). The Explorer's node search and its trade-off axis use the lead time.</summary>
public readonly record struct BatchRow(BatchOutcome Outcome, double ChargeKg, double VelocityMs, double PressureBar, double LoadRatio,
    double Burnt, double BarrelTimeMs, bool BurnoutInBarrel, double BurnoutM, bool ChargeTooHigh, double LeadTimeMs = double.NaN)
{
    public bool Ran => Outcome == BatchOutcome.Ran;

    public static BatchRow Refused(double chargeKg = double.NaN) =>
        new(BatchOutcome.Refused, chargeKg, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, false, double.NaN, false);

    public static BatchRow OutOfRange(double chargeKg = double.NaN) => Refused(chargeKg) with { Outcome = BatchOutcome.OutOfRange };

    /// <summary>The numbers of one of GMP's results: refused unless it has numbers and the bullet left the barrel
    /// (<see cref="RangeRun.Valid"/>). The burnout point is where GMP shows it (its ReportValues "burnoutpos": the point of
    /// <c>PointIdxBurnout</c> when <c>BurnoutInBarrel</c>), else NaN: still burning at the muzzle.
    /// <paramref name="shotStartBar"/> is the load's shot-start pressure (<see cref="Simulation.ShotStartBar"/>): the lead
    /// time is kept only when the shot starts under 10 % of peak pressure, as GMP lists nodes only then
    /// (<c>ObtTool.ShotStartTooHigh</c>); NaN otherwise, and when no shot start is given.</summary>
    public static BatchRow Of(Result r, double chargeKg, double shotStartBar = double.NaN)
    {
        if (r.invalidData || r.invalidPressure || r.invalidPropellant || !(r.MuzzleVelocity > 0)) return Refused(chargeKg);
        bool burnout = r.BurnoutInBarrel && r.PointIdxBurnout >= 0 && r.PointIdxBurnout < r.Points.Count;
        return new(BatchOutcome.Ran, chargeKg, r.MuzzleVelocity, r.MaxPressure, r.LoadRatio, r.z, r.MuzzleTime,
            burnout, burnout ? r.Points[r.PointIdxBurnout].xp : double.NaN, r.PropellantChargeTooHigh, LeadOf(r, shotStartBar));
    }

    /// <summary>GMP's bullet lead time from 10 % of peak pressure (ms) when it means something: the shot starts under 10 % of
    /// peak pressure (GMP's <c>ObtTool.ShotStartTooHigh</c> is false) and the time is above 0. NaN otherwise.</summary>
    public static double LeadOf(Result r, double shotStartBar) =>
        shotStartBar < 0.1 * r.MaxPressure && r.BulletLeadTime10Pmax > 0 ? r.BulletLeadTime10Pmax : double.NaN;
}

/// <summary>One run of a batch: a change made to a copy of the load (a field written as the canvas writes it, or another
/// powder put in through GMP's database code). <see cref="Change"/> gets a copy it may change; null back means the value
/// is out of what GMP's engine takes (the run is counted as out of range, not run).</summary>
public sealed record BatchJob(string Key, Func<XDocument, XDocument?> Change)
{
    /// <summary>The load as it is (nothing written): GMP's own numbers to the last digit.</summary>
    public static BatchJob AsIs(string key = "") => new(key, load => load);

    /// <summary>The load with one field at a value in its base unit, written as the canvas writes it (<see cref="LoadEdit.SetBase"/>).</summary>
    public static BatchJob Field(FieldDef field, double value, string key = "") => new(key, load =>
    {
        if (!double.IsFinite(value) || value < 0 || value == 0 && field != Fields.SeatingDepth) return null;
        var doc = new LoadDocument(load);
        LoadEdit.SetBase(doc, field, value);
        return doc.Snapshot();
    });

    public static BatchJob Charge(double kg, string key = "") => Field(Fields.Charge, kg, key);
    public static BatchJob Seating(double m, string key = "") => Field(Fields.SeatingDepth, m, key);

    /// <summary>The load with another powder, through GMP's own database code (<see cref="PowderSynthesis.WithPropellant"/>).</summary>
    public static BatchJob Powder(PowderRow row, string key = "") => new(key, load => PowderSynthesis.WithPropellant(load, row.Get));
}

/// <summary>A finished batch: one row per job (in the jobs' order) and how many ran, were refused or out of range. Every
/// refused run is counted here, never dropped.</summary>
public sealed class BatchRun
{
    internal BatchRun(IReadOnlyList<BatchJob> jobs, BatchRow[] rows)
    {
        Jobs = jobs;
        Rows = rows;
        Ran = rows.Count(r => r.Outcome == BatchOutcome.Ran);
        Refused = rows.Count(r => r.Outcome == BatchOutcome.Refused);
        OutOfRange = rows.Count(r => r.Outcome == BatchOutcome.OutOfRange);
        ChargeTooHigh = rows.Count(r => r.Ran && r.ChargeTooHigh);
    }

    public IReadOnlyList<BatchJob> Jobs { get; }
    public IReadOnlyList<BatchRow> Rows { get; }
    public int Ran { get; }
    public int Refused { get; }
    public int OutOfRange { get; }
    /// <summary>Runs that ran but that GMP flags "the charge does not fit the case" (its PropellantChargeTooHigh).</summary>
    public int ChargeTooHigh { get; }
}

/// <summary>The batch runner. Many runs of GMP's engine, each on its own copy of the load, on
/// <see cref="DefaultWorkers"/> threads (half the cores, or the number the user set; all cores but one in earlier versions);
/// the threading, progress and cancel that the Monte Carlo had, taken out so both use the one copy
/// (<see cref="MonteCarlo.Run"/> runs on <see cref="For"/>). Blocks: call it on a background thread. Nothing here changes the
/// load it is given.</summary>
public static class Batch
{
    /// <summary>Set for one caller (it flows with the caller's async context into the batch's worker threads, and nowhere
    /// else): every batch run under it counts what each item allocated on the thread that ran it. A batch run inside an
    /// item is not counted as items of its own (no double count). Null, as it always is outside tests: nothing is
    /// measured.</summary>
    internal static readonly AsyncLocal<BatchMeter?> Meter = new();

    /// <summary>The number of engine runs at once the user set (<see cref="Prefs.EngineWorkers"/>); 0 = half the
    /// cores. Never more than the cores.</summary>
    public static int Workers
    {
        get => Volatile.Read(ref _workers);
        set => Volatile.Write(ref _workers, Math.Clamp(value, 0, Prefs.MaxEngineWorkers));
    }
    static int _workers;

    /// <summary>Half the cores (at least one), or the number set in <see cref="Workers"/>, capped at the cores,
    /// so a batch or a sweep leaves the rest of the machine room (the memory guard, other programs). It was all cores but
    /// one in earlier versions.</summary>
    public static int DefaultWorkers => RunCache.InReference ? 1 : Workers > 0 ? Math.Min(Workers, Environment.ProcessorCount) : Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>How deep this thread is in a batch's or a sweep's item: a sweep started inside one runs on that thread
    /// alone, so parallel work never nests into more threads than <see cref="DefaultWorkers"/>.</summary>
    [ThreadStatic] static int _depth;

    /// <summary>True on a thread running an item of a batch or a sweep.</summary>
    public static bool InItem => _depth > 0;

    /// <summary>Runs <paramref name="work"/> for 0 … <paramref name="count"/>−1 on <paramref name="workers"/> threads (0:
    /// <see cref="DefaultWorkers"/>). <paramref name="progress"/> is told how many are done (from worker threads, about every hundredth, and
    /// at the end). Cancelling throws <see cref="OperationCanceledException"/>; an exception in <paramref name="work"/> stops
    /// the batch and is thrown, so work that may fail catches its own.</summary>
    public static void For(int count, int workers, Action<int> work, Action<int>? progress = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (count <= 0) return;
        int done = 0, step = Math.Max(1, count / 100);
        var po = new ParallelOptions { MaxDegreeOfParallelism = workers > 0 ? workers : DefaultWorkers, CancellationToken = ct };
        var meter = Meter.Value;
        using var run = LongRuns.Begin(count);   // The taskbar's progress (nothing outside the app)
        Parallel.For(0, count, po, i =>
        {
            ct.ThrowIfCancellationRequested();
            _depth++;
            try
            {
                if (meter == null) work(i);
                else
                {
                    // a batch the item runs itself (the finder's spread runs a Monte Carlo) is not metered as items of its
                    // own: what it allocates on this thread counts once, in this item
                    Meter.Value = null;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    try { work(i); }
                    finally { Meter.Value = meter; }
                    meter.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                }
            }
            finally { _depth--; }
            int d = Interlocked.Increment(ref done);
            if (d % step == 0 || d == count) { progress?.Invoke(d); run?.Report(d); }
        });
        ct.ThrowIfCancellationRequested();
        run?.Done();
    }

    /// <summary>Maps each item through <paramref name="work"/> on the batch's threads. An item whose work throws (anything
    /// but a cancel or running out of memory) gets <paramref name="failed"/>'s value, so no item is dropped.</summary>
    public static TOut[] Map<TIn, TOut>(IReadOnlyList<TIn> items, Func<TIn, TOut> work, Func<TIn, Exception, TOut> failed,
        int workers = 0, Action<int>? progress = null, CancellationToken ct = default)
    {
        var outs = new TOut[items.Count];
        For(items.Count, workers, i =>
        {
            try { outs[i] = work(items[i]); }
            catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { outs[i] = failed(items[i], e); }
        }, progress, ct);
        return outs;
    }

    /// <summary>Runs <paramref name="work"/> for 0 … <paramref name="count"/>−1, independent engine runs of a
    /// sweep, on up to <paramref name="workers"/> threads (0: <see cref="DefaultWorkers"/>), and gives the outputs in
    /// index order. Each output is what the same work gives on one thread, to the bit: the items share nothing they
    /// write, and each is placed by its index, not by when it ends. Inside another batch's or sweep's item it runs on
    /// that thread alone. As a plain loop would, it throws the exception of the lowest item that threw (the later items
    /// may have run); a cancel throws <see cref="OperationCanceledException"/>. <paramref name="progress"/> is told how many
    /// are done, as <see cref="For"/> tells it (the ladder's taskbar progress).</summary>
    public static T[] Sweep<T>(int count, Func<int, T> work, CancellationToken ct = default, int workers = 0, Action<int>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        var outs = new T[Math.Max(0, count)];
        if (count <= 0) return outs;
        int n = workers > 0 ? workers : DefaultWorkers;
        if (n <= 1 || count == 1 || InItem)
        {
            for (int i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                outs[i] = work(i);
                progress?.Invoke(i + 1);
            }
            return outs;
        }
        var failed = new Exception?[count];
        try
        {
            For(count, Math.Min(n, count), i =>
            {
                try { outs[i] = work(i); }
                catch (Exception e) when (e is not OutOfMemoryException) { failed[i] = e; }
            }, progress, ct);
        }
        catch (AggregateException) when (ct.IsCancellationRequested) { }
        ct.ThrowIfCancellationRequested();
        foreach (var e in failed)
            if (e != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e);
        return outs;
    }

    /// <summary>The settings a batch runs with: GMP's "compare" off (one engine run each) and, in BNP1 mode, the burn-rate
    /// seeds kept in memory (<see cref="Bnp1PowderStore.InMemory"/>, as the powder synthesis does), never written.</summary>
    public static Settings Plain(Settings settings, CancellationToken ct = default)
    {
        var s = Bnp1PowderStore.InMemory(settings, ct);
        return s.CompareGrt ? s with { CompareGrt = false } : s;
    }

    /// <summary>Runs each job on its own copy of the load through GMP's engine (<see cref="Simulation.Run"/>, as the canvas
    /// runs a load) and keeps its summary numbers. In BNP1 mode the powder is resolved once (<see cref="LadderSweep.Pinned"/>):
    /// with <paramref name="pinFrom"/>, once per job key, from the document it gives for that key and the load (a trade-off
    /// line: its copy at the load's own charge), and that powder is used for every job of the key, as the charge search and
    /// the ladder pin once. GMP's store seeds a powder with no BNP1 entry from a fit to the other model's velocity for the
    /// exact load, charge included, so pinning each copy anew would fit every charge to that model. Without
    /// <paramref name="pinFrom"/>, each copy's own powder is resolved from the copy. The load is a snapshot and is never
    /// changed.</summary>
    public static BatchRun Simulate(XDocument load, Settings settings, IReadOnlyList<BatchJob> jobs, int workers = 0,
        Action<int>? progress = null, CancellationToken ct = default, Func<string, XDocument, XDocument>? pinFrom = null)
    {
        var plain = Plain(settings, ct);
        var pins = new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Settings>>();
        Settings PinFor(BatchJob job, XDocument copy) => pinFrom == null || plain.Model != InteriorModel.Bnp1
            ? LadderSweep.Pinned(copy, plain)
            : pins.GetOrAdd(job.Key, key => new Lazy<Settings>(() => LadderSweep.Pinned(pinFrom(key, new XDocument(load)), plain))).Value;
        var rows = Map(jobs, job =>
        {
            var copy = job.Change(new XDocument(load));
            if (copy == null) return BatchRow.OutOfRange();
            // A row this copy gave before (the same text, settings, powder, data and engine) is taken from memory
            var (with, powder) = RunCache.Pin(copy, PinFor(job, copy));
            var key = RunCache.KeyOf(copy, with, powder, 0);
            if (RunCache.Rows.TryGet(key, out var kept)) return kept;
            var sim = Simulation.Run(copy, with);
            var row = BatchRow.Of(sim.Result, sim.ChargeKg, sim.ShotStartBar);
            RunCache.Rows.Put(key, row);
            return row;
        }, (_, _) => BatchRow.Refused(), workers, progress, ct);
        return new BatchRun(jobs, rows);
    }
}

/// <summary>The late-result rule of the Spreads sheet, for a sheet that runs batches. Each run gets a
/// ticket; starting another, cancelling or closing makes the old ticket stale, and a ticket is also stale when the open
/// load is no longer the one it ran on (another tab, or an edit). A result is written into the sheet only while its ticket
/// is current.</summary>
public sealed class RunGate
{
    Ticket? _now;

    public sealed class Ticket
    {
        internal Ticket(object? load, string stamp) { Load = load; Stamp = stamp; }
        internal readonly CancellationTokenSource Source = new();
        internal object? Load { get; }
        internal string Stamp { get; }
        public CancellationToken Token => Source.Token;
        public bool Cancelled => Source.IsCancellationRequested;
    }

    /// <summary>A run going on.</summary>
    public bool Busy => _now != null;

    /// <summary>A new run on <paramref name="load"/> as it is now (<paramref name="stamp"/>: its text): the old one is cancelled.</summary>
    public Ticket Start(object? load, string stamp)
    {
        _now?.Source.Cancel();
        return _now = new Ticket(load, stamp);
    }

    /// <summary>Cancels the run going on; its result, should it come, is dropped.</summary>
    public void Cancel() => _now?.Source.Cancel();

    /// <summary>Cancels and forgets the run going on (the sheet closed). Its source is not disposed here: the work may still
    /// be running with its token. The run's own <see cref="Done"/>, called once its work has ended, disposes it.</summary>
    public void Stop()
    {
        _now?.Source.Cancel();
        _now = null;
    }

    /// <summary>The run is still the sheet's own (not replaced or stopped), whether or not it was cancelled.</summary>
    public bool Owns(Ticket t) => ReferenceEquals(_now, t);

    /// <summary>A result of <paramref name="t"/> may be written: it is the run going on, not cancelled, the sheet is open,
    /// and the load open now is the same load with the same text.</summary>
    public bool Current(Ticket t, bool open, object? load, Func<string> stamp) =>
        open && Owns(t) && !t.Cancelled && ReferenceEquals(load, t.Load) && stamp() == t.Stamp;

    /// <summary>The run is over (it finished, failed or was cancelled): the sheet is no longer busy with it, and the ticket's
    /// cancellation source is disposed. Call it only after the run's work has ended (every sheet awaits its work first and
    /// checks <see cref="Current"/> before), so nothing holds the token any more. A ticket no longer current (replaced or
    /// stopped) is never the gate's own run, so the gate never cancels a disposed source.</summary>
    public void Done(Ticket t)
    {
        if (Owns(t)) _now = null;
        t.Source.Dispose();
    }

    /// <summary>A load's text as a stamp (an edit changes it).</summary>
    public static string StampOf(XDocument load) => load.ToString(SaveOptions.DisableFormatting);
}

/// <summary>What the items of a measured batch allocated (<see cref="Batch.Meter"/>): each item's bytes are read from its own
/// thread's allocation counter before and after it runs, so nothing another test or thread allocates is counted.</summary>
internal sealed class BatchMeter
{
    long items, bytes, most;

    public long Items => Interlocked.Read(ref items);
    public long Bytes => Interlocked.Read(ref bytes);
    /// <summary>The most one item allocated.</summary>
    public long Most => Interlocked.Read(ref most);

    internal void Add(long b)
    {
        Interlocked.Increment(ref items);
        Interlocked.Add(ref bytes, b);
        long m;
        while (b > (m = Interlocked.Read(ref most)) && Interlocked.CompareExchange(ref most, b, m) != m) { }
    }
}
