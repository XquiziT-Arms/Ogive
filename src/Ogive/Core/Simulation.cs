using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

public enum PressureLevel { Unknown, Ok, Near, Over }

/// <summary>One run of GMP's engine for a load snapshot, with nothing recomputed: <see cref="Result"/> is exactly what
/// GMP's <c>Interior.Run</c> returned. The arrays are the result's own points laid out for drawing.</summary>
public sealed class Simulation
{
    Simulation(Result r, Work w, double chargeKg)
    {
        Result = r;
        MaxAllowedBar = w.pMaxZul;
        ChargeKg = chargeKg;
        BarrelLengthM = w.xe;
        ShotStartBar = w.ps;
        int n = HasNumbers ? r.Points.Count : 0;
        TimeMs = new double[n];
        PressureBar = new double[n];
        TravelM = new double[n];
        VelocityMs = new double[n];
        Burnt = new double[n];
        for (int i = 0; i < n; i++)
        {
            var p = r.Points[i];
            TimeMs[i] = p.time;
            PressureBar[i] = p.pressure;
            TravelM[i] = p.xp;
            VelocityMs[i] = p.velocity;
            Burnt[i] = p.z;
        }
    }

    public Result Result { get; }
    /// <summary>The cartridge's maximum allowed pressure in bar; 0 = not set.</summary>
    public double MaxAllowedBar { get; }
    public double ChargeKg { get; }
    public double[] TimeMs { get; }
    public double[] PressureBar { get; }
    public double[] TravelM { get; }
    public double[] VelocityMs { get; }
    /// <summary>The share of the powder burnt at each point, 0 to 1 (the engine's z).</summary>
    public double[] Burnt { get; }
    /// <summary>The barrel length (m) and shot-start pressure (bar) the run was made with: what GMP's barrel-time
    /// nodes are worked out from.</summary>
    public double BarrelLengthM { get; }
    public double ShotStartBar { get; }
    /// <summary>The same load through the model of Gordon's Reloading Tool, when this is a BNP1 result and GMP's
    /// "compare" setting is on (its <c>Interior.RunBoth</c>). Null when either side has no numbers, as in GMP.</summary>
    public Simulation? Gordon { get; private init; }

    /// <summary>True when GMP's BNP1 model made this result; <see cref="Seeded"/> when its burn rate was not a
    /// stored one but worked out by GMP from the other model for this load.</summary>
    public bool Bnp1 => Result.ModelLabel.StartsWith("BNP1", StringComparison.Ordinal);
    public bool Seeded => Bnp1 && Result.ModelLabel.Contains("seeded", StringComparison.Ordinal);
    /// <summary>The model in Ogive's words; empty for the model of Gordon's Reloading Tool.</summary>
    public string ModelText => ModelTextOf(Result);
    /// <summary>Which model made a result, in words; "" for the model of Gordon's Reloading Tool.</summary>
    public static string ModelTextOf(Result r) => ModelTextOf(r.ModelLabel);

    /// <summary><see cref="ModelTextOf(Result)"/> from GMP's model label.</summary>
    public static string ModelTextOf(string modelLabel) =>
        !modelLabel.StartsWith("BNP1", StringComparison.Ordinal) ? ""
        : modelLabel.Contains("seeded", StringComparison.Ordinal) ? Loc.T("Sim.Bnp1ModelBurnRateSeeded") : Loc.T("Sim.Bnp1Model");

    /// <summary>GMP's rule for "this result has numbers to show".</summary>
    public bool HasNumbers => !(Result.invalidData || Result.invalidPressure || Result.invalidPropellant);

    /// <summary>Peak pressure over the limit (1 = at the limit); 0 when there is no limit or no result.</summary>
    public double PressureRatio => HasNumbers && MaxAllowedBar > 0 ? Result.MaxPressure / MaxAllowedBar : 0;

