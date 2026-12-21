using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>One barrel length of a plan, the numbers GMP's engine gave for it, in GMP's base units:
/// metres of barrel, m/s, bar (peak and at the muzzle), joules, the burnt share as a fraction (GMP's <c>z</c>) and metres of
/// bullet travel where the powder is all burnt (NaN: still burning at the muzzle, as GMP shows no burnout point then). A run
/// GMP's engine refused has NaN numbers, never a number made up.</summary>
public readonly record struct BarrelPoint(double LengthM, bool Ran, double VelocityMs, double PressureBar, double MuzzlePressureBar,
    double EnergyJ, double Burnt, bool BurnoutInBarrel, double BurnoutM)
{
    public static BarrelPoint Refused(double lengthM) =>
        new(lengthM, false, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, false, double.NaN);

    /// <summary>The numbers of one of GMP's results, read as GMP's result view reads them (its muzzle pressure and energy,
    /// <c>z</c> for the powder burnt, the point of <c>PointIdxBurnout</c> for the burnout when <c>BurnoutInBarrel</c>).
    /// Refused unless it has numbers and the bullet left the barrel.</summary>
    public static BarrelPoint Of(Result r, double lengthM)
    {
        if (r.invalidData || r.invalidPressure || r.invalidPropellant || !(r.MuzzleVelocity > 0)) return Refused(lengthM);
        bool burnout = r.BurnoutInBarrel && r.PointIdxBurnout >= 0 && r.PointIdxBurnout < r.Points.Count;
        return new(lengthM, true, r.MuzzleVelocity, r.MaxPressure, r.MuzzlePressure, r.MuzzleEnergy, r.z,
            burnout, burnout ? r.Points[r.PointIdxBurnout].xp : double.NaN);
    }
}

/// <summary>One line of a plan: a powder (<see cref="TradeLine"/>: the load's own, or one put in through GMP's database code)
/// at a charge (kg). The load's own powder runs at the load's own charge, untouched; another powder at the charge the user
/// typed. Ogive never picks a charge.</summary>
public sealed record BarrelLine(TradeLine Powder, double ChargeKg)
{
    public bool Own => Powder.Own;

    /// <summary>The line's copy of the load at the load's own barrel length: the load itself for its own powder, else the
    /// powder put in through GMP's database code and the charge written as the canvas writes it. Null when the charge is not
    /// one GMP's engine takes.</summary>
    public XDocument? Copy(XDocument load)
    {
        if (Powder.Powder is not { } row) return load;
        if (!double.IsFinite(ChargeKg) || !(ChargeKg > 0)) return null;
        var doc = new LoadDocument(PowderSynthesis.WithPropellant(load, row.Get));
        LoadEdit.SetBase(doc, Fields.Charge, ChargeKg);
        return doc.Snapshot();
    }
}

/// <summary>A finished plan: for each line one point per barrel length (in the lengths' order), the load's own length (one of
/// the lengths when it is in the range) and the load's pressure limit (bar, 0 for none). Nothing is dropped or made up.</summary>
public sealed class BarrelRun
{
    internal BarrelRun(IReadOnlyList<BarrelLine> lines, IReadOnlyList<double> lengths, BarrelPoint[][] points, double ownLengthM, double limitBar, bool bnp1)
    {
        Lines = lines;
        LengthsM = lengths;
        Points = points;
        OwnLengthM = ownLengthM;
        LimitBar = limitBar;
        Bnp1 = bnp1;
        var all = points.SelectMany(p => p).ToList();
        Ran = all.Count(p => p.Ran);
        Refused = all.Count - Ran;
    }

