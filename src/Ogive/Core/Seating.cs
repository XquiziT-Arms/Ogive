using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>A load's seating lengths as GMP reads them. The cartridge lengths come from GMP's own
/// reader (<c>GrtLoad.Parse</c>), the comparator lengths (CBTO, BBTO, GMP's own fields, <c>GmpFields</c>) as the canvas
/// reads them. Lengths in m; a length the load does not hold is 0 (or null for the comparator ones).</summary>
public sealed record SeatingLengths(double CaseLenM, double BulletLenM, double DepthM, double OalM, double? CbtoM, double? BbtoM,
    double DiameterM, int TailType, double TailM, double TailAM, double TailBM)
{
    /// <summary>The load holds what GMP's link between the lengths needs: the bullet's length and the case's.</summary>
    public bool Linked => BulletLenM > 0 && CaseLenM > 0;
}

/// <summary>Where the newest distance to the lands came from: the barrel the load is shot in and the log entry.</summary>
public sealed record LandsSource(string Barrel, string Date, int Rounds, double LengthM);

/// <summary>A cartridge length against the magazine the user typed: the room left (negative when it is too long).</summary>
public sealed record MagazineFit(double LongestM, double MagazineM)
{
    public double RoomM => MagazineM - LongestM;
    public bool Fits => RoomM >= 0;
}

/// <summary>One step of the jump planner: the seating as the canvas writes it, and the model's run with it. The model
/// knows nothing of the lands: a bullet touching or pushed into them is run as if it were free.</summary>
public sealed record SeatingStep(LadderPoint Point, double DepthM, double OalM, double? CbtoM, double? JumpM, MagazineFit? Magazine, bool Own)
{
    public bool Valid => Point.Valid;
    /// <summary>GMP's inspector warning for the step: the guided depth is under a third of the bullet's diameter.</summary>
    public bool Shallow => Point.Sim.Result.GuidedSeatingDepthTooSmall;
    public double PressureBar => Point.PressureBar;
    public double VelocityMs => Point.VelocityMs;
    /// <summary>GMP's "Barrel time, total" (<c>Result.MuzzleTime</c>, from shot start, ms): the canvas's figure.</summary>
    public double BarrelTimeMs => Point.Sim.Result.MuzzleTime;
}

/// <summary>The jump planner's steps, shortest cartridge first.</summary>
public sealed record SeatingPlan(IReadOnlyList<SeatingStep> Steps, double MaxAllowedBar)
{
    public static readonly SeatingPlan Empty = new([], 0);
}

/// <summary>The seating maths. GMP's links between the cartridge lengths (seating depth = bullet
/// length + case length − overall length; CBTO = case length − seating depth + BBTO, GMP's <c>CbtoFromSeating</c>), the
/// comparator offset the user types, the magazine fit and the jump to the lands, and the jump planner: a seating-depth
/// ladder run through GMP's engine (<see cref="LadderSweep"/>). Nothing here picks a seating depth; every step is shown
/// with the model's numbers as they are.</summary>
public static class Seating
{
    /// <summary>The most steps a plan runs.</summary>
    public const int MostSteps = 41;

    public static SeatingLengths Read(XDocument load)
    {
        var (w, _) = GrtLoad.Parse(load);
        var doc = new LoadDocument(new XDocument(load));
        double? cbto = Positive(LoadEdit.GetBase(doc, LoadEdit.Cbto)), bbto = Positive(LoadEdit.GetBase(doc, LoadEdit.Bbto));
        return new(w.caselen, w.gLen, w.gdepth, w.oal, cbto, bbto, w.Dbul, w.gtailtype, w.gtailh, w.gtaildiaA, w.gtaildiaB);
    }

    static double? Positive(double v) => double.IsFinite(v) && v > 0 ? v : null;

    /// <summary>The overall length with the bullet seated this deep (GMP's link).</summary>
    public static double OalAt(SeatingLengths s, double depthM) => s.BulletLenM + s.CaseLenM - depthM;

    /// <summary>The seating depth that gives this overall length (GMP's link).</summary>
    public static double DepthAt(SeatingLengths s, double oalM) => s.BulletLenM + s.CaseLenM - oalM;

    /// <summary>The cartridge's base-to-ogive length (CBTO) with the bullet seated this deep: case length − seating depth +
    /// BBTO, GMP's <c>CbtoFromSeating</c>; null without a BBTO.</summary>
    public static double? CbtoAt(SeatingLengths s, double depthM, double? bbtoM) =>
        bbtoM is > 0 && s.CaseLenM > 0 && s.CaseLenM - depthM + bbtoM.Value is var v && v > 0 ? v : null;

    /// <summary>What the user's comparator reads for a length: the length plus the offset they typed.</summary>
    public static double ToolReading(double lengthM, double? offsetM) => lengthM + (offsetM ?? 0);

    /// <summary>The length a comparator reading stands for.</summary>
    public static double FromToolReading(double readingM, double? offsetM) => readingM - (offsetM ?? 0);

