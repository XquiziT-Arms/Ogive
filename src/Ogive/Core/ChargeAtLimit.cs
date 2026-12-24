using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>How a search for a charge ended.</summary>
public enum LimitOutcome : byte
{
    /// <summary>The model reaches the target at the charge found.</summary>
    Reached,
    /// <summary>The target is not reached up to GMP's compressed-charge limit (<see cref="ChargeAtLimit.MaxLoadRatio"/>): the
    /// charge is the largest on GMP's grid at or under that limit, and its numbers are given.</summary>
    FullCase,
    /// <summary>The target is passed already at the smallest charge the model gives numbers for (GMP's first charge, 0.10 gr,
    /// or the first charge with numbers, past the target by more than a step's worth): the model can't tell where it is
    /// crossed, so no charge is given.</summary>
    AtSmallest,
    /// <summary>GMP's engine refused the load (no numbers at the charge it stopped at, no room for powder, or it threw).</summary>
    Refused,
    /// <summary>Cancelled.</summary>
    Cancelled,
}

/// <summary>A charge found. <see cref="Row"/> is GMP's own result at <see cref="ChargeKg"/> (refused rows have NaN numbers).</summary>
public sealed record LimitHit(LimitOutcome Outcome, double ChargeKg, BatchRow Row)
{
    /// <summary>A charge with numbers to show: the target reached, or GMP's compressed-charge limit.</summary>
    public bool HasCharge => Outcome is LimitOutcome.Reached or LimitOutcome.FullCase && Row.Ran;
}

/// <summary>The charge at which the model reaches a target, for one powder (the one in the load). It calls GMP's
/// own charge search (<see cref="ChargeSearch.Find"/>, the "Assist ▸ Propellant mass" of Gordon's Reloading Tool) with the
/// target and GMP's compressed-charge limit (<see cref="MaxLoadRatio"/>, a load ratio of 1.2: GMP runs a compressed charge
/// up to it and refuses one past it), so it never looks past what GMP runs and never extrapolates. GMP's search scans up
/// from 0.10 gr in 0.10 gr steps and then in 0.01 gr steps (no bisection: only a window of charges gives valid runs); the
/// charge found is the smallest one on its 0.01 gr grid where the target is reached, so the tolerance is
/// <see cref="StepKg"/> (0.01 gr). A peak pressure is a ceiling (item 3): the charge given for it is the
/// largest on the grid at or under it, never the first step past it. Each trial is one plain run of GMP's engine.</summary>
public static class ChargeAtLimit
{
    /// <summary>The tolerance: GMP's charge grid, 0.01 gr.</summary>
    public const double StepKg = ChargeSearch.StepKg;

    /// <summary>The most grid steps looked at under GMP's charge for one at or under the pressure ceiling (GMP's step before its
    /// charge reached nothing, so one is enough unless the model's pressure is not monotone in the charge).</summary>
    const int MostStepsBack = 20;

    /// <summary>GMP's compressed-charge limit, the load ratio its engine flags as too much powder for the case and gives no
    /// numbers past: <c>R.PropellantChargeTooHigh = W.Lv &gt; 1.2</c> (Grt.Engine Solver.cs:121, which then refuses the run).
    /// GMP's own charge search scans further (to 1.5); the search here stops at this limit.</summary>
    public const double MaxLoadRatio = 1.2;

    /// <summary>The charge where the model's peak pressure reaches <paramref name="ceilingBar"/> (bar): the largest 0.01 gr step
    /// at or under it.</summary>
    public static LimitHit Find(XDocument load, Settings settings, double ceilingBar, CancellationToken ct = default) =>
        Search(load, settings, new ChargeTargets(MaxPressure: ceilingBar), ct);

