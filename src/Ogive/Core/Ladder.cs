using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What a ladder steps through.</summary>
public enum LadderAxis { Charge, SeatingDepth, BarrelLength }

/// <summary>One step: the value of the input stepped through, in GMP's base unit (kg for a charge, m for a length),
/// and the run made with it.</summary>
public sealed record LadderPoint(double Value, Simulation Sim)
{
    public bool Valid => Sim.HasNumbers;
    /// <summary>The charge the step was run with: the step's value on a charge ladder, the load's own otherwise.</summary>
    public double ChargeKg => Sim.ChargeKg;
    public double VelocityMs => Sim.Result.MuzzleVelocity;
    public double PressureBar => Sim.Result.MaxPressure;
    /// <summary>The same step in the model of Gordon's Reloading Tool, when the sweep was run with the comparison
    /// (GMP's ladder) and both sides have numbers; else null.</summary>
    public Simulation? Gordon => Sim.Gordon;
}

/// <summary>A sweep over one input, the rest of the load as it is. A charge sweep runs each point through GMP's own
/// ladder step (<c>LadderDriver.RunAt</c>), so a point equals what GMP shows for that charge. A seating-depth or
/// barrel-length sweep writes the input into a copy of the load the way the canvas does (GMP's units, its link to the
/// overall length) and runs it through <c>Interior.Run</c>. In BNP1 mode every step of those two uses the burn rate
/// of the load itself, resolved once, as GMP's charge ladder does for its steps: seeding each step anew would fit it
/// to the other model's velocity and hide what the sweep is for.</summary>
public sealed record LadderSweep(IReadOnlyList<LadderPoint> Points, double MaxAllowedBar, double LoadChargeKg)
{
    public LadderAxis Axis { get; init; } = LadderAxis.Charge;
    /// <summary>The load's own value of the input stepped through (base unit).</summary>
    public double LoadValue { get; init; } = LoadChargeKg;
    /// <summary>True when the steps are the load's own saved ladder (GMP's <c>LadderDriver.StepCharges</c> and the
    /// load's charge), not a range chosen in Ogive.</summary>
    public bool Saved { get; init; }

    /// <summary>The step run with the load's own value exactly (the load as it is), or −1 when the ladder has none.</summary>
    public int LoadIndex
    {
        get
        {
            for (int i = 0; i < Points.Count; i++)
                if (Points[i].Value == LoadValue) return i;
            return -1;
        }
    }

    /// <summary>Where the pressure curve crosses the limit, interpolated between the two sweep points around it.</summary>
    public double? LimitChargeKg => CrossingKg(1.0);

    /// <summary>The charge at which peak pressure first reaches a fraction of the limit (1 = the limit itself),
    /// interpolated between the two sweep points around it; null when the sweep never crosses it.</summary>
    public double? CrossingKg(double fraction) =>
        Crossing(fraction) is { } c ? c.Below.Value + (c.AtOrOver.Value - c.Below.Value) * c.Part : null;

    /// <summary>The two points that ran between which peak pressure first reaches a fraction of the limit, and how
    /// far between them (0..1). Points that did not run are stepped over, never taken as "under the limit": a
    /// crossing next to one is still found.</summary>
    public (LadderPoint Below, LadderPoint AtOrOver, double Part)? Crossing(double fraction)
    {
        double level = MaxAllowedBar * fraction;
        if (level <= 0) return null;
        LadderPoint? a = null;
        foreach (var b in Points)
        {
            if (!b.Valid) continue;
            if (a != null && a.PressureBar < level && b.PressureBar >= level)
                return (a, b, (level - a.PressureBar) / (b.PressureBar - a.PressureBar));
            a = b;
        }
        return null;
    }

    /// <summary>The barrel time (GMP's lead time from 10 % of peak, ms) where peak pressure first reaches a fraction
    /// of the limit, interpolated like <see cref="CrossingKg"/>; null when the sweep never crosses it.</summary>
    public double? LeadTimeAt(double fraction)
    {
        if (Crossing(fraction) is not { } c) return null;
        double ta = c.Below.Sim.Result.BulletLeadTime10Pmax, tb = c.AtOrOver.Sim.Result.BulletLeadTime10Pmax;
        return ta + (tb - ta) * c.Part;
    }

    /// <summary>True when even the lowest valid charge of the sweep is at or over a fraction of the limit.</summary>
    public bool StartsAbove(double fraction) =>
        MaxAllowedBar > 0 && Points.FirstOrDefault(p => p.Valid) is { } first && first.PressureBar >= MaxAllowedBar * fraction;