    /// <summary>GMP's pressure check: over at or above the limit, near above 90 % of it.</summary>
    public PressureLevel Level =>
        !HasNumbers || MaxAllowedBar <= 0 ? PressureLevel.Unknown
        : Result.MaxPressure >= MaxAllowedBar ? PressureLevel.Over
        : Result.MaxPressure > 0.9 * MaxAllowedBar ? PressureLevel.Near
        : PressureLevel.Ok;

    /// <summary>The load as it is, through GMP's <c>Interior.Run</c>.</summary>
    public static Simulation Run(XDocument load, Settings settings)
    {
        var (w, p) = GrtLoad.Parse(load);
        if (!settings.CompareGrt || settings.Model != InteriorModel.Bnp1)
            return new(Interior.Run(load, settings), w, p.mc);
        var (bnp1, grt) = Interior.RunBoth(load, settings);
        return Paired(bnp1, grt, w, p.mc);
    }

    /// <summary>The load at another charge, through GMP's own ladder step (<c>LadderDriver.RunAt</c>). With
    /// <paramref name="compare"/>, in BNP1 mode with GMP's "compare" setting on, the step is also run in the model of
    /// Gordon's Reloading Tool, as GMP's ladder does for every step since (<c>LadderDriver.RunMain</c>: its
    /// <c>Interior.RunBoth</c> with the step's charge): the BNP1 side is the same run as without it, and
    /// <see cref="Gordon"/> is null when either side has no numbers. Off by default, so the canvas's slider zones and
    /// the self-test do not run every step twice.</summary>
    public static Simulation RunAt(XDocument load, Settings settings, double chargeKg, bool compare = false)
    {
        var (w, _) = GrtLoad.Parse(load);
        if (!compare || !settings.CompareGrt || settings.Model != InteriorModel.Bnp1)
            return new(LadderDriver.RunAt(load, settings, chargeKg), w, chargeKg);
        // GMP's Interior.RunBoth, each side through GMP's own ladder step (its private Charge: the step's charge, the
        // ladder off): the BNP1 side first, then the other model, which gives an invalid result rather than throwing
        var bnp1 = LadderDriver.RunAt(load, settings with { Model = InteriorModel.Bnp1 }, chargeKg);
        Result grt;
        try { grt = LadderDriver.RunAt(load, settings with { Model = InteriorModel.Grt }, chargeKg); }
        catch (Exception e) when (e is not OperationCanceledException) { grt = new Result { invalidData = true }; }
        return Paired(bnp1, grt, w, chargeKg);
    }

    /// <summary>A BNP1 result with the other model's beside it, only when both have numbers (GMP's rule).</summary>
    static Simulation Paired(Result bnp1, Result grt, Work w, double chargeKg)
    {
        var main = new Simulation(bnp1, w, chargeKg);
        var other = new Simulation(grt, w, chargeKg);
        return main.HasNumbers && other.HasNumbers
            ? new(bnp1, w, chargeKg) { Gordon = other }
            : main;
    }

    /// <summary>GMP's "compressed charge" load ratio (its <c>Result.CompressedCharge</c>, <c>W.Lv &gt; 1.03</c>, and its
    /// powder search's note): the fill Ogive calls compressed.</summary>
    public const double CompressedLoadRatio = 1.03;

