using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>An input the Monte Carlo varies. The order is the order of <see cref="McSpreads"/>, of the per-sample
/// inputs a result keeps and of the random streams (do not reorder: a seed's result would change).</summary>
public enum McInput { Charge, CaseVolume, BulletWeight, Seating, Temperature }

/// <summary>One input's spread: on or off, and its standard deviation in GMP's base unit of the input (kg, m³, kg, m, and
/// for the powder temperature a difference in °C). Off, or an SD of 0, leaves the input as the load has it.</summary>
public sealed record McSpread(bool On, double Sd)
{
    public static readonly McSpread Off = new(false, 0);

    /// <summary>The input is varied: on, with an SD above 0 (and finite).</summary>
    public bool Varies => On && double.IsFinite(Sd) && Sd > 0;
}

/// <summary>The spread of every input. Each is off by default.</summary>
public sealed record McSpreads(McSpread Charge, McSpread CaseVolume, McSpread BulletWeight, McSpread Seating, McSpread Temperature)
{
    public static readonly McSpreads None = new(McSpread.Off, McSpread.Off, McSpread.Off, McSpread.Off, McSpread.Off);

    public static readonly IReadOnlyList<McInput> Inputs = [McInput.Charge, McInput.CaseVolume, McInput.BulletWeight, McInput.Seating, McInput.Temperature];

    public McSpread this[McInput input] => input switch
    {
        McInput.Charge => Charge,
        McInput.CaseVolume => CaseVolume,
        McInput.BulletWeight => BulletWeight,
        McInput.Seating => Seating,
        _ => Temperature,
    };

    /// <summary>The same spreads with one input's changed.</summary>
    public McSpreads With(McInput input, McSpread spread) => input switch
    {
        McInput.Charge => this with { Charge = spread },
        McInput.CaseVolume => this with { CaseVolume = spread },
        McInput.BulletWeight => this with { BulletWeight = spread },
        McInput.Seating => this with { Seating = spread },
        _ => this with { Temperature = spread },
    };

    /// <summary>Only one input's spread on (the others off): a one-at-a-time run. With the same seed, that input's draws are
    /// the very ones it had in the full run.</summary>
    public McSpreads Only(McInput input) => None.With(input, this[input]);

    public bool AnyVaries => Inputs.Any(i => this[i].Varies);
}

/// <summary>How a run is made: the sample count, the seed, and the powder temperature the spread is centred on (null: the
/// load's own; else a range day's, °C). <see cref="Workers"/> 0 is all cores but one.</summary>
public sealed record McOptions(int Samples = MonteCarlo.DefaultSamples, int Seed = 1, double? CentreTempC = null, int Workers = 0);

/// <summary>What became of one sample.</summary>
public enum McOutcome : byte
{
    /// <summary>GMP's engine gave numbers and the bullet left the barrel: counted in the statistics.</summary>
    Ran,
    /// <summary>GMP's engine gave no numbers for it (its invalid flags), the bullet did not leave the barrel, or it threw.</summary>
    Refused,
    /// <summary>A drawn input was past what GMP's engine accepts (a mass or volume of 0 or less, a seating depth below 0, a
    /// powder temperature outside −60 to 80 °C): not run.</summary>
    OutOfRange,
}

/// <summary>One quantity's statistics over the samples that ran: mean, SD (n−1) and ES exactly as GMP's
/// <see cref="ChargeStats"/> works them out for a measured string, and the 5th, 50th and 95th percentiles (linear
/// between the two nearest samples, R's type 7). <see cref="Sd"/> is null under 2 samples, as GMP has it.</summary>
public sealed record McStat(double Mean, double? Sd, double Es, double Min, double Max, double P5, double P50, double P95, int Count);

/// <summary>A finished Monte Carlo run. All numbers are model estimates in GMP's base units (m/s, bar). Per sample it keeps
/// the drawn inputs, the muzzle velocity and the peak pressure (NaN when not run or refused) and what became of it; no
/// curve is kept.</summary>
public sealed class McResult
{
    internal McResult(McSpreads spreads, McOptions options, Simulation own, double[][] inputs, double[] velocity, double[] pressure,
        McOutcome[] outcome, int chargeTooHigh)
    {
        Spreads = spreads;
        Seed = options.Seed;
        Samples = velocity.Length;
        CentreTempC = options.CentreTempC;
        Own = RangeRun.Valid(own) ? own.Result : null;
        OwnVelocity = Own?.MuzzleVelocity ?? double.NaN;
        OwnPressure = Own?.MaxPressure ?? double.NaN;
        LimitBar = own.MaxAllowedBar;
        Inputs = inputs;
        Velocity = velocity;
        Pressure = pressure;
        Outcome = outcome;
        Ran = outcome.Count(o => o == McOutcome.Ran);
        Refused = outcome.Count(o => o == McOutcome.Refused);
        OutOfRange = outcome.Count(o => o == McOutcome.OutOfRange);
        ChargeTooHigh = chargeTooHigh;
        (VelocityStats, PressureStats) = MonteCarlo.Stats(velocity, pressure, outcome);
    }

