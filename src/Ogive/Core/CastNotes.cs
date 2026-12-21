using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>The sizing of a casting held against a slug: sized minus groove and sized minus throat (m, signed); null when
/// either side is not known.</summary>
public sealed record CastSizing(double? OverGrooveM, double? OverThroatM)
{
    public static readonly CastSizing None = new(null, null);
    /// <summary>The casting is larger than the throat (the bullet would be swaged down as it enters it).</summary>
    public bool OverThroat => OverThroatM > 0;
    /// <summary>The casting is not larger than the groove.</summary>
    public bool NotOverGroove => OverGrooveM <= 0;
}

/// <summary>The hardness rule of thumb beside the load's model peak. <see cref="RuleBar"/> is the old rule of thumb
/// (BHN taken as kgf/mm², a pressure: BHN × 98.07 bar, the "BHN × 1,422 psi" of cast-bullet books), not a model.
/// <see cref="ModelBar"/> is GMP's engine's peak pressure for the load as it is (a model estimate), never recomputed here.</summary>
public sealed record HardnessNote(double Bhn, double RuleBar, double ModelBar)
{
    /// <summary>The model peak over the rule-of-thumb figure: 0.1 = 10 % above it, −0.1 = 10 % below.</summary>
    public double Over => ModelBar / RuleBar - 1;
}

/// <summary>What the cast sheet works out. Only sums of what the user typed, the old hardness rule of
/// thumb, and numbers GMP's engine already gave: Ogive has no friction model of its own, and the sized diameter is not
/// fed to the engine. GMP's bullet data for the load (its bullet diameter and bore resistance) is shown as the load has it.</summary>
public static class CastNotes
{
    /// <summary>1 kgf/mm² in bar (9.80665 MPa): BHN read as a pressure.</summary>
    public const double BarPerBhn = 98.0665;
    /// <summary>The cast-bullet books' sizing rule of thumb: about 0.001 in over the groove, and not over the throat.</summary>
    public const double OverGrooveRuleM = 0.0254e-3;

    public static double RuleOfThumbBar(double bhn) => bhn * BarPerBhn;

    public static CastSizing Sizing(CastEntry cast, CastSlug? slug) =>
        cast.SizedM is not { } d || slug == null ? CastSizing.None
        : new(slug.GrooveM is { } g ? d - g : null, slug.ThroatM is { } t ? d - t : null);

    /// <summary>The load's peak pressure from GMP's engine (bar), when the run has numbers; null otherwise.</summary>
    public static double? ModelPeakBar(Simulation? sim) => sim is { HasNumbers: true } && sim.Result.MaxPressure > 0 ? sim.Result.MaxPressure : null;

    /// <summary>The rule of thumb beside the model peak; null without a hardness or a run with numbers.</summary>
    public static HardnessNote? Hardness(double? bhn, Simulation? sim) =>
        bhn is { } b && CastLog.BhnOk(b) && ModelPeakBar(sim) is { } peak ? new(b, RuleOfThumbBar(b), peak) : null;

    /// <summary>GMP's bullet data for the load as it is: its bullet diameter (m) and bore resistance (bar, what the model of
    /// Gordon's Reloading Tool uses for the bullet's grip on the bore); null when the load has none.</summary>
    public static (double? DiameterM, double? ResistanceBar) BulletData(LoadSession session)
    {
        double d = session.GetBase(Fields.BulletDiameter), r = session.GetBase(Fields.Friction);
        return (double.IsFinite(d) && d > 0 ? d : null, double.IsFinite(r) && r > 0 ? r : null);
    }

    /// <summary>The measured weights of a bullet lot (count, mean, spread), as the bullets sheet works them out.</summary>
    public static MeasureStats? Weights(BulletLot? lot) => lot == null ? null : BulletSort.Stats(lot.Pieces, BulletMeasure.Weight);
}
