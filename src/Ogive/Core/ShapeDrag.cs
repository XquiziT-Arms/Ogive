using Grt.Core;
using Ogive.Core.Store;
using Ext = Grt.Engine.Exterior;

namespace Ogive.Core;

/// <summary>The load's bullet as McDrag needs it, in base units (kg, m): its name (as the load names it, the
/// key of its kept shape), weight, diameter and length (GMP's estimate from the weight and diameter when the load has no
/// length, and <see cref="LengthEstimated"/> says so), and the boattail (its length and base diameter; 0 and the
/// diameter for a flat base). One builder for the bullet drag sheet and Downrange, so the two can't drift.</summary>
public sealed record DragBullet(string Name, double MassKg, double DiameterM, double LengthM, bool LengthEstimated, double TailM, double BaseM)
{
    /// <summary>The load's bullet; null when the load has no bullet weight or diameter (or no length can be estimated).</summary>
    public static DragBullet? Of(LoadDocument doc)
    {
        if (TwistCheck.BulletOf(doc) is not { } b) return null;
        var (mass, diameter, length, estimated) = b;
        double tail = 0, baseD = diameter;
        try
        {
            var len = Seating.Read(doc.Snapshot());
            double d = Math.Min(len.TailAM, len.TailBM);
            if (TailAssist.CardFor(len.TailType, len.TailAM, len.TailBM) == TailCard.Boattail && len.TailM > 0 && d > 0 && d < diameter)
                (tail, baseD) = (len.TailM, d);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        return new(NameOf(doc), mass, diameter, length, estimated, tail, baseD);
    }

    /// <summary>The bullet's name as the load gives it: ProjectileName, else the maker and the bullet's name.</summary>
    public static string NameOf(LoadDocument doc)
    {
        string T(string name) => (doc.Get("projectile", name) ?? "").Trim();
        string name = T("ProjectileName");
        return name.Length > 0 ? name : string.Join(" ", new[] { T("mname"), T("pname") }.Where(x => x.Length > 0));
    }

    /// <summary>A nose length (m) the bullet can have: more than 0 and shorter than the bullet without its boattail.</summary>
    public bool NoseFits(double noseM) => double.IsFinite(noseM) && noseM > 0 && noseM < LengthM - TailM;

    /// <summary>A meplat (m) the bullet can have: 0 or more and smaller than its diameter.</summary>
    public bool MeplatFits(double meplatM) => double.IsFinite(meplatM) && meplatM >= 0 && meplatM < DiameterM;

    /// <summary>McDrag's input for this bullet with a nose of <paramref name="noseM"/> to a meplat of <paramref name="meplatM"/>
    /// and the head shape <paramref name="rtr"/>: every length in calibres of the load's diameter, no band.</summary>
    public McDragInput Input(double noseM, double meplatM, double rtr, BoundaryLayer layer = BoundaryLayer.LaminarTurbulent)
    {
        double d = DiameterM;
        return new(d * 1000, LengthM / d, noseM / d, rtr, TailM / d, BaseM / d, meplatM / d, 1, layer);
    }

    /// <summary>McDrag's input from the shape kept for this bullet (<see cref="BulletLots.SetShape"/>), as the drag sheet
    /// fills its boxes from it: no meplat is a sharp point, no head shape a tangent ogive, no layer the sheet's default
    /// boundary layer. Null when there is no nose length, or the kept nose or meplat doesn't fit this bullet.</summary>
    public McDragInput? Kept(BulletShapeNote note)
    {
        if (note.NoseM is not { } nose || !NoseFits(nose)) return null;
        double meplat = note.MeplatM ?? 0, rtr = note.RtR ?? 1;
        if (!MeplatFits(meplat) || !double.IsFinite(rtr) || rtr < 0 || rtr > 1) return null;
        return Input(nose, meplat, rtr, LayerOf(note.Layer));
    }

    /// <summary>The boundary layer a kept number (and the sheet's choice index) stands for.</summary>
    public static BoundaryLayer LayerOf(int? layer) => layer switch
    {
        1 => BoundaryLayer.LaminarLaminar,
        2 => BoundaryLayer.TurbulentTurbulent,
        _ => BoundaryLayer.LaminarTurbulent,
    };

    /// <summary>The shape kept for this bullet in <paramref name="bullets"/>, or null.</summary>
    public BulletShapeNote? NoteIn(BulletFile? bullets) => bullets == null ? null : BulletLots.ShapeOf(bullets, Name, DiameterM);
}

/// <summary>The bullet's own drag curve as GMP's exterior engine flies it (its <see cref="Ext.IDragModel"/>):
/// the retardation ½·ρ·v²·Cd(M)·A/m with A = π·d²/4 and M = the speed over the air's speed of sound, Cd linearly
/// interpolated over the curve's Mach numbers (GMP's <see cref="Ext.Interpolation"/>) and held flat below the first and
/// above the last (for McDrag's table, Mach 0.5 and 4). GMP's own Cd-curve model is not public, so this is Ogive's, the
/// same sum.</summary>
public sealed class ShapeDrag : Ext.IDragModel
{
    readonly double[] _machs, _cds;
    readonly double _area;

