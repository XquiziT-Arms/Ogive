using System.Xml.Linq;
using Grt.Core;

namespace Ogive.Core;

/// <summary>One of GMP's models as the second opinion runs it: the model of Gordon's Reloading Tool (GMP mode), or GMP's
/// BNP1 model at one of the heat-loss steps GMP offers (<see cref="EngineModel.HeatLossSteps"/>).</summary>
public sealed record OpinionModel(bool Bnp1, double HeatLoss)
{
    /// <summary>Gordon's model first, then BNP1 at each heat-loss step, in GMP's order (full to none).</summary>
    public static IReadOnlyList<OpinionModel> All { get; } =
        [new(false, 1), .. EngineModel.HeatLossSteps.Select(h => new OpinionModel(true, h))];

    /// <summary>True when this is the model the loads run with now (GMP's model switch and heat loss).</summary>
    public bool IsInUse(bool bnp1, double heatLoss) => Bnp1 == bnp1 && (!bnp1 || HeatLoss == EngineModel.HeatLoss(heatLoss));
}

/// <summary>The load through one model: GMP's result (null when the run failed) and, with measured shots, GMP's Chrono vs Sim
/// for the same settings (null without usable shots).</summary>
public sealed record OpinionRow(OpinionModel Model, Simulation? Sim, ChronoVsSimResult? Chrono)
{
    public bool HasNumbers => Sim is { HasNumbers: true };
    public bool Seeded => Sim is { Seeded: true };
    public double PeakBar => HasNumbers ? Sim!.Result.MaxPressure : double.NaN;
    public double VelocityMs => HasNumbers ? Sim!.Result.MuzzleVelocity : double.NaN;
    /// <summary>The time of peak pressure from the start of the run, in ms: the time of GMP's peak point.</summary>
    public double TimeToPeakMs => HasNumbers && Sim!.Result.PointIdxPmax is var i && i >= 0 && i < Sim.Result.Points.Count
        ? Sim.Result.Points[i].time : double.NaN;
    /// <summary>All the powder burnt before the muzzle (GMP's <c>BurnoutInBarrel</c> with its point).</summary>
    public bool BurnoutInBarrel => HasNumbers && Sim!.Result.BurnoutInBarrel && Sim.Result.PointIdxBurnout >= 0
        && Sim.Result.PointIdxBurnout < Sim.Result.Points.Count;
    /// <summary>Where all the powder is burnt, as bullet travel in m (as GMP's report and Ogive's batch rows take it); NaN
    /// when it is still burning at the muzzle.</summary>
    public double BurnoutM => BurnoutInBarrel ? Sim!.Result.Points[Sim.Result.PointIdxBurnout].xp : double.NaN;
    /// <summary>The share of the powder burnt at the muzzle, 0 to 1 (GMP's z).</summary>
    public double Burnt => HasNumbers ? Sim!.Result.z : double.NaN;
}

public enum OpinionQuantity { Peak, Velocity, Burnout, TimeToPeak }

/// <summary>How the models with numbers compare on one quantity. <see cref="Agree"/>: the spread (highest minus lowest) is
/// at most <see cref="SecondOpinion.AgreeShare"/> of the middle of the two. A fact about the models, never which one is
/// right. <see cref="Highest"/> and <see cref="Lowest"/> are row indexes (-1 when not compared). For burnout,
/// <see cref="Mixed"/> is true when some models burn all the powder in the barrel and others do not (a split), and
/// <see cref="NoneInBarrel"/> when no model does (nothing to compare: they agree it is still burning).</summary>
public sealed record OpinionSpread(OpinionQuantity Quantity, int Compared, bool Agree, double Spread, double Share,
    int Highest, int Lowest, bool Mixed = false, bool NoneInBarrel = false)
{
    public bool CanCompare => Compared >= 2;
}

/// <summary>A second-opinion run: a row per model in <see cref="OpinionModel.All"/>'s order, the four quantities compared,
/// and with measured shots, how far each model's velocities are from them.</summary>
public sealed record OpinionRun(IReadOnlyList<OpinionRow> Rows, IReadOnlyList<OpinionSpread> Spreads)
{
    /// <summary>Each row's mean distance, in m/s, between the measured velocities and the model's at the same charges, over
    /// the charges every model with numbers ran (<see cref="SharedCharges"/>); NaN for a row not compared.</summary>
    public IReadOnlyList<double> MissMs { get; init; } = [];
    /// <summary>The measured charges every model ran at (0: no closeness is shown).</summary>
    public int SharedCharges { get; init; }
    /// <summary>The rows whose velocities are closest to the measured ones (more than one only on an exact tie); empty
    /// without measured shots.</summary>
    public IReadOnlyList<int> Closest { get; init; } = [];

    public OpinionSpread Of(OpinionQuantity q) => Spreads.First(s => s.Quantity == q);
}

/// <summary>One load through GMP's models side by side, with GMP's engines as GMP calls them. Each model is run
/// with GMP's own settings (built as GMP's app builds them, <see cref="EngineModel.Build"/>: its <c>Bnp1Startup.Settings</c>)
/// through <see cref="Simulation.Run"/> (GMP's <c>Interior.Run</c>), and the measured shots through GMP's Chrono vs Sim
/// (<see cref="ChronoSim.Compute"/>). The BNP1 powders are read from the same file as the app's, into a store of the run's
/// own, so the app's seeds and its seeding settings are never touched; that store's seeds are kept in memory only, as GMP
/// keeps them. Nothing is written. No model is changed, and the spread is never turned into an answer.</summary>
public static class SecondOpinion
{
    /// <summary>The models agree on a quantity when their spread is at most this share of its middle value (2 %).</summary>
    public const double AgreeShare = 0.02;