    public static IReadOnlyList<double> Charges(double fromKg, double toKg, int count)
    {
        count = Math.Clamp(count, 2, 61);
        var list = new double[count];
        for (int i = 0; i < count; i++) list[i] = fromKg + (toKg - fromKg) * i / (count - 1);
        return list;
    }

    public static LadderSweep Run(XDocument load, Settings settings, double fromKg, double toKg, int count,
        CancellationToken ct = default) => Run(load, settings, Charges(fromKg, toKg, count), ct);

    /// <summary>A charge ladder over the given charges (kg), each one GMP's own ladder step. With
    /// <paramref name="compare"/> (the ladder page), in BNP1 mode with GMP's "compare" setting on, each step also
    /// carries its run in the model of Gordon's Reloading Tool, GMP's <c>LadderStep.Compare</c>.</summary>
    public static LadderSweep Run(XDocument load, Settings settings, IReadOnlyList<double> chargesKg, CancellationToken ct = default,
        bool compare = false)
    {
        var (w, p) = GrtLoad.Parse(load);
        // The steps run at once on the batch's threads and repeat steps come from memory; each step is GMP's
        // ladder step to the bit, in the steps' order. In BNP1 mode the powder is resolved once for the load (each step
        // asked the resolver for the same load before, and got the same powder)
        var (with, _) = RunCache.Pin(load, settings);
        string stamp = RunCache.StampOf(load);
        // every step reads the same load side by side, as it read it one after another before: GMP's step only reads it,
        // and LINQ to XML's reads are safe at once (the one lazy change a read makes, text to a node, is an atomic swap)
        using var run = LongRuns.Begin(chargesKg.Count, "Win.Run.Ladder");   // The taskbar's progress
        var sims = Batch.Sweep(chargesKg.Count, i => RunCache.Shared.RunAt(load, with, chargesKg[i], compare, stamp), ct,
            progress: d => run?.Report(d));
        var points = new List<LadderPoint>(chargesKg.Count);
        for (int i = 0; i < sims.Length; i++) points.Add(new(chargesKg[i], sims[i]));
        run?.Done();
        return new(points, w.pMaxZul, p.mc);
    }

    /// <summary>The load's own value of an input (base unit), read the way a sweep of it reads it: the charge as GMP
    /// parses it (so a step at it is GMP's run of the load itself), a length as the canvas reads it.</summary>
    public static double OwnValue(XDocument load, LadderAxis axis) => axis == LadderAxis.Charge
        ? GrtLoad.Parse(load).P.mc
        : LoadEdit.GetBase(new LoadDocument(new XDocument(load)), Field(axis));

    /// <summary>The steps with the load's own value among them, so "the load as it is" is a real step with the
    /// canvas's numbers, not the nearest one. A step within a millionth of it is replaced by it; outside
    /// the range (<paramref name="from"/> to <paramref name="to"/>, else the steps' own), or with no value, the steps
    /// stay as they are: a range that ends on the load keeps it though its last whole step falls short. Ascending order
    /// is kept.</summary>
    public static IReadOnlyList<double> WithLoad(IReadOnlyList<double> values, double own, double? from = null, double? to = null)
    {
        if (!(own > 0) || values.Count == 0) return values;
        double lo = Math.Min(from ?? values.Min(), values.Min()), hi = Math.Max(to ?? values.Max(), values.Max()), near = Math.Abs(own) * 1e-6;
        if (own < lo - near || own > hi + near) return values;
        var list = values.ToList();
        int close = list.FindIndex(v => Math.Abs(v - own) <= near);
        if (close >= 0) list[close] = own;
        else list.Add(own);
        list.Sort();
        return list;
    }

    /// <summary>The charges (kg) of the load's own saved ladder, lowest first and ending with the load's charge: GMP's
    /// <c>LadderDriver.StepCharges</c> (the main charge less the saved gaps, or the ladder step each) and the main
    /// charge itself, as GMP runs them. GMP runs the steps even when it marks the ladder as wrong
    /// (<c>LadderDriver.Compute</c> never asks <c>LadderError</c>; the mark is only a note on the powder mass row), so
    /// Ogive does too and says so (<see cref="SavedLadderWrong"/>). Null when the load has no ladder (laddercnt under 2
    /// or no step), its saved steps cannot be read, or a step's charge is not above 0 (the engine cannot run it): then
    /// Ogive's own range is used.</summary>
    public static IReadOnlyList<double>? SavedCharges(XDocument load)
    {
        var (_, p) = GrtLoad.Parse(load);
        if (!(p.mc > 0)) return null;
        var custom = GrtLoad.LadderSteps(load);
        if (custom is null) return null;
        var steps = LadderDriver.StepCharges(p, custom);
        if (steps.Count == 0 || steps.Any(c => !(c > 0))) return null;
        return steps.Reverse().Append(p.mc).ToList();
    }