    /// <summary>The longest cartridge the lot makes at an overall length: each measured bullet seated as deep, its own length
    /// in place of the load's (overall length + the longest bullet − the load's bullet length). Without measured lengths,
    /// the overall length itself.</summary>
    public static double Longest(SeatingLengths s, double oalM, IEnumerable<BulletPiece>? lot)
    {
        var lengths = (lot ?? []).Select(p => p.LengthM).OfType<double>().Where(BulletLots.LengthOk).ToList();
        if (lengths.Count == 0 || !(s.BulletLenM > 0)) return oalM;
        return oalM + lengths.Max() - s.BulletLenM;
    }

    /// <summary>The cartridge against the magazine; null without a magazine length.</summary>
    public static MagazineFit? Fit(double longestM, double? magazineM) =>
        magazineM is { } m && BulletLots.MagazineOk(m) && double.IsFinite(longestM) ? new(longestM, m) : null;

    /// <summary>The jump to the lands: the distance to the lands less the cartridge's length measured the same way (the
    /// overall length, or the CBTO on the comparator). Negative: into the lands. Null when the length it needs is not known.</summary>
    public static double? Jump(string landsAs, double landsM, double oalM, double? cbtoM) =>
        landsAs == SeatingTools.Comparator ? cbtoM is { } c ? landsM - c : null : landsM - oalM;

    /// <summary>The newest distance to the lands in the log of the barrel the load is shot in; null when the load
    /// names no barrel or its barrel has no lands check.</summary>
    public static LandsSource? Lands(RifleFile? rifles, LoadLink? load)
    {
        if (rifles == null || load == null || Rifles.UseOf(rifles, load) is not { } use || Rifles.FindBarrel(rifles, use.Barrel) is not { } barrel)
            return null;
        var log = Rifles.LandsLog(barrel);
        if (log.Count == 0) return null;
        var last = log[^1];
        return new(barrel.Name, last.Date, last.Rounds, last.LengthM);
    }

    /// <summary>The overall lengths a plan steps through, evenly from one to the other.</summary>
    public static IReadOnlyList<double> Lengths(double fromM, double toM, int count)
    {
        count = Math.Clamp(count, 2, MostSteps);
        var list = new double[count];
        for (int i = 0; i < count; i++) list[i] = fromM + (toM - fromM) * i / (count - 1);
        return list;
    }

    /// <summary>The jump planner: a seating-depth ladder through GMP's engine over the given overall lengths, the load's
    /// own seating among them (a step within a millionth of it is the load as it is). Each step's overall length and CBTO
    /// are read back from the load as the canvas writes it; without the load's own BBTO the CBTO uses
    /// <paramref name="bbtoM"/> (the lot's measured base to ogive). A length that leaves no seating depth is not run.</summary>
    public static SeatingPlan Plan(XDocument load, Settings settings, IReadOnlyList<double> oalsM, SeatingTools tools, double? landsM,
        double? bbtoM = null, IEnumerable<BulletPiece>? lot = null, CancellationToken ct = default)
    {
        var s = Read(load);
        if (!s.Linked) return SeatingPlan.Empty;
        double own = LadderSweep.OwnValue(load, LadderAxis.SeatingDepth);
        var depths = oalsM.Where(double.IsFinite).Select(o => DepthAt(s, o)).Where(d => d > 0 && OalAt(s, d) > 0).Distinct().Order().ToList();
        if (depths.Count == 0) return SeatingPlan.Empty;
        var values = LadderSweep.WithLoad(depths, own, depths[0], depths[^1]);
        var sweep = LadderSweep.Run(LadderAxis.SeatingDepth, load, settings, values, ct);
        var pieces = lot?.ToList();
        double? bbto = s.BbtoM ?? (bbtoM is { } b && BulletLots.LengthOk(b) ? b : null);
        var steps = new List<SeatingStep>(sweep.Points.Count);
        foreach (var p in sweep.Points)
        {
            ct.ThrowIfCancellationRequested();
            bool isOwn = p.Value == own;
            var xml = isOwn ? new XDocument(load) : LadderSweep.At(load, LadderAxis.SeatingDepth, p.Value);
            // the depth GMP ran: the stepped load's own, as GMP reads it back (the asked value passes through the load's units)
            double depth = GrtLoad.Parse(xml).Item1.gdepth;
            var at = new LoadDocument(xml);
            double oal = LoadEdit.GetBase(at, Fields.Oal);
            if (!(oal > 0)) oal = OalAt(s, depth);
            double? cbto = s.CbtoM != null && s.BbtoM != null ? Positive(LoadEdit.GetBase(at, LoadEdit.Cbto)) : CbtoAt(s, depth, bbto);
            double? jump = landsM is { } l ? Jump(tools.LandsAs, l, oal, cbto) : null;
            steps.Add(new(p, depth, oal, cbto, jump, Fit(Longest(s, oal, pieces), tools.MagazineM), isOwn));
        }
        return new(steps.OrderBy(x => x.OalM).ToList(), sweep.MaxAllowedBar);
    }
}