    /// <summary>Why a result has no numbers, or what to watch, in Ogive's own words. Empty when all is well. GMP's order
    /// (its <c>ResultView.Messages</c>): the reasons for no numbers first, then the pressure, then Gordon's notes on a valid
    /// result (friction below zero with the errors; under 85 % burnt, compressed, hardly fits and shot shell after the
    /// burnout line). A charge too small or too high gives no numbers in Gordon's model (as Gordon's Reloading Tool): its own
    /// reason is said, not the general "missing or out of range".</summary>
    public IReadOnlyList<Notice> Notices()
    {
        var r = Result;
        var list = new List<Notice>();
        bool chargeSaysWhy = r.PropellantChargeTooSmall || r.PropellantChargeTooHigh;
        if (r.invalidData && !chargeSaysWhy) list.Add(new(true, Loc.T("Sim.SomeInputsAreMissingOr")));
        if (r.invalidPropellant) list.Add(new(true, Bnp1
            ? Loc.T("Sim.TheBnp1ModelHasNo")
            : Loc.T("Sim.ThePowdersDataIsIncomplete")));
        if (r.invalidPressure && !r.invalidData) list.Add(new(true, r.Bnp1TimedOut
            ? Loc.T("Sim.TheBulletDidNotLeave")
            : Loc.T("Sim.TheSimulationDidNotProduce")));
        if (r.Bnp1FastPowder) list.Add(new(false, Loc.T("Sim.ThisPowderIsFasterThan")));
        if (r.PropellantChargeTooHigh) list.Add(new(true, Loc.T("Sim.TheChargeDoesNotFit")));
        if (r.PropellantChargeTooSmall) list.Add(new(true, Loc.T("Sim.ChargeTooSmallNoResult")));
        if (r.FrictionTooLow) list.Add(new(true, Loc.T("Sim.FrictionBelowZero")));   // an error in Gordon's notes; numbers stay
        if (Level == PressureLevel.Over) list.Add(new(true, Loc.T("Sim.PeakPressureIsAtOr")));
        else if (Level == PressureLevel.Near) list.Add(new(false, Loc.T("Sim.PeakPressureIsWithin10")) { RepeatsBadge = true });
        if (HasNumbers && !r.BurnoutInBarrel) list.Add(new(false, Loc.T("Sim.ThePowderIsStillBurning")));
        if (r.PoorBurn) list.Add(new(false, Loc.T("Sim.UnderPartBurnt")));
        if (r.CompressedCharge) list.Add(new(false, Loc.T("Sim.CompressedOver103")));
        if (r.ImpossibleFill) list.Add(new(false, Loc.T("Sim.HardlyFits")));
        if (r.ShotShell) list.Add(new(false, Loc.T("Sim.ShotShellExperimental")));
        if (r.GuidedSeatingDepthTooSmall) list.Add(new(false, Loc.T("Sim.TheBulletIsSeatedVery")));
        return list;
    }
}

public sealed record Notice(bool Serious, string Text)
{
    /// <summary>True for the note that only repeats the "near the limit" badge.</summary>
    public bool RepeatsBadge { get; init; }
}

/// <summary>A result against the pressure limit as Ogive says it: always words with an icon and a tone. The levels
/// are GMP's (<see cref="Simulation.Level"/>); the last half percent under the limit is called "at the limit", so a
/// load never reads as having room it does not have.</summary>
public static class Status
{
    public static bool AtLimit(Simulation sim) => sim.Level == PressureLevel.Near && sim.PressureRatio >= 0.995;

    /// <summary>The badge's words for a peak pressure against a limit (both bar; a limit of 0 is none), by the same levels
    /// as <see cref="Simulation.Level"/> and <see cref="AtLimit"/> (the batch file marks them too).</summary>
    public static string TextOf(double pressureBar, double limitBar) =>
        !double.IsFinite(pressureBar) ? ""
        : limitBar <= 0 ? Loc.T("Canvas.NoPressureLimitSet")
        : pressureBar >= limitBar ? Loc.T("Canvas.OverTheLimit")
        : pressureBar > 0.9 * limitBar ? Loc.T(pressureBar / limitBar >= 0.995 ? "Canvas.AtTheLimit" : "Canvas.NearTheLimit")
        : Loc.T("Canvas.WithinTheLimit");

    public static (string Text, string Icon, string Tone) Of(Simulation sim) => sim.Level switch
    {
        PressureLevel.Over => (Loc.T("Canvas.OverTheLimit"), "stop", "danger"),
        PressureLevel.Near => (AtLimit(sim) ? Loc.T("Canvas.AtTheLimit") : Loc.T("Canvas.NearTheLimit"), "alert", "warn"),
        PressureLevel.Ok => (Loc.T("Canvas.WithinTheLimit"), "check", "ok"),
        _ => (sim.HasNumbers ? Loc.T("Canvas.NoPressureLimitSet") : Loc.T("Canvas.NoResultYet"), "info", "muted"),
    };
}
