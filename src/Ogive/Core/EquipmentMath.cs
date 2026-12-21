using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>Where a scale stands: never checked, or the last check's age and drift (reading minus the check weight's
/// stated mass, kg), and whether either is past what the user set. A reminder only.</summary>
public sealed record ScaleState(bool NeverChecked, int? DaysSince, bool Overdue, double? LastDriftKg, bool OffTolerance)
{
    public bool Remind => NeverChecked || Overdue || OffTolerance;
}

/// <summary>Two chronographs over the shots both read: the offset (mean of B − A, m/s), the SD of the differences, the 95 %
/// limits of agreement (offset ± 1.96 SD: Bland and Altman), and each one's own mean, SD and ES over those shots (GMP's
/// <see cref="ChargeStats"/>). <see cref="OnlyA"/> and <see cref="OnlyB"/> count shots only one of them read.</summary>
public sealed record ChronoAgreement(int Pairs, int OnlyA, int OnlyB, double OffsetMs, double? SdMs, double? LowMs, double? HighMs, Stat A, Stat B);

/// <summary>An upkeep task's count: rounds since it was last done, and rounds left until it is due (0 or less: due).</summary>
public sealed record UpkeepState(int Since, int? Left, bool Due);

/// <summary>The numbers behind the Equipment sheet. Mean, SD and ES are GMP's (<see cref="ChargeStats"/>,
/// SD n−1, null under two); what a thrower's spread costs in velocity is the model (<see cref="MonteCarlo.Run"/>
/// through GMP's engine) with the charge spread alone; Ogive adds only the drift, the paired differences and the
/// reminders' counting. Records and model estimates, never advice.</summary>
public static class EquipmentMath
{
    /// <summary>The Bland and Altman limits: offset ± this many SDs of the differences.</summary>
    public const double Limits = 1.96;
    /// <summary>The thrower cost's fixed sample count and seed: the same throws give the same estimate every time.</summary>
    public const int CostSamples = MonteCarlo.DefaultSamples, CostSeed = 1;

    /// <summary>Mean, SD and ES of values above 0 (masses in kg, velocities in m/s) by GMP's <see cref="ChargeStats"/>:
    /// each value goes in as one shot's speed. Null when there is none.</summary>
    public static Stat? Of(IEnumerable<double> values)
    {
        var shots = values.Where(v => double.IsFinite(v) && v > 0).Select(v => new Shot("", v, 0, "")).ToList();
        return shots.Count == 0 ? null : ChargeStats.For(new Charge("", 0, "", false, shots), null)?.Velocity;
    }

    /// <summary>A check's drift: what the scale read minus the check weight's stated mass (kg); null when either is not typed.</summary>
    public static double? Drift(ScaleRecord s, ScaleCheck c) => s.CheckKg is { } m && c.ReadKg is { } r ? r - m : null;

    /// <summary>A scale's state on <paramref name="today"/>: the newest check by date (a check without a date counts for
    /// the drift, not for the age). Overdue: more days than the scale's interval since it; off: the newest drift past the
    /// tolerance.</summary>
    public static ScaleState State(ScaleRecord s, DateOnly today)
    {
        var ordered = Equipment.Oldest(s);
        if (ordered.Count == 0) return new(true, null, false, null, false);
        var last = ordered[^1];
        var dated = ordered.Select(c => EntryDates.Parse(c.Date)).OfType<DateTime>().ToList();
        int? days = dated.Count > 0 ? today.DayNumber - DateOnly.FromDateTime(dated.Max()).DayNumber : null;
        bool overdue = days is { } d && s.EveryDays is { } every && d > every;
        double? drift = Drift(s, last);
        bool off = drift is { } x && s.ToleranceKg is { } tol && Math.Abs(x) > tol + 1e-12;
        return new(false, days, overdue, drift, off);
    }

    /// <summary>The drifts in the chart's order (oldest first), checks without one left out.</summary>
    public static IReadOnlyList<double> Drifts(ScaleRecord s) => Equipment.Oldest(s).Select(c => Drift(s, c)).OfType<double>().ToList();

    /// <summary>How two chronographs agree over the shots both read; null under one such shot.</summary>
    public static ChronoAgreement? Agree(ChronoPair p)
    {
        var both = p.Shots.Where(s => s.A is { } a && s.B is { } b && Equipment.SpeedOk(a) && Equipment.SpeedOk(b)).Select(s => (A: s.A!.Value, B: s.B!.Value)).ToList();
        int onlyA = p.Shots.Count(s => s.A != null && s.B == null), onlyB = p.Shots.Count(s => s.B != null && s.A == null);
        if (both.Count == 0) return null;
        var diffs = both.Select(x => x.B - x.A).ToList();
        double offset = diffs.Average();
        // the same n−1 formula GMP's ChargeStats uses; a difference may be below 0, which ChargeStats leaves out, so it
        // is worked out here
        double? sd = diffs.Count < 2 ? null : Math.Sqrt(diffs.Sum(d => (d - offset) * (d - offset)) / (diffs.Count - 1));
        var a = Of(both.Select(x => x.A))!;
        var b = Of(both.Select(x => x.B))!;
        return new(both.Count, onlyA, onlyB, offset, sd, sd is { } s1 ? offset - Limits * s1 : null, sd is { } s2 ? offset + Limits * s2 : null, a, b);
    }

    /// <summary>An upkeep task's count: due when the rounds since it was last done reach its interval.</summary>
    public static UpkeepState State(UpkeepTask t)
    {
        int since = Math.Max(0, t.Rounds - t.DoneAt);
        int? left = t.Every is { } e ? e - since : null;
        return new(since, left, left is <= 0);
    }

    /// <summary>The spreads of a thrower cost run: the charge alone, varied by the throws' SD (kg).</summary>
    public static McSpreads CostSpreads(double sdKg) => McSpreads.None.With(McInput.Charge, new McSpread(true, sdKg));

    public static McOptions CostOptions => new(CostSamples, CostSeed);

    /// <summary>What a thrower's spread costs in velocity: Monte Carlo (GMP's engine, a model estimate) on the
    /// load with its charge varied by <paramref name="sdKg"/> about the load's own charge, every other input as the load
    /// has it. The load is not changed.</summary>
    public static McResult Cost(XDocument load, Settings settings, double sdKg, Action<int>? progress = null, CancellationToken ct = default) =>
        MonteCarlo.Run(load, settings, CostSpreads(sdKg), CostOptions, progress, ct);

    /// <summary>Upkeep tasks due and scales to check on <paramref name="today"/>: the counts the sheet's reminder line says.</summary>
    public static (int Scales, int Tasks) Reminders(EquipmentFile f, DateOnly today) =>
        (f.Scales.Count(s => State(s, today).Remind), f.Upkeep.Count(t => State(t).Due));
}
