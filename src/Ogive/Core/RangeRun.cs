using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What "Run at these conditions" found.</summary>
public enum RangeOutcome
{
    /// <summary>Both runs have numbers and the day's differs from the load's own.</summary>
    Ran,
    /// <summary>The day's powder temperature is the load's own: GMP runs nothing more (its calculator's difference is 0).</summary>
    SameTemperature,
    /// <summary>Both runs have numbers and they are the same to the last bit at another temperature: in GMP's engine this
    /// powder does not answer to temperature, so there is nothing to show.</summary>
    NoChange,
    /// <summary>One of the runs has no numbers (GMP's "no result at this powder temperature").</summary>
    NoResult,
}

/// <summary>The open load at a range day's powder temperature, GMP's way. GMP's ballistic calculator corrects a
/// load for another powder temperature (its BallisticViewModel.PowderTempDelta): a copy of the load with the propellant's
/// "pt" set to the temperature (its LoadDocument.Set, "Cel", "decimal"), run once by its ObtTool.Run (the load's own
/// charge, ladder off), against the same run of the load as it is. The engine turns the temperature into the burn rate
/// with Solver.BaPt and the powder's tcc (colder than 21 °C) and tch (warmer), each taken as GMP's standard one when the
/// powder's is 0 (Solver.Coefficients); BNP1 also takes it as the barrel wall's temperature. Nothing is estimated here and
/// the load itself is never changed.</summary>
public sealed record RangeRun(Simulation Own, Simulation? Day, double OwnTempC, double DayTempC, RangeOutcome Outcome,
    bool OwnCold, bool OwnHot)
{
    /// <summary>The numbers to show for the day: the day's run, or the load's own at its own temperature; null when
    /// there is nothing to show (no change, no result).</summary>
    public Simulation? Shown => Outcome switch
    {
        RangeOutcome.Ran => Day,
        RangeOutcome.SameTemperature => Own,
        _ => null,
    };

    /// <summary>The load (a snapshot) as GMP runs it at another powder temperature: GMP's own write of "pt".</summary>
    public static XDocument AtTemperature(XDocument load, double tempC)
    {
        var doc = new LoadDocument(new XDocument(load));
        doc.Set("propellant", "pt", LoadDocument.Format(tempC), "Cel", "decimal");
        return doc.Xml;
    }

    /// <summary>One run of the load as GMP's calculator runs it (ObtTool.Run: its own charge, ladder off).</summary>
    public static Simulation RunAsIs(XDocument load, Settings settings)
    {
        var (_, p) = GrtLoad.Parse(load);
        return Simulation.RunAt(load, settings, p.mc);
    }

    /// <summary>Runs <paramref name="load"/> (a snapshot) at <paramref name="tempC"/> against itself as it is.</summary>
    public static RangeRun At(XDocument load, Settings settings, double tempC)
    {
        var (_, p) = GrtLoad.Parse(load);
        bool cold = p.tcc != 0, hot = p.tch != 0;
        var own = RunAsIs(load, settings);
        if (!Valid(own)) return new(own, null, p.pt, tempC, RangeOutcome.NoResult, cold, hot);
        if (Math.Abs(tempC - p.pt) < 1e-9) return new(own, null, p.pt, tempC, RangeOutcome.SameTemperature, cold, hot);
        var day = RunAsIs(AtTemperature(load, tempC), settings);
        var outcome = !Valid(day) ? RangeOutcome.NoResult
            : day.Result.MuzzleVelocity == own.Result.MuzzleVelocity && day.Result.MaxPressure == own.Result.MaxPressure ? RangeOutcome.NoChange
            : RangeOutcome.Ran;
        return new(own, day, p.pt, tempC, outcome, cold, hot);
    }

    /// <summary>GMP's rule for a usable run here: numbers, and the bullet leaves the barrel.</summary>
    public static bool Valid(Simulation s) => s.HasNumbers && s.Result.MuzzleVelocity > 0;
}