    public McSpreads Spreads { get; }
    public int Seed { get; }
    public int Samples { get; }
    /// <summary>The range day's powder temperature the run was centred on (°C); null for the load's own.</summary>
    public double? CentreTempC { get; }
    /// <summary>GMP's own result for the load (at the range day's temperature when centred on one), every spread at zero;
    /// null when it has no numbers. <see cref="OwnVelocity"/> and <see cref="OwnPressure"/> are its numbers (NaN without).</summary>
    public Result? Own { get; }
    public double OwnVelocity { get; }
    public double OwnPressure { get; }
    /// <summary>The cartridge's maximum allowed pressure in the load (GMP's pMaxZul, bar); 0 when not set.</summary>
    public double LimitBar { get; }
    /// <summary>Per input (in <see cref="McInput"/> order), per sample: the value it was run with, in GMP's base unit (the
    /// load's own when the input is not varied).</summary>
    public IReadOnlyList<double[]> Inputs { get; }
    public double[] Velocity { get; }
    public double[] Pressure { get; }
    public McOutcome[] Outcome { get; }
    public int Ran { get; }
    public int Refused { get; }
    public int OutOfRange { get; }
    /// <summary>Samples that ran but that GMP flags "the charge does not fit the case" (its PropellantChargeTooHigh). They
    /// are in the statistics, as GMP still shows their numbers, and their count is said.</summary>
    public int ChargeTooHigh { get; }
    /// <summary>Null when fewer than <see cref="MonteCarlo.MinRan"/> samples ran: then there is no spread to show.</summary>
    public McStat? VelocityStats { get; }
    public McStat? PressureStats { get; }
}

/// <summary>The Monte Carlo through GMP's engine. Each sample is one plain run of GMP's engine
/// (<see cref="Simulation.Run"/>, as the canvas runs the load) on a copy of the load with the varied inputs written as the
/// canvas writes them (<see cref="LoadEdit.SetBase"/>; the overall length follows the seating depth by GMP's link). An
/// input that is not varied is not written at all, so with every spread at zero each sample is the load as it is and
/// gives GMP's own numbers to the last digit. Draws are a normal distribution cut at ±4 SD. Each sample's draws come from
/// its own SplitMix64 stream keyed by the seed, the sample and the input, so the result does not depend on how the
/// threads were scheduled, and a one-at-a-time run (<see cref="McSpreads.Only"/>) draws exactly what the full run drew
/// for that input. Same seed, same machine: the same result bit for bit (the draws use Math.Log and Math.Cos, and GMP's
/// engine its own maths, so another processor or runtime may differ in the last digit).</summary>
public static class MonteCarlo
{
    public const int MinSamples = 100, MaxSamples = 10_000, DefaultSamples = 1000;
    /// <summary>The cut of the normal distribution, in SDs.</summary>
    public const double Cut = 4;
    /// <summary>Fewer samples that ran than this, and there is no spread to show.</summary>
    public const int MinRan = 2;

    /// <summary>The field each input is written to.</summary>
    public static FieldDef Field(McInput input) => input switch
    {
        McInput.Charge => Fields.Charge,
        McInput.CaseVolume => Fields.CaseVolume,
        McInput.BulletWeight => Fields.BulletWeight,
        McInput.Seating => Fields.SeatingDepth,
        _ => Fields.Temperature,
    };

    /// <summary>A value GMP's engine accepts for the input (base unit): a mass or volume above 0, a seating depth of 0 or
    /// more, a powder temperature in GMP's −60 to 80 °C.</summary>
    public static bool Accepts(McInput input, double value) => double.IsFinite(value) && input switch
    {
        McInput.Seating => value >= 0,
        McInput.Temperature => RangeDays.PowderOk(value),
        _ => value > 0,
    };

    public static int ClampSamples(int n) => Math.Clamp(n, MinSamples, MaxSamples);

    /// <summary>All cores but one (at least one).</summary>
    public static int DefaultWorkers => Batch.DefaultWorkers;

    /// <summary>The load a run starts from: the load itself, or at the range day's powder temperature (GMP's write of "pt",
    /// <see cref="RangeRun.AtTemperature"/>).</summary>
    public static XDocument Base(XDocument load, double? centreTempC) =>
        centreTempC is { } t ? RangeRun.AtTemperature(load, t) : load;

    /// <summary>The input's value in the load (base unit).</summary>
    public static double OwnValue(XDocument load, McInput input) => LoadEdit.GetBase(new LoadDocument(new XDocument(load)), Field(input));

