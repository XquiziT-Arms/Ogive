using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What one input does when it alone is a step higher or lower: the relative change of peak pressure, of
/// muzzle velocity and of barrel time (GMP's <c>Result.MuzzleTime</c>, the canvas's barrel time) (0.029 = 2.9 % more).</summary>
public sealed record SenseRow(FieldDef Field, double PressureUp, double PressureDown, double VelocityUp, double VelocityDown,
    double BarrelTimeUp = 0, double BarrelTimeDown = 0)
{
    public double Pressure => Math.Max(Math.Abs(PressureUp), Math.Abs(PressureDown));
    public double Velocity => Math.Max(Math.Abs(VelocityUp), Math.Abs(VelocityDown));
    public double BarrelTime => Math.Max(Math.Abs(BarrelTimeUp), Math.Abs(BarrelTimeDown));
}

/// <summary>Which result a sensitivity view shows.</summary>
public enum SenseQuantity { Pressure, Velocity, BarrelTime }

/// <summary>Two inputs changed together: each takes the steps of <see cref="Steps"/> (fractions of its value, 0 = as
/// it is), and every pair of steps is one run of GMP's engine. Cells[i, j] is input A at Steps[i] with input B at
/// Steps[j]; null when it did not run.</summary>
public sealed record SensePair(FieldDef A, FieldDef B, IReadOnlyList<double> Steps, Simulation?[,] Cells, Simulation Now)
{
    /// <summary>The relative change of a cell against the load as it is (0.029 = 2.9 % more); null without numbers.</summary>
    public double? Change(int i, int j, SenseQuantity q)
    {
        if (Cells[i, j] is not { HasNumbers: true } s) return null;
        return Sensitivity.Of(s.Result, q) / Sensitivity.Of(Now.Result, q) - 1;
    }
}

/// <summary>How the simulated load answers to small errors of its inputs and to the powder's temperature. Every
/// number is a run of GMP's engine on a copy of the load with one input changed, written the way the canvas writes
/// it; nothing is estimated here. In BNP1 mode the load's own burn rate is used for every run, as the ladders do.
/// It reads the load and never changes it.</summary>
public sealed record Sensitivity(IReadOnlyList<SenseRow> Rows, IReadOnlyList<LadderPoint> Temperature, double LoadTemperature, double MaxAllowedBar)
{
    /// <summary>The size of the step each input takes up and down: one percent of its value.</summary>
    public const double Step = 0.01;

    /// <summary>The inputs that are tried: what a reloader measures or sets, and the two powder constants that
    /// differ most from lot to lot.</summary>
    public static readonly IReadOnlyList<FieldDef> Inputs =
    [
        Fields.Charge, Fields.CaseVolume, Fields.BulletWeight, Fields.SeatingDepth, Fields.BarrelLength, Fields.StartPressure,
        Fields.BoreArea, Fields.Friction, Fields.Ba, Fields.Qex,
    ];

    /// <summary>The powder temperature (the field's base unit) where peak pressure first reaches the limit, between
    /// the two sweep points around it; null when the sweep never crosses it.</summary>
    public double? LimitTemperature
    {
        get
        {
            if (MaxAllowedBar <= 0) return null;
            LadderPoint? a = null;
            foreach (var b in Temperature)
            {
                if (!b.Valid) continue;   // a point that did not run is stepped over, not taken as under the limit
                if (a != null && a.PressureBar < MaxAllowedBar && b.PressureBar >= MaxAllowedBar)
                    return a.Value + (b.Value - a.Value) * (MaxAllowedBar - a.PressureBar) / (b.PressureBar - a.PressureBar);
                a = b;
            }
            return null;
        }
    }

    /// <summary>True when every temperature of the sweep that ran is at or over the limit.</summary>
    public bool OverThroughout => MaxAllowedBar > 0 && Temperature.Any(p => p.Valid) && Temperature.Where(p => p.Valid).All(p => p.PressureBar >= MaxAllowedBar);

    /// <summary>The hottest-running point of the sweep: the one with the highest peak pressure (null when none ran).</summary>
    public LadderPoint? Highest => Temperature.Where(p => p.Valid).MaxBy(p => p.PressureBar);

    /// <summary>False when the simulation gives the same pressure at every temperature (a powder without
    /// temperature coefficients).</summary>
    public bool TemperatureMatters
    {
        get
        {
            var valid = Temperature.Where(p => p.Valid).Select(p => p.PressureBar).ToList();
            return valid.Count > 1 && valid.Max() - valid.Min() > valid.Max() * 1e-6;
        }
    }

    /// <summary>Velocity (m/s) and peak pressure (bar) per degree at the load's own temperature: the slope between
    /// the two sweep points around it.</summary>
    public (double VelocityMs, double PressureBar)? PerDegree
    {
        get
        {
            var valid = Temperature.Where(p => p.Valid).ToList();
            for (int i = 1; i < valid.Count; i++)
            {
                var (a, b) = (valid[i - 1], valid[i]);
                if (b.Value <= a.Value || (LoadTemperature > b.Value && i < valid.Count - 1)) continue;
                return ((b.VelocityMs - a.VelocityMs) / (b.Value - a.Value), (b.PressureBar - a.PressureBar) / (b.Value - a.Value));
            }
            return null;
        }
    }

