using Ogive.Core.Store;
using Ext = Grt.Engine.Exterior;

namespace Ogive.Core;

/// <summary>A zero-shift line: two zeros of one scope after each other, where the load or the lot changed, and how far the
/// turrets moved between them (clicks, the angle they turn through with the real click, and the move that makes at the
/// newer zero's distance). A value that cannot be worked out (a turret not typed, no click, no distance) is null.</summary>
public sealed record ZeroShift(ZeroRecord From, ZeroRecord To, bool LoadChanged, bool LotChanged,
    double? ElevationClicks, double? WindageClicks, double? ElevationAngle, double? WindageAngle, double? ElevationMoveM, double? WindageMoveM);

/// <summary>The plain maths of a scope. Angles go through GMP's own conversions
/// (Grt.Engine.Exterior.Units: a milliradian is a thousandth of a radian, a minute of angle a sixtieth of a degree), so a
/// click and GMP's holds on the dope card are the same unit. Nothing here is measured or looked up: every number comes from
/// what the user typed.</summary>
public static class OpticsMath
{
    public const string Moa = "moa", Mil = "mil";

    /// <summary>An angle in radians in a scope's unit (GMP's RadToMil or RadToMoa).</summary>
    public static double FromRad(double rad, string unit) => unit == Mil ? Ext.Units.RadToMil(rad) : Ext.Units.RadToMoa(rad);

    /// <summary>An angle in a scope's unit in radians.</summary>
    public static double ToRad(double angle, string unit) => angle / FromRad(1, unit);

    /// <summary>The angle a move on the target subtends at a distance, in the unit: atan(move / distance).</summary>
    public static double AngleOf(double moveM, double distanceM, string unit) => FromRad(Math.Atan2(moveM, distanceM), unit);

    /// <summary>The move on a target at a distance that an angle in the unit makes: distance × tan(angle).</summary>
    public static double MoveOf(double angle, string unit, double distanceM) => distanceM * Math.Tan(ToRad(angle, unit));

    /// <summary>What the turret was asked for: the clicks dialled times the nominal click, in its unit.</summary>
    public static double Dialled(double clicks, double clickValue) => clicks * clickValue;

    /// <summary>The tall-target factor: the angle the point of impact really moved (from the measured move at the distance)
    /// over the angle dialled. 1 means the turret moves what it says; under 1, less. Null when the numbers give none.</summary>
    public static double? Factor(double clicks, double clickValue, string unit, double distanceM, double measuredM)
    {
        double dialled = Dialled(clicks, clickValue);
        if (!(dialled > 0) || !(distanceM > 0) || !(measuredM > 0)) return null;
        double f = AngleOf(measuredM, distanceM, unit) / dialled;
        return double.IsFinite(f) ? f : null;
    }

    /// <summary>The real click: the nominal click times the factor (1 when there is none).</summary>
    public static double RealClick(double clickValue, double? factor) => clickValue * (factor ?? 1);

    /// <summary>A hold in the scope's unit as clicks of its real click.</summary>
    public static double Clicks(double hold, double realClick) => hold / realClick;

    /// <summary>A trajectory row's elevation hold in the scope's unit (GMP's own figure for it).</summary>
    public static double Elevation(Ext.TrajectoryRow row, string unit) => unit == Mil ? row.ElevationMil : row.ElevationMoa;

    /// <summary>A trajectory row's windage hold in the scope's unit (GMP's own figure for it).</summary>
    public static double Windage(Ext.TrajectoryRow row, string unit) => unit == Mil ? row.WindageMil : row.WindageMoa;

    // ── the sight height, measured on the rifle ────────────────────────────────────────────────────────────────

    /// <summary>At the objective: half the objective bell's outside diameter, the gap from the bell down to the barrel, and
    /// half the barrel's diameter there.</summary>
    public static double SightFromBell(double bellDiameter, double gap, double barrelDiameter) => bellDiameter / 2 + gap + barrelDiameter / 2;

    /// <summary>Over the action: from the top of the scope's main tube down to the bottom of the bolt body, less half the
    /// tube's diameter and half the bolt's (the bolt's axis is the bore's).</summary>
    public static double SightFromTube(double overall, double tubeDiameter, double boltDiameter) => overall - tubeDiameter / 2 - boltDiameter / 2;

    // ── the zero-shift log ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The load of two zeros differs: one has a load and the other none, or the two point at different files (by
    /// path, else by what the load is).</summary>
    public static bool LoadDiffers(LoadLink? a, LoadLink? b)
    {
        if (a == null || b == null) return (a == null) != (b == null);
        if (BrassLots.PathComparer.Equals(a.Path, b.Path)) return false;
        return LoadLinks.FingerprintOf(a) != LoadLinks.FingerprintOf(b);
    }

    public static bool LotDiffers(string a, string b) => !string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The scope's zeros in order (oldest first), and a line each time the load or the lot changed from one zero to
    /// the next.</summary>
    public static IReadOnlyList<ZeroShift> Shifts(ScopeRecord scope, IReadOnlyList<ZeroRecord> zeros)
    {
        var list = new List<ZeroShift>();
        double? click = OpticsStore.RealClick(scope);
        for (int i = 1; i < zeros.Count; i++)
        {
            var (a, b) = (zeros[i - 1], zeros[i]);
            bool load = LoadDiffers(a.Load, b.Load), lot = LotDiffers(a.AmmoLot, b.AmmoLot);
            if (!load && !lot) continue;
            double? de = a.ElevationClicks is { } e0 && b.ElevationClicks is { } e1 ? e1 - e0 : null;
            double? dw = a.WindageClicks is { } w0 && b.WindageClicks is { } w1 ? w1 - w0 : null;
            double? ae = de is { } x && click is { } c ? x * c : null;
            double? aw = dw is { } y && click is { } c2 ? y * c2 : null;
            double? me = ae is { } p && b.RangeM is { } d ? MoveOf(p, scope.ClickUnit, d) : null;
            double? mw = aw is { } q && b.RangeM is { } d2 ? MoveOf(q, scope.ClickUnit, d2) : null;
            list.Add(new ZeroShift(a, b, load, lot, de, dw, ae, aw, me, mw));
        }
        return list;
    }
}
