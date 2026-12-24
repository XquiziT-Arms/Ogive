using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>How far a result is backed by the user's own measured shots.</summary>
public enum TrustLevel : byte
{
    /// <summary>No badge: the result has no numbers.</summary>
    None,
    /// <summary>The load has no measured charge with a mass and a velocity.</summary>
    NotYet,
    /// <summary>Some of the checks back the estimate, some weaken it.</summary>
    Partly,
    /// <summary>Measured shots near the result's charge agree with the model, and no check weakens it.</summary>
    Backed,
}

/// <summary>What a reason is about.</summary>
public enum TrustKind : byte { Shots, Distance, Agree, Compressed, Unburnt, Burnout, Calibration }

/// <summary>A reason backs the estimate, weakens it, or only says something worth knowing.</summary>
public enum TrustTone : byte { Backs, Weakens, Info }

/// <summary>Where a reason's link goes.</summary>
public enum TrustLink : byte { None, Measured, ChronoVsSim, Calibration, BurnRate, LessonFill, LessonBurnout }

/// <summary>One reason, as data: <see cref="Case"/> says which words (Trust.&lt;Kind&gt;.&lt;Case&gt;), the numbers are
/// in GMP's base units (kg, m/s) or fractions. A reason only says why; it never changes or hides a result.</summary>
public sealed record TrustReason(TrustKind Kind, TrustTone Tone, string Case, TrustLink Link)
{
    public double A { get; init; } = double.NaN;
    public double B { get; init; } = double.NaN;
    public double C { get; init; } = double.NaN;
    public int Count { get; init; }
    public int Count2 { get; init; }
}

/// <summary>Where the powder's model values come from, read on the UI thread (the stores are not shared across threads).</summary>
public enum TrustCalibration : byte
{
    /// <summary>BNP1: Ba fitted to the user's shots (GMP's BNP1 store, source "fitted").</summary>
    Fitted,
    /// <summary>Gordon's model: the powder is a calibrated or fitted copy (GMP's dated name).</summary>
    Calibrated,
    /// <summary>BNP1: a Ba the user typed.</summary>
    OwnBa,
    /// <summary>Gordon's model: the user's own powder entry, which may or may not hold a calibration.</summary>
    OwnEntry,
    /// <summary>BNP1: Ba seeded from Gordon's model, or a starting value, or none: not calibrated to the user's shots.</summary>
    Bnp1None,
    /// <summary>Gordon's model: the powder's values as in Gordon's database: not calibrated to the user's shots.</summary>
    None,
    /// <summary>No powder to look at.</summary>
    Unknown,
}

/// <summary>The trust badge of one result: its level and every reason, the passed ones too.</summary>
public sealed record TrustReport(TrustLevel Level, IReadOnlyList<TrustReason> Reasons, double ChargeKg)
{
    public static readonly TrustReport Empty = new(TrustLevel.None, [], double.NaN);
    /// <summary>(10): how much faster the rifle is than the model at the charges comparable to the result's
    /// (GMP's Chrono vs Sim rows, <see cref="TrustCheck.Ahead"/>): the mean difference in m/s and as a share of the measured
    /// velocity. NaN unless the rifle is ahead by more than <see cref="TrustCheck.AheadShare"/>.</summary>
    public double AheadMs { get; init; } = double.NaN;
    public double AheadShareOf { get; init; } = double.NaN;
    /// <summary>The rifle runs well ahead of the model, so the real peak pressure is likely higher than the result's.</summary>
    public bool RifleAhead => double.IsFinite(AheadMs);
    public int Weakening => Reasons.Count(r => r.Tone == TrustTone.Weakens);
}

/// <summary>The trust badge. Built only from the user's own measured shots (the load's measured
/// sheets, as GMP's Chrono vs Sim reads them) and plain checks of GMP's own result: no private, published or third-party
/// check data, and nothing recomputed. Every model number comes from GMP's engine (<see cref="Result"/>: the load ratio,
/// <c>PropellantChargeTooHigh</c>, <c>BurnoutInBarrel</c>, the burnout point and the burnt share; the model velocity at a
/// measured charge from <see cref="ChronoVsSim.Compute"/>). The load is only read (a copy); the result is never changed.
/// Rules.</summary>
public static class TrustCheck
{
    /// <summary>A measured charge within this share of the result's charge is near it.</summary>
    public const double NearShare = 0.02;
    /// <summary>A charge between the lowest and highest measured ones is still covered when the nearest is within this share.</summary>
    public const double BetweenShare = 0.05;
    /// <summary>GMP's own "close" for a model against the chronograph (OBT Auto Fit's 0.5 % of the speed).</summary>
    public static double CloseShare => ObtAutoFit.TolerancePercent / 100;
    /// <summary>(10): the rifle is "well ahead" of the model when its measured mean velocity is more than
    /// this share above the model's, on average over the comparable charges (<see cref="Ahead"/>). Why 2 %: it is four times
    /// GMP's own "close" (<see cref="CloseShare"/>, 0.5 %), so a chronograph's scatter and a lot's spread do not trip it;
    /// and at the same charge a velocity gap that large means the real pressure is well above the model's, since a load's peak
    /// pressure rises much faster than its velocity (in a rifle typically some 2–3 % per 1 % of velocity), enough to move a load
    /// from "Within" past "Near" the limit. A plain 2 % (not a fixed ft/s) holds for a 1,000 ft/s handgun as for a 3,000 ft/s
    /// rifle: about 60 ft/s at 3,000 ft/s. The reviewed 25 Sherman MEGA (rifle 5.6–6.1 % ahead) trips it; a 7 Creedmoor whose
    /// gap is 0.8–2.6 % trips it only at charges where the comparable strings average over 2 % (its top charges), not below.
    /// A model faster than the rifle, or slower by less, says nothing. The rule is GMP's shared one
    /// (<see cref="ChronoVsSim.AheadPercent"/>, the same 2 %), so GMP's speed caution and this badge always agree.</summary>
    public static double AheadShare => ChronoVsSim.AheadPercent / 100;