    /// <summary>The charge where the model first reaches any of <paramref name="targets"/> (step B's goal seek gives a
    /// velocity or a pressure). GMP's compressed-charge limit (<see cref="MaxLoadRatio"/>) is added, so the search stops
    /// there: <see cref="LimitOutcome.FullCase"/> when only the limit was reached, with the numbers of the largest grid
    /// charge at or under it (GMP's first grid charge past it is refused by Gordon's model; BNP1 has no such flag, and the
    /// same charge is taken so both models stop at one charge). A target passed already at the first charge with numbers,
    /// by more than a step's worth, is <see cref="LimitOutcome.AtSmallest"/>. In BNP1 mode the load's powder is resolved
    /// once (seeds kept in memory); GMP's "compare" is off.</summary>
    public static LimitHit Search(XDocument load, Settings settings, ChargeTargets targets, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return new(LimitOutcome.Cancelled, double.NaN, BatchRow.Refused());
        var mine = targets with { LoadRatio = null };
        if (!mine.Any) return new(LimitOutcome.Refused, double.NaN, BatchRow.Refused());
        try
        {
            var plain = LadderSweep.Pinned(load, Batch.Plain(settings, ct));
            var found = ChargeSearch.Find(load, plain, targets with { LoadRatio = MaxLoadRatio }, ct);
            switch (found.Failure)
            {
                case ChargeSearchFailure.Cancelled: return new(LimitOutcome.Cancelled, double.NaN, BatchRow.Refused());
                case ChargeSearchFailure.ReachedAtSmallest: return new(LimitOutcome.AtSmallest, double.NaN, BatchRow.Refused());
                case ChargeSearchFailure.None: break;
                default: return new(LimitOutcome.Refused, double.NaN, BatchRow.Refused());
            }
            var r = found.Result!;
            long step = (long)Math.Round(found.ChargeKg / StepKg);   // GMP's grid step: its charge is step × StepKg
            BatchRow At(long k) => BatchRow.Of(ChargeSearch.Trial(load, plain, k * StepKg), k * StepKg);
            if (r.LoadRatio > MaxLoadRatio)
            {
                // past GMP's limit: the step under it is the last GMP runs, and its search found it reaching nothing
                var under = At(step - 1);
                return new(under.Ran ? LimitOutcome.FullCase : LimitOutcome.Refused, (step - 1) * StepKg, under);
            }
            var row = BatchRow.Of(r, found.ChargeKg);
            if (!row.Ran) return new(LimitOutcome.Refused, found.ChargeKg, row);
            // GMP lists the targets reached in ChargeLimit order (the load ratio first): reached when any of the user's is in it
            if (ChargeSearch.Reached(mine, r).Count == 0) return new(LimitOutcome.FullCase, found.ChargeKg, row);
            // (3): a pressure is a ceiling, never passed. GMP's search stops on the first step at or past
            // it; the charge given is the last grid step at or under it (one step down, more only if the model is not monotone)
            if (mine.MaxPressure is { } cap && row.PressureBar > cap)
            {
                for (long k = step - 1; k > 0 && step - k <= MostStepsBack; k--)
                {
                    var under = At(k);
                    if (!under.Ran) break;
                    if (under.PressureBar <= cap) return new(LimitOutcome.Reached, k * StepKg, under);
                }
                // no charge with numbers at or under the ceiling: passed already at the first one the model gives
                return new(LimitOutcome.AtSmallest, double.NaN, BatchRow.Refused());
            }
            // GMP counts a target only on a run with numbers: with none one step under, the target may have been passed
            // long before this charge (a ceiling far under the first pressure the model gives)
            if (!At(step - 1).Ran && PastByMoreThanAStep(mine, row, At(step + 1)))
                return new(LimitOutcome.AtSmallest, double.NaN, BatchRow.Refused());
            return new(LimitOutcome.Reached, found.ChargeKg, row);
        }
        catch (OperationCanceledException) { return new(LimitOutcome.Cancelled, double.NaN, BatchRow.Refused()); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new(LimitOutcome.Refused, double.NaN, BatchRow.Refused()); }
    }

    /// <summary>Every target <paramref name="row"/> reaches is past by more than the change one grid step up gives
    /// (<paramref name="next"/>): the crossing is not at this charge. A step up with no numbers, or no change, counts as past.</summary>
    static bool PastByMoreThanAStep(ChargeTargets targets, BatchRow row, BatchRow next)
    {
        static bool Within(double over, double stepWorth) => over <= stepWorth;
        bool within = false;
        if (targets.MaxPressure is { } p && row.PressureBar >= p)
            within |= next.Ran && Within(row.PressureBar - p, next.PressureBar - row.PressureBar);
        if (targets.MuzzleVelocity is { } v && row.VelocityMs >= v)
            within |= next.Ran && Within(row.VelocityMs - v, next.VelocityMs - row.VelocityMs);
        // the barrel-time targets (GMP's own Assist only) are not judged here
        within |= targets.BarrelTime != null || targets.BulletLeadTime != null;
        return !within;
    }

    /// <summary>One plain run of GMP's engine with the load at this charge (GMP's <see cref="ChargeSearch.Trial"/>), with the
    /// batch's settings.</summary>
    public static Result Trial(XDocument load, Settings settings, double chargeKg, CancellationToken ct = default) =>
        ChargeSearch.Trial(load, LadderSweep.Pinned(load, Batch.Plain(settings, ct)), chargeKg);
}