    public IReadOnlyList<BarrelLine> Lines { get; }
    public IReadOnlyList<double> LengthsM { get; }
    /// <summary>Points[line][length].</summary>
    public IReadOnlyList<IReadOnlyList<BarrelPoint>> Points { get; }
    public double OwnLengthM { get; }
    public double LimitBar { get; }
    /// <summary>Run in BNP1 mode (each line's burn rate resolved once, at the load's own length).</summary>
    public bool Bnp1 { get; }
    public int Ran { get; }
    public int Refused { get; }
    /// <summary>The index of the load's own length, or −1 when the range leaves it out.</summary>
    public int OwnIndex
    {
        get
        {
            for (int i = 0; i < LengthsM.Count; i++)
                if (LengthsM[i] == OwnLengthM) return i;
            return -1;
        }
    }
}

/// <summary>What a stretch of barrel is worth on one line, in the model: the change in muzzle velocity and energy between two
/// barrel lengths that both ran, and the average per unit of barrel (per inch, or per 10 mm). Negative going shorter.</summary>
public readonly record struct BarrelLoss(double FromM, double ToM, double VelocityMs, double EnergyJ, double VelocityPerM, double EnergyPerM);

/// <summary>The barrel length planner. A load run at many barrel lengths through GMP's engine, the rest
/// of the load as it is: each length written into a copy the way the canvas writes it (<see cref="LadderSweep.At"/>) and run
/// through GMP's <c>Interior.Run</c> (<see cref="Simulation.Run"/>), the load's own length the load itself. Up to three powders
/// on one chart (<see cref="BarrelLine"/>). In BNP1 mode each line's burn rate is resolved once, from its copy at the load's
/// own length (<see cref="LadderSweep.Pinned"/>), as the barrel-length ladder does, so a length is not refitted to the other
/// model. Every number is a model estimate; the planner never suggests a barrel length, a charge or a seating depth. Blocks:
/// call it on a background thread. The load is never changed.</summary>
public static class BarrelPlan
{
    /// <summary>The most powders one chart holds.</summary>
    public const int MaxLines = 3;
    /// <summary>The fewest and most lengths a range runs (the ladder's bounds).</summary>
    public const int MinSteps = 2, MaxSteps = 61, DefaultSteps = 13;

    /// <summary>The lengths (m) of a typed range: <paramref name="steps"/> evenly from one end to the other, the load's own
    /// length among them when it is in the range (<see cref="LadderSweep.WithLoad"/>). Null when an end is not above 0 or not
    /// finite, or the ends are the same.</summary>
    public static IReadOnlyList<double>? Lengths(double fromM, double toM, int steps, double ownM = double.NaN)
    {
        if (!double.IsFinite(fromM) || !double.IsFinite(toM) || !(fromM > 0) || !(toM > 0) || fromM == toM) return null;
        if (fromM > toM) (fromM, toM) = (toM, fromM);
        var list = LadderSweep.Charges(fromM, toM, Math.Clamp(steps, MinSteps, MaxSteps));
        return double.IsFinite(ownM) ? LadderSweep.WithLoad(list, ownM, fromM, toM) : list;
    }

    /// <summary>The load's own barrel length (m), as the canvas reads it.</summary>
    public static double OwnLength(XDocument load) => LadderSweep.OwnValue(load, LadderAxis.BarrelLength);

    /// <summary>The range a plan opens with: from half the load's barrel length to a quarter longer than it, so a cut, a short
    /// or suppressed build and a handgun-length stub all show. Not a suggestion: only the span the chart starts on. Null when
    /// the load has no barrel length.</summary>
    public static (double FromM, double ToM)? DefaultRange(XDocument load)
    {
        double own = OwnLength(load);
        return own > 0 && double.IsFinite(own) ? (own * 0.5, own * 1.25) : null;
    }