    /// <summary>Runs the Monte Carlo. Blocks; call it on a background thread. <paramref name="progress"/> is told how many
    /// samples are done (from worker threads, now and then). Cancelling throws <see cref="OperationCanceledException"/>.
    /// The load is a snapshot and is never changed.</summary>
    public static McResult Run(XDocument load, Settings settings, McSpreads spreads, McOptions options,
        Action<int>? progress = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var kind = LongRuns.Kind("Win.Run.MonteCarlo");   // The taskbar names the run
        int n = ClampSamples(options.Samples);
        options = options with { Samples = n, Seed = RangePlans.TidySeed(options.Seed) };
        var start = Base(load, options.CentreTempC);
        var pinned = LadderSweep.Pinned(start, settings);
        var own = Simulation.Run(start, pinned);
        var inputs = McSpreads.Inputs;
        var owns = inputs.Select(i => OwnValue(start, i)).ToArray();
        var drawn = inputs.Select(_ => new double[n]).ToArray();
        var velocity = new double[n];
        var pressure = new double[n];
        var outcome = new McOutcome[n];
        var tooHigh = new bool[n];
        // The threading, progress and cancel are the batch runner's (one copy for both)
        Batch.For(n, options.Workers, i =>
        {
            bool changed = false, past = false;
            for (int k = 0; k < inputs.Count; k++)
            {
                var s = spreads[inputs[k]];
                double v = s.Varies ? owns[k] + Draw(options.Seed, i, k) * s.Sd : owns[k];
                drawn[k][i] = v;
                if (s.Varies) { changed = true; past |= !Accepts(inputs[k], v); }
            }
            velocity[i] = pressure[i] = double.NaN;
            if (past) outcome[i] = McOutcome.OutOfRange;
            else
            {
                try
                {
                    var sim = Simulation.Run(changed ? Sample(start, spreads, drawn, i) : start, pinned);
                    if (RangeRun.Valid(sim))
                    {
                        velocity[i] = sim.Result.MuzzleVelocity;
                        pressure[i] = sim.Result.MaxPressure;
                        tooHigh[i] = sim.Result.PropellantChargeTooHigh;
                        outcome[i] = McOutcome.Ran;
                    }
                    else outcome[i] = McOutcome.Refused;
                }
                catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { outcome[i] = McOutcome.Refused; }
            }
        }, progress, ct);
        return new McResult(spreads, options, own, drawn, velocity, pressure, outcome, tooHigh.Count(t => t));
    }

    /// <summary>A copy of the load with the varied inputs of sample <paramref name="i"/> written as the canvas writes them.</summary>
    static XDocument Sample(XDocument start, McSpreads spreads, double[][] drawn, int i)
    {
        var doc = new LoadDocument(new XDocument(start));
        for (int k = 0; k < McSpreads.Inputs.Count; k++)
            if (spreads[McSpreads.Inputs[k]].Varies) LoadEdit.SetBase(doc, Field(McSpreads.Inputs[k]), drawn[k][i]);
        return doc.Snapshot();
    }

    /// <summary>The standard normal draw, cut at ±<see cref="Cut"/> SD (drawn again past it), for one sample and input.
    /// Box–Muller on a SplitMix64 stream seeded from the seed, the sample and the input.</summary>
    public static double Draw(int seed, int sample, int input)
    {
        ulong state = Mix((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ Mix(((ulong)(uint)sample << 8) | (uint)input));
        while (true)
        {
            double u1 = Unit(ref state), u2 = Unit(ref state);
            double z = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            if (Math.Abs(z) <= Cut) return z;
        }
    }

    // SplitMix64 (as RangePlans.Shuffle): a step, and its finaliser
    static ulong Next(ref ulong state) => Mix(state += 0x9E3779B97F4A7C15UL);

    static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A number in (0, 1]: never 0, so its logarithm is finite.</summary>
    static double Unit(ref ulong state) => ((Next(ref state) >> 11) + 1) * (1.0 / (1UL << 53));

    /// <summary>The statistics of the samples that ran, through GMP's <see cref="ChargeStats"/> (the code Ogive uses for
    /// a measured string): each sample is a shot. Null for both under <see cref="MinRan"/> samples.</summary>
    internal static (McStat? Velocity, McStat? Pressure) Stats(double[] velocity, double[] pressure, McOutcome[] outcome)
    {
        var shots = new List<Shot>();
        for (int i = 0; i < outcome.Length; i++)
            if (outcome[i] == McOutcome.Ran) shots.Add(new Shot("", velocity[i], pressure[i], ""));
        if (shots.Count < MinRan || ChargeStats.For(new Charge("", 0, "", false, shots), null) is not { } st) return (null, null);
        return (Of(st.Velocity, shots.Select(s => s.VelocityMs).Where(v => v > 0)),
            Of(st.Pressure, shots.Select(s => s.PressureBar).Where(p => p > 0)));
    }

    static McStat? Of(Stat s, IEnumerable<double> values)
    {
        var sorted = values.ToArray();
        if (sorted.Length < MinRan) return null;
        Array.Sort(sorted);
        return new(s.Avg, s.Sd, s.Es, s.Min, s.Max, Percentile(sorted, 5), Percentile(sorted, 50), Percentile(sorted, 95), sorted.Length);
    }

    /// <summary>The <paramref name="pct"/>th percentile of sorted values, linear between the two nearest (R's type 7).</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double pct)
    {
        if (sorted.Count == 0) return double.NaN;
        double h = (sorted.Count - 1) * pct / 100;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }
}