    /// <summary>Burnout before this share of the bullet's travel is very early.</summary>
    public const double EarlyShare = 0.10;
    /// <summary>Burnout after this share of the bullet's travel (but in the barrel) is late.</summary>
    public const double LateShare = 0.90;

    /// <summary>Where the powder's values come from: BNP1's store for a BNP1 run, else the powder's name (GMP's dated
    /// calibrated or fitted copy) and the user database. Reads only; never throws.</summary>
    public static TrustCalibration CalibrationOf(LoadDocument doc, bool bnp1, Bnp1PowderStore? store, UserDb? user)
    {
        try
        {
            if (BurnRate.Powder(doc) is not { } powder) return TrustCalibration.Unknown;
            if (bnp1)
            {
                if (store == null) return TrustCalibration.Bnp1None;
                var e = BurnRate.Read(store, doc).Entry;
                if (e == null || e.Source == Bnp1Entry.SeededSource || Bnp1Book.IsStarting(e)) return TrustCalibration.Bnp1None;
                return e.Source == "fitted" ? TrustCalibration.Fitted : TrustCalibration.OwnBa;
            }
            // GMP's own rule for a calibrated or fitted copy's name: its dates taken off leave another name
            if (ObtAutoFit.BaseName(powder.Name) != powder.Name.Trim()) return TrustCalibration.Calibrated;
            if (user != null && PowderCalibrationSave.FindUserEntry(user, powder) != null) return TrustCalibration.OwnEntry;
            return TrustCalibration.None;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return TrustCalibration.Unknown; }
    }

    /// <summary>(10): the mean of GMP's Chrono vs Sim differences (measured − model, m/s, and as a share of
    /// the measured velocity) over the measured charges comparable to <paramref name="kg"/>: those within
    /// <see cref="BetweenShare"/> of it, or the nearest one with a difference when none is. NaN when no row has one.
    /// The charges are GMP's shared <see cref="ChronoVsSim.Comparable"/> (the same 5 % window).</summary>
    public static (double Ms, double Share) Ahead(IReadOnlyList<ChronoVsSimRow> rows, double kg)
    {
        var near = ChronoVsSim.Comparable(new ChronoVsSimResult(rows, null, 0, null), kg);
        if (near.Count == 0) return (double.NaN, double.NaN);
        return (near.Average(r => r.DiffMs!.Value), near.Average(r => r.DiffMs!.Value / r.MeasuredMs));
    }