    /// <summary>Runs every line at every length. A refused run, or a line whose charge GMP's engine does not take, gives NaN
    /// points at their lengths.</summary>
    public static BarrelRun Run(XDocument load, Settings settings, IReadOnlyList<BarrelLine> lines, IReadOnlyList<double> lengthsM,
        int workers = 0, Action<int>? progress = null, CancellationToken ct = default)
    {
        if (lines.Count > MaxLines) throw new ArgumentException($"At most {MaxLines} lines.", nameof(lines));
        var (w, _) = GrtLoad.Parse(load);
        double own = OwnLength(load);
        var plain = Batch.Plain(settings, ct);
        // each line's copy at the load's own length, and its burn rate resolved once from it (BNP1)
        var copies = lines.Select(l => l.Copy(load)).ToArray();
        var pinned = copies.Select(c => c == null ? plain : LadderSweep.Pinned(c, plain)).ToArray();
        var jobs = new List<(int Line, int Index)>(lines.Count * lengthsM.Count);
        for (int i = 0; i < lines.Count; i++)
            for (int j = 0; j < lengthsM.Count; j++) jobs.Add((i, j));
        var done = Batch.Map(jobs, job =>
        {
            ct.ThrowIfCancellationRequested();
            double m = lengthsM[job.Index];
            if (copies[job.Line] is not { } copy || !double.IsFinite(m) || !(m > 0)) return BarrelPoint.Refused(m);
            return At(copy, pinned[job.Line], m, own);
        }, (job, e) =>
        {
            Trouble.Log("running a barrel length", e);
            return BarrelPoint.Refused(lengthsM[job.Index]);
        }, workers, progress, ct);
        var points = new BarrelPoint[lines.Count][];
        for (int i = 0; i < lines.Count; i++)
        {
            points[i] = new BarrelPoint[lengthsM.Count];
            for (int j = 0; j < lengthsM.Count; j++) points[i][j] = done[i * lengthsM.Count + j];
        }
        return new BarrelRun(lines, lengthsM, points, own, w.pMaxZul, settings.Model == InteriorModel.Bnp1);
    }

    /// <summary>One length of one line: the line's copy with the length written as the canvas writes it (the load's own length:
    /// the copy as it is, so the load's own numbers come back to the last digit), run through GMP's engine.</summary>
    public static BarrelPoint At(XDocument copy, Settings settings, double lengthM, double ownM)
    {
        var doc = lengthM == ownM ? copy : LadderSweep.At(copy, LadderAxis.BarrelLength, lengthM);
        var sim = Simulation.Run(doc, settings);
        return BarrelPoint.Of(sim.Result, lengthM);
    }

    /// <summary>What each stretch between neighbouring lengths that ran is worth, shortest first: from the shorter length to the
    /// longer one (positive when the longer barrel is faster). A length that did not run is stepped over.</summary>
    public static IReadOnlyList<BarrelLoss> Steps(IReadOnlyList<BarrelPoint> points)
    {
        var ran = points.Where(p => p.Ran).OrderBy(p => p.LengthM).ToList();
        var list = new List<BarrelLoss>();
        for (int i = 1; i < ran.Count; i++) list.Add(Between(ran[i - 1], ran[i]));
        return list;
    }

    /// <summary>The change from <paramref name="from"/> to <paramref name="to"/> (velocity and energy at <paramref name="to"/>
    /// less at <paramref name="from"/>), and the average per metre of barrel between them.</summary>
    public static BarrelLoss Between(BarrelPoint from, BarrelPoint to)
    {
        double dv = to.VelocityMs - from.VelocityMs, de = to.EnergyJ - from.EnergyJ, dl = to.LengthM - from.LengthM;
        return new(from.LengthM, to.LengthM, dv, de, dl != 0 ? dv / dl : double.NaN, dl != 0 ? de / dl : double.NaN);
    }

    /// <summary>The shortest length at which the powder is all burnt before the muzzle with every longer length that ran
    /// burning out too; null when it never is, or is at the longest length only when that is still burning.</summary>
    public static double? BurntOutFrom(IReadOnlyList<BarrelPoint> points)
    {
        var ran = points.Where(p => p.Ran).OrderBy(p => p.LengthM).ToList();
        double? from = null;
        for (int i = ran.Count - 1; i >= 0; i--)
        {
            if (!ran[i].BurnoutInBarrel) break;
            from = ran[i].LengthM;
        }
        return from;
    }
}