    /// <summary>The steps each input of a pair takes: two of <see cref="Step"/> down to two up.</summary>
    public static readonly IReadOnlyList<double> PairSteps = [-2 * Step, -Step, 0, Step, 2 * Step];

    /// <summary>The number of a result a sensitivity is taken of: bar, m/s or ms.</summary>
    public static double Of(Result r, SenseQuantity q) => q switch
    {
        SenseQuantity.Velocity => r.MuzzleVelocity,
        SenseQuantity.BarrelTime => r.MuzzleTime,
        _ => r.MaxPressure,
    };

    /// <summary>Two inputs changed together over <see cref="PairSteps"/>: both are written into one copy of the load
    /// the way the canvas writes them, and the copy runs through GMP's engine with the settings the single-input
    /// rows use. Null when the result on screen has no numbers, the inputs are the same, or either is 0 in the load.</summary>
    public static SensePair? Pair(XDocument load, Simulation now, Settings settings, FieldDef a, FieldDef b, CancellationToken ct = default)
    {
        if (a == b || !now.HasNumbers || !(now.Result.MaxPressure > 0 && now.Result.MuzzleVelocity > 0 && now.Result.MuzzleTime > 0)) return null;
        var with = LadderSweep.Pinned(load, settings);
        var doc = new LoadDocument(new XDocument(load));
        double va = LoadEdit.GetBase(doc, a), vb = LoadEdit.GetBase(doc, b);
        if (!(Math.Abs(va) > 0) || !(Math.Abs(vb) > 0)) return null;
        var steps = PairSteps;
        int n = steps.Count;
        // Each cell's copy is written on the thread that runs it; the cells run at once, repeats from memory,
        // each in its place
        var sims = Batch.Sweep(n * n, k =>
        {
            int i = k / n, j = k % n;
            var changed = new LoadDocument(new XDocument(load));
            // a step of 0 leaves the load's own number, not one written back from the base unit (I4)
            if (steps[i] != 0) LoadEdit.SetBase(changed, a, va * (1 + steps[i]));
            if (steps[j] != 0) LoadEdit.SetBase(changed, b, vb * (1 + steps[j]));
            return RunCache.Shared.Run(changed.Snapshot(), with);
        }, ct);
        var cells = new Simulation?[n, n];
        for (int k = 0; k < sims.Length; k++) cells[k / n, k % n] = sims[k];
        return new(a, b, steps, cells, now);
    }

    public static Sensitivity Of(XDocument load, Simulation now, Settings settings, IReadOnlyList<double> temperatures, CancellationToken ct = default)
    {
        var with = LadderSweep.Pinned(load, settings);
        var doc = new LoadDocument(new XDocument(load));
        // Each run's copy is written on the thread that runs it (the load and the canvas's reading of it are
        // only read there), the runs go at once on the batch's threads, repeats come from memory, and each result is
        // read from its own place: each input up and down, then the temperatures
        bool any = now.HasNumbers && now.Result.MaxPressure > 0 && now.Result.MuzzleVelocity > 0;
        var fields = any ? Inputs.Where(f => Math.Abs(LoadEdit.GetBase(doc, f)) > 0).ToList() : [];
        var jobs = new List<(FieldDef Field, double Value, bool Own)>(2 * fields.Count + temperatures.Count);
        foreach (var field in fields)
        {
            double value = LoadEdit.GetBase(doc, field);
            jobs.Add((field, value * (1 + Step), value * (1 + Step) == value));
            jobs.Add((field, value * (1 - Step), value * (1 - Step) == value));
        }
        double ownTemperature = LoadEdit.GetBase(doc, Fields.Temperature);
        foreach (var t in temperatures) jobs.Add((Fields.Temperature, t, t == ownTemperature));
        var sims = Batch.Sweep(jobs.Count, k =>
        {
            var (field, value, own) = jobs[k];
            var changed = new LoadDocument(new XDocument(load));
            if (!own) LoadEdit.SetBase(changed, field, value);   // own value: the load as it is (I4)
            return RunCache.Shared.Run(changed.Snapshot(), with);
        }, ct);

        var rows = new List<SenseRow>();
        if (any)
        {
            for (int f = 0; f < fields.Count; f++)
            {
                var field = fields[f];
                var (up, down) = (sims[2 * f], sims[2 * f + 1]);
                if (!up.HasNumbers || !down.HasNumbers) continue;
                double P(Simulation s) => s.Result.MaxPressure / now.Result.MaxPressure - 1;
                double V(Simulation s) => s.Result.MuzzleVelocity / now.Result.MuzzleVelocity - 1;
                double T(Simulation s) => now.Result.MuzzleTime > 0 ? s.Result.MuzzleTime / now.Result.MuzzleTime - 1 : 0;
                var row = new SenseRow(field, P(up), P(down), V(up), V(down), T(up), T(down));
                if (row.Pressure >= 5e-5 || row.Velocity >= 5e-5 || row.BarrelTime >= 5e-5) rows.Add(row);
            }
        }
        var sweep = temperatures.Select((t, k) => new LadderPoint(t, sims[2 * fields.Count + k])).ToList();
        return new(rows, sweep, LoadEdit.GetBase(doc, Fields.Temperature), now.MaxAllowedBar);
    }
}