    /// <summary>The badge of <paramref name="sim"/> (a run of <paramref name="load"/>, a copy here) with
    /// <paramref name="settings"/>, the settings it ran with. The measured charges are run by GMP's Chrono vs Sim at their
    /// own masses, with the same settings.</summary>
    public static TrustReport Run(XDocument load, Simulation sim, Settings settings, TrustCalibration calibration, CancellationToken ct = default)
    {
        if (!sim.HasNumbers || !(sim.Result.MuzzleVelocity > 0)) return TrustReport.Empty;
        var doc = new LoadDocument(new XDocument(load));
        var reasons = new List<TrustReason>();
        double kg = sim.ChargeKg;

        // the user's shots: charges with a mass and a velocity that counts, as GMP's Chrono vs Sim takes them
        var charges = Measurements.Sheets(doc).SelectMany(s => s.Charges).ToList();
        ct.ThrowIfCancellationRequested();
        var cvs = ChronoVsSim.Usable(charges) ? ChronoVsSim.Compute(doc.Snapshot(), settings, charges, ct) : null;
        ct.ThrowIfCancellationRequested();
        var rows = cvs?.Rows ?? [];
        bool haveShots = rows.Count > 0;
        bool near = false, agree = false;
        if (!haveShots)
            reasons.Add(new(TrustKind.Shots, TrustTone.Weakens, "None", TrustLink.Measured));
        else
        {
            reasons.Add(new(TrustKind.Shots, TrustTone.Backs, "Some", TrustLink.Measured)
                { Count = rows.Count, Count2 = rows.Sum(r => r.Shots) });

            // distance to the measured charges
            var nearest = rows.MinBy(r => Math.Abs(r.ChargeKg - kg))!;
            double gap = nearest.ChargeKg - kg, share = kg > 0 ? Math.Abs(gap) / kg : double.PositiveInfinity;
            double low = rows.Min(r => r.ChargeKg), high = rows.Max(r => r.ChargeKg);
            bool between = kg >= low - MeasuredSpread.SameMassKg && kg <= high + MeasuredSpread.SameMassKg;
            string where = share <= NearShare ? "Near"
                : between && share <= BetweenShare ? "Between"
                : kg > high ? "Above"
                : kg < low ? "Below"
                : "Gap";
            near = where is "Near" or "Between";
            reasons.Add(new(TrustKind.Distance, near ? TrustTone.Backs : TrustTone.Weakens, where, TrustLink.Measured)
                { A = nearest.ChargeKg, B = Math.Abs(gap), C = share });

            // the model against the chronograph at the nearest measured charge (GMP's Chrono vs Sim row)
            if (nearest.DiffMs is { } diff && nearest.MeasuredMs > 0)
            {
                double off = Math.Abs(diff) / nearest.MeasuredMs;
                agree = off <= CloseShare;
                reasons.Add(new(TrustKind.Agree, agree ? TrustTone.Backs : TrustTone.Weakens, agree ? "Close" : diff > 0 ? "Slower" : "Faster", TrustLink.ChronoVsSim)
                    { A = nearest.ChargeKg, B = Math.Abs(diff), C = off, Count = cvs!.Matched });
            }
            else reasons.Add(new(TrustKind.Agree, TrustTone.Weakens, "NoNumbers", TrustLink.ChronoVsSim) { A = nearest.ChargeKg });
        }

        // plain checks of GMP's result, read as GMP shows them (BatchRow.Of: the load ratio, burnt share, burnout point)
        var r = sim.Result;
        var row = BatchRow.Of(r, kg);
        if (row.ChargeTooHigh)
            reasons.Add(new(TrustKind.Compressed, TrustTone.Weakens, "TooHigh", TrustLink.LessonFill) { A = row.LoadRatio });
        else if (row.LoadRatio > 1)
            reasons.Add(new(TrustKind.Compressed, TrustTone.Weakens, "Yes", TrustLink.LessonFill) { A = row.LoadRatio });
        else
            reasons.Add(new(TrustKind.Compressed, TrustTone.Backs, "No", TrustLink.LessonFill) { A = row.LoadRatio });

        if (!row.BurnoutInBarrel)
            reasons.Add(new(TrustKind.Unburnt, TrustTone.Weakens, "Yes", TrustLink.LessonBurnout) { A = row.Burnt });
        else
        {
            reasons.Add(new(TrustKind.Unburnt, TrustTone.Backs, "No", TrustLink.LessonBurnout) { A = row.Burnt });
            double travel = r.Points.Count > 0 ? r.Points[^1].xp : double.NaN;
            double at = travel > 0 ? row.BurnoutM / travel : double.NaN;
            if (double.IsFinite(at))
            {
                string when = at < EarlyShare ? "Early" : at > LateShare ? "Late" : "Middle";
                reasons.Add(new(TrustKind.Burnout, when == "Middle" ? TrustTone.Backs : TrustTone.Weakens, when, TrustLink.LessonBurnout) { A = at });
            }
        }

        var (tone, link) = calibration switch
        {
            TrustCalibration.Fitted => (TrustTone.Backs, TrustLink.BurnRate),
            TrustCalibration.Calibrated => (TrustTone.Backs, TrustLink.Calibration),
            TrustCalibration.OwnBa => (TrustTone.Info, TrustLink.BurnRate),
            TrustCalibration.OwnEntry => (TrustTone.Info, TrustLink.Calibration),
            TrustCalibration.Bnp1None => (TrustTone.Weakens, TrustLink.BurnRate),
            TrustCalibration.None => (TrustTone.Weakens, TrustLink.Calibration),
            _ => (TrustTone.Info, TrustLink.None),
        };
        if (calibration != TrustCalibration.Unknown) reasons.Add(new(TrustKind.Calibration, tone, calibration.ToString(), link));

        var level = !haveShots ? TrustLevel.NotYet
            : near && agree && reasons.All(x => x.Tone != TrustTone.Weakens) ? TrustLevel.Backed
            : TrustLevel.Partly;
        // the rifle well ahead of the model: GMP's shared speed caution, so both apps say it at the same loads
        return cvs is { } c && ChronoVsSim.Ahead(c, kg) is { } ahead
            ? new(level, reasons, kg) { AheadMs = ahead.MeanGapMs, AheadShareOf = ahead.MeanPercent / 100 }
            : new(level, reasons, kg);
    }
}