    /// <summary>Runs <paramref name="load"/> through every model in <see cref="OpinionModel.All"/>, one after the other, with
    /// the BNP1 powders of <paramref name="storeFile"/> and GMP's covolume switch as the user has it. With
    /// <paramref name="charges"/> (the load's measured charges) GMP's Chrono vs Sim is run for each model too.</summary>
    public static OpinionRun Run(XDocument load, string storeFile, bool covolume, IReadOnlyList<Charge> charges, CancellationToken token = default)
    {
        var model = new EngineModel(storeFile);
        bool measured = ChronoSim.Usable(charges);
        var rows = new List<OpinionRow>();
        foreach (var m in OpinionModel.All)
        {
            token.ThrowIfCancellationRequested();
            var settings = model.Build(m.Bnp1, m.HeatLoss, covolume);
            Simulation? sim;
            try { sim = Simulation.Run(load, settings); }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("second opinion run", e); sim = null; }
            token.ThrowIfCancellationRequested();
            ChronoVsSimResult? chrono = null;
            if (measured && sim is { HasNumbers: true })
            {
                try { chrono = ChronoSim.Compute(load, settings, charges); }
                catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("second opinion chrono", e); }
            }
            rows.Add(new(m, sim, chrono));
        }
        return Of(rows);
    }

    /// <summary>The comparison of finished rows (tests feed their own).</summary>
    public static OpinionRun Of(IReadOnlyList<OpinionRow> rows)
    {
        var spreads = new List<OpinionSpread>
        {
            Compare(OpinionQuantity.Peak, rows, r => r.PeakBar),
            Compare(OpinionQuantity.Velocity, rows, r => r.VelocityMs),
            Burnout(rows),
            Compare(OpinionQuantity.TimeToPeak, rows, r => r.TimeToPeakMs),
        };
        var (miss, shared, closest) = Closeness(rows);
        return new(rows, spreads) { MissMs = miss, SharedCharges = shared, Closest = closest };
    }

    /// <summary>The spread of one quantity over the rows that have a finite value for it.</summary>
    public static OpinionSpread Compare(OpinionQuantity q, IReadOnlyList<OpinionRow> rows, Func<OpinionRow, double> value)
    {
        var have = rows.Select((r, i) => (v: r.HasNumbers ? value(r) : double.NaN, i)).Where(x => double.IsFinite(x.v)).ToList();
        if (have.Count < 2) return new(q, have.Count, false, double.NaN, double.NaN, -1, -1);
        var hi = have.MaxBy(x => x.v);
        var lo = have.MinBy(x => x.v);
        double spread = hi.v - lo.v;
        double middle = (hi.v + lo.v) / 2;
        double share = middle != 0 ? Math.Abs(spread / middle) : spread == 0 ? 0 : double.PositiveInfinity;
        return new(q, have.Count, share <= AgreeShare, spread, share, hi.i, lo.i);
    }

    /// <summary>Burnout: where all the powder is burnt when every model burns it in the barrel; a split when some do and some
    /// do not; agreement that it is still burning at the muzzle when none does.</summary>
    static OpinionSpread Burnout(IReadOnlyList<OpinionRow> rows)
    {
        var with = rows.Where(r => r.HasNumbers).ToList();
        int inBarrel = with.Count(r => r.BurnoutInBarrel);
        if (with.Count < 2) return new(OpinionQuantity.Burnout, with.Count, false, double.NaN, double.NaN, -1, -1);
        if (inBarrel == 0) return new(OpinionQuantity.Burnout, with.Count, true, double.NaN, double.NaN, -1, -1, NoneInBarrel: true);
        if (inBarrel < with.Count)
        {
            // the split: the rows that burn out earliest and those still burning at the muzzle
            var early = rows.Select((r, i) => (r, i)).Where(x => x.r.BurnoutInBarrel).MinBy(x => x.r.BurnoutM).i;
            var late = rows.Select((r, i) => (r, i)).First(x => x.r.HasNumbers && !x.r.BurnoutInBarrel).i;
            return new(OpinionQuantity.Burnout, with.Count, false, double.NaN, double.NaN, late, early, Mixed: true);
        }
        return Compare(OpinionQuantity.Burnout, rows, r => r.BurnoutM);
    }

    /// <summary>The mean distance between the measured velocities and each model's (GMP's Chrono vs Sim rows, measured minus
    /// model) over the charges every model with numbers ran, and the rows closest to them.</summary>
    static (IReadOnlyList<double> Miss, int Shared, IReadOnlyList<int> Closest) Closeness(IReadOnlyList<OpinionRow> rows)
    {
        var nan = rows.Select(_ => double.NaN).ToList();
        var compared = rows.Select((r, i) => (r, i)).Where(x => x.r.Chrono is { Rows.Count: > 0 }).ToList();
        if (compared.Count == 0) return (nan, 0, []);
        // GMP's rows are the measured charges in order, the same for every model (which charges count does not depend on
        // the model): a charge is shared when every compared model ran it
        int n = compared.Min(x => x.r.Chrono!.Rows.Count);
        var shared = Enumerable.Range(0, n).Where(k => compared.All(x => x.r.Chrono!.Rows[k].DiffMs is not null)).ToList();
        if (shared.Count == 0) return (nan, 0, []);
        var miss = nan.ToArray();
        foreach (var (r, i) in compared) miss[i] = shared.Average(k => Math.Abs(r.Chrono!.Rows[k].DiffMs!.Value));
        double least = compared.Min(x => miss[x.i]);
        var closest = compared.Where(x => miss[x.i] == least).Select(x => x.i).ToList();
        return (miss, shared.Count, closest);
    }
}