    /// <summary>GMP's mark on the load's saved ladder (<c>LadderDriver.LadderError</c>, its Err_laddermc): a step not
    /// above 0, or the steps adding up to the whole charge.</summary>
    public static bool SavedLadderWrong(XDocument load)
    {
        var (_, p) = GrtLoad.Parse(load);
        return p.laddercnt > 1 && LadderDriver.LadderError(p, GrtLoad.LadderSteps(load));
    }

    /// <summary>The input a sweep steps through.</summary>
    public static FieldDef Field(LadderAxis axis) => axis switch
    {
        LadderAxis.SeatingDepth => Fields.SeatingDepth,
        LadderAxis.BarrelLength => Fields.BarrelLength,
        _ => Fields.Charge,
    };

    /// <summary>A copy of the load with the input set to a value (base unit), written as the canvas writes it.</summary>
    public static XDocument At(XDocument load, LadderAxis axis, double value)
    {
        var doc = new LoadDocument(new XDocument(load));
        LoadEdit.SetBase(doc, Field(axis), value);
        return doc.Snapshot();
    }

    /// <summary>The settings a seating-depth or barrel-length sweep runs with: in BNP1 mode the resolver is replaced
    /// by the load's own powder, resolved once here (null when it has none, as GMP's engine treats a failed lookup).
    /// The comparison with Gordon's model is left out (the grid, sensitivity and explanations run many points); the
    /// ladder page asks for it on a sweep (<c>compare</c>), as GMP's ladder compares every step.</summary>
    public static Settings Pinned(XDocument load, Settings settings)
    {
        if (settings.CompareGrt) settings = settings with { CompareGrt = false };
        if (settings.Model != InteriorModel.Bnp1 || settings.Bnp1Powder is not { } resolve) return settings;
        Bnp1Powder? powder = null;
        try { powder = resolve(load); }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return settings with { Bnp1Powder = _ => powder };
    }

    public static LadderSweep Run(LadderAxis axis, XDocument load, Settings settings, double from, double to, int count,
        CancellationToken ct = default) => Run(axis, load, settings, Charges(from, to, count), ct);

    /// <summary>A sweep over the given values (base unit) of one input. With <paramref name="compare"/>, in BNP1 mode
    /// with GMP's "compare" setting on, each step also carries its run in the model of Gordon's Reloading Tool: a
    /// charge step as GMP's ladder step (<see cref="Simulation.RunAt"/>), a seating-depth or barrel-length step as the
    /// canvas compares the load with that value (GMP's <c>Interior.RunBoth</c>; GMP has no such ladder). That model
    /// needs no burn rate, so the pinned powder leaves its side as it is.</summary>
    public static LadderSweep Run(LadderAxis axis, XDocument load, Settings settings, IReadOnlyList<double> values,
        CancellationToken ct = default, bool compare = false)
    {
        if (axis == LadderAxis.Charge) return Run(load, settings, values, ct, compare);
        var (w, p) = GrtLoad.Parse(load);
        var with = Pinned(load, settings);
        if (compare && settings.CompareGrt) with = with with { CompareGrt = true };
        double own = OwnValue(load, axis);
        // the load's own step is the load as it is: written back from the base unit, a length can
        // come back one bit off the file's number, and the seating depth would move the OAL.
        // Each step's copy is written on the thread that runs it; the runs go at once, repeats from memory
        using var run = LongRuns.Begin(values.Count, "Win.Run.Ladder");   // The taskbar's progress
        var sims = Batch.Sweep(values.Count, i => RunCache.Shared.Run(values[i] == own ? load : At(load, axis, values[i]), with), ct,
            progress: d => run?.Report(d));
        var points = new List<LadderPoint>(values.Count);
        for (int i = 0; i < sims.Length; i++) points.Add(new(values[i], sims[i]));
        run?.Done();
        return new(points, w.pMaxZul, p.mc) { Axis = axis, LoadValue = own };
    }
}