    /// <param name="machs">Ascending Mach numbers.</param>
    /// <param name="cds">The drag coefficient at each.</param>
    /// <param name="massKg">The bullet's mass, kg.</param>
    /// <param name="diameterM">The reference diameter, m.</param>
    /// <param name="input">The shape the curve was worked from (null: a curve given directly).</param>
    public ShapeDrag(IReadOnlyList<double> machs, IReadOnlyList<double> cds, double massKg, double diameterM, McDragInput? input = null)
    {
        if (machs.Count == 0 || machs.Count != cds.Count) throw new ArgumentException("the curve needs as many Cd values as Mach numbers", nameof(cds));
        for (int i = 1; i < machs.Count; i++)
            if (!(machs[i] > machs[i - 1])) throw new ArgumentException("the Mach numbers must rise", nameof(machs));
        if (!(massKg > 0) || !double.IsFinite(massKg)) throw new ArgumentOutOfRangeException(nameof(massKg), massKg, "the mass must be above 0");
        if (!(diameterM > 0) || !double.IsFinite(diameterM)) throw new ArgumentOutOfRangeException(nameof(diameterM), diameterM, "the diameter must be above 0");
        _machs = [.. machs];
        _cds = [.. cds];
        MassKg = massKg;
        DiameterM = diameterM;
        Input = input;
        _area = Math.PI * diameterM * diameterM / 4;
    }

    /// <summary>The curve McDrag gives for <paramref name="input"/> (its total Cd0 at the report's Mach numbers), flown for a
    /// bullet of <paramref name="massKg"/>; the reference diameter is the input's. Null when McDrag refuses the shape
    /// (<see cref="McDrag.Problem"/>) or the mass is not above 0.</summary>
    public static ShapeDrag? From(McDragInput input, double massKg)
    {
        if (!(massKg > 0) || !double.IsFinite(massKg) || McDrag.Table(input) is not { } table) return null;
        if (table.Any(r => !double.IsFinite(r.Cd0) || r.Cd0 <= 0)) return null;
        return new ShapeDrag(table.Select(r => r.Mach).ToArray(), table.Select(r => r.Cd0).ToArray(), massKg, input.DiameterMm / 1000, input);
    }

    public double MassKg { get; }
    public double DiameterM { get; }
    /// <summary>The shape the curve comes from (null: a curve given directly).</summary>
    public McDragInput? Input { get; }
    /// <summary>The lowest and highest Mach of the curve: below and above them the Cd is held at the end value.</summary>
    public double MinMach => _machs[0];
    public double MaxMach => _machs[^1];

    /// <summary>The drag coefficient at <paramref name="mach"/>, linear between the curve's points, flat beyond its ends.</summary>
    public double Cd(double mach) => Ext.Interpolation.Interpolate(_machs, _cds, mach);

    public double Retardation(double speed, Ext.Atmosphere atmosphere)
    {
        double mach = speed / atmosphere.SpeedOfSound;
        return 0.5 * atmosphere.Density * speed * speed * Cd(mach) * _area / MassKg;
    }

    /// <summary>What the curve is, for keys that must change when it does (the vertical spread's).</summary>
    public override string ToString() =>
        $"ShapeDrag {{ {Input?.ToString() ?? string.Join(";", _cds.Select(c => c.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))}, MassKg = {MassKg.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, DiameterM = {DiameterM.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} }}";
}
